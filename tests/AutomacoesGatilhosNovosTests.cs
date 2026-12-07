using System.IO;
using System.Text.Json;
using SRT;
using SRT.Core;

// Os quatro gatilhos novos das automações (1.2.1): a ligação ao servidor perdida, o ping e a perda do servidor onde estás (não do
// telemóvel), um servidor vigiado que passa de cheio a ter lugar, e o filtro de mapas no next-server. Cada um no motor (com um mundo
// falso e um relógio virtual), na janela (por fonte), no formato de texto v1 e no guia. Um teste por regra.
static class AutomacoesGatilhosNovosTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    /// <summary>A app como o motor a vê: cada passo corrido fica em Feitos.</summary>
    sealed class Mundo : IAutoWorld
    {
        public bool Partida, Janela = true;
        public readonly List<string> Feitos = new();
        public int Perguntas;
        public bool InMatch => Partida;
        public bool WindowShown => Janela;
        public string Busy => null;
        public Task Pause(TimeSpan t) => Task.CompletedTask;
        public Task<bool> AskOnScreen(string title, string text) { Perguntas++; return Task.FromResult(true); }
        public bool? Confirms(AutoEvent e) => true;
        public bool JoinedSince(DateTime at) => false;
        public (bool Ok, string Text) Check(string c, AutoSetup s, AutoEvent e) => (true, c);
        public AutoPlan Plan(AutoStep step, AutoSetup s, AutoEvent e) => new(true, step.Action);
        public Task<AutoDone> Run(AutoStep step, AutoSetup s, AutoEvent e) { Feitos.Add(step.Action); return Task.FromResult(new AutoDone(true, step.Action)); }
    }

    const string Aqui = "192.0.2.10:27015", Outro = "192.0.2.11:27015", S1 = "203.0.113.10:27015", S2 = "203.0.113.11:27015";
    static readonly DateTime T0 = new(2026, 12, 7, 21, 0, 0);

    static AutoSetup Uma(AutoTrigger t, params string[] passos) => new()
    {
        Id = "n" + (int)t, On = true, Agreed = true, Trigger = t, PerHour = 20, Conditions = [],
        Steps = passos.Select(a => new AutoStepSetup { Action = a, Minutes = a == AutoCatalog.Wait ? 1 : null }).ToList(),
    };

    static AutoText.Place Sitio() => new([S1, S2], new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase), new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
    static AutoText.Pasted Ler(string corpo) => AutoText.Read("{ \"pickroute\": 1, \"automations\": [ " + corpo + " ] }", Sitio(), () => "a12345678");

    public static void Run(Action<string, bool, string> check)
    {
        LigacaoPerdida(check).GetAwaiter().GetResult();
        PingDoServidor(check).GetAwaiter().GetResult();
        LugarAbriu(check).GetAwaiter().GetResult();
        FiltroDeMapas(check);
        Texto(check);
        Editor(check);
    }

    // ---- 1. A ligação ao servidor perdida: só o código do CS2 de um servidor que deixou de responder, nunca um kick nem um ban

    static Disconnect Linhas(params string[] linhas)
    {
        var k = new DisconnectTracker();
        k.Feed($"11/01 18:30:00 [Client] CL:  Connected to '{Aqui}'", T0);
        foreach (var l in linhas) k.Feed(l, T0);
        return k.Take(T0);
    }

    static async Task LigacaoPerdida(Action<string, bool, string> check)
    {
        check("Ligação perdida: o timeout do CS2 no servidor conta",
            Linhas("11/01 18:40:51 [Client] Disconnected from server: NETWORK_DISCONNECT_TIMEDOUT") is { } a && MainWindow.LostConnection(a), "");
        check("Ligação perdida: já dentro do jogo (sign-on 6) conta",
            Linhas("11/01 18:40:51 [Client] Disconnection during connection phase. Sign-on state: 6 (SIGNONSTATE_FULL). Disconnect reason: NETWORK_DISCONNECT_TIMEDOUT.") is { } b && MainWindow.LostConnection(b), "");
        check("Ligação perdida: uma entrada que não chegou ao jogo (sign-on 3) não conta",
            Linhas("11/01 18:40:51 [Client] Disconnection during connection phase. Sign-on state: 3 (SIGNONSTATE_CONNECTED). Disconnect reason: NETWORK_DISCONNECT_TIMEDOUT.") is not { } c || !MainWindow.LostConnection(c), "");
        check("Ligação perdida: um servidor que nunca respondeu não conta",
            Linhas("11/01 18:40:51 [Client] Disconnected from server: NETWORK_DISCONNECT_CONNECT_REQUEST_TIMEDOUT") is not { } d || !MainWindow.LostConnection(d), "");
        check("Ligação perdida: \"Connection failed after N retries\" (sem código) não conta",
            Linhas("11/01 18:40:51 [Client] Connection failed after 3 retries.") is not { } e || !MainWindow.LostConnection(e), "");
        check("Ligação perdida: nunca um kick nem um ban",
            Linhas("11/01 18:40:51 [Client] Disconnected from server: NETWORK_DISCONNECT_KICKED") is { } f && !MainWindow.LostConnection(f)
            && Linhas("11/01 18:40:51 [Client] Disconnected from server: NETWORK_DISCONNECT_KICKBANADDED") is { } g && !MainWindow.LostConnection(g), "");
        check("Ligação perdida: o mesmo código escrito no chat não é nada", Linhas("11/01 18:40:51 [ALL] Bob: NETWORK_DISCONNECT_TIMEDOUT") == null, "");

        var kick = Src("Views", "MainWindow.Kick.cs");
        var on = kick.IndexOf("AutoRaise(new AutoEvent(AutoTrigger.ConnectionLost", StringComparison.Ordinal);
        check("Ligação perdida: a janela só a levanta depois de pôr de parte a troca de IP da app, o telemóvel a cair e o servidor que a app bloqueia",
            on > kick.IndexOf("while the connection was changing", StringComparison.Ordinal) && on > kick.IndexOf("_bannedIpTargets.Contains(server)", StringComparison.Ordinal)
            && kick[..on].LastIndexOf("if (kind == KickKind.NoAnswer)", StringComparison.Ordinal) > kick.IndexOf("_bannedIpTargets.Contains(server)", StringComparison.Ordinal), "");
        check("Ligação perdida: vem do console.log (qualquer programa escreve): NeedsYes como um kick", kick.Contains("AutoTrigger.ConnectionLost, DateTime.Now) { Server = server, NeedsYes = true }"), "");

        // no motor: espera e volta, sem pergunta (voltar não mexe na rede); um kick não a dispara
        var w = new Mundo();
        var eng = new AutoEngine(w, () => T0);
        var s = Uma(AutoTrigger.ConnectionLost, AutoCatalog.Wait, AutoCatalog.Rejoin);
        var runs = await eng.Raise(new AutoEvent(AutoTrigger.ConnectionLost, T0) { Server = Aqui, NeedsYes = true }, [s]);
        check("Ligação perdida: espera e volta a entrar, sem perguntar", runs is [{ End: RunEnd.Done }] && w.Feitos.SequenceEqual([AutoCatalog.Wait, AutoCatalog.Rejoin]) && w.Perguntas == 0,
            string.Join(",", w.Feitos));
        var w2 = new Mundo();
        var kicked = await new AutoEngine(w2, () => T0).Raise(new AutoEvent(AutoTrigger.Kicked, T0) { Server = Aqui, Kick = KickKind.Kick }, [s]);
        check("Ligação perdida: um kick não é uma ligação perdida", kicked.Count == 0 && w2.Feitos.Count == 0, "");
        check("Ligação perdida: o registo diz qual servidor", AutoEngine.When(new AutoEvent(AutoTrigger.ConnectionLost, T0) { Server = Aqui }, s).Contains(Aqui), "");

        // nada muda o IP a meio de uma partida: a ligação perdida não é um kick (o IP não muda com a partida ainda a correr)
        var w3 = new Mundo { Partida = true };
        var ip = Uma(AutoTrigger.ConnectionLost, AutoCatalog.ChangeIpRejoin);
        var r3 = await new AutoEngine(w3, () => T0).Raise(new AutoEvent(AutoTrigger.ConnectionLost, T0) { Server = Aqui, NeedsYes = true }, [ip]);
        check("Ligação perdida: nunca muda o IP a meio de uma partida", w3.Feitos.Count == 0 && r3 is [{ End: RunEnd.NotRun }], r3.FirstOrDefault()?.Result ?? "");
    }

    // ---- 2. O ping e a perda do servidor onde estás (perguntado pelo telemóvel de 5 em 5 s), não do telemóvel

    /// <summary>Quantas vezes dispara com uma amostra de 5 em 5 s, de 0 a <paramref name="ate"/> s, com o ping que <paramref name="ms"/> dá a cada segundo.</summary>
    static List<int> Disparos(Func<int, int> ms, int limite = 100, int? perda = null, int por = 60, int ate = 300, int cada = 5)
    {
        var g = new LagGate();
        var quando = new List<int>();
        for (var t = 0; t <= ate; t += cada)
            if (g.Feed(ms(t), T0.AddSeconds(t), limite, perda, TimeSpan.FromSeconds(por))) quando.Add(t);
        return quando;
    }

    static async Task PingDoServidor(Action<string, bool, string> check)
    {
        check("Lag do servidor: ping alto o tempo todo dispara aos 60 s, uma vez", Disparos(_ => 150) is [60], string.Join(",", Disparos(_ => 150)));
        // bom aos 40 s: os 60 s contam da amostra má seguinte (45 s)
        check("Lag do servidor: um ping abaixo do limite no meio começa o tempo outra vez", Disparos(t => t == 40 ? 60 : 150) is [105], string.Join(",", Disparos(t => t == 40 ? 60 : 150)));
        check("Lag do servidor: depois de disparar volta a armar só quando fica bom", Disparos(t => t is >= 120 and < 130 ? 50 : 150, ate: 240) is [60, 190], string.Join(",", Disparos(t => t is >= 120 and < 130 ? 50 : 150, ate: 240)));
        check("Lag do servidor: um ping no limite conta (\"ou mais\")", Disparos(_ => 100) is [60], "");
        check("Lag do servidor: ping bom nunca dispara", Disparos(_ => 40).Count == 0, "");
        // perda: 1 em cada 4 sem resposta (25 %)
        Func<int, int> perde = t => t / 5 % 4 == 3 ? -1 : 40;
        check("Lag do servidor: com perda de 10 %, 25 % das respostas perdidas dispara", Disparos(perde, perda: 10) is [60], string.Join(",", Disparos(perde, perda: 10)));
        check("Lag do servidor: sem limite de perda, respostas perdidas com ping bom não disparam", Disparos(perde).Count == 0, "");
        check("Lag do servidor: perda abaixo do limite não dispara", Disparos(perde, perda: 40).Count == 0, "");
        var g = new LagGate();
        var cedo = Enumerable.Range(0, LagGate.MinAsks - 1).Select(i => g.Feed(-1, T0.AddSeconds(i * 15), 100, 10, TimeSpan.FromSeconds(60))).ToList();
        check("Lag do servidor: a perda só conta com 6 perguntas ou mais no tempo", cedo.All(x => !x), "");
        check("Lag do servidor: um intervalo de mais de 90 s (PC a dormir) começa o tempo outra vez", Disparos(_ => 150, cada: 100, ate: 400).Count == 0, "");

        // no motor: outro servidor começa o tempo outra vez; o registo diz o ping ou a perda
        var w = new Mundo();
        var agora = T0;
        var eng = new AutoEngine(w, () => agora);
        var s = Uma(AutoTrigger.ServerLag, AutoCatalog.Notify);
        s.PingMs = 100;
        s.ForSeconds = 60;
        var feitos = new List<AutoRun>();
        for (var t = 0; t <= 55; t += 5) { agora = T0.AddSeconds(t); feitos.AddRange(await eng.Raise(new AutoEvent(AutoTrigger.ServerLag, agora) { Server = Aqui, PingMs = 160 }, [s])); }
        for (var t = 60; t <= 115; t += 5) { agora = T0.AddSeconds(t); feitos.AddRange(await eng.Raise(new AutoEvent(AutoTrigger.ServerLag, agora) { Server = Outro, PingMs = 160 }, [s])); }
        check("Lag do servidor: noutro servidor o tempo começa outra vez", feitos.Count == 0, feitos.Count.ToString());
        agora = T0.AddSeconds(120);
        feitos.AddRange(await eng.Raise(new AutoEvent(AutoTrigger.ServerLag, agora) { Server = Outro, PingMs = 170 }, [s]));
        check("Lag do servidor: 60 s no mesmo servidor correm o passo", feitos is [{ End: RunEnd.Done }] && w.Feitos.SequenceEqual([AutoCatalog.Notify]), feitos.Count.ToString());
        check("Lag do servidor: o registo diz o servidor e o ping medido", feitos.FirstOrDefault()?.When.Contains(Outro) == true && feitos[0].When.Contains("160"), feitos.FirstOrDefault()?.When ?? "");
        check("Lag do servidor: o registo da perda diz a percentagem",
            AutoEngine.When(new AutoEvent(AutoTrigger.ServerLag, T0) { Server = Aqui, PingMs = 40, LossPct = 25 }, s).Contains("25%"), "");

        // a janela: pergunta de 5 em 5 s, conta cada resposta uma vez, e não conta como perdida uma pergunta que não saiu
        check("Lag do servidor: lido do servidor onde estás (FromServer), de 5 em 5 s",
            AutoCatalog.FromServer(AutoTrigger.ServerLag) && MainWindow.WatchEvery(false, true) == TimeSpan.FromSeconds(5) && MainWindow.WatchEvery(false) == MainWindow.AskEvery, "");
        check("Lag do servidor: uma pergunta sem resposta conta -1", MainWindow.LagSample(true, false, 40, T0, T0) == -1, "");
        check("Lag do servidor: uma resposta nova conta o seu ping", MainWindow.LagSample(true, true, 55, T0.AddSeconds(5), T0) == 55, "");
        check("Lag do servidor: a mesma resposta não conta duas vezes", MainWindow.LagSample(false, true, 55, T0, T0) == null, "");
        check("Lag do servidor: sem pergunta e sem resposta não conta nada", MainWindow.LagSample(false, false, -1, T0, T0.AddSeconds(-5)) == null, "");
        var srv = Src("Views", "MainWindow.AutomationServer.cs");
        check("Lag do servidor: um servidor ainda sem rota pelo telemóvel não conta como pergunta perdida", srv.Contains("asked = OnHome || Routed(srv);"), "");
        check("Lag do servidor: o limite de perda fica entre 5 e 50 %",
            new AutoSetup { LossPct = 90 }.Clamp().LossPct == AutoSetup.MaxLoss && new AutoSetup { LossPct = 1 }.Clamp().LossPct == AutoSetup.MinLoss && new AutoSetup().Clamp().LossPct == null, "");
    }

    // ---- 3. Um servidor vigiado passa de cheio a ter lugar

    static async Task LugarAbriu(Action<string, bool, string> check)
    {
        var g = new SlotGate();
        check("Lugar: a primeira resposta só diz como está (já com lugar não é novidade)", !g.Feed(S1, false, T0), "");
        check("Lugar: com lugar e outra vez com lugar não dispara", !g.Feed(S1, false, T0.AddSeconds(15)), "");
        g.Feed(S1, true, T0.AddSeconds(30));
        check("Lugar: sem resposta não muda nada", !g.Feed(S1, null, T0.AddSeconds(45)), "");
        check("Lugar: de cheio a ter lugar dispara", g.Feed(S1, false, T0.AddSeconds(60)), "");
        g.Feed(S2, true, T0);
        check("Lugar: depois de mais de 90 s sem resposta a seguinte só diz como está", !g.Feed(S2, false, T0.AddSeconds(200)), "");
        g.Feed(S2, true, T0.AddSeconds(300));
        g.Keep([S1]);
        check("Lugar: esquece os servidores que já ninguém vigia", !g.Feed(S2, false, T0.AddSeconds(315)), "");

        // no motor: só os servidores que ela vigia, e voltar conta no orçamento de servidores de todas
        var w = new Mundo();
        var agora = T0;
        var eng = new AutoEngine(w, () => agora);
        var s = Uma(AutoTrigger.SlotOpened, AutoCatalog.Rejoin);
        s.Servers = [S1];
        var outro = await eng.Raise(new AutoEvent(AutoTrigger.SlotOpened, agora) { Server = S2, Free = 1 }, [s]);
        check("Lugar: um servidor que ela não vigia não a dispara", outro.Count == 0 && w.Feitos.Count == 0, "");
        var runs = new List<AutoRun>();
        for (var i = 0; i < 5; i++) { agora = T0.AddMinutes(i * 2); runs.AddRange(await eng.Raise(new AutoEvent(AutoTrigger.SlotOpened, agora) { Server = S1, Free = 1 }, [s])); }
        check("Lugar: entra nesse servidor, e no máximo 4 vezes em 10 min (orçamento de servidores igual)",
            w.Feitos.Count(x => x == AutoCatalog.Rejoin) == AutoEngine.ServerBudget && runs.Last().Result.Contains("moved you"), runs.LastOrDefault()?.Result ?? "");
        check("Lugar: o registo diz o servidor e os lugares", AutoEngine.When(new AutoEvent(AutoTrigger.SlotOpened, T0) { Server = S1, Free = 2 }, s).Contains(S1)
            && AutoEngine.When(new AutoEvent(AutoTrigger.SlotOpened, T0) { Server = S1, Free = 2 }, s).Contains("2"), "");

        // a janela: os vigiados de todas as ligadas, cada um uma vez, no máximo 12; sem servidores não liga
        var a = Uma(AutoTrigger.SlotOpened, AutoCatalog.Notify); a.Servers = [S1, S2];
        var b = Uma(AutoTrigger.SlotOpened, AutoCatalog.Notify); b.Id = "b"; b.Servers = [S2, Aqui];
        var c = Uma(AutoTrigger.SlotOpened, AutoCatalog.Notify); c.Id = "c"; c.Servers = [Outro]; c.On = false;
        check("Lugar: a janela vigia os servidores das ligadas, cada um uma vez", MainWindow.WatchedServers([a, b, c]).SequenceEqual([S1, S2, Aqui]), string.Join(",", MainWindow.WatchedServers([a, b, c])));
        var muitas = Enumerable.Range(0, 3).Select(i => { var x = Uma(AutoTrigger.SlotOpened, AutoCatalog.Notify); x.Id = "m" + i; x.Servers = Enumerable.Range(0, 6).Select(j => $"198.51.100.{i * 6 + j + 1}:27015").ToList(); return x; }).ToList();
        check("Lugar: no máximo 12 servidores vigiados ao todo", MainWindow.WatchedServers(muitas).Count == AutoStepSetup.MaxChain, "");
        check("Lugar: até 6 servidores por automação, só IP:porta",
            new AutoSetup { Servers = [.. Enumerable.Range(1, 9).Select(i => $"198.51.100.{i}:27015"), "steam://connect/1.2.3.4:27015"] }.Clamp().Servers.Count == AutoSetup.MaxWatch, "");
        var t = AutoCatalog.Of(new AutoSetup { Trigger = AutoTrigger.SlotOpened, Steps = [new() { Action = AutoCatalog.Notify }] });
        check("Lugar: sem servidores para vigiar não liga", MainWindow.WatchMissing(t, new AutoSetup { Servers = [] }) && !MainWindow.WatchMissing(t, new AutoSetup { Servers = [S1] }), "");
        var srv = Src("Views", "MainWindow.AutomationServer.cs");
        var watch = srv[srv.IndexOf("async Task AutoWatchSlots()", StringComparison.Ordinal)..srv.IndexOf("// ------------------------------------------------------------ Phase 2", StringComparison.Ordinal)];
        check("Lugar: de 15 em 15 s, 4 de cada vez, nunca o servidor onde estás, só com Servers ligado",
            watch.Contains("SlotEvery") && watch.Contains("new SemaphoreSlim(4)") && watch.Contains("x.Key == _consoleServer") && watch.Contains("ServersAsked(_s.Parts)"), "");
        check("Lugar: a janela corre a vigia a cada segundo (com o seu próprio passo)", Src("MainWindow.xaml.cs").Contains("_ = AutoWatchSlots();"), "");
    }

    // ---- 4. O filtro de mapas no next-server

    static void FiltroDeMapas(Action<string, bool, string> check)
    {
        ChainServer Srv(string key, string map, int players = 8) => new(key, key, true, players, 0, 10, Map: map);
        var cadeia = new List<ChainServer> { Srv(S1, "de_dust2", 9), Srv(S2, "de_mirage", 5), Srv(Outro, null) };
        var p = ServerPick.Next(cadeia, Aqui, [], 2, 1, false, out var why, ["de_mirage", "de_inferno"]);
        check("Mapas: escolhe o primeiro num dos mapas", p?.Key == S2, p?.Key ?? "nenhum");
        check("Mapas: diz porque o outro mapa não serve", why.Any(x => x.Contains("de_dust2")), string.Join(" | ", why));
        var n = ServerPick.Next([Srv(Outro, null)], Aqui, [], 2, 1, false, out var why2, ["de_mirage"]);
        check("Mapas: um servidor de mapa desconhecido não serve", n == null && why2.Any(x => x.Contains("isn't known")), string.Join(" | ", why2));
        check("Mapas: sem filtro, tudo como antes", ServerPick.Next(cadeia, Aqui, [], 2, 1, false, out _)?.Key == S1, "");
        check("Mapas: com o mais cheio primeiro, só entre os do mapa",
            ServerPick.Next([Srv(S1, "de_dust2", 9), Srv(S2, "de_mirage", 5), Srv(Outro, "de_mirage", 7)], Aqui, [], 2, 1, true, out _, ["de_mirage"])?.Key == Outro, "");
        check("Mapas: o mapa do servidor em maiúsculas lê-se igual", ServerPick.Next([Srv(S1, "DE_Mirage")], Aqui, [], 0, 1, false, out _, ["de_mirage"])?.Key == S1, "");
        var st = new AutoStepSetup { Action = AutoCatalog.NextServer, Maps = ["DE_MIRAGE", "de_mirage", "../x", " de_inferno "] }.Clamp();
        check("Mapas: o passo guarda-os em minúsculas, uma vez, só nomes do CS2", st.Maps.SequenceEqual(["de_mirage", "de_inferno"]), string.Join(",", st.Maps ?? []));
        check("Mapas: no máximo 10", new AutoStepSetup { Maps = Enumerable.Range(0, 14).Select(i => "de_m" + i).ToList() }.Clamp().Maps.Count == AutoCatalog.MaxMaps, "");
        check("Mapas: lista vazia é qualquer mapa (null)", new AutoStepSetup { Maps = [] }.Clamp().Maps == null, "");
        var t = AutoCatalog.Of(new AutoSetup { Trigger = AutoTrigger.MapLoaded, Steps = [new() { Action = AutoCatalog.NextServer, Chain = [S1], Maps = ["de_mirage"] }] });
        check("Mapas: o passo leva-os para o motor e a frase diz-os", t.Steps[0].Maps.SequenceEqual(["de_mirage"]) && AutoCatalog.ChainText(t.Steps[0]).Contains("de_mirage"), AutoCatalog.ChainText(t.Steps[0]));
        var srv = Src("Views", "MainWindow.AutomationServer.cs");
        check("Mapas: o plano e a corrida da janela passam os mapas e o mapa de cada servidor",
            System.Text.RegularExpressions.Regex.Matches(srv, @"step\.Fullest, out (_|var why), step\.Maps\)").Count == 2 && srv.Contains("Map: x.Answered == true ? x.Map : null"), "");
        check("Mapas: o editor mantém os mapas do passo (Spelled)", Src("Views", "MainWindow.AutomationEdit.cs").Contains("c.Steps[i].Maps = x.Maps?.ToList();"), "");
    }

    // ---- 5. O formato de texto v1: os novos só acrescentam (a versão fica 1), e tudo dá ida e volta

    static void Texto(Action<string, bool, string> check)
    {
        check("Texto novo: a versão do formato continua 1", AutoText.Version == 1, "");
        var lig = Ler("{ \"when\": \"connection-lost\", \"steps\": [ { \"do\": \"wait\", \"minutes\": 1 }, { \"do\": \"rejoin\" } ] }");
        check("Texto novo: connection-lost entra", lig.Ok && lig.Automations[0].Trigger == AutoTrigger.ConnectionLost, string.Join(" | ", lig.Problems));
        var lag = Ler("{ \"when\": \"server-lag\", \"pingMs\": 120, \"lossPercent\": 10, \"forSeconds\": 90, \"steps\": [ { \"do\": \"warn\" } ] }");
        check("Texto novo: server-lag com ping, perda e tempo", lag.Ok && lag.Automations[0] is { Trigger: AutoTrigger.ServerLag, PingMs: 120, LossPct: 10, ForSeconds: 90 }, string.Join(" | ", lag.Problems));
        var lag2 = Ler("{ \"when\": \"server-lag\", \"steps\": [ { \"do\": \"warn\" } ] }");
        check("Texto novo: server-lag sem campos usa 80 ms e só o ping", lag2.Ok && lag2.Automations[0] is { PingMs: 80, LossPct: null }, "");
        var lugar = Ler("{ \"when\": \"slot-opens\", \"servers\": [\"" + S1 + "\"], \"steps\": [ { \"do\": \"rejoin\" } ] }");
        check("Texto novo: slot-opens com os servidores da lista", lugar.Ok && lugar.Automations[0].Servers.SequenceEqual([S1]), string.Join(" | ", lugar.Problems));
        var vazio = Ler("{ \"name\": \"Watch\", \"when\": \"slot-opens\", \"servers\": [], \"steps\": [ { \"do\": \"warn\" } ] }");
        check("Texto novo: slot-opens sem servidores entra com a nota de os escolher", vazio.Ok && vazio.Notes.Any(x => x.Contains("servers it watches")), string.Join(" | ", vazio.Notes));
        var mapas = Ler("{ \"when\": \"map-loads\", \"steps\": [ { \"do\": \"next-server\", \"servers\": [\"" + S1 + "\"], \"maps\": [\"de_mirage\", \"DE_INFERNO\"] } ] }");
        check("Texto novo: maps no next-server", mapas.Ok && mapas.Automations[0].Steps[0].Maps.SequenceEqual(["de_mirage", "de_inferno"]), string.Join(" | ", mapas.Problems));
        check("Texto novo: maps [] é qualquer mapa", Ler("{ \"when\": \"cs2-opens\", \"steps\": [ { \"do\": \"next-server\", \"maps\": [] } ] }") is { Ok: true } m0 && m0.Automations[0].Steps[0].Maps == null, "");

        void Recusa(string nome, string corpo, string diz)
        {
            var r = Ler(corpo);
            check("Texto novo recusa: " + nome, !r.Ok && r.Problems.Any(p => p.Contains(diz, StringComparison.OrdinalIgnoreCase)), string.Join(" | ", r.Problems));
        }
        Recusa("perda fora do limite", "{ \"when\": \"server-lag\", \"lossPercent\": 80, \"steps\": [ { \"do\": \"warn\" } ] }", "from 5 to 50");
        Recusa("perda no ping do telemóvel", "{ \"when\": \"high-ping\", \"lossPercent\": 10, \"steps\": [ { \"do\": \"warn\" } ] }", "goes only with");
        Recusa("servers num gatilho que não vigia", "{ \"when\": \"cs2-opens\", \"servers\": [\"" + S1 + "\"], \"steps\": [ { \"do\": \"warn\" } ] }", "goes only with");
        Recusa("servidor vigiado fora da lista", "{ \"when\": \"slot-opens\", \"servers\": [\"198.51.100.7:27015\"], \"steps\": [ { \"do\": \"warn\" } ] }", "isn't in your Servers list");
        Recusa("7 servidores vigiados", "{ \"when\": \"slot-opens\", \"servers\": [" + string.Join(",", Enumerable.Range(1, 7).Select(i => $"\"203.0.113.{i}:27015\"")) + "], \"steps\": [ { \"do\": \"warn\" } ] }", "more than 6");
        Recusa("URL nos vigiados", "{ \"when\": \"slot-opens\", \"servers\": [\"https://example.com\"], \"steps\": [ { \"do\": \"warn\" } ] }", "isn't a server address");
        Recusa("mapa com caminho no next-server", "{ \"when\": \"cs2-opens\", \"steps\": [ { \"do\": \"next-server\", \"maps\": [\"..\\\\x\"] } ] }", "map names");
        Recusa("11 mapas", "{ \"when\": \"cs2-opens\", \"steps\": [ { \"do\": \"next-server\", \"maps\": [" + string.Join(",", Enumerable.Range(0, 11).Select(i => $"\"de_m{i}\"")) + "] } ] }", "map names");
        Recusa("maps noutro passo", "{ \"when\": \"cs2-opens\", \"steps\": [ { \"do\": \"rejoin\", \"maps\": [\"de_mirage\"] } ] }", "doesn't go here");

        // ida e volta
        var todas = new List<AutoSetup> { lig.Automations[0], lag.Automations[0], lugar.Automations[0], mapas.Automations[0] };
        var escrito = AutoText.Write(todas, _ => null, _ => null);
        var volta = AutoText.Read(escrito, Sitio(), () => "b1");
        string F(AutoSetup x) => string.Concat(AutoCatalog.Describe(AutoCatalog.Of(x), x, _ => null).Select(y => y.Text));
        check("Texto novo: Copy as text volta a entrar com a mesma frase", volta.Ok && todas.Zip(volta.Automations).All(p => F(p.First) == F(p.Second)), string.Join(" | ", volta.Problems));
        check("Texto novo: ida e volta guarda a perda, os vigiados e os mapas", volta.Ok && volta.Automations[1].LossPct == 10 && volta.Automations[2].Servers.SequenceEqual([S1])
            && volta.Automations[3].Steps[0].Maps.SequenceEqual(["de_mirage", "de_inferno"]), "");
        var antigo = AutoText.Write([new AutoSetup { Trigger = AutoTrigger.Cs2Opened, Steps = [new() { Action = AutoCatalog.NextServer, Chain = [S1] }] }], _ => null, _ => null);
        check("Texto novo: um next-server sem mapas escreve-se como antes (sem \"maps\")", !antigo.Contains("\"maps\""), antigo);
        var semPerda = AutoText.Write([lag2.Automations[0]], _ => null, _ => null);
        check("Texto novo: server-lag sem perda não escreve lossPercent", !semPerda.Contains("lossPercent") && semPerda.Contains("\"pingMs\": 80"), semPerda);
        check("Texto novo: o Clamp não muda nada do que entrou",
            todas.All(x => JsonSerializer.Serialize(x) == JsonSerializer.Serialize(JsonSerializer.Deserialize<AutoSetup>(JsonSerializer.Serialize(x)).Clamp())), "");

        var doc = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "docs", "AUTOMATIONS-FOR-AI.md"));
        check("Texto novo: o guia explica cada um com exemplo", doc.Contains("`connection-lost`") && doc.Contains("`server-lag`") && doc.Contains("`slot-opens`")
            && doc.Contains("\"lossPercent\"") && doc.Contains("`maps`: optional") && doc.Contains("{ \"when\": \"slot-opens\""), "");
        check("Texto novo: o guia diz que o ping do servidor não é o do telemóvel", doc.Contains("not the phone's own ping"), "");
        var site = Path.Combine(SecurityTests.Repo(), "site", "automations-for-ai.txt");
        check("Texto novo: o .txt do site é o guia de agora", !File.Exists(site) || File.ReadAllText(site).Replace("\r\n", "\n").Contains("`slot-opens`"), "");
    }

    // ---- 6. O editor: os três gatilhos na lista, os seus campos, o mapa do next-server

    static void Editor(Action<string, bool, string> check)
    {
        var ed = Src("Views", "MainWindow.AutomationEdit.cs");
        var lista = ed[ed.IndexOf("static List<Choice<AutoTrigger>> AutoTriggerChoices", StringComparison.Ordinal)..];
        lista = lista[..lista.IndexOf("];", StringComparison.Ordinal)];
        var falta = Enum.GetValues<AutoTrigger>().Where(t => !lista.Contains("AutoTrigger." + t + ",")).ToList();
        check("Editor: cada gatilho do motor está na lista do When", falta.Count == 0, string.Join(", ", falta));
        check("Editor: o lag do servidor usa a linha do ping e junta a perda", ed.Contains("trig is AutoTrigger.LinkSample or AutoTrigger.ServerLag") && ed.Contains("d.LossPct = v == 0 ? null : v"), "");
        check("Editor: o lugar escolhe até 6 servidores da lista", ed.Contains("mine.Count < AutoSetup.MaxWatch"), "");
        check("Editor: o next-server tem Only on maps", ed.Contains("Loc.T(\"Only on maps\")") && ed.Contains("step.Maps = AutoCatalog.CleanMaps(words)"), "");
        check("Editor: ligar uma sem servidores vigiados pede-os primeiro", ed.Contains("if (WatchMissing(t, s))"), "");
        var auto = Src("Views", "MainWindow.Automation.cs");
        check("Editor: Testar sem fazer finge cada gatilho novo", auto.Contains("AutoTrigger.ServerLag or AutoTrigger.SlotOpened => ServerPretend(t, s)") && auto.Contains("AutoTrigger.ConnectionLost => new(t.Trigger"), "");
        // as ideias novas: desligadas, não mudam o IP, e a do lugar não liga sem servidores
        var ideias = AutoCatalog.Ideas.Where(i => i.Trigger is AutoTrigger.ConnectionLost or AutoTrigger.ServerLag or AutoTrigger.SlotOpened).ToList();
        check("Ideias novas: uma por gatilho novo, desligadas, sem mudar o IP", ideias.Count == 3 && ideias.All(i => !i.On && AutoCatalog.Of(i) is { ChangesIp: false } && i.Name.Length <= AutoSetup.MaxName), "");
        check("Ideias novas: a do lugar pede os servidores antes de ligar", ideias.FirstOrDefault(i => i.Trigger == AutoTrigger.SlotOpened) is { } l && MainWindow.WatchMissing(AutoCatalog.Of(l), l), "");
    }
}
