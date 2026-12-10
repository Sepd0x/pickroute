using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using SRT;
using SRT.Core;

// Erros ainda por corrigir, um teste por erro: cada um diz o comportamento certo e falha enquanto o erro estiver no código. Só corre
// com o seu filtro; entra na corrida completa quando as correções entrarem. Primeiro o comportamento (pastas temporárias, Guard com
// broker e Firewall falsos, adb falso, Cs2ConfigStore num userdata inventado); só se lê a fonte quando o comportamento precisa da
// janela ou do Windows a sério, e cada um desses diz porquê.
static class ErrosPorCorrigirTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    /// <summary>O corpo de um método no ficheiro (da assinatura até à chaveta que fecha ao mesmo nível).</summary>
    static string Body(string src, string signature)
    {
        var i = src.IndexOf(signature, StringComparison.Ordinal);
        if (i < 0) return "";
        var open = src.IndexOf('{', i);
        if (open < 0) return "";
        var depth = 0;
        for (var j = open; j < src.Length; j++)
        {
            if (src[j] == '{') depth++;
            else if (src[j] == '}' && --depth == 0) return src[i..(j + 1)];
        }
        return src[i..];
    }

    /// <summary>Um membro com corpo de expressão (=&gt;): da assinatura até ao ; que o fecha.</summary>
    static string Expr(string src, string signature)
    {
        var i = src.IndexOf(signature, StringComparison.Ordinal);
        if (i < 0) return "";
        var end = src.IndexOf(';', i);
        return end < 0 ? src[i..] : src[i..(end + 1)];
    }

    /// <summary>O texto de <paramref name="from"/> (a primeira ou a última vez) até ao <paramref name="to"/> seguinte.</summary>
    static string Between(string src, string from, string to, bool last = false)
    {
        var i = last ? src.LastIndexOf(from, StringComparison.Ordinal) : src.IndexOf(from, StringComparison.Ordinal);
        if (i < 0) return "";
        var j = src.IndexOf(to, i + from.Length, StringComparison.Ordinal);
        return j < 0 ? src[i..] : src[i..j];
    }

    static string Temp(string what)
    {
        var d = Path.Combine(Path.GetTempPath(), "pickroute-erros-" + what + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(d);
        return d;
    }

    static void Drop(string dir) { try { Directory.Delete(dir, true); } catch { } }

    /// <summary>Um teste que lança conta como falha com o erro, e os outros correm na mesma.</summary>
    static async Task Guarded(Action<string, bool, string> check, string name, Func<Task> test)
    {
        try { await test(); }
        catch (Exception ex) { check(name, false, ex.GetType().Name + ": " + ex.Message); }
    }

    public static async Task Run(Action<string, bool, string> check)
    {
        await Guarded(check, "6 cópia original", () => { CopiaOriginal(check); return Task.CompletedTask; });
        await Guarded(check, "7 undo por cima do jogo", () => { UndoPorCima(check); return Task.CompletedTask; });
        await Guarded(check, "8 mira tira a Copy", () => { MiraTiraCopy(check); return Task.CompletedTask; });
        await Guarded(check, "9 Undo system changes", () => { DepoisDoUndoSystem(check); return Task.CompletedTask; });
        await Guarded(check, "10 rejoin de outra sessão", () => { RejoinDeOutraSessao(check); return Task.CompletedTask; });
        await Guarded(check, "22 Test da automação de staff", () => { TestDoStaff(check); return Task.CompletedTask; });
        await Guarded(check, "23 perfis Steam sem resposta", () => { PerfisSemResposta(check); return Task.CompletedTask; });
        await Guarded(check, "24 chegada retida", () => ChegadaRetida(check));
    }

    // ------------------------------------------------------------ 6 a 8. Configs do CS2

    const string D = "76561198000000041", E = "76561198000000042";

    static string KeysOf(string mouse4) => Cs2Config.Crlf("\"config\"\n{\n\t\"bindings\"\n\t{\n\t\t\"MOUSE4\"\t\t\"" + mouse4 + "\"\n\t\t\"e\"\t\t\"+use\"\n\t}\n}\n");

    static string KeysPath(string ud, string id) => Path.Combine(ud, Cs2Config.Id32(id), "730", Cs2Config.PathsOf(CfgPart.Keys).Local);

    static void PutKeys(string ud, string id, string text)
    {
        var p = KeysPath(ud, id);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, text);
    }

    static CfgJob CopyKeys(string reason = CfgTrigger.Copy) => new() { SourceId = D, Target = E, Categories = new() { "binds" }, Reason = reason };

    // A limpeza guarda as mais novas e a original (a config da conta antes de a app lhe mexer). A original é a primeira pelo nome
    // (Backups marca-a assim), não a de data de criação mais antiga: uma pasta com a data de criação de 2020 levava a original.
    static void CopiaOriginal(Action<string, bool, string> check)
    {
        var root = Temp("copias");
        try
        {
            var ud = Path.Combine(root, "userdata");
            PutKeys(ud, D, KeysOf("+jump"));
            PutKeys(ud, E, KeysOf("<unbound>"));
            var store = new Cs2ConfigStore(ud, Path.Combine(root, "store")) { Cs2Running = () => false, KeepBackups = 1 };
            var r1 = store.Push(CopyKeys(), "b1");
            var original = store.Backups().Where(b => b.SteamId == E).Select(b => b.Dir).SingleOrDefault();
            Thread.Sleep(30);
            PutKeys(ud, D, KeysOf("+duck"));
            var r2 = store.Push(CopyKeys(), "b2");
            var second = store.Backups().Where(b => b.SteamId == E && b.Dir != original).Select(b => b.Dir).FirstOrDefault();
            if (second != null) Directory.SetCreationTimeUtc(second, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            Thread.Sleep(30);
            PutKeys(ud, D, KeysOf("+walk"));
            var r3 = store.Push(CopyKeys(), "b3");
            var ran = r1.Outcome == CfgOutcome.Copied && r2.Outcome == CfgOutcome.Copied && r3.Outcome == CfgOutcome.Copied && original != null && second != null;
            check("Configs: a limpeza das cópias guarda a original (a primeira pelo nome), mesmo com outra de data de criação mais antiga",
                ran && Directory.Exists(original), $"{r1.Outcome} {r2.Outcome} {r3.Outcome}, original {(original != null && Directory.Exists(original) ? "ficou" : "foi apagada")}");
        }
        finally { Drop(root); }
    }

    // Undo last sync põe de volta o ficheiro inteiro da cópia: o que o jogador mudou no jogo depois da sync perdia-se sem aviso.
    static void UndoPorCima(Action<string, bool, string> check)
    {
        var root = Temp("undo");
        try
        {
            var ud = Path.Combine(root, "userdata");
            PutKeys(ud, D, KeysOf("+jump"));
            PutKeys(ud, E, KeysOf("<unbound>"));
            var store = new Cs2ConfigStore(ud, Path.Combine(root, "store")) { Cs2Running = () => false };
            var r = store.Push(CopyKeys(CfgTrigger.Login), "s1");
            PutKeys(ud, E, KeysOf("+changed-in-game"));
            var failed = new List<string>();
            var n = store.UndoLast("u1", failed);
            var now = File.Exists(KeysPath(ud, E)) ? File.ReadAllText(KeysPath(ud, E)) : null;
            check("Configs: Undo last sync não escreve por cima do que mudou no jogo depois da sync",
                r.Outcome == CfgOutcome.Copied && now != null && now.Contains("+changed-in-game"), $"undo {n}, por repor {failed.Count}");
        }
        finally { Drop(root); }
    }

    // Com o CS2 aberto a fila guarda uma cópia por conta: uma mira que entra tirava a Copy pedida que esperava (o DropQueued guarda-as).
    static void MiraTiraCopy(Action<string, bool, string> check)
    {
        var root = Temp("fila");
        try
        {
            var ud = Path.Combine(root, "userdata");
            PutKeys(ud, D, KeysOf("+jump"));
            PutKeys(ud, E, KeysOf("<unbound>"));
            var store = new Cs2ConfigStore(ud, Path.Combine(root, "store")) { Cs2Running = () => true };
            var copy = store.Push(new CfgJob { SourceId = D, Target = E, Categories = new() { "video" }, Reason = CfgTrigger.Copy }, "q1");
            var cross = store.ApplyCrosshair("CSGO-Cn37R-YE7vo-pLCAL-aURmZ-z6zkG", new[] { E }, "q2").Single();
            var kept = store.State.Pending.Any(j => j.Reason == CfgTrigger.Copy && j.Categories.Contains("video"));
            check("Configs: com o CS2 aberto, uma mira posta na fila não tira a Copy que já esperava para a mesma conta",
                copy.Outcome == CfgOutcome.Queued && cross.Outcome == CfgOutcome.Queued && kept,
                string.Join(" | ", store.State.Pending.Select(j => j.Reason + ":" + string.Join("+", j.Categories))));
        }
        finally { Drop(root); }
    }

    // ------------------------------------------------------------ 9. Depois de Undo system changes

    // Depois de Undo system changes nada volta sozinho até Turn on protection (Settings.SystemUndone): o preset de início já espera
    // (StartPresetHeld), mas uma automação com o passo Preset voltava a escrever a regra das regiões. Lido na fonte: as automações
    // correm na janela.
    static void DepoisDoUndoSystem(Action<string, bool, string> check)
    {
        var auto = Src("Views", "MainWindow.Automation.cs");
        var raise = Body(auto, "void AutoRaise(AutoEvent e)");
        var preset = Between(auto, "case AutoCatalog.Preset:", "case AutoCatalog.Idle:", last: true);
        var now = Body(Src("Views", "MainWindow.RegionPresets.cs"), "async Task<bool> ApplyRegionPresetNow(");
        bool Held(string t) => t.Contains("SystemUndone") || t.Contains("StartPresetHeld");
        check("Depois de Undo system changes: uma automação não volta a pôr a regra das regiões (o passo Preset espera, como o preset de início)",
            preset.Length > 0 && (Held(raise) || Held(preset) || Held(now)), "");
    }

    // ------------------------------------------------------------ 10. Change IP & rejoin de uma automação

    // O passo Change IP & rejoin de uma automação ia ao último servidor guardado, mesmo de outra sessão do CS2 (o de ontem). O passo
    // Rejoin já usa o servidor do evento (BackTo, CrashServer). Lido na fonte: o passo corre na janela com o CS2.
    static void RejoinDeOutraSessao(Action<string, bool, string> check)
    {
        var auto = Src("Views", "MainWindow.Automation.cs");
        var plan = Body(auto, "AutoPlan AutoRejoinPlan(AutoEvent e)");
        var run = Between(auto, "case AutoCatalog.ChangeIpRejoin:", "return new(false, step.Action);", last: true);
        bool ThisSession(string t) => t.Contains("BackTo(") || t.Contains("RejoinTarget(") || t.Contains("CrashServer(") || t.Contains("LastServerRecent")
            || t.Contains("RejoinRecent(") || t.Contains("e.Server");
        check("Automações: Change IP & rejoin só volta a um servidor desta sessão do CS2 (o do evento), nunca ao último guardado de outra",
            plan.Length > 0 && run.Length > 0 && ThisSession(plan) && ThisSession(run), "");
    }

    // ------------------------------------------------------------ 22. O Test de uma automação de staff

    // O Test de uma automação do servidor inventa o evento (ServerPretend) e passa-o ao motor sem perguntar se a vigia lê o servidor
    // (WatchBlock): diz "Would run now" com o servidor fora da lista de Servers, Servers desligado ou a consola sem -condebug, e aí a
    // vigia nunca pergunta nada e a automação nunca corre. Lido na fonte: o Test lê o servidor da consola, a lista e as definições
    // da janela.
    static void TestDoStaff(Action<string, bool, string> check)
    {
        var src = Src("Views", "MainWindow.Automation.cs") + "\n" + Src("Views", "MainWindow.AutomationEdit.cs") + "\n" + Src("Views", "MainWindow.AutomationServer.cs");
        // o AutoPretend tem corpo de expressão (=> switch): lido das duas maneiras, para valer também se passar a ter chavetas
        var test = Body(src, "(List<string> Lines, bool? Would) AutoTestOf(AutoSetup s)") + Expr(src, "AutoEvent AutoPretend(AutoTemplate t, AutoSetup s)")
            + Body(src, "AutoEvent AutoPretend(AutoTemplate t, AutoSetup s)") + Body(src, "AutoEvent ServerPretend(AutoTemplate t, AutoSetup s)");
        check("Automações: o Test de uma automação do servidor diz quando a vigia não lê o servidor (fora da lista, Servers desligado, consola sem -condebug)",
            test.Length > 0 && (test.Contains("WatchBlock") || test.Contains("AsksServer(")), "");
    }

    // ------------------------------------------------------------ 23. Os perfis Steam sem resposta do servidor

    // A vigia sai logo que o servidor não responde à pergunta (QueryOne), antes de ler os perfis Steam (RefreshAutoProfiles) e os
    // marcados por SteamID que eles põem no servidor (ByProfileOn): num servidor que não responde, um staff marcado pelo perfil nunca
    // é visto, e é a fonte que não precisa da resposta. Lido na fonte: a vigia é da janela (CS2, a lista, o telemóvel).
    static void PerfisSemResposta(Action<string, bool, string> check)
    {
        var watch = Body(Src("Views", "MainWindow.AutomationServer.cs"), "async Task AutoWatchServer()");
        var noAnswer = watch.IndexOf("didn't answer through the phone", StringComparison.Ordinal);
        var guardAt = noAnswer < 0 ? -1 : watch.LastIndexOf("if (", noAnswer, StringComparison.Ordinal);
        var returnAt = noAnswer < 0 ? -1 : watch.IndexOf("return;", noAnswer, StringComparison.Ordinal);
        var guard = guardAt >= 0 && returnAt > guardAt ? watch[guardAt..returnAt] : "";
        int At(string what) => watch.IndexOf(what, StringComparison.Ordinal);
        bool Before(string what) => At(what) >= 0 && At(what) < guardAt;
        // ou a saída sem resposta olha primeiro para os perfis, ou os perfis leem-se e disparam antes dela
        var profilesFirst = guard.Contains("byId") || guard.Contains("ByProfileOn") || Before("ByProfileOn(") && Before("AutoTrigger.PlayerJoined, DateTime.Now");
        check("Automações: os marcados por perfil Steam leem-se e contam mesmo com o servidor sem resposta",
            watch.Length > 0 && guardAt >= 0 && Before("RefreshAutoProfiles()") && profilesFirst,
            $"perfis lidos antes da saída {Before("RefreshAutoProfiles()")}, contados {profilesFirst}");
    }

    // ------------------------------------------------------------ 24. Uma chegada retida pelo intervalo entre corridas

    /// <summary>A app como o motor a vê: cada passo corrido fica em Feitos e corre sempre bem.</summary>
    sealed class MundoAuto : IAutoWorld
    {
        public readonly List<string> Feitos = new();
        public bool InMatch => false;
        public bool WindowShown => true;
        public string Busy => null;
        public Task Pause(TimeSpan t) => Task.CompletedTask;
        public Task<bool> AskOnScreen(string title, string text) => Task.FromResult(true);
        public bool? Confirms(AutoEvent e) => true;
        public bool JoinedSince(DateTime at) => false;
        public (bool Ok, string Text) Check(string c, AutoSetup s, AutoEvent e) => (true, c);
        public AutoPlan Plan(AutoStep step, AutoSetup s, AutoEvent e) => new(true, step.Action);
        public Task<AutoDone> Run(AutoStep step, AutoSetup s, AutoEvent e)
        {
            Feitos.Add(step.Action);
            return Task.FromResult(new AutoDone(true, step.Action));
        }
    }

    // O PresenceGate dá a chegada por gasta (_fired) antes de o motor ver se a automação está retida (Held) ou se as condições
    // passam: uma chegada retida pelo minuto entre corridas nunca mais conta enquanto o staff lá estiver. A 1.ª chegada corre o
    // próximo servidor; 40 s depois, já no servidor novo, outro staff é retido pelo minuto (aos 20 s ainda seria a regra "a sua
    // própria corrida fez isto", que dura 30 s); 30 s depois ele continua lá e o minuto já passou: tem de correr outra vez.
    static async Task ChegadaRetida(Action<string, bool, string> check)
    {
        const string aqui = "192.0.2.10:27015", outro = "192.0.2.11:27015";
        var t = new DateTime(2026, 12, 7, 21, 0, 0);
        var w = new MundoAuto();
        var m = new AutoEngine(w, () => t);
        var s = new AutoSetup
        {
            Id = "staff24", On = true, Agreed = true, Trigger = AutoTrigger.PlayerJoined, Labels = ["Staff"], PerHour = 20,
            Steps = [new() { Action = AutoCatalog.NextServer, Chain = [outro] }],
        };
        SeenPlayer bob = new("Bob", "Staff"), carl = new("Carl", "Staff");
        AutoEvent Leitura(string server, SeenPlayer p) => new(AutoTrigger.PlayerJoined, t) { Server = server, Present = [p], Players = 8 };
        var runs = new List<AutoRun>();
        runs.AddRange(await m.Raise(Leitura(aqui, bob), [s]));
        t = t.AddSeconds(40);
        runs.AddRange(await m.Raise(Leitura(outro, carl), [s]));
        t = t.AddSeconds(30);
        runs.AddRange(await m.Raise(Leitura(outro, carl), [s]));
        var vezes = w.Feitos.Count(x => x == AutoCatalog.NextServer);
        check("Automações: um staff retido pelo minuto entre corridas conta outra vez quando o minuto passa e ele continua no servidor",
            vezes == 2, $"próximo servidor {vezes} vezes; " + string.Join(" | ", runs.Select(r => r.End + ": " + r.Result)));
    }
}
