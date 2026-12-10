using System.IO;
using SRT;
using SRT.Core;

// Correções da 1.2.3 nas configs do CS2 e nas automações: a cópia original das configs, Undo last sync, a fila com o CS2 aberto,
// Undo system changes e o passo Preset, Change IP & rejoin de uma automação, e o staff marcado que entra sem disparar (o Test que
// dizia que corria, os perfis Steam sem resposta do servidor, a chegada retida pelo minuto entre corridas). Primeiro o comportamento
// (Cs2ConfigStore num userdata inventado, o motor com um mundo falso, os estáticos da janela); só se lê a fonte quando o
// comportamento precisa da janela, e cada um desses diz porquê.
static class Correcoes123AutomacoesTests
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
        var d = Path.Combine(Path.GetTempPath(), "pickroute-c123-" + what + "-" + Guid.NewGuid().ToString("N")[..8]);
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
        await Guarded(check, "cópia original", () => { CopiaOriginal(check); return Task.CompletedTask; });
        await Guarded(check, "undo por cima do jogo", () => { UndoPorCima(check); return Task.CompletedTask; });
        await Guarded(check, "mira tira a Copy", () => { MiraTiraCopy(check); return Task.CompletedTask; });
        await Guarded(check, "Undo system changes", () => { DepoisDoUndoSystem(check); return Task.CompletedTask; });
        await Guarded(check, "rejoin de outra sessão", () => { RejoinDeOutraSessao(check); return Task.CompletedTask; });
        await Guarded(check, "Test da automação de staff", () => { TestDoStaff(check); return Task.CompletedTask; });
        await Guarded(check, "perfis Steam sem resposta", () => PerfisSemResposta(check));
        await Guarded(check, "chegada retida", () => ChegadaRetida(check));
        await Guarded(check, "espera por vaga noutro jogo", () => { VagaNoutroJogo(check); return Task.CompletedTask; });
        await Guarded(check, "Join com o CS2 a carregar", () => { JoinACarregar(check); return Task.CompletedTask; });
    }

    // ------------------------------------------------------------ A espera por uma vaga e o Join com o CS2 a carregar

    // A espera por uma vaga (a barra do Join e o passo Wait for a slot) continuava depois de o CS2 entrar num jogo da Valve ou noutro
    // servidor, e quando a vaga abria fazia Join: tirava-te de um Premier (abandono e cooldown) ou de outro jogo. Agora acaba, como a
    // nova tentativa num servidor cheio; o servidor onde já jogavas quando a espera começou e o menu não a acabam.
    static void VagaNoutroJogo(Action<string, bool, string> check)
    {
        const string x = "192.0.2.30:27015", y = "192.0.2.31:27015", z = "192.0.2.32:27015";
        check("Vaga: a espera acaba quando o CS2 entra num jogo da Valve, noutro servidor ou no próprio",
            MainWindow.SlotWaitStops(x, null, null, true) && MainWindow.SlotWaitStops(x, null, z, false) && MainWindow.SlotWaitStops(x, null, x, false)
            && MainWindow.SlotWaitStops(x, y, z, false) && MainWindow.SlotWaitStops(x, y, null, true), "");
        check("Vaga: o menu e o servidor onde já estavas quando a espera começou não a acabam",
            !MainWindow.SlotWaitStops(x, null, null, false) && !MainWindow.SlotWaitStops(x, y, y, false) && !MainWindow.SlotWaitStops(null, null, z, true), "");
        // Lido na fonte: a espera vive na janela (o relógio de 5 s, a consola do CS2, o Join)
        var watch = Body(Src("Views", "MainWindow.Kick.cs"), "void WatchCs2Console()");
        var slot = Body(Src("Views", "MainWindow.Servers.cs"), "async Task SlotCheck()");
        var step = Body(Src("Views", "MainWindow.AutomationServer.cs"), "async Task<AutoDone> WaitSlot(");
        int At(string t, string what) => t.IndexOf(what, StringComparison.Ordinal);
        check("Vaga: a consola acaba a espera quando o CS2 entra noutro sítio, e o relógio lê-o outra vez antes de entrar",
            watch.Contains("SlotWaitStopsNow(waiting)) EndSlotWaitElsewhere(waiting.Key)")
            && At(slot, "SlotWaitStopsNow(s)") > 0 && At(slot, "SlotWaitStopsNow(s)") < At(slot, "await Join(s, fromSlotWait: true)")
            && slot.IndexOf("SlotWaitStopsNow(s)", At(slot, "QueryOne(s, eg)"), StringComparison.Ordinal) > 0, "");
        check("Vaga: o passo Wait for a slot vê a cada volta e antes do Join se o CS2 foi para outro jogo",
            step.Contains("SlotWaitStops(to.Key, startedOn, _consoleServer, _kicks.OnValve)") && At(step, "if (Elsewhere() is { } gone) return gone;") > 0
            && At(step, "if (Elsewhere() is { } left) return left;") > 0 && At(step, "if (Elsewhere() is { } left) return left;") < At(step, "await AutoJoin(to, true"), "");
    }

    // Join com o CS2 aberto mas ainda a carregar mandava o steam://connect logo, e ele perdia-se antes do menu; "CS2 opens: join the
    // fullest in my chain" dizia "Joined" a verde com o CS2 no menu. Agora espera pelo menu, como com o CS2 fechado.
    static void JoinACarregar(Action<string, bool, string> check)
    {
        var now = new DateTime(2026, 12, 7, 21, 0, 0);
        check("Join: com o CS2 aberto há pouco e sem menu na consola, espera pelo menu",
            MainWindow.WaitForMenu(true, false, now.AddSeconds(-10), now), "");
        check("Join: com o menu visto, o CS2 aberto há muito, sem hora de arranque ou fechado, entra logo como antes",
            !MainWindow.WaitForMenu(true, true, now.AddSeconds(-10), now) && !MainWindow.WaitForMenu(true, false, now.AddMinutes(-10), now)
            && !MainWindow.WaitForMenu(true, false, null, now) && !MainWindow.WaitForMenu(false, false, now.AddSeconds(-10), now), "");
        // Lido na fonte: o Join precisa da janela, do Steam e do CS2
        var connect = Body(Src("Views", "MainWindow.Servers.cs"), "async Task<bool> Connect(ServerItem s");
        var watch = Body(Src("Views", "MainWindow.Kick.cs"), "void WatchCs2Console()");
        int At(string what) => connect.IndexOf(what, StringComparison.Ordinal);
        check("Join: com o CS2 a carregar, o connect só sai depois do menu (ConnectWhenMenuReady), e a consola diz quando chegou ao menu",
            At("WaitForMenu(Steam.Cs2Running, _cs2MenuSeen") > 0 && At("ConnectWhenMenuReady(s, loading, menu, full, alreadyOpen: true)") > At("WaitForMenu(")
            && At("ConnectWhenMenuReady(s, loading, menu, full, alreadyOpen: true)") < connect.LastIndexOf("Steam.OpenUrl(ConnectUrl(s.Key, full));", StringComparison.Ordinal)
            && watch.Contains("_cs2MenuSeen = true;") && watch.Contains("_cs2MenuSeen = false;"), "");
    }

    // ------------------------------------------------------------ Configs do CS2

    const string D = "76561198000000041", E = "76561198000000042";

    static string KeysOf(string mouse4) => Cs2Config.Crlf("\"config\"\n{\n\t\"bindings\"\n\t{\n\t\t\"MOUSE4\"\t\t\"" + mouse4 + "\"\n\t\t\"e\"\t\t\"+use\"\n\t}\n}\n");

    static string KeysPath(string ud, string id) => Path.Combine(ud, Cs2Config.Id32(id), "730", Cs2Config.PathsOf(CfgPart.Keys).Local);

    static void PutKeys(string ud, string id, string text)
    {
        var p = KeysPath(ud, id);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, text);
    }

    static string KeysNow(string ud, string id) => File.Exists(KeysPath(ud, id)) ? File.ReadAllText(KeysPath(ud, id)) : null;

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
            var left = store.Backups().Where(b => b.SteamId == E).ToList();
            check("Configs: a limpeza das cópias guarda a original (a primeira pelo nome), mesmo com outra de data de criação mais antiga",
                ran && Directory.Exists(original), $"{r1.Outcome} {r2.Outcome} {r3.Outcome}, original {(original != null && Directory.Exists(original) ? "ficou" : "foi apagada")}");
            check("Configs: a limpeza continua a guardar só a mais nova e a original (a do relógio errado sai)",
                ran && left.Count == 2 && !Directory.Exists(second) && left.Single(b => b.Original).Dir == original, $"{left.Count} cópias");
        }
        finally { Drop(root); }
    }

    // Undo last sync punha de volta o ficheiro inteiro da cópia: o que o jogador mudou no jogo depois da sync perdia-se sem aviso.
    // Agora essa conta fica como está (por repor: a janela diz para a repor de Backups) e as outras voltam.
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
            var now = KeysNow(ud, E);
            check("Configs: Undo last sync não escreve por cima do que mudou no jogo depois da sync",
                r.Outcome == CfgOutcome.Copied && now != null && now.Contains("+changed-in-game") && n == 0 && failed.SequenceEqual(new[] { E }), $"undo {n}, por repor {failed.Count}");

            // sem mudança no jogo, o Undo continua a repor
            PutKeys(ud, E, KeysOf("<unbound>"));
            var r2 = store.Push(CopyKeys(CfgTrigger.Login), "s2");
            var copied = KeysNow(ud, E);
            var failed2 = new List<string>();
            var n2 = store.UndoLast("u2", failed2);
            check("Configs: sem mudança no jogo, Undo last sync repõe a conta como estava antes da sync",
                r2.Outcome == CfgOutcome.Copied && copied.Contains("+jump") && n2 == 1 && failed2.Count == 0 && KeysNow(ud, E).Contains("<unbound>"), $"undo {n2}, por repor {failed2.Count}");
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

            // um sync automático também não a tira; um sync novo ainda substitui o sync que esperava, e uma mira nova a mira
            store.Push(new CfgJob { SourceId = D, Target = E, Categories = new() { "binds" }, Reason = CfgTrigger.Login }, "q3");
            store.Push(new CfgJob { SourceId = D, Target = E, Categories = new() { "binds" }, Reason = CfgTrigger.Login }, "q4");
            store.ApplyCrosshair("CSGO-Cn37R-YE7vo-pLCAL-aURmZ-z6zkG", new[] { E }, "q5");
            var reasons = store.State.Pending.Select(j => j.Reason).ToList();
            check("Configs: na fila, um sync não tira a Copy nem a mira; o mais novo de cada tipo substitui o mais velho",
                reasons.Count(x => x == CfgTrigger.Copy) == 1 && reasons.Count(x => x == CfgTrigger.Login) == 1 && reasons.Count(x => x == CfgTrigger.Crosshair) == 1 && reasons.Count == 3,
                string.Join(",", reasons));
        }
        finally { Drop(root); }
    }

    // ------------------------------------------------------------ Depois de Undo system changes

    // Depois de Undo system changes nada volta sozinho até Turn on protection (Settings.SystemUndone): o preset de início já espera
    // (StartPresetHeld), e o passo Preset de uma automação também, no plano (o Test diz porquê) e ao correr (depois de uma espera).
    // Lido na fonte: as automações correm na janela.
    static void DepoisDoUndoSystem(Action<string, bool, string> check)
    {
        var auto = Src("Views", "MainWindow.Automation.cs");
        var plan = Between(auto, "case AutoCatalog.Preset:", "case AutoCatalog.Idle:");
        var run = Between(auto, "case AutoCatalog.Preset:", "case AutoCatalog.Idle:", last: true);
        const string held = "StartPresetHeld(w._restored, w._s.SystemUndone)";
        check("Depois de Undo system changes: uma automação não volta a pôr a regra das regiões (o passo Preset espera, como o preset de início)",
            plan.Length > 0 && run.Length > 0 && plan != run && plan.Contains(held) && run.Contains(held)
            && run.IndexOf(held, StringComparison.Ordinal) < run.IndexOf("ApplyRegionPresetNow", StringComparison.Ordinal)
            && MainWindow.StartPresetHeld(false, true) && !MainWindow.StartPresetHeld(false, false), "");
    }

    // ------------------------------------------------------------ Change IP & rejoin de uma automação

    // O passo Change IP & rejoin de uma automação ia ao último servidor guardado, mesmo de outra sessão do CS2 (o de ontem). Agora só
    // quando é o servidor do evento: depois de o CS2 fechar, o servidor onde estava (CrashServer, nenhum de outra sessão); outro gatilho,
    // o seu servidor, senão o último só se for desta sessão. O botão e a tecla continuam a ir ao último servidor.
    static void RejoinDeOutraSessao(Action<string, bool, string> check)
    {
        const string ultimo = "192.0.2.20:27015", outro = "192.0.2.21:27015";
        check("Automações: depois de um crash, Change IP & rejoin só volta ao servidor desta sessão do CS2",
            !MainWindow.AutoRejoinsLast(AutoTrigger.Cs2Closed, null, ultimo, true) && MainWindow.AutoRejoinsLast(AutoTrigger.Cs2Closed, ultimo, ultimo, false)
            && !MainWindow.AutoRejoinsLast(AutoTrigger.Cs2Closed, outro, ultimo, true), "");
        check("Automações: noutro gatilho, o servidor do evento; sem ele, o último só se for desta sessão",
            !MainWindow.AutoRejoinsLast(AutoTrigger.Kicked, outro, ultimo, true) && MainWindow.AutoRejoinsLast(AutoTrigger.Kicked, ultimo, ultimo, false)
            && !MainWindow.AutoRejoinsLast(AutoTrigger.LinkSample, null, ultimo, false) && MainWindow.AutoRejoinsLast(AutoTrigger.LinkSample, null, ultimo, true)
            && !MainWindow.AutoRejoinsLast(AutoTrigger.LinkSample, null, null, true), "");
        // Lido na fonte: o plano e o passo correm na janela com o CS2; o botão (Rejoin_Click) não passa por aqui
        var auto = Src("Views", "MainWindow.Automation.cs");
        var plan = Body(auto, "AutoPlan AutoRejoinPlan(AutoEvent e)");
        var run = Between(auto, "case AutoCatalog.ChangeIpRejoin:", "return new(false, step.Action);", last: true);
        check("Automações: o plano e o passo Change IP & rejoin leem o servidor do evento antes de ir ao último",
            plan.Contains("AutoRejoinsLast(e.Trigger, e.Server, _s.LastServer, LastServerRecent)") && run.Contains("AutoRejoinsLast(e.Trigger, e.Server, w._s.LastServer, w.LastServerRecent)")
            && !Body(Src("Views", "MainWindow.Kick.cs"), "Task<bool> ChangeIpAndRejoin(string from)").Contains("AutoRejoinsLast"), "");
    }

    // ------------------------------------------------------------ O staff marcado que entra sem disparar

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

    const string Aqui = "192.0.2.10:27015", Outro = "192.0.2.11:27015";

    static AutoSetup Staff(string id) => new()
    {
        Id = id, On = true, Agreed = true, Trigger = AutoTrigger.PlayerJoined, Labels = ["Staff"], PerHour = 20,
        Steps = [new() { Action = AutoCatalog.NextServer, Chain = [Outro] }],
    };

    // O Test de uma automação do servidor inventava o evento e dizia "Would run now" com o servidor fora da lista de Servers, Servers
    // desligado, um servidor da Valve ou a consola sem dizer o servidor: aí a vigia nunca pergunta nada e a automação nunca corre.
    static void TestDoStaff(Action<string, bool, string> check)
    {
        check("Automações: o Test sabe porque é que a vigia não leria o servidor (Valve, consola, fora da lista, Servers desligado)",
            MainWindow.WatchBlockText(true, true, Aqui, true, true) != null && MainWindow.WatchBlockText(true, false, null, true, true) != null
            && MainWindow.WatchBlockText(false, false, null, false, true) != null && MainWindow.WatchBlockText(false, false, null, true, false) != null
            && MainWindow.WatchBlockText(true, false, Aqui, true, true) == null && MainWindow.WatchBlockText(false, false, null, true, true) == null, "");

        var w = new MundoAuto();
        var m = new AutoEngine(w, () => new DateTime(2026, 12, 7, 21, 0, 0));
        var s = Staff("staff22");
        SeenPlayer who = new("Bob", "Staff");
        var why = MainWindow.WatchBlockText(false, false, null, false, true);
        var lido = m.Test(s, new AutoEvent(AutoTrigger.PlayerJoined, new DateTime(2026, 12, 7, 21, 0, 0)) { Server = Aqui, Present = [who], Who = [who] });
        var naoLido = m.Test(s, new AutoEvent(AutoTrigger.PlayerJoined, new DateTime(2026, 12, 7, 21, 0, 0)) { Server = Aqui, Present = [who], Who = [who], Unread = why });
        check("Automações: o Test de uma automação de staff diz que não corria quando a vigia não lê o servidor, e porquê",
            lido.End == RunEnd.Done && naoLido.End == RunEnd.NotRun && MainWindow.PreviewResult(naoLido).Contains(why) && w.Feitos.Count == 0,
            MainWindow.PreviewResult(naoLido));

        // Lido na fonte: o evento do Test é feito na janela (o servidor da consola, a lista, as definições)
        var pretend = Body(Src("Views", "MainWindow.AutomationServer.cs"), "AutoEvent ServerPretend(AutoTemplate t, AutoSetup s)");
        check("Automações: o evento do Test de um gatilho do servidor leva a razão da vigia",
            pretend.Contains("WatchBlockText(Steam.Cs2Running, _kicks.OnValve, _consoleServer, ListServer(server) != null, ServersAsked(_s.Parts))")
            && pretend.Contains("with { Unread = unread }") && pretend.Contains("AutoCatalog.FromServer(t.Trigger)"), "");
    }

    // A vigia saía logo que o servidor não respondia (QueryOne), antes de ler os perfis Steam e os marcados por SteamID que eles põem no
    // servidor: num servidor que não responde (ainda sem rota pelo telemóvel, a proteção desligada, a pergunta bloqueada), um staff
    // marcado pelo perfil nunca era visto, e é a fonte que não precisa da resposta.
    static async Task PerfisSemResposta(Action<string, bool, string> check)
    {
        var t = new DateTime(2026, 12, 7, 21, 0, 0);
        SeenPlayer bob = new("Bob", "Staff", ById: true), ana = new("Ana", "Staff");
        var semResposta = MainWindow.WatchStep(Aqui, t, false, [ana], [bob], 9, true, true);
        var nada = MainWindow.WatchStep(Aqui, t, false, null, [], 9, true, true);
        var comResposta = MainWindow.WatchStep(Aqui, t, true, [ana], [], 9, true, true);
        check("Automações: sem resposta do servidor, um marcado pelo perfil Steam conta (só por perfil, e ninguém sai por essa leitura)",
            semResposta.Count == 1 && semResposta[0].Trigger == AutoTrigger.PlayerJoined && semResposta[0].Partial
            && semResposta[0].Present.Select(p => p.Name).SequenceEqual(new[] { "Bob" }) && nada.Count == 0, string.Join(" | ", semResposta.Select(e => e.Trigger)));
        check("Automações: com resposta, a vigia levanta como antes (marcado pelo nome e poucos jogadores)",
            comResposta.Count == 2 && comResposta[0].Trigger == AutoTrigger.PlayerJoined && !comResposta[0].Partial && comResposta[0].Present.Single().Name == "Ana"
            && comResposta[1].Trigger == AutoTrigger.FewPlayers && comResposta[1].Players == 9, "");

        var w = new MundoAuto();
        var m = new AutoEngine(w, () => t);
        var runs = await m.Raise(semResposta[0], [Staff("staff23")]);
        check("Automações: o marcado pelo perfil sem resposta do servidor corre a automação",
            w.Feitos.Count == 1 && runs.Count == 1 && runs[0].End == RunEnd.Done, string.Join(" | ", runs.Select(r => r.End + ": " + r.Result)));

        // Lido na fonte: a vigia é da janela (o CS2, a lista, o telemóvel); entre a pergunta e o WatchStep não há saída
        var watch = Body(Src("Views", "MainWindow.AutomationServer.cs"), "async Task AutoWatchServer()");
        int At(string what) => watch.IndexOf(what, StringComparison.Ordinal);
        var asked = At("QueryOne(");
        var step = At("WatchStep(");
        check("Automações: a vigia lê os perfis Steam antes de ver se o servidor respondeu, e não sai antes do WatchStep",
            asked > 0 && step > asked && At("RefreshAutoProfiles()") > asked && At("RefreshAutoProfiles()") < step && At("ByProfileOn(key)") < step
            && !watch[asked..step].Contains("return;"), "");
    }

    // O PresenceGate dava a chegada por gasta antes de o motor ver se a automação estava retida: uma chegada retida pelo minuto entre
    // corridas nunca mais contava enquanto o staff lá estivesse. A 1.ª chegada corre o próximo servidor; 40 s depois, já no servidor
    // novo, outro staff é retido pelo minuto (aos 20 s ainda seria a regra "a sua própria corrida fez isto", que dura 30 s); lido de
    // 5 em 5 s, o registo diz uma vez que ficou retido; 30 s depois ele continua lá e o minuto já passou: corre outra vez.
    static async Task ChegadaRetida(Action<string, bool, string> check)
    {
        var t = new DateTime(2026, 12, 7, 21, 0, 0);
        var w = new MundoAuto();
        var m = new AutoEngine(w, () => t);
        var s = Staff("staff24");
        SeenPlayer bob = new("Bob", "Staff"), carl = new("Carl", "Staff");
        AutoEvent Leitura(string server, SeenPlayer p) => new(AutoTrigger.PlayerJoined, t) { Server = server, Present = [p], Players = 8 };
        var runs = new List<AutoRun>();
        runs.AddRange(await m.Raise(Leitura(Aqui, bob), [s]));
        t = t.AddSeconds(40);
        runs.AddRange(await m.Raise(Leitura(Outro, carl), [s]));
        for (var i = 0; i < 3; i++)
        {
            t = t.AddSeconds(5);
            runs.AddRange(await m.Raise(Leitura(Outro, carl), [s]));
        }
        t = t.AddSeconds(10);
        runs.AddRange(await m.Raise(Leitura(Outro, carl), [s]));
        var vezes = w.Feitos.Count(x => x == AutoCatalog.NextServer);
        check("Automações: um staff retido pelo minuto entre corridas conta outra vez quando o minuto passa e ele continua no servidor",
            vezes == 2, $"próximo servidor {vezes} vezes; " + string.Join(" | ", runs.Select(r => r.End + ": " + r.Result)));
        check("Automações: a chegada retida diz-se uma vez no registo, não a cada leitura",
            runs.Count(r => r.End == RunEnd.NotRun) == 1 && m.Trace.Runs.Count(r => r.End == RunEnd.NotRun) == 1, string.Join(" | ", runs.Select(r => r.End.ToString())));
        // e uma chegada que correu já não é retida em silêncio: outra chegada retida depois diz-se outra vez
        var g = new PresenceGate();
        g.Feed(Aqui, [carl], t);
        var primeira = g.Hold([carl]);
        var segunda = g.Hold([carl]);
        g.Ran([carl]);
        check("Automações: o porteiro da chegada diz a retenção uma vez até a chegada correr",
            primeira && !segunda && g.Hold([carl]) && g.Feed(Aqui, [carl], t.AddSeconds(5)).Single().Name == "Carl", "");
    }
}
