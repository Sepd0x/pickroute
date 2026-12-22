using System.IO;
using System.Text.RegularExpressions;
using SRT;
using SRT.Core;

// Automações do servidor (src/Core/Automation/ServerPick.cs, AutoEngine.cs, src/Views/MainWindow.AutomationServer.cs): um jogador
// marcado entra no servidor onde estás, o servidor fica com poucos jogadores, o próximo servidor de uma cadeia, fechar o CS2, esperar
// que saia e voltar. Um teste por regra, com um mundo falso e um relógio virtual: nada de rede, CS2 nem janela.
static class AutomacoesServidorTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    sealed class Relogio { public DateTime Agora = new(2026, 12, 7, 21, 0, 0); public DateTime Now() => Agora; }

    /// <summary>A app como o motor a vê: cada passo corrido fica em Feitos; o que cada ação devolve escolhe-se por ação.</summary>
    sealed class Mundo : IAutoWorld
    {
        public bool Partida, Valve, Janela = true;
        public readonly List<string> Feitos = new();
        public readonly Dictionary<string, AutoDone> Devolve = new();
        public int Perguntas;
        public bool InMatch => Partida;
        public bool WindowShown => Janela;
        public string Busy => null;
        public bool OnValve => Valve;
        public Task Pause(TimeSpan t) => Task.CompletedTask;
        public Task<bool> AskOnScreen(string title, string text) { Perguntas++; return Task.FromResult(true); }
        public bool? Confirms(AutoEvent e) => true;
        public bool JoinedSince(DateTime at) => false;
        public (bool Ok, string Text) Check(string c, AutoSetup s, AutoEvent e) => (true, c);
        public AutoPlan Plan(AutoStep step, AutoSetup s, AutoEvent e) => new(true, step.Action);
        public Task<AutoDone> Run(AutoStep step, AutoSetup s, AutoEvent e)
        {
            Feitos.Add(step.Action);
            return Task.FromResult(Devolve.GetValueOrDefault(step.Action) ?? new AutoDone(true, step.Action));
        }
        public int Conta(string action) => Feitos.Count(x => x == action);
    }

    const string Aqui = "192.0.2.10:27015", Outro = "192.0.2.11:27015";

    static AutoSetup Staff(params string[] passos) => new()
    {
        Id = "staff1", On = true, Agreed = true, Trigger = AutoTrigger.PlayerJoined, Labels = ["Staff"], PerHour = 20,
        Steps = passos.Select(a => new AutoStepSetup { Action = a, Chain = a == AutoCatalog.NextServer ? [Outro] : null, Minutes = a == AutoCatalog.WaitGone ? 10 : null }).ToList(),
    };

    static AutoEvent Leitura(DateTime at, string server = Aqui, params SeenPlayer[] quem) =>
        new(AutoTrigger.PlayerJoined, at) { Server = server, Present = quem, Players = 8 };

    static readonly SeenPlayer Bob = new("Bob", "Staff"), Ana = new("Ana", "Friend");

    public static void Run(Action<string, bool, string> check)
    {
        Catalogo(check);
        Limpeza(check);
        Presenca(check);
        Motor(check).GetAwaiter().GetResult();
        Escolha(check);
        Cadeias(check);
        Janela(check);
        Condicoes(check);
        Fase2Motor(check).GetAwaiter().GetResult();
        Fase2Janela(check);
        ProvaReal(check).GetAwaiter().GetResult();
        AcimaDoMaximo(check);
        StaffNaoDisparou(check);
        PerguntarCada(check);
        Recuo(check);
    }

    // ---- 1.2.4: abaixo de 5 s, um servidor com limite de perguntas por IP corta respostas sem lag nenhum

    /// <summary>
    /// A vigia a <paramref name="cada"/> s durante <paramref name="segundos"/> ticks (relógio falso), a perguntar a sério a um servidor
    /// UDP local que, com pedidos a menos de 3 s uns dos outros, só responde a 1 em cada 3 (um limite por IP). "O servidor laga" com
    /// 100 ms e 10 % perdidas em 1 min, com os passos do AutoWatchServer por esta ordem.
    /// </summary>
    static (int Perguntas, int Respostas, int? RecuouNa, bool Lagou, List<TimeSpan> Ritmos) VigiaComLimite(int cada, int segundos, bool comRecuo = true)
    {
        using var udp = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0));
        var port = ((System.Net.IPEndPoint)udp.Client.LocalEndPoint!).Port;
        byte[] Str(string t) => System.Text.Encoding.UTF8.GetBytes(t + "\0");
        byte[] FF = [0xFF, 0xFF, 0xFF, 0xFF];
        var info = FF.Concat(new byte[] { 0x49, 17 }).Concat(Str("Limite")).Concat(Str("de_mirage")).Concat(Str("csgo")).Concat(Str("CS2")).Concat(new byte[] { 0xDA, 0x02, 0, 10, 0 }).ToArray();
        var agora = new DateTime(2026, 12, 16, 21, 0, 0);
        DateTime? anterior = null;
        var seguidos = 0;
        using var fim = new CancellationTokenSource();
        var falso = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    var r = await udp.ReceiveAsync(fim.Token);
                    var perto = anterior is { } a && agora - a < TimeSpan.FromSeconds(3);
                    anterior = agora;
                    if (perto && seguidos++ % 3 != 0) continue;   // cortada pelo limite
                    if (!perto) seguidos = 1;
                    await udp.SendAsync(info, r.RemoteEndPoint);
                }
            }
            catch (OperationCanceledException) { }
        });
        var recuo = new AskBackoff();
        var lag = new LagGate();
        DateTime olhou = default, perguntou = default, respondeu = default;
        int perguntas = 0, respostas = 0;
        int? recuouNa = null;
        var lagou = false;
        var ritmos = new List<TimeSpan>();
        for (var i = 0; i < segundos; i++)
        {
            agora = agora.AddMilliseconds(1007);
            var every = comRecuo ? recuo.Pace(Aqui, TimeSpan.FromSeconds(cada), agora) : TimeSpan.FromSeconds(cada);
            if (AppClock.Within(olhou, agora, MainWindow.WatchLook(every))) continue;
            olhou = agora;
            if (AppClock.Within(perguntou, agora, MainWindow.WatchGap(every))) continue;
            perguntou = agora;
            if (agora - respondeu < every - MainWindow.WatchSlack(every)) continue;
            bool respondida;
            try { respondida = A2S.Query("127.0.0.1", port, "127.0.0.1", 100).GetAwaiter().GetResult() != null; }
            catch (Exception ex) when (A2S.NoAnswer(ex)) { respondida = false; }
            perguntas++;
            ritmos.Add(every);
            if (respondida) { respostas++; respondeu = agora.AddMilliseconds(80); }
            if (comRecuo && recuo.Asked(Aqui, every, respondida, agora)) recuouNa ??= perguntas;
            var amostra = MainWindow.LagSample(true, respondida, 20, agora, default);
            if (comRecuo) amostra = MainWindow.LagCounted(amostra, every);
            if (amostra is int ms && lag.Feed(ms, agora, 100, 10, TimeSpan.FromSeconds(60))) lagou = true;
        }
        fim.Cancel();
        try { falso.Wait(2000); } catch { }
        return (perguntas, respostas, recuouNa, lagou, ritmos);
    }

    static void Recuo(Action<string, bool, string> check)
    {
        var s = TimeSpan.FromSeconds(1);
        var t0 = new DateTime(2026, 12, 16, 21, 0, 0);
        bool Recua(params bool[] respostas)
        {
            var r = new AskBackoff();
            var recuou = false;
            for (var i = 0; i < respostas.Length; i++) recuou |= r.Asked(Aqui, s, respostas[i], t0.AddSeconds(i));
            return recuou;
        }
        check("Recuo: abaixo de 5 s, 2 das últimas 5 perguntas sem resposta (seguidas ou não) passam esse servidor a 5 s",
            Recua(false, false) && Recua(false, true, true, false) && Recua(true, false, true, true, false)
            && !Recua(false, true, true, true, true, false) && !Recua(true, true, false, true, true, true), "");
        var r = new AskBackoff();
        r.Asked(Aqui, s, false, t0);
        var entrou = r.Asked(Aqui, s, false, t0.AddSeconds(2));
        check("Recuo: dura 10 min, só nesse servidor, e depois volta ao teu ritmo",
            entrou && r.Pace(Aqui, s, t0.AddMinutes(9)) == AskBackoff.Slow && r.Pace(Outro, s, t0.AddMinutes(9)) == s
            && r.Pace(Aqui, s, t0.AddMinutes(10).AddSeconds(3)) == s && r.Pace(Aqui, TimeSpan.FromSeconds(30), t0.AddMinutes(1)) == TimeSpan.FromSeconds(30), "");
        var a5 = new AskBackoff();
        check("Recuo: a 5 s ou mais nunca recua (as perdidas aí contam como sempre)",
            !a5.Asked(Aqui, AskBackoff.Slow, false, t0) && !a5.Asked(Aqui, AskBackoff.Slow, false, t0.AddSeconds(5)) && a5.Pace(Aqui, s, t0.AddSeconds(6)) == s, "");
        check("Recuo: uma resposta perdida abaixo de 5 s não conta para \"o servidor laga\"; a 5 s conta, e uma resposta conta sempre",
            MainWindow.LagCounted(-1, s) == null && MainWindow.LagCounted(-1, AskBackoff.Slow) == -1 && MainWindow.LagCounted(20, s) == 20 && MainWindow.LagCounted(null, s) == null, "");

        var sem = VigiaComLimite(1, 70, comRecuo: false);
        var com = VigiaComLimite(1, 120);
        check("Recuo: sem ele, um servidor que só responde a 1 em cada 3 a 1 s faria disparar \"o servidor laga\" sem lag",
            sem.Lagou && sem.Respostas * 2 < sem.Perguntas, $"{sem.Respostas}/{sem.Perguntas}");
        check("Recuo: com o UDP que só responde a 1 em cada 3 a 1 s, o recuo entra, passa a 5 s, as respostas voltam e \"o servidor laga\" não dispara",
            com.RecuouNa is <= 5 && !com.Lagou && com.Ritmos.Skip(com.RecuouNa ?? 0).All(x => x == AskBackoff.Slow)
            && com.Ritmos.Count(x => x == AskBackoff.Slow) >= 20 && com.Respostas >= com.Perguntas - 3,
            $"recuou na {com.RecuouNa}, {com.Respostas}/{com.Perguntas}, lagou {com.Lagou}");
    }

    // ---- 1.2.4: "Check the server every" nas automações que perguntam ao servidor (1 a 60 s), sem mexer: como antes

    /// <summary>
    /// Quantas vezes a vigia pergunta mesmo ao servidor em <paramref name="segundos"/> ticks do relógio de 1 s (cada tick 7 ms atrasado,
    /// como um DispatcherTimer), com a resposta 80 ms depois da pergunta: os mesmos passos do AutoWatchServer, por esta ordem.
    /// </summary>
    static int PerguntasDaVigia(IEnumerable<AutoSetup> setups, int segundos = 120)
    {
        if (MainWindow.WatchEvery(setups) is not TimeSpan every) return 0;
        DateTime olhou = default, perguntou = default, respondeu = default;
        var agora = new DateTime(2026, 12, 16, 21, 0, 0);
        var n = 0;
        for (var i = 0; i < segundos; i++)
        {
            agora = agora.AddMilliseconds(1007);
            if (AppClock.Within(olhou, agora, MainWindow.WatchLook(every))) continue;
            olhou = agora;
            if (AppClock.Within(perguntou, agora, MainWindow.WatchGap(every))) continue;
            perguntou = agora;
            if (agora - respondeu < every - MainWindow.WatchSlack(every)) continue;   // usa a resposta que tem
            n++;
            respondeu = agora.AddMilliseconds(80);
        }
        return n;
    }

    static void PerguntarCada(Action<string, bool, string> check)
    {
        AutoSetup Com(AutoTrigger t, int? cada, bool on = true) => new() { Id = "a" + t, On = on, Agreed = true, Trigger = t, AskSeconds = cada, Steps = [new() { Action = AutoCatalog.Notify }] };
        var antiga = System.Text.Json.JsonSerializer.Deserialize<AutoSetup>(DoDono).Clamp();
        check("Perguntar cada: uma automação guardada antes (sem o campo) pergunta como antes, de 5 em 5 s, e a vigia pergunta mesmo a esse ritmo",
            antiga.AskSeconds == null && MainWindow.WatchEvery([antiga]) == TimeSpan.FromSeconds(5) && PerguntasDaVigia([antiga]) == 24, PerguntasDaVigia([antiga]).ToString());
        check("Perguntar cada: sem mexer, o servidor laga de 5 em 5 s e poucos jogadores de 30 em 30 s",
            PerguntasDaVigia([Com(AutoTrigger.ServerLag, null)]) == 24 && PerguntasDaVigia([Com(AutoTrigger.FewPlayers, null)]) == 4
            && PerguntasDaVigia([Com(AutoTrigger.FewPlayers, null), Com(AutoTrigger.PlayerJoined, null)]) == 24, "");
        var contas = MainWindow.AskChoices.Select(c => (c, n: PerguntasDaVigia([Com(AutoTrigger.FewPlayers, c)]))).ToList();
        check("Perguntar cada: as escolhas são 1, 2, 3, 5, 10, 15, 30 e 60 s e a vigia pergunta a cada uma ao seu ritmo",
            MainWindow.AskChoices.SequenceEqual([1, 2, 3, 5, 10, 15, 30, 60]) && contas.All(x => x.n == 120 / x.c), string.Join(", ", contas.Select(x => $"{x.c} s: {x.n}")));
        check("Perguntar cada: com várias ligadas pergunta ao ritmo da mais rápida; desligada, em pausa ou fora do servidor não conta",
            PerguntasDaVigia([Com(AutoTrigger.PlayerJoined, 15), Com(AutoTrigger.FewPlayers, 1)]) == 120
            && PerguntasDaVigia([Com(AutoTrigger.PlayerJoined, 15), Com(AutoTrigger.FewPlayers, 1, on: false)]) == 8
            && PerguntasDaVigia([Com(AutoTrigger.PlayerJoined, 15), new AutoSetup { Id = "p", On = true, Paused = true, Trigger = AutoTrigger.ServerLag, AskSeconds = 1, Steps = [new() { Action = AutoCatalog.Notify }] }]) == 8
            && MainWindow.WatchEvery([Com(AutoTrigger.Cs2Opened, 1)]) == null, "");
        var guardada = System.Text.Json.JsonSerializer.Deserialize<AutoSetup>(System.Text.Json.JsonSerializer.Serialize(Com(AutoTrigger.PlayerJoined, 2)));
        check("Perguntar cada: o que o editor guarda fica no settings.json e é o que a vigia usa; um valor escrito à mão fica entre 1 e 60 s",
            guardada.AskSeconds == 2 && MainWindow.AskEveryOf(guardada, AutoTrigger.PlayerJoined) == TimeSpan.FromSeconds(2)
            && new AutoSetup { AskSeconds = 0 }.Clamp().AskSeconds == 1 && new AutoSetup { AskSeconds = 600 }.Clamp().AskSeconds == 60, "");
        check("Perguntar cada: um Data update pode pôr o ritmo de origem até 1 s",
            DataUpdate.Rule(DataParam.FlaggedAskSeconds).Min == 1 && DataUpdate.Rule(DataParam.ServerAskSeconds).Min == 1, "");

        // 16 dez. (ronda de desenho): "Check the server every", com uma dica que diz o recuo como ele é (AskBackoff: 5 s durante 10 min)
        const string rotulo = "Check the server every";
        var dica = $"Under {AskBackoff.Slow.TotalSeconds:0} s: if the server stops responding, checks switch to {AskBackoff.Slow.TotalSeconds:0} s intervals for {AskBackoff.For.TotalMinutes:0} min.";
        var xaml = Src("MainWindow.xaml");
        var combo = Regex.Match(xaml, "<ComboBox x:Name=\"AutoEdAskEvery\"[^>]*/>").Value;
        check("Perguntar cada: o editor diz Check the server every, e a dica da escolha diz o recuo de 5 s durante 10 min",
            xaml.Contains("<TextBlock Text=\"" + rotulo + "\"") && combo.Contains("AutomationProperties.Name=\"" + rotulo + "\"") && combo.Contains("ToolTip=\"" + dica + "\"")
            && !xaml.Contains("Ask the server every"), combo);
        var falta = Loc.Codes.Where(c => c != "en").Select(c => (c, d: Loc.Load(c)))
            .Where(x => !x.d.ContainsKey(rotulo) || !x.d.ContainsKey(dica) || x.d.ContainsKey("Ask the server every")).Select(x => x.c).ToList();
        check("Perguntar cada: o rótulo e a dica nas 6 línguas, e o texto antigo fora", falta.Count == 0, string.Join(", ", falta));
    }

    // ---- 7 dez., 1.2.0: um staff marcado por nome entrou no servidor do dono e a automação não fez nada, nem disse porquê

    /// <summary>Quantas vezes o gatilho conta um staff que está no servidor de <paramref name="chega"/> a <paramref name="sai"/> (s), perguntado de <paramref name="cada"/> em <paramref name="cada"/> s (mais <paramref name="atraso"/>).</summary>
    static int Disparos(int cada, int chega, int sai, int ate = 300, int atraso = 0, int leituras = 1)
    {
        var g = new PresenceGate(leituras);
        var t0 = new DateTime(2026, 12, 7, 19, 7, 40);
        var n = 0;
        for (var s = 0; s <= ate; s += cada + atraso)
            n += g.Feed(Aqui, s >= chega && s < sai ? [Bob] : [], t0.AddSeconds(s)).Count;
        return n;
    }

    /// <summary>A automação como o settings.json do dono a guarda (a cadeia com IPs de documentação).</summary>
    const string DoDono = """
        {"Template":null,"On":true,"Agreed":true,"Paused":false,"AskEachTime":false,"PingMs":80,"ForSeconds":60,"Preset":null,"Games":[],"WaitMinutes":2,
         "Labels":["Staff"],"FewUnder":4,"Only":null,"Id":"a58abdfc7","Name":"Staff joins my server: next server of my chain","Trigger":6,"AnyKick":false,"Closes":0,
         "Conditions":[],"Steps":[{"Action":"next-server","AfterMatch":false,"Preset":null,"Minutes":null,"Games":null,"Chain":["192.0.2.11:27015","192.0.2.12:27015"],
         "MinPlayers":0,"MinSlots":1,"Fullest":true},{"Action":"notify","AfterMatch":false,"Preset":null,"Minutes":null,"Games":null,"Chain":null,"MinPlayers":null,
         "MinSlots":null,"Fullest":false}],"PerHour":20}
        """;

    static void StaffNaoDisparou(Action<string, bool, string> check)
    {
        {
            var s = System.Text.Json.JsonSerializer.Deserialize<AutoSetup>(DoDono).Clamp();
            var w = new Mundo();
            var t = new DateTime(2026, 12, 7, 19, 8, 0);
            var m = new AutoEngine(w, () => t);
            var runs = m.Raise(Leitura(t, Aqui, Bob), [s]).GetAwaiter().GetResult();
            t = t.AddSeconds(10);
            runs.AddRange(m.Raise(Leitura(t, Aqui, Bob), [s]).GetAwaiter().GetResult());
            check("Staff 7 dez.: a automação do dono, como está no settings.json, corre quando o staff marcado aparece no servidor",
                AutoCatalog.Of(s) is { Trigger: AutoTrigger.PlayerJoined } && runs.Count == 1 && w.Feitos.FirstOrDefault() == AutoCatalog.NextServer, string.Join(" | ", runs.Select(r => r.Result)));
        }
        // A causa que se reproduz: duas respostas seguidas a 30 s precisam do staff no servidor até um minuto; se ele entra e bane antes,
        // nada corre. Uma leitura lenta dos perfis Steam no meio (até 2 min sem steamcommunity.com) afastava as respostas além dos
        // 150 s e o nome nunca contava.
        check("Staff 7 dez.: a 30 s, um staff que fica 40 s (entra aos 5, bane aos 45) não é contado; a 15 s é",
            Disparos(30, 5, 45, leituras: 2) == 0 && Disparos(5, 5, 45) == 1 && Disparos(5, 5, 12) == 1, $"{Disparos(30, 5, 45, leituras: 2)} {Disparos(5, 5, 45)}");
        check("Staff 7 dez.: respostas afastadas por uma leitura lenta dos perfis (30 s + 2 min) nunca contam o nome, mesmo com ele sempre lá",
            Disparos(30, 0, 9999, 1200, atraso: 130, leituras: 2) == 0 && Disparos(5, 0, 9999, 1200) == 1, "");
        var srv = Src("Views", "MainWindow.AutomationServer.cs");
        check("Staff 7 dez.: a leitura dos perfis Steam já não segura a pergunta ao servidor (corre à parte)",
            srv.Contains("if (joinedOn) _ = RefreshAutoProfiles();") && !srv.Contains("await RefreshAutoProfiles()") && srv.Contains("_autoProfilesBusy = true;"), "");
        check("Staff 7 dez.: o relógio de cada segundo leva a vigia, que lê o CS2 e a lista no máximo de 5 em 5 s",
            Src("MainWindow.xaml.cs").Contains("_ = AutoWatchServer();") && srv.Contains("AppClock.Within(_autoWatchLookedAt, DateTime.Now, WatchLook(every))")
            && MainWindow.WatchLook(TimeSpan.FromSeconds(5)) == TimeSpan.FromSeconds(5) && MainWindow.WatchLook(TimeSpan.FromSeconds(30)) == TimeSpan.FromSeconds(5), "");
        check("Staff 7 dez.: o Log diz uma vez porque é que o servidor não é lido (Valve, consola, fora da lista, Servers desligado)",
            MainWindow.WatchBlock(true, Aqui, true, true).Contains("Valve") && MainWindow.WatchBlock(false, null, true, true).Contains("console")
            && MainWindow.WatchBlock(false, Aqui, false, true).Contains("isn't in your Servers list") && MainWindow.WatchBlock(false, Aqui, true, false).Contains("Servers is off")
            && MainWindow.WatchBlock(false, Aqui, true, true) == null && srv.Contains("if (WatchBlock(_kicks.OnValve, key, srv != null, ServersAsked(_s.Parts), ConsoleStateNow) is string why) WatchSay(key ?? \"-\", why);"), "");
        SeenPlayer[] marcados = [Bob, Ana];
        check("Staff 7 dez.: a consola do CS2 dispara na hora quando o servidor escreve a entrada de um marcado",
            MainWindow.ConsoleJoin("12/07 19:10:00 Bob connected from Portugal", marcados) == Bob
            && MainWindow.ConsoleJoin("12/07 19:10:00 [VIP] Ana has joined the game", marcados) == Ana
            && MainWindow.ConsoleJoin("12/07 19:10:00 Jogador Bob entrou no servidor", marcados) == Bob, "");
        check("Staff 7 dez.: o chat, as linhas do próprio CS2, outro nome com o mesmo pedaço e linhas sem entrada não disparam",
            MainWindow.ConsoleJoin("12/07 19:10:00 [ALL] Carl: Bob connected lol", marcados) == null
            && MainWindow.ConsoleJoin("12/07 19:10:00 [SteamNetSockets] [#1 UDP Bob] connected", marcados) == null
            && MainWindow.ConsoleJoin("12/07 19:10:00 Bobby connected", marcados) == null
            && MainWindow.ConsoleJoin("12/07 19:10:00 Bob killed Ana with ak47", marcados) == null, "");
        check("Staff 7 dez.: cada linha nova da consola passa por ela, e o evento só diz quem entrou (ninguém sai por ele)",
            Src("Views", "MainWindow.Kick.cs").Contains("AutoConsoleSeen(line);") && srv.Contains("Present = [p], Partial = true"), "");
        check("Staff 7 dez.: o servidor onde estás é perguntado de 5 em 5 s com \"jogador marcado entra\" ligada",
            MainWindow.WatchEvery(true) == TimeSpan.FromSeconds(5) && MainWindow.WatchEvery(false) == TimeSpan.FromSeconds(30), "");
        check("Staff 7 dez.: o Log diz quando o servidor não respondeu ou esconde a lista de jogadores",
            srv.Contains("didn't answer through the phone, so who is on it isn't known") && srv.Contains("doesn't share its player list"), "");
        check("Staff 7 dez.: um marcado visto diz-se no Log (por nome: corre na resposta seguinte; por perfil: agora)",
            MainWindow.SeenText(Bob, Aqui).Contains("by name") && MainWindow.SeenText(Bob, Aqui).Contains("runs now")
            && MainWindow.SeenText(Bob with { ById = true }, Aqui).Contains("runs now") && srv.Contains("WatchSay(key, SeenText(p, key));"), "");
    }

    // ---- "11/10" é real (staff, VIP em lugares reservados): mostra-se como está, mas conta 0 lugares livres, nunca negativo, e
    // "X lugares livres" e "esperar lugar" não o tomam como tendo lugar

    static void AcimaDoMaximo(Action<string, bool, string> check)
    {
        var onze = new ChainServer("x", "X", true, 11, 0, 10);
        check("11/10: lugares livres 0, nunca negativo", onze.Free == 0 && new ChainServer("y", "Y", true, 30, 0, 10).Free == 0, onze.Free.ToString());
        var nada = ServerPick.Next([onze], null, [], 0, 1, false, out var why);
        check("11/10: a cadeia não o escolhe com 1 lugar livre e diz que está acima do máximo",
            nada == null && why.Count == 1 && why[0].Contains("full") && why[0].Contains("Above max"), string.Join(" | ", why));
        check("11/10: a cadeia passa ao seguinte, mesmo pelo mais cheio",
            ServerPick.Next([onze, new ChainServer("z", "Z", true, 4, 0, 10)], null, [], 0, 1, true, out _)?.Key == "z", "");
        check("11/10: esperar lugar toma-o como cheio (com bots que saem para dar lugar já não)",
            MainWindow.IsFull(11, 0, 10) && !MainWindow.IsFull(11, 2, 10), "");
        check("11/10: está acima do máximo; 10/10 e um servidor sem máximo não",
            AboveMax.Is(11, 10) && !AboveMax.Is(10, 10) && !AboveMax.Is(5, 0), "");
        var agora = new AutoCatalog.ServerNow("X", 11, 0, "de_mirage", []);
        check("11/10: \"tem 1 lugar livre\" é falso e diz 0",
            AutoCatalog.CheckServer("slots-min:1", agora) is { Ok: false } r && r.Text.Contains("0 free slots"), AutoCatalog.CheckServer("slots-min:1", agora)?.Text);
        check("11/10: o servidor das condições conta os livres com Math.Max(0, …)",
            Src("Views", "MainWindow.AutomationServer.cs").Contains("fresh ? Math.Max(0, srv.MaxPlayers - humans.Value) : null"), "");
        var srv = new ServerItem { Ip = "203.0.113.40", Port = 27015, PlayerCount = 11, MaxPlayers = 10 };
        check("11/10: a dica do número de jogadores diz porquê, e o número fica como está",
            srv.PlayersTip.StartsWith("Above max: reserved slots, often staff or VIP\n", StringComparison.Ordinal) && srv.PlayersTip.EndsWith("Show who is on the server", StringComparison.Ordinal), srv.PlayersTip);
        srv.Bots = 2;
        check("11/10 com 2 bots: sem a dica (os bots saem para dar lugar)", srv.PlayersTip == "Show who is on the server", srv.PlayersTip);
        check("Dica: a lista escondida também leva a frase do máximo",
            ServerItem.PlayersTipText(true, true).StartsWith("Above max", StringComparison.Ordinal) && ServerItem.PlayersTipText(true, false).StartsWith("This server hides", StringComparison.Ordinal), "");
        var servers = Src("Views", "MainWindow.Servers.cs");
        check("11/10: o texto do número não é cortado ao máximo", servers.Contains("$\"{info.Players}/{info.MaxPlayers}\"") && !servers.Contains("Math.Min(info.Players"), "");
    }

    // ---- A prova real na windoh: o "Kicked for being AFK: join again" tirou a pergunta da app e não fez nada (escondida, esperava
    // por uma pergunta que ninguém via); e os baixos: menu de servidores, servidor sem nome, mapa com maiúscula, a pergunta ao ligar

    sealed class MundoLento : IAutoWorld
    {
        public readonly TaskCompletionSource Solta = new();
        public bool InMatch => false;
        public bool WindowShown => false;
        public string Busy => null;
        public Task Pause(TimeSpan t) => Task.CompletedTask;
        public Task<bool> AskOnScreen(string title, string text) => Task.FromResult(true);
        public bool? Confirms(AutoEvent e) => true;
        public bool JoinedSince(DateTime at) => false;
        public (bool Ok, string Text) Check(string c, AutoSetup s, AutoEvent e) => (true, c);
        public AutoPlan Plan(AutoStep step, AutoSetup s, AutoEvent e) => new(true, step.Action == AutoCatalog.Wait ? "wait 1 min" : "join Retakes #2");
        public async Task<AutoDone> Run(AutoStep step, AutoSetup s, AutoEvent e) { if (step.Action == AutoCatalog.Wait) await Solta.Task; return new(true, step.Action); }
    }

    static async Task ProvaReal(Action<string, bool, string> check)
    {
        check("Prova real: uma entrada de automação nunca espera por uma pergunta escondida (minimizada ou na bandeja); com a janela à vista pergunta",
            MainWindow.AutoJoinSkipsAsk(true, false) && !MainWindow.AutoJoinSkipsAsk(true, true) && !MainWindow.AutoJoinSkipsAsk(false, false), "");
        // Relatório #7: a automação de staff ficava parada na pergunta "Steam is on another network" (reiniciar a Steam pelo telemóvel)
        check("Prova real: com a Steam na rede de casa, a entrada de uma automação segue (Join anyway) e a entrada à mão pergunta",
            MainWindow.SteamNetworkStep(true, false, true) == MainWindow.SteamNetwork.JoinAnyway
            && MainWindow.SteamNetworkStep(true, false, false) == MainWindow.SteamNetwork.Ask, "");
        check("Prova real: Steam no telemóvel, por saber ou sem a opção ligada: nem pergunta nem aviso",
            new[] { (true, (bool?)true, true), (true, null, true), (false, false, true), (false, false, false), (true, true, false) }
                .All(x => MainWindow.SteamNetworkStep(x.Item1, x.Item2, x.Item3) == MainWindow.SteamNetwork.Fine), "");
        check("Prova real: sem nada aberto na Steam, a entrada de uma automação reinicia-a pelo telemóvel; à mão pergunta na mesma, e com a Steam no telemóvel nada muda",
            MainWindow.SteamNetworkStep(true, false, true, nothingToCut: true) == MainWindow.SteamNetwork.Restart
            && MainWindow.SteamNetworkStep(true, false, false, nothingToCut: true) == MainWindow.SteamNetwork.Ask
            && MainWindow.SteamNetworkStep(true, true, true, nothingToCut: true) == MainWindow.SteamNetwork.Fine, "");
        // (jogo aberto, Remember me, é a conta em que a Steam entra a seguir)
        check("Prova real: um jogo, o Idle ou os Achievements abertos, ou uma conta que a Steam não abre sozinha: a automação não a reinicia",
            MainWindow.SteamRestartCutsNothing(false, true, true)
            && new[] { (true, true, true), (false, false, true), (false, true, false) }.All(x => !MainWindow.SteamRestartCutsNothing(x.Item1, x.Item2, x.Item3))
            && MainWindow.SteamGameOpen(false, 0, 0, appGames: true) && MainWindow.SteamGameOpen(false, 0, 440, false), "");
        var ask = Src("Views", "MainWindow.Feedback.cs");
        check("Prova real: o Ask diz não antes de abrir a janela da bandeja, e guarda qual pergunta era",
            ask.IndexOf("AutoJoinSkipsAsk(_autoJoining", StringComparison.Ordinal) is var a && a > 0 && a < ask.IndexOf("ShowQuestion(ShowFor(", StringComparison.Ordinal)
            && ask.Contains("_autoAsked = title;"), "");
        var srv = Src("Views", "MainWindow.AutomationServer.cs");
        check("Prova real: as três entradas das automações passam pelo AutoJoin (o registo diz a pergunta que não fez)",
            Regex.Matches(srv, @"await AutoJoin\(").Count == 3 && !srv.Contains("await RunCommand(Loc.T(\"Join\"), Loc.F(\"joining {0}…\", back.Title)")
            && srv.Contains("it would ask \\\"{1}\\\", and the app was hidden"), "");
        var kick = Src("Views", "MainWindow.Kick.cs");
        check("Prova real: kick tomado por uma automação que não te devolve: a pergunta da app vem a seguir; cheio: o aviso de cheio",
            kick.Contains("if (taken) _ = AutoTookThen(auto, () =>") && kick.Contains("_ = OfferRejoin(d); });")
            && kick.Contains("_ = AutoTookThen(full, () => Toast(Loc.T(\"The server is full."), "");
        var afk = new AutoSetup { Id = "afk", Trigger = AutoTrigger.Kicked, Only = KickOnly.Afk, Steps = [new() { Action = AutoCatalog.Wait, Minutes = 1 }, new() { Action = AutoCatalog.Rejoin }] };
        var aviso = new AutoSetup { Id = "av", Trigger = AutoTrigger.Kicked, Only = KickOnly.Afk, Steps = [new() { Action = AutoCatalog.Notify }] };
        AutoRun R(string id, RunEnd end) => new() { Id = id, Name = id, End = end };
        check("Prova real: só conta como \"devolveu\" uma que voltou a entrar (feita); uma que só avisa, ou que não correu, deixa a pergunta",
            MainWindow.TookYouBack([R("afk", RunEnd.Done)], [afk, aviso]) && !MainWindow.TookYouBack([R("av", RunEnd.Done)], [afk, aviso])
            && !MainWindow.TookYouBack([R("afk", RunEnd.NotRun)], [afk]) && !MainWindow.TookYouBack([R("afk", RunEnd.Failed)], [afk]) && !MainWindow.TookYouBack([], [afk]), "");
        // enquanto espera (o minuto antes de voltar a entrar), a linha diz o que está a fazer, nunca "Never ran"
        {
            var w = new MundoLento();
            var m = new AutoEngine(w, () => new DateTime(2026, 12, 7, 16, 22, 54));
            var vezes = 0;
            m.Stepped += _ => vezes++;
            var s = new AutoSetup { Id = "afk", On = true, Agreed = true, Trigger = AutoTrigger.Kicked, Only = KickOnly.Afk,
                Steps = [new() { Action = AutoCatalog.Wait, Minutes = 1 }, new() { Action = AutoCatalog.Rejoin }] };
            var corre = m.Raise(new AutoEvent(AutoTrigger.Kicked, new DateTime(2026, 12, 7, 16, 22, 54)) { Kick = KickKind.Kick, Afk = true, Server = Aqui, NeedsYes = true }, [s]);
            var aMeio = m.RunningStep("afk");
            w.Solta.SetResult();
            var runs = await corre;
            check("Prova real: a meio da espera a automação diz o passo em que está; no fim deixa de dizer e o registo fica",
                aMeio == "wait 1 min" && m.RunningStep("afk") == null && vezes >= 2 && runs.Single().End == RunEnd.Done, $"{aMeio} {vezes} {runs.FirstOrDefault()?.End}");
            check("Prova real: com a app escondida, voltar a entrar depois de um kick lido do console.log corre sem pergunta", runs.Single().Lines.All(l => l.Ok != false), "");
        }
        check("Prova real (a): o menu de servidores vem pela comunidade e pelo número (#2 antes de #19), os sem nome no fim",
            MainWindow.ChainMenuOrder([("203.0.113.9:1", null, null), ("203.0.113.1:19", "[PT] EXAMPLE.GG • Retakes #19", null), ("203.0.113.1:2", "[PT] EXAMPLE.GG • Retakes #2", null)])
                .SequenceEqual(["203.0.113.1:2", "203.0.113.1:19", "203.0.113.9:1"]), "");
        check("Prova real (b): um servidor sem nome diz o endereço uma vez, nunca \"IP · IP\"",
            MainWindow.ChainServerText(null, null, "203.0.113.9:27015") == "203.0.113.9:27015 (no name yet)"
            && MainWindow.ChainServerText(null, "Retakes #2", "203.0.113.9:27015") == "Retakes #2 · 203.0.113.9:27015"
            && Src("Views", "MainWindow.AutomationEdit.cs").Contains("Text = srv?.RowTitle ?? chain[k]"), "");
        var mapa = AutoEngine.When(new AutoEvent(AutoTrigger.MapLoaded, DateTime.Now) { Map = "de_mirage", Server = Aqui }, null);
        check("Prova real (c): o mapa nunca abre a frase (\"The map de_mirage loaded\"), assim não fica \"De_mirage\"",
            mapa.StartsWith("The map de_mirage loaded", StringComparison.Ordinal) && AutoRunRow.Prose(new AutoRun { When = mapa, Result = "Completed." }).StartsWith("The map de_mirage", StringComparison.Ordinal), mapa);
        var afkIdea = AutoCatalog.Ideas.Single(i => i.Only == KickOnly.Afk);
        var diz = MainWindow.AutoWhatItDoes(AutoCatalog.Of(afkIdea), afkIdea);
        check("Prova real (d): a pergunta ao ligar a do AFK diz só o que ela faz (voltar a entrar), sem cadeia nem fechar o CS2",
            diz.Contains("joining that server") && !diz.Contains("chain") && !diz.Contains("closing CS2"), diz);
        check("Prova real (d): uma com a cadeia e fechar o CS2 diz as duas",
            MainWindow.MovesSaid(AutoCatalog.Of(Staff(AutoCatalog.NextServer, AutoCatalog.CloseCs2))) == "the next server of your chain or closing CS2", "");
        check("Prova real: uma entrada que falha diz sempre porquê (a pergunta escondida, a sem resposta, o que a app disse, ou que parou)",
            MainWindow.JoinFailedText("Retakes #2", "Server is full", null, null).Contains("\"Server is full\"")
            && MainWindow.JoinFailedText("Retakes #2", null, "Server is full", null).Contains("had no answer in 2 min")
            && MainWindow.JoinFailedText("Retakes #2", null, null, "Not joining Retakes #2: no connection.").EndsWith("no connection", StringComparison.Ordinal)
            && MainWindow.JoinFailedText("Retakes #2", null, null, null).Contains("you said no, or it was cancelled")
            && new[] { MainWindow.JoinFailedText("x", "q", null, null), MainWindow.JoinFailedText("x", null, null, null) }.All(t => !t.Contains("the Log says why")), "");
        var fb = Src("Views", "MainWindow.Feedback.cs");
        check("Prova real: uma pergunta de automação no ecrã não é fechada por outra (a outra espera pela resposta), diz quanto espera e fecha como não ao fim de 2 min",
            fb.Contains("if (!forAuto && _autoQuestion is { Task.IsCompleted: false } pending)") && fb.Contains("pending.Task.ContinueWith(")
            && fb.Contains("if (forAuto) { _autoQuestion = _dialogTcs; _ = AutoQuestionTimeout(_dialogTcs, title); }")
            && MainWindow.AutoQuestionWait == TimeSpan.FromMinutes(2) && MainWindow.AutoQuestionNote().Contains("2 min")
            && Src("Views", "MainWindow.Automation.cs").Contains("public Task<bool> AskOnScreen(string title, string text) => w.AskForAutomation(title, text);"), "");
        check("Prova real: o que a app avisa durante a entrada de uma automação vai para o registo dela", fb.Contains("if (_autoJoining && tone != Tone.Ok) _autoToast = text;"), "");
        check("Prova real (e): o editor da cadeia pede os nomes que faltam, no máximo uma vez por minuto (a página Servers só pergunta com ela aberta)",
            srv.Contains("if (_demo || DateTime.Now - _chainNamesAt < ChainEvery) return;") && Src("Views", "MainWindow.AutomationEdit.cs").Contains("_ = AskNamesForChain();"), "");
    }

    // ---- Fase 2: condições do servidor, mapa, seguidos, kick por AFK, servidor cheio, esperar lugar, perfil Steam

    static void Condicoes(Action<string, bool, string> check)
    {
        check("Condições: cada condição do servidor lê-se e volta igual",
            AutoCatalog.ServerCond("players-min:4") is { Kind: AutoCatalog.PlayersMin, Number: 4 } && AutoCatalog.ServerCond("players-max:0") is { Number: 0 }
            && AutoCatalog.ServerCond("slots-min:2") is { Number: 2 } && AutoCatalog.ServerCond("map-is:de_mirage,DE_Inferno")?.Maps.SequenceEqual(["de_mirage", "de_inferno"]) == true
            && AutoCatalog.ServerCond("flag-on:Staff|Admin")?.Labels.SequenceEqual(["Staff", "Admin"]) == true && AutoCatalog.ServerCond("flag-off:")?.Labels.Count == 0, "");
        check("Condições: valores fora do sítio não se leem (64 jogadores, 0 lugares, mapa com espaço, número com sinal, 11 mapas)",
            AutoCatalog.ServerCond("players-min:64") == null && AutoCatalog.ServerCond("slots-min:0") == null && AutoCatalog.ServerCond("map-is:de mirage") == null
            && AutoCatalog.ServerCond("players-min:+4") == null && AutoCatalog.ServerCond("map-is:" + string.Join(",", Enumerable.Range(1, 11).Select(i => "de_m" + i))) == null
            && AutoCatalog.ServerCond("flag-on:Ad\u0007min")?.Labels.SequenceEqual(["Admin"]) == true && AutoCatalog.ServerCond("flag-on:Staff||") == null, "");
        var s = new AutoSetup { Conditions = ["players-min:4", "map-not:de_dust2", "players-min:99", "flag-on:Staff", "nada:1"] }.Clamp();
        check("Condições: o Clamp guarda as que se leem e deita fora as outras", s.Conditions.SequenceEqual(["players-min:4", "map-not:de_dust2", "flag-on:Staff"]), string.Join("|", s.Conditions));
        var now = new AutoCatalog.ServerNow("Retakes #2", 6, 3, "de_mirage", [new("Bob", "Staff"), new("Ana", "Friend")]);
        bool Ok(string c, AutoCatalog.ServerNow n = null) => AutoCatalog.CheckServer(c, n ?? now)?.Ok == true;
        check("Condições: jogadores e lugares pela última resposta",
            Ok("players-min:6") && !Ok("players-min:7") && Ok("players-max:6") && !Ok("players-max:5") && Ok("slots-min:3") && !Ok("slots-min:4"), "");
        check("Condições: sem resposta recente, as de jogadores e lugares não passam",
            !Ok("players-min:0", now with { Players = null, Free = null }) && !Ok("slots-min:1", now with { Free = null })
            && AutoCatalog.CheckServer("players-min:0", now with { Players = null })?.Text.Contains("hasn't answered") == true, "");
        check("Condições: o mapa é / não é, sem ligar a maiúsculas; mapa desconhecido não passa",
            Ok("map-is:de_mirage,de_nuke") && !Ok("map-not:de_mirage") && Ok("map-not:de_dust2") && Ok("map-is:de_mirage", now with { Map = "DE_Mirage" })
            && !Ok("map-is:de_mirage", now with { Map = null }) && !Ok("map-not:de_mirage", now with { Map = null }), "");
        check("Condições: uma bandeira com estas etiquetas está / não está",
            Ok("flag-on:Staff") && Ok("flag-on:") && !Ok("flag-on:Admin") && Ok("flag-off:Admin") && !Ok("flag-off:staff") && !Ok("flag-off:"), "");
        check("Condições: um servidor que esconde a lista não diz que a bandeira não está",
            !Ok("flag-off:Staff", now with { Flagged = null }) && !Ok("flag-on:Staff", now with { Flagged = null }), "");
        check("Condições: as frases dizem o que pedem",
            AutoCatalog.CondText("players-min:4").Contains("at least 4 players") && AutoCatalog.CondText("slots-min:1").Contains("free slot")
            && AutoCatalog.CondText("map-not:de_dust2").Contains("isn't de_dust2") && AutoCatalog.CondText("flag-on:Staff").Contains("Staff")
            && AutoCatalog.CondPhrase("players-max:10").StartsWith("if ", StringComparison.Ordinal), "");
        check("Condições: as horas e os dias continuam a valer para os gatilhos do servidor",
            AutoCatalog.KnownCondition(AutoCatalog.TimeCondition(20 * 60, 2 * 60)) && AutoCatalog.KnownCondition("players-min:1"), "");
    }

    static async Task Fase2Motor(Action<string, bool, string> check)
    {
        var afk = new AutoTemplate("x", "x", AutoTrigger.Kicked, [], [new(AutoCatalog.Rejoin, AutoLevel.MovesServer)], TimeSpan.Zero, 5) { Only = KickOnly.Afk };
        var full = afk with { Only = KickOnly.Full };
        var normal = afk with { Only = null };
        AutoEvent K(KickKind k, bool a = false) => new(AutoTrigger.Kicked, DateTime.Now) { Kick = k, Afk = a, Server = Aqui };
        check("Fase 2: só AFK apanha um kick por AFK, e não um kick qualquer nem um ban",
            AutoCatalog.Matches(afk, K(KickKind.Kick, true)) && !AutoCatalog.Matches(afk, K(KickKind.Kick)) && !AutoCatalog.Matches(afk, K(KickKind.Ban)), "");
        check("Fase 2: só cheio apanha o servidor cheio; as de ban continuam sem o apanhar",
            AutoCatalog.Matches(full, K(KickKind.Full)) && !AutoCatalog.Matches(full, K(KickKind.Kick)) && !AutoCatalog.Matches(normal, K(KickKind.Full)) && AutoCatalog.Matches(normal, K(KickKind.Ban)), "");
        check("Fase 2: o código de AFK do motor e a razão do servidor com AFK contam; o chat não",
            Cs2Console.IsAfk("12/07 21:00:00 [Client] Disconnected from server: NETWORK_DISCONNECT_KICKED_IDLE", null)
            && Cs2Console.IsAfk("12/07 21:00:00 [Client] Disconnected from server: NETWORK_DISCONNECT_KICKED", "Kicked for being AFK")
            && !Cs2Console.IsAfk("12/07 21:00:00 [ALL] Bob: NETWORK_DISCONNECT_KICKED_IDLE", null) && !Cs2Console.IsAfk("x", "Vote kick"), "");
        check("Fase 2: as quatro ideias novas vêm desligadas, não mudam o IP e a do AFK corre no máximo 3 vezes por hora",
            AutoCatalog.Ideas.Where(i => (i.Trigger is AutoTrigger.MapLoaded or AutoTrigger.FollowedSeen || i.Only != null) && AutoCatalog.Of(i)?.Level == AutoLevel.MovesServer).ToList() is { Count: 4 } novas
            && novas.All(i => !i.On && AutoCatalog.Of(i) is { ChangesIp: false, Level: AutoLevel.MovesServer })
            && novas.Single(i => i.Only == KickOnly.Afk).PerHour == 3, "");
        check("Fase 2: esperar lugar tem o seu tempo (5 a 60 min) e tem o \"senão\"",
            new AutoStepSetup { Action = AutoCatalog.WaitSlot, Minutes = 500 }.Clamp().Minutes == 60 && new AutoStepSetup { Action = AutoCatalog.WaitSlot, Minutes = 1 }.Clamp().Minutes == 5
            && AutoCatalog.HasElse(AutoCatalog.WaitSlot) && AutoCatalog.MovesServer(AutoCatalog.WaitSlot) && AutoCatalog.Waits(AutoCatalog.WaitSlot), "");
        var cheio = AutoCatalog.Ideas.Single(i => i.Only == KickOnly.Full);
        var frase = string.Concat(AutoCatalog.Describe(AutoCatalog.Of(cheio), cheio, _ => null).Select(x => x.Text));
        check("Fase 2: a frase do servidor cheio diz \"senão\" antes da cadeia", frase.Contains("and join, or else go to the next server"), frase);
        check("Fase 2: o perfil Steam (SteamID) conta numa só resposta",
            new PresenceGate().Feed(Aqui, [new SeenPlayer("Bob", "Staff", ById: true)], DateTime.Now).Count == 1, "");
        // seguidos: só as etiquetas escolhidas
        {
            var w = new Mundo();
            var m = new AutoEngine(w, () => new DateTime(2026, 12, 7, 21, 0, 0));
            var s = new AutoSetup { Id = "seg", On = true, Agreed = true, Trigger = AutoTrigger.FollowedSeen, Labels = ["Friend"], Steps = [new() { Action = AutoCatalog.WaitSlot, Minutes = 5 }] };
            await m.Raise(new AutoEvent(AutoTrigger.FollowedSeen, new DateTime(2026, 12, 7, 21, 0, 0)) { Server = Outro, Who = [Bob] }, [s]);
            var antes = w.Feitos.Count;
            await m.Raise(new AutoEvent(AutoTrigger.FollowedSeen, new DateTime(2026, 12, 7, 21, 5, 0)) { Server = Outro, Who = [Ana] }, [s]);
            check("Fase 2: um seguido de outra etiqueta não dispara; o da etiqueta escolhida sim", antes == 0 && w.Feitos.SequenceEqual([AutoCatalog.WaitSlot]), "");
        }
        // esperar lugar sem lugar: correm os passos seguintes (a cadeia); com lugar, acaba aí
        foreach (var abriu in new[] { false, true })
        {
            var w = new Mundo();
            w.Devolve[AutoCatalog.WaitSlot] = abriu ? new AutoDone(true, "Joined") { Finish = true } : new AutoDone(true, "No slot") { Else = true };
            var m = new AutoEngine(w, () => new DateTime(2026, 12, 7, 21, 0, 0));
            var s = new AutoSetup { Id = "cheio", On = true, Agreed = true, Trigger = AutoTrigger.Kicked, Only = KickOnly.Full,
                Steps = [new() { Action = AutoCatalog.WaitSlot, Minutes = 5 }, new() { Action = AutoCatalog.NextServer, Chain = [Outro] }] };
            var run = (await m.Raise(new AutoEvent(AutoTrigger.Kicked, new DateTime(2026, 12, 7, 21, 0, 0)) { Kick = KickKind.Full, Server = Aqui, NeedsYes = true }, [s])).Single();
            check(abriu ? "Fase 2: abriu lugar: entra e a cadeia não corre" : "Fase 2: sem lugar a tempo: vai para a cadeia",
                abriu ? w.Feitos.SequenceEqual([AutoCatalog.WaitSlot]) && run.End == RunEnd.Done : w.Feitos.SequenceEqual([AutoCatalog.WaitSlot, AutoCatalog.NextServer]) && run.End == RunEnd.Done,
                string.Join(",", w.Feitos) + " " + run.Result);
            check(abriu ? "Fase 2: um kick lido do console.log não pede o sim no ecrã para entrar num servidor da lista" : "Fase 2: nem para a cadeia", w.Perguntas == 0, w.Perguntas.ToString());
        }
        // a pergunta da app (Rejoin?) não corre por cima de uma automação que volta a entrar depois do AFK
        {
            var w = new Mundo();
            var m = new AutoEngine(w, () => new DateTime(2026, 12, 7, 21, 0, 0));
            var s = new AutoSetup { Id = "afk", On = true, Agreed = true, Trigger = AutoTrigger.Kicked, Only = KickOnly.Afk, Steps = [new() { Action = AutoCatalog.Wait, Minutes = 1 }, new() { Action = AutoCatalog.Rejoin }] };
            var e = new AutoEvent(AutoTrigger.Kicked, new DateTime(2026, 12, 7, 21, 0, 0)) { Kick = KickKind.Kick, Afk = true, Server = Aqui, NeedsYes = true };
            check("Fase 2: uma automação que volta a entrar fica com o kick, e a app não pergunta também", m.WouldTake(e, [s]) && !m.WouldTake(e with { Afk = false }, [s]), "");
            var aviso = new AutoSetup { Id = "av", On = true, Trigger = AutoTrigger.Kicked, Only = KickOnly.Afk, Steps = [new() { Action = AutoCatalog.Notify }] };
            check("Fase 2: uma que só avisa deixa a pergunta da app", !m.WouldTake(e, [aviso]), "");
        }
    }

    static void Fase2Janela(Action<string, bool, string> check)
    {
        var srv = Src("Views", "MainWindow.AutomationServer.cs");
        check("Fase 2 janela: o perfil Steam usa o relógio do Seguir e no máximo 100 perfis com chave, 10 sem",
            MainWindow.ProfilesCap(true) == 100 && MainWindow.ProfilesCap(false) == 10 && srv.Contains("(key ? 25 : 120)") && srv.Contains(".Take(ProfilesCap(key))"), "");
        check("Fase 2 janela: esperar lugar pergunta de 15 em 15 s", MainWindow.SlotEvery == TimeSpan.FromSeconds(15) && srv.Contains("await Task.Delay(SlotEvery)"), "");
        check("Fase 2 janela: o mapa vem da consola do CS2 (não da informação da partida) e nunca na Valve",
            Src("Views", "MainWindow.Blocked.cs").Contains("else OnAutoMap(key, map);") && srv.Contains("if (_demo || _kicks.OnValve") && !srv.Contains("gsiMap"), "");
        check("Fase 2 janela: as condições do servidor leem a última resposta, sem perguntar outra vez",
            Src("Views", "MainWindow.Automation.cs").Contains("AutoCatalog.CheckServer(condition, w.ServerNowOf(e.Server ?? w._consoleServer))")
            && srv.Contains("DateTime.Now - srv.AnsweredAt < TimeSpan.FromSeconds(90)"), "");
        var kick = Src("Views", "MainWindow.Kick.cs");
        check("Fase 2 janela: o kick diz se foi por AFK; o servidor cheio vai às automações antes do tentar de 15 em 15 s",
            kick.Contains("Afk = kind == KickKind.Kick && Cs2Console.IsAfk(line, d.Reason)")
            && kick.IndexOf("var fullTaken = inList != null && AutoTakes(full);", StringComparison.Ordinal) is var a && a > 0 && a < kick.IndexOf("_ = RetryFull(inList);", StringComparison.Ordinal), "");
        check("Fase 2 janela: um seguido vai às automações antes da pergunta de entrar da app",
            Src("Views", "MainWindow.Players.cs").Contains("if (AutoFollowed(f, at, byProfile)) return;"), "");
        check("Fase 2 janela: continua sem firewall e sem sites", !srv.Contains("Firewall") && !srv.Contains("http"), "");
    }

    static void Catalogo(Action<string, bool, string> check)
    {
        check("Servidor: próximo da cadeia, fechar o CS2 e voltar são MovesServer; esperar que saia só avisa",
            new[] { AutoCatalog.NextServer, AutoCatalog.CloseCs2, AutoCatalog.Rejoin }.All(a => AutoCatalog.Actions[a] == AutoLevel.MovesServer && AutoCatalog.MovesServer(a) && !AutoCatalog.ChangesIp(a))
            && AutoCatalog.Actions[AutoCatalog.WaitGone] == AutoLevel.Notify && AutoCatalog.Waits(AutoCatalog.WaitGone), "");
        check("Servidor: MovesServer fica abaixo de cortar a ligação (nunca muda o IP nem baixa a proteção)",
            AutoLevel.Undoable < AutoLevel.MovesServer && AutoLevel.MovesServer < AutoLevel.CutsConnection, "");
        check("Servidor: os dois gatilhos novos vêm do servidor; os antigos não",
            AutoCatalog.FromServer(AutoTrigger.PlayerJoined) && AutoCatalog.FromServer(AutoTrigger.FewPlayers) && !AutoCatalog.FromServer(AutoTrigger.Kicked), "");
        var staff = AutoCatalog.Ideas.FirstOrDefault(i => i.Trigger == AutoTrigger.PlayerJoined);
        var vazio = AutoCatalog.Ideas.FirstOrDefault(i => i.Trigger == AutoTrigger.FewPlayers);
        check("Servidor: o modelo Staff vem desligado, pela etiqueta Staff, e a saída é a cadeia ou fechar o CS2",
            staff is { On: false, Agreed: false } && staff.Labels.SequenceEqual(["Staff"]) && staff.Steps[0].Action == AutoCatalog.NextServer
            && staff.Steps.Select(x => x.Action).Contains(AutoCatalog.CloseCs2) && AutoCatalog.Of(staff) is { Level: AutoLevel.MovesServer, ChangesIp: false }, "");
        check("Servidor: o modelo do servidor a esvaziar só muda de servidor, o mais cheio primeiro",
            vazio is { On: false } && vazio.Steps.Single() is { Action: AutoCatalog.NextServer, Fullest: true, MinPlayers: 6 }, "");
        var t = AutoCatalog.Of(Staff(AutoCatalog.NextServer, AutoCatalog.CloseCs2));
        var frase = string.Concat(AutoCatalog.Describe(t, Staff(), _ => null).Select(x => x.Text));
        check("Servidor: a frase diz \"ou então\" depois do próximo servidor da cadeia", frase.Contains(", or else close CS2") && frase.Contains("flagged Staff joins your server"), frase);
        check("Servidor: o texto do gatilho com poucos jogadores tem o número e o tempo",
            AutoCatalog.TriggerText(new AutoTemplate("x", "x", AutoTrigger.FewPlayers, [], [], TimeSpan.Zero, 1), new AutoSetup { FewUnder = 5, ForSeconds = 120 }).Contains("fewer than 5 players"), "");
    }

    static void Limpeza(Action<string, bool, string> check)
    {
        var s = new AutoSetup
        {
            FewUnder = 500, Labels = ["  Staff ", "staff", "", "Ad\u0007min", new string('x', 90)],
            Steps =
            [
                new() { Action = AutoCatalog.NextServer, Chain = ["198.51.100.7:27015", "198.51.100.7:27015", "10.0.0.5:27015", "203.0.113.9", "203.0.113.9:70000", "x:1", "203.0.113.9:027015"], MinPlayers = 99, MinSlots = 0 },
                new() { Action = AutoCatalog.WaitGone, Minutes = 999 },
                new() { Action = AutoCatalog.Wait, Minutes = 999 },
            ],
        }.Clamp();
        check("Campos do servidor: etiquetas sem espaços, sem caracteres de controlo, até 40, cada uma uma vez",
            s.Labels.SequenceEqual(["Staff", "Admin", new string('x', 40)]), string.Join("|", s.Labels));
        check("Campos do servidor: poucos jogadores entre 1 e 63", s.FewUnder == 63 && new AutoSetup { FewUnder = -3 }.Clamp().FewUnder == 1, "");
        check("Campos do servidor: a cadeia só guarda IP:porta públicos e válidos, cada um uma vez",
            s.Steps[0].Chain.SequenceEqual(["198.51.100.7:27015"]), string.Join("|", s.Steps[0].Chain));
        check("Campos do servidor: mínimo de jogadores até 63 e de lugares entre 1 e 10", s.Steps[0].MinPlayers == 63 && s.Steps[0].MinSlots == 1, "");
        check("Campos do servidor: esperar que saia vai até 120 min; a espera simples continua até 30", s.Steps[1].Minutes == 120 && s.Steps[2].Minutes == 30, "");
        check("Campos do servidor: no máximo 12 servidores na cadeia",
            new AutoStepSetup { Action = AutoCatalog.NextServer, Chain = Enumerable.Range(1, 20).Select(i => $"203.0.113.{i}:27015").ToList() }.Clamp().Chain.Count == AutoStepSetup.MaxChain, "");
        check("Campos do servidor: ServerAddress.Key aceita só IP:porta que a lista guarda",
            ServerAddress.Key("203.0.113.5:27015") == "203.0.113.5:27015" && ServerAddress.Key("192.168.1.2:27015") == null && ServerAddress.Key("203.0.113.5:0") == null
            && ServerAddress.Key("203.0.113.5") == null && ServerAddress.Key(null) == null, "");
        check("Campos do servidor: sem etiquetas conta qualquer bandeira; com etiquetas, só essas (maiúsculas não contam)",
            new AutoSetup().LabelCounts("Friend") && new AutoSetup { Labels = ["Staff"] }.LabelCounts("staff ") && !new AutoSetup { Labels = ["Staff"] }.LabelCounts("Friend"), "");
    }

    static void Presenca(Action<string, bool, string> check)
    {
        // desde 7 dez. (1.2.0): uma resposta com o nome dispara logo; duas sem ele rearmam
        var g = new PresenceGate();
        var t = new DateTime(2026, 12, 7, 21, 0, 0);
        var a = g.Feed(Aqui, [Bob], t);
        var b = g.Feed(Aqui, [Bob], t.AddSeconds(5));
        check("Presença: uma resposta com o staff dispara logo, e uma só vez", a.Single() == Bob && b.Count == 0, "");
        g.Feed(Aqui, [], t.AddSeconds(10));
        var d = g.Feed(Aqui, [Bob], t.AddSeconds(15));
        check("Presença: uma resposta sem ele não rearma (pode ser uma resposta má): não dispara outra vez", d.Count == 0, "");
        g.Feed(Aqui, [], t.AddSeconds(20));
        g.Feed(Aqui, [], t.AddSeconds(25));
        var f = g.Feed(Aqui, [Bob], t.AddSeconds(30));
        check("Presença: duas respostas sem ele rearmam, e volta a disparar quando volta", f.Single() == Bob, "");
        var h = new PresenceGate();
        h.Feed(Aqui, [Bob], t);
        check("Presença: noutro servidor é uma entrada nova", h.Feed(Outro, [Bob], t.AddSeconds(5)).Count == 1, "");
        var k = new PresenceGate();
        k.Feed(Aqui, [Bob], t);
        check("Presença: respostas muito afastadas (PC a dormir) começam de novo: conta como entrada nova", k.Feed(Aqui, [Bob], t.AddMinutes(10)).Count == 1, "");
        var c = new PresenceGate();
        c.Feed(Aqui, [Bob], t);
        c.Feed(Aqui, [Ana], t.AddSeconds(1), partial: true);
        c.Feed(Aqui, [Ana], t.AddSeconds(2), partial: true);
        check("Presença: a consola só diz quem entrou: ninguém sai por ela (o Bob não rearma)", c.Feed(Aqui, [Bob, Ana], t.AddSeconds(5)).Count == 0, "");
        check("Presença: GoneCount conta seguidas e recomeça quando ele aparece",
            MainWindow.GoneCount(1, false) == 2 && MainWindow.GoneCount(1, true) == 0, "");
    }

    static async Task Motor(Action<string, bool, string> check)
    {
        // a etiqueta escolhida: Friend não dispara uma de Staff
        {
            var r = new Relogio();
            var w = new Mundo();
            var m = new AutoEngine(w, r.Now);
            var s = Staff(AutoCatalog.Notify);
            await m.Raise(Leitura(r.Agora, Aqui, Ana), [s]);
            r.Agora = r.Agora.AddSeconds(30);
            await m.Raise(Leitura(r.Agora, Aqui, Ana), [s]);
            check("Motor: uma bandeira com outra etiqueta não dispara", w.Feitos.Count == 0, "");
            r.Agora = r.Agora.AddSeconds(5);
            var runs = await m.Raise(Leitura(r.Agora, Aqui, Ana, Bob), [s]);
            r.Agora = r.Agora.AddSeconds(5);
            await m.Raise(Leitura(r.Agora, Aqui, Ana, Bob), [s]);
            check("Motor: a de Staff dispara na primeira resposta com ele, uma vez, e diz quem entrou",
                w.Feitos.SequenceEqual([AutoCatalog.Notify]) && runs.Single().When.Contains("Bob (Staff)") && !runs.Single().When.Contains("Ana"), runs.FirstOrDefault()?.When);
        }
        // a meio do jogo num comunitário corre (é para isso); num servidor da Valve não
        foreach (var valve in new[] { false, true })
        {
            var r = new Relogio();
            var w = new Mundo { Partida = true, Valve = valve };
            var m = new AutoEngine(w, r.Now);
            var s = Staff(AutoCatalog.NextServer);
            await m.Raise(Leitura(r.Agora, Aqui), [s]);   // antes de ele entrar
            r.Agora = r.Agora.AddSeconds(30);
            var run = (await m.Raise(Leitura(r.Agora, Aqui, Bob), [s])).Single();
            check(valve ? "Motor: num servidor da Valve não sai (castigo de abandono)" : "Motor: a meio do jogo num comunitário muda de servidor",
                valve ? w.Feitos.Count == 0 && run.End == RunEnd.NotRun && run.Result.Contains("Valve") : w.Feitos.SequenceEqual([AutoCatalog.NextServer]) && run.End == RunEnd.Done,
                run.Result);
        }
        // sem o sim no ecrã não sai do servidor
        {
            var r = new Relogio();
            var w = new Mundo();
            var m = new AutoEngine(w, r.Now);
            var s = Staff(AutoCatalog.CloseCs2);
            s.Agreed = false;
            await m.Raise(Leitura(r.Agora, Aqui), [s]);   // antes de ele entrar
            r.Agora = r.Agora.AddSeconds(30);
            var run = (await m.Raise(Leitura(r.Agora, Aqui, Bob), [s])).Single();
            check("Motor: sem o sim ao ligar não fecha o CS2 nem muda de servidor", w.Feitos.Count == 0 && run.Result.Contains("takes you off your server"), run.Result);
        }
        // ou então: encontrou servidor (Finish) e os passos seguintes não correm; não encontrou (Else) e correm
        {
            var r = new Relogio();
            var w = new Mundo();
            w.Devolve[AutoCatalog.NextServer] = new AutoDone(true, "Joined") { Finish = true };
            var m = new AutoEngine(w, r.Now);
            var s = Staff(AutoCatalog.NextServer, AutoCatalog.CloseCs2, AutoCatalog.WaitGone, AutoCatalog.Rejoin);
            await m.Raise(Leitura(r.Agora, Aqui), [s]);   // antes de ele entrar
            r.Agora = r.Agora.AddSeconds(30);
            var run = (await m.Raise(Leitura(r.Agora, Aqui, Bob), [s])).Single();
            check("Motor: o servidor da cadeia chega; fechar o CS2 e esperar não correm", w.Feitos.SequenceEqual([AutoCatalog.NextServer]) && run.End == RunEnd.Done, string.Join(",", w.Feitos));
        }
        {
            var r = new Relogio();
            var w = new Mundo();
            w.Devolve[AutoCatalog.NextServer] = new AutoDone(true, "No server of the chain fits") { Else = true };
            var m = new AutoEngine(w, r.Now);
            var s = Staff(AutoCatalog.NextServer, AutoCatalog.CloseCs2, AutoCatalog.WaitGone, AutoCatalog.Rejoin);
            await m.Raise(Leitura(r.Agora, Aqui), [s]);   // antes de ele entrar
            r.Agora = r.Agora.AddSeconds(30);
            var run = (await m.Raise(Leitura(r.Agora, Aqui, Bob), [s])).Single();
            check("Motor: nenhum servidor serve, então fecha o CS2, espera e volta",
                w.Feitos.SequenceEqual([AutoCatalog.NextServer, AutoCatalog.CloseCs2, AutoCatalog.WaitGone, AutoCatalog.Rejoin]) && run.End == RunEnd.Done, string.Join(",", w.Feitos));
        }
        {
            var r = new Relogio();
            var w = new Mundo();
            w.Devolve[AutoCatalog.NextServer] = new AutoDone(true, "No server of the chain fits") { Else = true };
            var m = new AutoEngine(w, r.Now);
            var s = Staff(AutoCatalog.NextServer);
            await m.Raise(Leitura(r.Agora, Aqui), [s]);   // antes de ele entrar
            r.Agora = r.Agora.AddSeconds(30);
            var run = (await m.Raise(Leitura(r.Agora, Aqui, Bob), [s])).Single();
            check("Motor: só a cadeia e nenhum serve: não fez nada, e não conta como falha", run.End == RunEnd.NotRun && !s.Paused, run.Result);
        }
        // esperar que saia: o tempo acaba, pára sem falha (três seguidas não a param)
        {
            var r = new Relogio();
            var w = new Mundo();
            w.Devolve[AutoCatalog.WaitGone] = new AutoDone(false, "Bob still there") { Stop = true };
            var m = new AutoEngine(w, r.Now);
            var s = Staff(AutoCatalog.CloseCs2, AutoCatalog.WaitGone, AutoCatalog.Rejoin);
            s.PerHour = 20;
            var ends = new List<RunEnd>();
            for (var i = 0; i < 4; i++)
            {
                // ele sai e volta: cada volta é uma entrada nova
                await m.Raise(Leitura(r.Agora, Aqui), [s]); r.Agora = r.Agora.AddSeconds(30);
                await m.Raise(Leitura(r.Agora, Aqui), [s]); r.Agora = r.Agora.AddSeconds(30);
                ends.AddRange((await m.Raise(Leitura(r.Agora, Aqui, Bob), [s])).Select(x => x.End));
                r.Agora = r.Agora.AddSeconds(30);
                r.Agora = r.Agora.AddMinutes(3);
            }
            check("Motor: esperar que saia sem tempo pára sem falha; não volta a entrar e não fica parada",
                ends.All(x => x == RunEnd.NotRun) && !s.Paused && !w.Feitos.Contains(AutoCatalog.Rejoin), string.Join(",", ends) + " " + string.Join(",", w.Feitos));
        }
        // orçamento de servidores: 4 em 10 min para todas
        {
            var r = new Relogio();
            var w = new Mundo();
            var m = new AutoEngine(w, r.Now);
            var s = new AutoSetup { Id = "vazio", On = true, Agreed = true, Trigger = AutoTrigger.FewPlayers, FewUnder = 4, ForSeconds = 60, PerHour = 20,
                Steps = [new() { Action = AutoCatalog.NextServer, Chain = [Outro] }] };
            var runs = new List<AutoRun>();
            for (var i = 0; i < 6; i++)
            {
                // fica vazio (dispara depois de 1 min), depois enche (rearma)
                await m.Raise(new AutoEvent(AutoTrigger.FewPlayers, r.Agora) { Server = Aqui, Players = 1 }, [s]); r.Agora = r.Agora.AddSeconds(30);
                await m.Raise(new AutoEvent(AutoTrigger.FewPlayers, r.Agora) { Server = Aqui, Players = 1 }, [s]); r.Agora = r.Agora.AddSeconds(30);
                runs.AddRange(await m.Raise(new AutoEvent(AutoTrigger.FewPlayers, r.Agora) { Server = Aqui, Players = 1 }, [s])); r.Agora = r.Agora.AddSeconds(10);
                await m.Raise(new AutoEvent(AutoTrigger.FewPlayers, r.Agora) { Server = Aqui, Players = 9 }, [s]); r.Agora = r.Agora.AddSeconds(10);
            }
            check("Motor: no máximo 4 mudanças de servidor em 10 min, as outras ficam com o motivo",
                w.Conta(AutoCatalog.NextServer) == AutoEngine.ServerBudget && runs.Any(x => x.Result.Contains("moved you 4 times")), string.Join(" | ", runs.Select(x => x.Result)));
        }
        // poucos jogadores: tem de durar o tempo escolhido, no mesmo servidor
        {
            var r = new Relogio();
            var w = new Mundo();
            var m = new AutoEngine(w, r.Now);
            var s = new AutoSetup { Id = "vazio", On = true, Agreed = true, Trigger = AutoTrigger.FewPlayers, FewUnder = 4, ForSeconds = 120, Steps = [new() { Action = AutoCatalog.Notify }] };
            await m.Raise(new AutoEvent(AutoTrigger.FewPlayers, r.Agora) { Server = Aqui, Players = 2 }, [s]); r.Agora = r.Agora.AddSeconds(60);
            await m.Raise(new AutoEvent(AutoTrigger.FewPlayers, r.Agora) { Server = Aqui, Players = 2 }, [s]); r.Agora = r.Agora.AddSeconds(30);
            // outro servidor: o tempo começa outra vez
            await m.Raise(new AutoEvent(AutoTrigger.FewPlayers, r.Agora) { Server = Outro, Players = 2 }, [s]); r.Agora = r.Agora.AddSeconds(60);
            await m.Raise(new AutoEvent(AutoTrigger.FewPlayers, r.Agora) { Server = Outro, Players = 2 }, [s]);
            var antes = w.Feitos.Count;
            r.Agora = r.Agora.AddSeconds(60);
            await m.Raise(new AutoEvent(AutoTrigger.FewPlayers, r.Agora) { Server = Outro, Players = 2 }, [s]);
            check("Motor: poucos jogadores só dispara depois do tempo, e outro servidor recomeça o tempo", antes == 0 && w.Feitos.Count == 1, $"{antes} {w.Feitos.Count}");
        }
        // Testar sem fazer não corre nada
        {
            var w = new Mundo();
            var m = new AutoEngine(w, () => new DateTime(2026, 12, 7, 21, 0, 0));
            var run = m.Test(Staff(AutoCatalog.NextServer, AutoCatalog.CloseCs2), new AutoEvent(AutoTrigger.PlayerJoined, DateTime.Now) { Server = Aqui, Who = [Bob] });
            check("Motor: Testar sem fazer não muda de servidor nem fecha o CS2", w.Feitos.Count == 0 && run.Result.Contains("No changes"), run.Result);
        }
    }

    static void Escolha(Action<string, bool, string> check)
    {
        ChainServer S(string k, int p, int max = 10, bool ans = true, bool ban = false, bool flag = false, int bots = 0) => new(k, k, ans, p, bots, max, ban, flag);
        var chain = new List<ChainServer>
        {
            S("a", 9, 10, flag: true), S("b", 9), S("c", 3, ban: true), S("d", 1), S("e", 10), S("f", 8, ans: false), S("g", 5), S("h", 7),
        };
        var pick = ServerPick.Next(chain, "b", ["h"], minPlayers: 4, minSlots: 1, fullest: false, out var why);
        check("Escolha: salta onde está a staff, o atual, o banido, o que não respondeu, o cheio, com poucos e o deixado há pouco",
            pick?.Key == "g" && why.Count == 7 && why.Any(x => x.Contains("flagged")) && why.Any(x => x.Contains("banned")) && why.Any(x => x.Contains("full"))
            && why.Any(x => x.Contains("didn't answer")) && why.Any(x => x.Contains("fewer than 4")) && why.Any(x => x.Contains("left it")), string.Join(" | ", why));
        var cheio = ServerPick.Next([S("x", 3), S("y", 7), S("z", 7)], null, [], 0, 1, fullest: true, out _);
        check("Escolha: o mais cheio primeiro, e entre dois iguais a ordem da cadeia", cheio?.Key == "y", cheio?.Key);
        check("Escolha: lugares livres pedidos (bots não ocupam lugar)",
            ServerPick.Next([S("x", 8, 10)], null, [], 0, 3, false, out _) == null && ServerPick.Next([S("x", 7, 10, bots: 2)], null, [], 0, 3, false, out _)?.Key == "x", "");
        check("Escolha: nenhum serve devolve null com o motivo de cada um", ServerPick.Next([S("x", 1)], null, [], 5, 1, false, out var w2) == null && w2.Count == 1, "");
    }

    static void Cadeias(Action<string, bool, string> check)
    {
        var list = new List<(string Key, string Name, string Network)>
        {
            ("203.0.113.1:27012", "[PT] EXAMPLE.GG • Retakes #12 [Only Mirage]", null),
            ("203.0.113.1:27002", "[PT] EXAMPLE.GG • Retakes #2", null),
            ("203.0.113.2:27001", "[PT] EXAMPLE.GG • Retakes #1", null),
            ("203.0.113.1:27050", "[PT] EXAMPLE.GG • AWP #1", null),
            ("203.0.113.1:27051", "[PT] EXAMPLE.GG • AWP #2", null),
            // a mesma máquina, outra comunidade, o mesmo modo
            ("203.0.113.1:60001", "[PT] OTHERS • Retakes #1", null),
            ("203.0.113.1:60002", "Retakes #2", null),
            ("203.0.113.1:60003", null, null),
            // a comunidade que o utilizador pôs junta nomes sem etiqueta
            ("198.51.100.1:27015", "Surf Beginner #1", "My clan"),
            ("198.51.100.1:27016", "Surf Beginner #2", "My clan"),
        };
        var sg = ServerChains.Suggest(list);
        var retakes = sg.FirstOrDefault(x => x.Name.StartsWith("EXAMPLE.GG · Retakes", StringComparison.Ordinal));
        check("Cadeias: a mesma comunidade e o mesmo modo, pela ordem dos números",
            retakes?.Keys.SequenceEqual(["203.0.113.2:27001", "203.0.113.1:27002", "203.0.113.1:27012"]) == true, string.Join(" | ", sg.Select(x => x.Name + ":" + string.Join(",", x.Keys))));
        check("Cadeias: AWP fica noutra cadeia", sg.Any(x => x.Name.Contains("Awp", StringComparison.OrdinalIgnoreCase) && x.Keys.Count == 2), "");
        check("Cadeias: outra comunidade no mesmo IP, nomes só com o modo ou sem nome não entram",
            sg.All(x => !x.Keys.Any(k => k.StartsWith("203.0.113.1:6000", StringComparison.Ordinal))), "");
        check("Cadeias: a comunidade que o utilizador pôs junta os servidores dela", sg.Any(x => x.Name.StartsWith("My clan", StringComparison.Ordinal) && x.Keys.Count == 2), "");
        check("Cadeias: uma só servidor não é cadeia", ServerChains.Suggest([("203.0.113.9:1", "[PT] EXAMPLE.GG • FFA", null)]).Count == 0, "");
    }

    static void Janela(Action<string, bool, string> check)
    {
        check("Janela: só pergunta ao servidor com uma ligada, o CS2 num comunitário da tua lista e Servers ligado",
            MainWindow.AsksServer(true, true, false, Aqui, true, true)
            && !MainWindow.AsksServer(false, true, false, Aqui, true, true) && !MainWindow.AsksServer(true, false, false, Aqui, true, true)
            && !MainWindow.AsksServer(true, true, true, Aqui, true, true) && !MainWindow.AsksServer(true, true, false, null, true, true)
            && !MainWindow.AsksServer(true, true, false, Aqui, false, true) && !MainWindow.AsksServer(true, true, false, Aqui, true, false), "");
        var srv = Src("Views", "MainWindow.AutomationServer.cs");
        var xamlCs = Src("MainWindow.xaml.cs");
        check("Janela: o servidor atual é perguntado ao seu ritmo (15 s com \"jogador marcado entra\", senão 30 s), nunca mais depressa",
            xamlCs.Contains("await AutoWatchServer();") && xamlCs.Contains("_ = AutoWatchServer();") && srv.Contains("AskEvery = TimeSpan.FromSeconds(30)")
            && srv.Contains("DateTime.Now - srv.AnsweredAt >= every") && MainWindow.WatchEvery(true) == TimeSpan.FromSeconds(5) && MainWindow.WatchEvery(false) == TimeSpan.FromSeconds(30), "");
        check("Janela: a cadeia é perguntada no máximo uma vez por minuto, 4 de cada vez, até 12",
            srv.Contains("ChainEvery = TimeSpan.FromSeconds(60)") && srv.Contains("new SemaphoreSlim(4)") && srv.Contains(".Take(AutoStepSetup.MaxChain)"), "");
        check("Janela: esperar que saia pergunta uma vez por minuto", srv.Contains("GoneEvery = TimeSpan.FromSeconds(60)") && srv.Contains("await Task.Delay(GoneEvery)"), "");
        check("Janela: mudar de servidor usa o Connect normal; fechar o CS2 marca-o como fechado pela app (não é um crash)",
            srv.Contains("if (!await Connect(to, fromSlotWait)) return false;") && srv.Contains("await _cs2.Close(\"an automation\")"), "");
        check("Janela: nada de regras de firewall nem sites para os passos do servidor",
            !srv.Contains("Firewall") && !srv.Contains("Broker") && !srv.Contains("http"), "");
        check("Janela: num servidor da Valve o motor sabe-o pela consola", Src("Views", "MainWindow.Automation.cs").Contains("public bool OnValve => Steam.Cs2Running && w._kicks.OnValve;"), "");
        var ed = Src("Views", "MainWindow.AutomationEdit.cs");
        check("Janela: guardar sem servidores na cadeia não deixa (e diz porquê na linha da cadeia)",
            ed.Contains("if (ChainMissing(t)) { _autoChainSaveTried = true; FillAutoEditor(); return; }") && ed.Contains("Pick the servers of this chain to save"), "");
        check("Janela: ligar uma que muda de servidor pede o sim com o que vai fazer",
            ed.Contains("t.Level >= AutoLevel.MovesServer && !await Ask(Loc.F(\"Turn on {0}?\", AutoName(s)), AutoWhatItDoes(t, s)"), "");
        var diz = MainWindow.AutoWhatItDoes(AutoCatalog.Of(Staff(AutoCatalog.NextServer)), Staff());
        check("Janela: o que diz antes de ligar fala do servidor, da Valve e das regras de cada comunidade, não do IP",
            diz.Contains("move you (the next server of your chain)") && diz.Contains("Valve") && diz.Contains("own rules") && !diz.Contains("change your IP"), diz);
    }
}
