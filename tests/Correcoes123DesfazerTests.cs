using System.IO;
using SRT;
using SRT.Core;

// Desfazer na 1.2.3: Undo last sync quando a fila pôs duas cópias na mesma conta (uma Copy e uma mira) e o passo Preset de uma
// automação depois de Undo system changes com o modo No phone. Primeiro o comportamento (Cs2ConfigStore num userdata inventado, as
// regras estáticas da janela); a fonte só se lê para ver que a janela usa essas regras.
static class Correcoes123DesfazerTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    static string Temp(string what)
    {
        var d = Path.Combine(Path.GetTempPath(), "pickroute-d123-" + what + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(d);
        return d;
    }

    static void Drop(string dir) { try { Directory.Delete(dir, true); } catch { } }

    static void Guarded(Action<string, bool, string> check, string name, Action test)
    {
        try { test(); }
        catch (Exception ex) { check(name, false, ex.GetType().Name + ": " + ex.Message); }
    }

    public static void Run(Action<string, bool, string> check)
    {
        Guarded(check, "Undo last sync com duas cópias na fila", () => UndoDuasCopias(check));
        Guarded(check, "preset depois de Undo system changes em No phone", () => PresetNoPhone(check));
    }

    // ------------------------------------------------------------ Undo last sync com duas cópias na fila

    const string D = "76561198000000051", E = "76561198000000052";
    const string Mira = "CSGO-Cn37R-YE7vo-pLCAL-aURmZ-z6zkG";

    static string Keys(string mouse4) => Cs2Config.Crlf("\"config\"\n{\n\t\"bindings\"\n\t{\n\t\t\"MOUSE4\"\t\t\"" + mouse4 + "\"\n\t\t\"e\"\t\t\"+use\"\n\t}\n}\n");

    static string Convars(params (string K, string V)[] kv) =>
        Cs2Config.Crlf("\"config\"\n{\n\t\"convars\"\n\t{\n" + string.Concat(kv.Select(x => $"\t\t\"{x.K}\"\t\t\"{x.V}\"\n")) + "\t}\n}\n");

    static string PathOf(string ud, string id, CfgPart p) => Path.Combine(ud, Cs2Config.Id32(id), "730", Cs2Config.PathsOf(p).Local);

    static void Put(string ud, string id, CfgPart p, string text)
    {
        var f = PathOf(ud, id, p);
        Directory.CreateDirectory(Path.GetDirectoryName(f)!);
        File.WriteAllText(f, text);
    }

    static string Now(string ud, string id, CfgPart p) => File.Exists(PathOf(ud, id, p)) ? File.ReadAllText(PathOf(ud, id, p)) : null;

    /// <summary>Um userdata com D (a origem) e E (o alvo), e o store com o CS2 aberto até <paramref name="running"/> dizer o contrário.</summary>
    static (string Ud, Cs2ConfigStore Store, string KeysE, string ConvE) Mundo(string root, Func<bool> running)
    {
        var ud = Path.Combine(root, "userdata");
        Put(ud, D, CfgPart.Keys, Keys("+jump"));
        Put(ud, D, CfgPart.Convars, Convars(("cl_crosshairsize", "7"), ("cl_crosshairgap", "1"), ("cl_crosshairstyle", "2"), ("sensitivity", "2")));
        var keysE = Keys("<unbound>");
        var convE = Convars(("cl_crosshairsize", "2"), ("cl_crosshairstyle", "4"), ("sensitivity", "3"));
        Put(ud, E, CfgPart.Keys, keysE);
        Put(ud, E, CfgPart.Convars, convE);
        return (ud, new Cs2ConfigStore(ud, Path.Combine(root, "store")) { Cs2Running = running }, keysE, convE);
    }

    // Com o CS2 aberto a fila guarda várias cópias para a mesma conta (uma Copy e uma mira) e, ao fechar, entram todas na mesma sync.
    // O Undo last sync punha de volta só a cópia de segurança mais antiga dessa conta: a mira (ou a Copy) que entrou a seguir ficava.
    // Agora cada ficheiro volta ao que era antes da 1.ª cópia da sync que lhe mexeu.
    static void UndoDuasCopias(Action<string, bool, string> check)
    {
        // Como no aviso: Copy das binds de D para E e uma mira para E, as duas na fila; o CS2 fecha; Undo last sync.
        var root = Temp("duas");
        try
        {
            var running = true;
            var (ud, store, keysE, convE) = Mundo(root, () => running);
            var copy = store.Push(new CfgJob { SourceId = D, Target = E, Categories = new() { "binds" }, Reason = CfgTrigger.Copy }, "q1");
            var cross = store.ApplyCrosshair(Mira, new[] { E }, "q2").Single();
            running = false;
            var ran = store.FlushPending("s1");
            var keysCopied = Now(ud, E, CfgPart.Keys);
            var convCopied = Now(ud, E, CfgPart.Convars);
            var failed = new List<string>();
            var n = store.UndoLast("u1", failed);
            var both = copy.Outcome == CfgOutcome.Queued && cross.Outcome == CfgOutcome.Queued && ran.Count == 2 && ran.All(r => r.Outcome == CfgOutcome.Copied)
                && keysCopied.Contains("+jump") && !Cs2Config.SameText(convCopied, convE);
            check("Configs: Undo last sync desfaz as duas cópias que a fila pôs na mesma conta (a Copy e a mira)",
                both && n == 1 && failed.Count == 0 && Cs2Config.SameText(Now(ud, E, CfgPart.Keys), keysE) && Cs2Config.SameText(Now(ud, E, CfgPart.Convars), convE),
                $"fila {string.Join(",", ran.Select(r => r.Outcome))}, undo {n}, por repor {failed.Count}, binds {(Cs2Config.SameText(Now(ud, E, CfgPart.Keys), keysE) ? "voltaram" : "ficaram")}, mira {(Cs2Config.SameText(Now(ud, E, CfgPart.Convars), convE) ? "voltou" : "ficou")}");
        }
        finally { Drop(root); }

        // As duas no mesmo ficheiro: uma mira e depois uma Copy da mira e das binds. O ficheiro das definições volta ao de antes da
        // mira (a 1.ª cópia), não ao que ficou entre as duas.
        root = Temp("mesmo");
        try
        {
            var running = true;
            var (ud, store, keysE, convE) = Mundo(root, () => running);
            var cross = store.ApplyCrosshair(Mira, new[] { E }, "q1").Single();
            var copy = store.Push(new CfgJob { SourceId = D, Target = E, Categories = new() { "binds", "crosshair" }, Reason = CfgTrigger.Copy }, "q2");
            running = false;
            var ran = store.FlushPending("s1");
            var failed = new List<string>();
            var n = store.UndoLast("u1", failed);
            check("Configs: com duas cópias no mesmo ficheiro, Undo last sync volta ao que ele era antes da primeira",
                cross.Outcome == CfgOutcome.Queued && copy.Outcome == CfgOutcome.Queued && ran.Count == 2 && ran.All(r => r.Outcome == CfgOutcome.Copied)
                && n == 1 && failed.Count == 0 && Cs2Config.SameText(Now(ud, E, CfgPart.Keys), keysE) && Cs2Config.SameText(Now(ud, E, CfgPart.Convars), convE),
                $"fila {string.Join(",", ran.Select(r => r.Outcome))}, undo {n}, por repor {failed.Count}");
        }
        finally { Drop(root); }

        // Uma só cópia continua igual: volta tudo, uma conta.
        root = Temp("uma");
        try
        {
            var (ud, store, keysE, convE) = Mundo(root, () => false);
            var r = store.ApplyCrosshair(Mira, new[] { E }, "s1").Single();
            var copied = Now(ud, E, CfgPart.Convars);
            var failed = new List<string>();
            var n = store.UndoLast("u1", failed);
            check("Configs: com uma só cópia, Undo last sync continua a repor a conta",
                r.Outcome == CfgOutcome.Copied && !Cs2Config.SameText(copied, convE) && n == 1 && failed.Count == 0 && Cs2Config.SameText(Now(ud, E, CfgPart.Convars), convE) && Cs2Config.SameText(Now(ud, E, CfgPart.Keys), keysE)
                && !store.CanUndo, $"{r.Outcome}, undo {n}, por repor {failed.Count}");
        }
        finally { Drop(root); }
    }

    // ------------------------------------------------------------ Preset depois de Undo system changes, com No phone

    // Depois de Undo system changes o passo Preset de uma automação espera por Turn on protection, que em No phone recusa: ficava
    // parado para sempre. O passo e o preset de início continuam parados com a marca em todos os modos; em No phone, mudar as regiões
    // à mão (um preset, uma região, um atalho, Allow all) tira a marca, e o passo parado diz isso em vez de mandar ligar a proteção.
    // Fora do No phone fica como estava (Turn on protection).
    static void PresetNoPhone(Action<string, bool, string> check)
    {
        check("Depois de Undo system changes, em No phone com a marca o preset das regiões continua parado",
            MainWindow.StartPresetHeld(false, systemUndone: true), "");
        var depois = MainWindow.UndoneAfterRegionsByHand(systemUndone: true, noPhone: true);
        check("Em No phone, mudar as regiões à mão tira a marca e o preset volta a correr",
            !depois && !MainWindow.StartPresetHeld(false, depois), "");
        var fora = MainWindow.UndoneAfterRegionsByHand(systemUndone: true, noPhone: false);
        check("Fora do No phone, mudar as regiões à mão não tira a marca (é o Turn on protection que a tira, como antes)",
            fora && MainWindow.StartPresetHeld(false, fora), "");
        check("Sem a marca, mudar as regiões à mão não a põe", !MainWindow.UndoneAfterRegionsByHand(false, true) && !MainWindow.UndoneAfterRegionsByHand(false, false), "");

        var noPhone = MainWindow.PresetHeldText(noPhone: true);
        var phone = MainWindow.PresetHeldText(noPhone: false);
        check("Em No phone o passo parado não manda fazer Turn on protection (lá recusa) e diz que Regions traz as regras",
            !noPhone.Contains("Turn on protection") && noPhone.Contains("Regions"), noPhone);
        check("Fora do No phone o passo parado continua a mandar fazer Turn on protection", phone.Contains("Turn on protection"), phone);

        // Lido na fonte: o passo, as regiões à mão e a regra dos IPs banidos correm na janela.
        var auto = Src("Views", "MainWindow.Automation.cs");
        var setBlocked = Src("Views", "MainWindow.Regions.cs");
        check("O plano e a corrida do passo Preset dizem o texto do modo; a mudança à mão em Regions tira a marca e volta a pôr a regra dos IPs banidos",
            auto.Split("PresetHeldText(w._s.NoPhone)").Length - 1 == 2 && !auto.Contains("Turn on protection brings the app's rules back")
            && setBlocked.Contains("UndoneAfterRegionsByHand(_s.SystemUndone, _s.NoPhone)") && setBlocked.Contains("if (undoneByHand) ApplyBannedIpBlock();"), "");
    }
}
