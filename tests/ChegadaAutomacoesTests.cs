using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using SRT;
using SRT.Core;

// As automations dizem o que o CS2 fez mesmo. Três casos vistos num PC a sério: a consola do CS2 dada como avariada com o CS2 no menu;
// o limite de mudanças gasto por um passo que não encontrou servidor, e a automation parada sem dizer porquê; e a mudança de servidor
// dada por feita com o CS2 no mesmo sítio. O motor com um mundo falso e um relógio virtual, a janela sem o construtor.
static class ChegadaAutomacoesTests
{
    const string Aqui = "192.0.2.10:27015", Outro = "192.0.2.11:27015";
    const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    static FieldInfo F(string name) => typeof(MainWindow).GetField(name, Inst)!;

    public static async Task Run(Action<string, bool, string> check)
    {
        ConsolaEMenu(check);
        await LimiteDeMudancas(check);
        await RazoesDaEspera(check);
        await Chegada(check);
        await ChegadaNoMotor(check);
        ConsolaDaEntrada(check);
        Limpa();
    }

    // ------------------------------------------------------------ Mudar de servidor só está feito quando a consola do CS2 o diz

    /// <summary>
    /// Um CS2 falso, segundo a segundo: <paramref name="muda"/> diz como a app o vê ao segundo n, e se leu a consola nesse momento.
    /// Devolve o fim e os segundos que demorou.
    /// </summary>
    static async Task<(JoinEnd Fim, int Segundos)> Segue(Func<int, bool, JoinLook> muda, string de = Aqui)
    {
        var seg = 0;
        var fim = await JoinArrival.Follow(Outro, de, lida => muda(seg, lida), t => { seg += (int)t.TotalSeconds; return Task.CompletedTask; });
        return (fim, seg);
    }

    static JoinLook Parado(string onde = Aqui, bool? consola = true) => new(onde, false, null, false, consola);
    static JoinLook Entrou(string onde = Outro) => new(onde, true, null, false, true);

    static async Task Chegada(Action<string, bool, string> check)
    {
        async Task Caso(string nome, JoinEnd fim, Func<int, bool, JoinLook> muda, int maxSeg = 60, string de = Aqui)
        {
            var r = await Segue(muda, de);
            check("Chegada: " + nome, r.Fim == fim && r.Segundos <= maxSeg, r.ToString());
        }
        await Caso("o CS2 muda aos 3 s: feito logo", JoinEnd.Arrived, (s, _) => s < 3 ? Parado() : Entrou(), maxSeg: 3);
        await Caso("o CS2 ignora o pedido: ao fim da espera não mudou", JoinEnd.Stayed, (_, _) => Parado(), maxSeg: 15);
        await Caso("o CS2 ignora o pedido, do menu: também não mudou", JoinEnd.Stayed, (_, _) => Parado(null), maxSeg: 15, de: null);
        await Caso("sem consola não se sabe: nem feito nem falhado, sem esperar", JoinEnd.Unknown, (_, _) => Parado(null, false), maxSeg: 1);
        await Caso("com a consola ainda por ler não se sabe", JoinEnd.Unknown, (_, _) => Parado(null, null));
        await Caso("foste para outro servidor entretanto", JoinEnd.Elsewhere, (s, _) => s < 5 ? Parado() : Entrou("198.51.100.7:27015"));
        await Caso("foste para uma partida da Valve entretanto", JoinEnd.Elsewhere, (s, _) => s < 5 ? Parado() : Entrou(JoinLook.Valve));
        await Caso("saíste para o menu entretanto, e o CS2 nunca tentou o servidor", JoinEnd.Menu, (s, _) => s < 5 ? Parado() : Parado(null));
        await Caso("o servidor recusou (cheio, banido, kick)", JoinEnd.Refused, (s, _) => Parado() with { Refused = s >= 4 });
        await Caso("cancelado", JoinEnd.Cancelled, (s, _) => Parado() with { Cancelled = s >= 4 });
        await Caso("a automation desligada entretanto", JoinEnd.TurnedOff, (s, _) => Parado() with { TurnedOff = s >= 4 });
        await Caso("o CS2 fechou", JoinEnd.Closed, (s, _) => Parado() with { Running = s < 4 });
        await Caso("o CS2 ainda está a ligar-se: espera mais", JoinEnd.Arrived, (s, _) => s < 20 ? Parado() with { Trying = Outro } : Entrou());
        await Caso("começou a ligar-se tarde e o servidor não respondeu: diz isso, e não que o CS2 não fez nada", JoinEnd.Refused, (s, _) => Parado() with { Trying = s >= 13 ? Outro : null, Refused = s >= 23 });
        await Caso("foste tu para outro servidor, e o CS2 ainda está a ligar-se a ele", JoinEnd.Elsewhere, (s, _) => s < 18 ? Parado() with { Trying = "198.51.100.7:27015" } : Entrou("198.51.100.7:27015"));
        await Caso("o CS2 tentou e não entrou, sem dizer porquê: não fica à espera para sempre", JoinEnd.NotThere, (_, _) => Parado() with { Trying = Outro }, maxSeg: 30);
        await Caso("o CS2 já entrou e a app ainda não leu a consola: lê-a antes de dizer que não mudou", JoinEnd.Arrived, (_, lida) => lida ? Entrou() : Parado(), maxSeg: 15);
        await Caso("o servidor de onde sai mudou de mapa (o CS2 liga-se outra vez a ele): não é outro servidor", JoinEnd.Stayed, (_, _) => Entrou(Aqui));
    }

    static async Task ChegadaNoMotor(Action<string, bool, string> check)
    {
        async Task<(AutoRun Run, AutoSetup S)> Corre(JoinEnd fim, bool saiu = false, KickKind? recusa = null, int vezes = 1)
        {
            var t = new DateTime(2026, 12, 18, 22, 33, 0);
            var w = new Mundo(_ => MainWindow.JoinStep(fim, "Retakes #2", "Joined Retakes #2", saiu, recusa));
            var m = new AutoEngine(w, () => t);
            var s = Staff(); s.Steps.RemoveAt(1);
            AutoRun ultima = null;
            for (var i = 1; i <= vezes; i++) { ultima = (await m.Raise(Leitura(t, i), [s])).Single(); t = t.AddSeconds(70); }
            return (ultima, s);
        }
        var (chegou, _) = await Corre(JoinEnd.Arrived, saiu: true);
        check("Chegada: só com o CS2 no servidor é que a automation fica completa", chegou.End == RunEnd.Done && chegou.Lines[^1].Text == "Joined Retakes #2", chegou.Result);
        var (ficou, parada) = await Corre(JoinEnd.Stayed, vezes: 3);
        check("Chegada: se o CS2 não mudou, falha e diz porquê; três seguidas param-na",
            ficou.End == RunEnd.Failed && parada.Paused && ficou.Lines.Any(l => l.Ok == false && l.Text.Contains("didn't move to Retakes #2")) && !ficou.Plain.Contains("Joined"), ficou.Plain);
        var (seila, _) = await Corre(JoinEnd.Unknown);
        check("Chegada: sem consola diz que mandou o pedido, nunca que entrou nem que falhou",
            seila.End == RunEnd.Sent && seila.Result.StartsWith("Sent the join for Retakes #2") && !seila.Plain.Contains("Completed") && !seila.Plain.Contains("Joined")
            && seila.Lines.All(l => l.Ok != false) && !MainWindow.AutoLastText(seila, seila.At).Contains("done"), seila.Plain + " / " + MainWindow.AutoLastText(seila, seila.At));
        var (cheio, livre) = await Corre(JoinEnd.Refused, recusa: KickKind.Full, vezes: 4);
        check("Chegada: recusada por cheio, pára com o motivo e não conta como falha", cheio.End == RunEnd.NotRun && cheio.Result.Contains("the server is full") && !livre.Paused, cheio.Result);
        var (menu, tambem) = await Corre(JoinEnd.Menu, saiu: true, vezes: 4);
        check("Chegada: saíste para o menu na espera: pára com o motivo, sem dizer que o CS2 aceitou a entrada e sem contar como falha",
            menu.End == RunEnd.NotRun && menu.Result.Contains("CS2 is in the menu now") && !menu.Plain.Contains("tried to join") && !tambem.Paused, menu.Plain);
        // Correu e parou a meio: "didn't run" era falso. O que nem chegou a começar continua a dizê-lo
        check("Chegada: parada a meio diz \"stopped\" e conta como corrida do dia",
            MainWindow.AutoLastText(cheio, cheio.At) == "Last time: today 22:36, stopped: Didn't join Retakes #2: the server is full" && MainWindow.AutoEnd(menu) == "stopped"
            && MainWindow.AutoRanOn([cheio, menu], cheio.At) == 2, MainWindow.AutoLastText(cheio, cheio.At));
        var parado = new AutoRun { Id = "x", Name = "x", At = cheio.At, End = RunEnd.NotRun, Result = "Skipped: it ran 1 min ago" };
        check("Chegada: a que não chegou a começar continua \"didn't run\" e não conta",
            MainWindow.AutoEnd(parado) == "didn't run" && MainWindow.AutoRanOn([parado], parado.At) == 0, MainWindow.AutoEnd(parado));
        var (semEntrar, _) = await Corre(JoinEnd.NotThere);
        check("Chegada: o CS2 tentou e não entrou: di-lo, e é uma falha", semEntrar.End == RunEnd.Failed && semEntrar.Plain.Contains("CS2 tried to join Retakes #2, but didn't get in"), semEntrar.Plain);
        check("Chegada: só conta como mudança quando o CS2 saiu de onde estava, ou pode ter saído",
            new[] { JoinEnd.Arrived, JoinEnd.Unknown, JoinEnd.NotThere, JoinEnd.Refused, JoinEnd.Elsewhere }.All(e => JoinArrival.Moved(e, false))
            && !JoinArrival.Moved(JoinEnd.Stayed, false)
            && !JoinArrival.Moved(JoinEnd.Cancelled, false) && JoinArrival.Moved(JoinEnd.Cancelled, true), "");
    }

    /// <summary>O que a janela tira da consola do CS2 (as linhas a sério) para saber da entrada que mandou.</summary>
    static void ConsolaDaEntrada(Action<string, bool, string> check)
    {
        object M(MainWindow w, string nome, params object[] a) => typeof(MainWindow).GetMethod(nome, Inst)!.Invoke(w, a);
        MainWindow Janela()
        {
            var w = JanelaDaVigia();
            F("_cs2StartedAt").SetValue(w, DateTime.Now.AddMinutes(-20));
            F("_cs2MenuSeen").SetValue(w, true);
            F("_consoleServer").SetValue(w, Aqui);
            F("_joinedAt").SetValue(w, DateTime.Now.AddMinutes(-5));
            F("_consoleReadAt").SetValue(w, DateTime.Now.AddSeconds(-6));
            Escreve(w, DateTime.Now.AddMinutes(-5), Ligado(Aqui));
            return w;
        }
        void Manda(MainWindow w) => ComCs2(() => M(w, "NoteJoinSent", new ServerItem { Ip = "192.0.2.11", Port = 27015 }));
        JoinLook Ve(MainWindow w, bool lida = false)
        {
            JoinLook l = default;
            ComCs2(() => l = (JoinLook)M(w, "LookAtJoin", F("_sentJoin").GetValue(w)!, new AutoSetup { On = true }, lida)!);
            return l;
        }
        string Sitio(MainWindow w)
        {
            string s = null;
            ComCs2(() => s = (string)typeof(MainWindow).GetMethod("Cs2PlaceNow", Inst)!.Invoke(w, null));
            return s;
        }
        // o fim de uma ligação como a app o lê, com o CS2 em `onde` (null: no menu)
        Disconnect Le(string linha, DateTime quando, string onde = null)
        {
            var k = new DisconnectTracker();
            if (onde != null) k.Feed(quando.AddMinutes(-5).ToString("MM/dd HH:mm:ss ", System.Globalization.CultureInfo.InvariantCulture) + Ligado(onde), DateTime.Now);
            k.Feed(quando.ToString("MM/dd HH:mm:ss ", System.Globalization.CultureInfo.InvariantCulture) + linha, DateTime.Now);
            return k.Take(DateTime.Now);
        }
        void Acaba(MainWindow w, Disconnect d) => M(w, "NoteJoinRefused", d.Kind, d.Line, d.Server);
        const string cheio = "[Client] Disconnected from server: NETWORK_DISCONNECT_REJECT_SERVERFULL";

        var j = Janela();
        Manda(j);
        var antes = Ve(j);
        F("_consoleServer").SetValue(j, Outro);
        F("_joinedAt").SetValue(j, DateTime.Now.AddSeconds(1));
        var depois = Ve(j);
        check("Consola da entrada: antes de a consola dizer o servidor novo não entrou; depois sim",
            antes is { Place: Aqui, Joined: false, Console: true } && depois is { Place: Outro, Joined: true }, $"{antes} {depois}");

        // O caso que tirava o jogador de onde ele estava: entrou noutro servidor, o CS2 já o escreveu e a app ainda não leu
        j = Janela();
        Manda(j);
        Escreve(j, DateTime.Now, Ligado("198.51.100.7:27015"));
        var (semLer, lido) = (Ve(j), Ve(j, lida: true));
        check("Consola da entrada: no fim da espera a app lê a consola nesse momento, também o que ainda não tinha lido",
            semLer is { Place: Aqui, Joined: false } && lido is { Place: "198.51.100.7:27015", Joined: true }, $"{semLer} {lido}");
        Escreve(j, DateTime.Now, "[Client] CL:  Connected to '=[A:1:4005189648:51168]'");
        check("Consola da entrada: também uma partida da Valve acabada de começar", Ve(j, lida: true) is { Place: JoinLook.Valve, Joined: true } && Sitio(j) == JoinLook.Valve, Sitio(j));
        Escreve(j, DateTime.Now, Ligado("loopback:1"));
        check("Consola da entrada: e a volta ao menu", Ve(j, lida: true) is { Place: null, Joined: false } && Sitio(j) == null, Sitio(j));
        check("Consola da entrada: sem nada de novo na consola fica o que a app já sabia", Sitio(Janela()) == Aqui, "");

        // As linhas de consolas a sério (só os endereços são de documentação). Um servidor que responde escreve as quatro no mesmo
        // segundo; um que não responde só escreve a primeira, e o CS2 desiste 10 s depois
        const string Terceiro = "198.51.100.7:27015", Valvula = "=[A:1:801634312:53137]";
        static string Abre(string a) => $"[NetSteamConn] Opened Steam Net Connection on socket 'client' to {a}, connection #2413199644 UDP invalid@{a}";
        const string AbreValve = "[NetSteamConn] Opened Steam Net Connection on socket 'client' to " + Valvula + ", connection #626369463 SDR server steamid:90300215026251784 vport 0";
        string Tenta(params string[] linhas)
        {
            var w = Janela();
            Manda(w);
            foreach (var l in linhas) M(w, "NoteJoinLine", "12/18 22:33:38 " + l);
            var pelaApp = Ve(w).Trying;
            w = Janela();
            Manda(w);
            Escreve(w, DateTime.Now, linhas);
            var pelaConsola = Ve(w, lida: true).Trying;
            return pelaApp == pelaConsola ? pelaApp : $"a app diz {pelaApp}, a consola diz {pelaConsola}";
        }
        void Tentativa(string nome, string espera, params string[] linhas) { var t = Tenta(linhas); check("Consola da entrada: " + nome, t == espera, t ?? "nenhuma"); }
        Tentativa("o CS2 a ligar-se ao servidor pedido vê-se antes de o servidor responder", Outro, "[Client] Disconnecting from server: NETWORK_DISCONNECT_LOOPDEACTIVATE",
            $"[NetSteamConn] Closing Steam Net Connection on socket 'client' to {Aqui}, handle #1609655402 (2055 NETWORK_DISCONNECT_LOOPDEACTIVATE)", Abre(Outro), "[Networking] Created poll group for socket 'client'");
        Tentativa("uma tentativa que falhou e voltou ao menu continua a ser uma tentativa", Outro, Abre(Outro),
            $"[NetSteamConn] Closing Steam Net Connection on socket 'client' to {Outro}, handle #2413199644 (1000 CloseSocket)", Ligado("loopback:1"));
        Tentativa("a ligar-se a outro servidor", Terceiro, Abre(Terceiro));
        Tentativa("a ligar-se a uma partida da Valve", JoinLook.Valve, AbreValve);
        Tentativa("um servidor que tentaste por ti e falhou já não conta", null, Abre(Terceiro), Ligado("loopback:1"));
        Tentativa("o servidor de onde sai a mudar de mapa não é uma tentativa", null, Abre(Aqui));
        Tentativa("sair do servidor sem ir para lado nenhum não é uma tentativa", null, "[Client] Disconnecting from server: NETWORK_DISCONNECT_DISCONNECT_BY_USER",
            $"[NetSteamConn] Closing Steam Net Connection on socket 'client' to {Aqui}, handle #3907443100 (1002 NETWORK_DISCONNECT_DISCONNECT_BY_USER)");
        Tentativa("as mesmas palavras no chat não contam", null, "[ALL] Bob: " + Abre(Outro));

        j = Janela();
        Manda(j);
        // o CS2 tentou o servidor pedido: a consola ainda não o ligou a ele, por isso o fim da ligação vem com o de onde saiu
        M(j, "NoteJoinLine", Abre(Outro));
        Acaba(j, Le(cheio, DateTime.Now.AddMinutes(-1), Aqui));
        var velha = Ve(j).Refused;
        Acaba(j, Le(cheio, DateTime.Now, Aqui));
        check("Consola da entrada: o servidor cheio é uma recusa; um kick de antes do pedido, lido depois, não", !velha && Ve(j).Refused, "");

        // O CS2 ignorou a entrada, e o staff do servidor onde ainda está expulsa-te durante a espera: não foi o outro que recusou
        const string expulso = "[Client] Disconnected from server: NETWORK_DISCONNECT_KICKED";
        j = Janela();
        Manda(j);
        Acaba(j, Le(expulso, DateTime.Now, Aqui));
        check("Consola da entrada: um kick do servidor de onde sai não é uma recusa do servidor pedido", !Ve(j).Refused, "");
        j = Janela();
        F("_consoleServer").SetValue(j, null);
        F("_joinedAt").SetValue(j, default(DateTime));
        Escreve(j, DateTime.Now.AddSeconds(-1), Ligado("loopback:1"));
        Manda(j);
        Acaba(j, Le(cheio, DateTime.Now));
        check("Consola da entrada: do menu, a recusa só pode ser do servidor pedido", Ve(j).Refused, "");

        j = Janela();
        F("_lastKickAt").SetValue(j, DateTime.Now);
        Manda(j);
        check("Consola da entrada: depois de um kick o CS2 já não está no servidor, mesmo antes de a consola mostrar o menu", Ve(j).Place == null, Ve(j).ToString());

        // Antes de mandar a entrada (depois de perguntar aos servidores e de esperar pela Steam), a app vê onde o CS2 está nesse momento
        AutoDone Tira(string esperado, params string[] consola)
        {
            var w = Janela();
            F("_autoJoinFlow").SetValue(w, new AsyncLocal<bool> { Value = true });
            F("_autoJoinFrom").SetValue(w, esperado);
            Escreve(w, DateTime.Now, consola);
            var pulls = false;
            ComCs2(() => pulls = (bool)M(w, "AutoJoinPullsOut", new ServerItem { Ip = "192.0.2.11", Port = 27015 })!);
            return pulls ? MainWindow.JoinStep(JoinEnd.Elsewhere, "Retakes #2", "Joined Retakes #2", false) : null;
        }
        check("Antes da entrada: foste para outro servidor desde que o staff entrou: a automation não te tira de lá e diz porquê",
            Tira(Aqui, Ligado(Terceiro)) is { Ok: false, Stop: true } foi && foi.Text.Contains("CS2 is on another server now"), "");
        check("Antes da entrada: nem de uma partida da Valve", Tira(Aqui, "[Client] CL:  Connected to '" + Valvula + "'") != null, "");
        check("Antes da entrada: no servidor do staff, no menu, ou já no servidor para onde ia, segue",
            Tira(Aqui) == null && Tira(Aqui, Ligado("loopback:1")) == null && Tira(Aqui, Ligado(Outro)) == null, "");
        // Um acontecimento que não diz o servidor (o CS2 abriu), e uma partida da Valve que a app ainda não leu: o motor não a vê, e o
        // sítio "esperado" já seria a própria partida
        var abriu = new AutoEvent(AutoTrigger.Cs2Opened, DateTime.Now);
        MainWindow EmPartida() { var w = Janela(); F("_consoleServer").SetValue(w, null); Escreve(w, DateTime.Now, "[Client] CL:  Connected to '" + Valvula + "'"); return w; }
        var partida = EmPartida();
        F("_autoJoinFlow").SetValue(partida, new AsyncLocal<bool> { Value = true });
        var sai = false;
        ComCs2(() =>
        {
            F("_autoJoinFrom").SetValue(partida, M(partida, "YourPlace", abriu));
            sai = !(bool)M(partida, "AutoJoinPullsOut", new ServerItem { Ip = "192.0.2.11", Port = 27015 })!;
        });
        check("Antes da entrada: uma partida da Valve acabada de começar nunca se corta, também num acontecimento sem servidor", !sai, "a entrada saía");
        // sem a verificação, o passo segue para fechar o CS2, que esta janela não tem: lança em vez de o fechar
        AutoDone fechou = null;
        try { ComCs2(() => fechou = ((Task<AutoDone>)M(EmPartida(), "ServerRun", new AutoStep(AutoCatalog.CloseCs2, AutoLevel.MovesServer), new AutoSetup { On = true }, abriu)!).GetAwaiter().GetResult()); }
        catch (NullReferenceException) { }
        check("Antes de fechar o CS2: nem com o passo que o fecha", fechou is { Ok: false, Stop: true } && fechou.Text.Contains("CS2 is on another server now"), fechou?.Text ?? "ia fechar o CS2");
        check("Antes da entrada: um Join à mão não passa por aqui", !((bool)M(Janela(), "AutoJoinPullsOut", new ServerItem { Ip = "192.0.2.11", Port = 27015 })!), "");
        AutoEvent Ev(AutoTrigger t) => new(t, DateTime.Now) { Server = Terceiro };
        check("Antes da entrada: o servidor do evento só é o teu quando o evento é do servidor onde estás",
            new[] { AutoTrigger.PlayerJoined, AutoTrigger.FewPlayers, AutoTrigger.ServerLag, AutoTrigger.Kicked, AutoTrigger.Cs2Closed, AutoTrigger.MapLoaded, AutoTrigger.ConnectionLost }.All(t => AutoCatalog.YourServer(Ev(t)) == Terceiro)
            && new[] { AutoTrigger.SlotOpened, AutoTrigger.FollowedSeen }.All(t => AutoCatalog.YourServer(Ev(t)) == null), "");

        // A ligação à janela lê-se na fonte (o Join precisa da janela desenhada, da Steam e do CS2): a automation segue o pedido depois
        // de o mandar, e o Join à mão usa o mesmo Connect sem esperar
        string Src(string f) => System.IO.File.ReadAllText(System.IO.Path.Combine(SecurityTests.Repo(), "src", "Views", f)).Replace("\r\n", "\n");
        var auto = Src("MainWindow.AutomationServer.cs");
        var srv = Src("MainWindow.Servers.cs");
        int liga = auto.IndexOf("if (!await Connect(to, fromSlotWait)) return false;", StringComparison.Ordinal), segue = auto.IndexOf("end = await FollowJoin(sent, s);", StringComparison.Ordinal);
        check("Consola da entrada: a automation segue a entrada depois de a mandar; o Join à mão não espera",
            liga > 0 && segue > liga && !srv.Contains("FollowJoin") && System.Text.RegularExpressions.Regex.Matches(srv, @"NoteJoinSent\(s\);\n\s+Steam\.OpenUrl\(ConnectUrl\(s\.Key, full\)\);").Count == 2, "");
        check("Antes da entrada: os dois sítios que mandam uma entrada, e o passo que fecha o CS2, veem primeiro onde ele está",
            System.Text.RegularExpressions.Regex.Matches(srv, @"if \(AutoJoinPullsOut\(s\)\) return false;\n\s+NoteJoinSent\(s\);").Count == 2
            && auto.IndexOf("if (JoinArrival.PullsOut(null, YourPlace(e), Cs2PlaceNow()))", StringComparison.Ordinal) is var fecha && fecha > 0 && fecha < auto.IndexOf("await _cs2.Close(\"an automation\")", StringComparison.Ordinal), "");
        check("Consola da entrada: seguir uma entrada nunca manda outra", !Src("MainWindow.JoinArrival.cs").Contains("OpenUrl"), "");
    }

    internal static string Ligado(string a) => $"[Client] CL:  Connected to '{a}'";

    static readonly string Pastas = Path.Combine(Path.GetTempPath(), "chegada-" + Guid.NewGuid().ToString("N"));

    /// <summary>No fim de cada classe: as console.log de mentira saem.</summary>
    internal static void Limpa() { try { Directory.Delete(Pastas, true); } catch { } }

    /// <summary>Uma linha na console.log do CS2 desta janela (uma pasta temporária, nunca a do CS2 deste PC).</summary>
    internal static void Escreve(MainWindow w, DateTime quando, params string[] linhas)
    {
        var s = (Settings)F("_s").GetValue(w)!;
        s.Cs2Path ??= Path.Combine(Pastas, Guid.NewGuid().ToString("N"), "game", "bin", "win64", "cs2.exe");
        var log = Cs2Console.LogPath(s.Cs2Path);
        Directory.CreateDirectory(Path.GetDirectoryName(log)!);
        File.AppendAllLines(log, linhas.Select(l => quando.ToString("MM/dd HH:mm:ss ", System.Globalization.CultureInfo.InvariantCulture) + l));
    }

    /// <summary>Corre com o CS2 aberto (ou fechado), sem olhar para os processos deste PC: uma lista partilhada que só tem o cs2.</summary>
    internal static void ComCs2(Action run, bool aberto = true)
    {
        var t = typeof(SessionProcesses);
        using (SessionProcesses.Reuse())
        {
            t.GetField("_seen", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, new List<(string, int)> { (aberto ? "cs2" : "nada", SessionProcesses.Current) });
            t.GetField("_seenAt", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, Environment.TickCount64);
            run();
        }
    }

    // ------------------------------------------------------------ O limite de mudanças e o porquê de uma automation parada

    /// <summary>A app como o motor a vê: a resposta de cada passo escolhe-se, e cada passo corrido fica em Feitos.</summary>
    sealed class Mundo(Func<AutoStep, AutoDone> faz) : IAutoWorld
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
            var d = faz(step);
            Feitos.Add(d.Text);
            return Task.FromResult(d);
        }
    }

    /// <summary>"Staff entra": o próximo servidor com 6 jogadores no mínimo; se nenhum serve, o próximo com quantos tiver.</summary>
    static AutoSetup Staff() => new()
    {
        Id = "staff1", On = true, Agreed = true, Trigger = AutoTrigger.PlayerJoined, Labels = ["Staff"], PerHour = 20,
        Steps = [new() { Action = AutoCatalog.NextServer, Chain = [Outro], MinPlayers = 6 }, new() { Action = AutoCatalog.NextServer, Chain = [Outro] }],
    };

    static AutoEvent Leitura(DateTime at, int servidor) =>
        new(AutoTrigger.PlayerJoined, at) { Server = $"192.0.2.10:{27000 + servidor}", Present = [new SeenPlayer("Bob", "Staff")], Players = 8 };

    static async Task LimiteDeMudancas(Action<string, bool, string> check)
    {
        var t = new DateTime(2026, 12, 14, 20, 4, 0);
        var w = new Mundo(x => x.MinPlayers == 6 ? new AutoDone(true, "nenhum") { Else = true } : new AutoDone(true, "mudou") { Finish = true });
        var m = new AutoEngine(w, () => t);
        var s = Staff();
        var runs = new List<AutoRun>();
        for (var i = 1; i <= 5; i++) { runs.AddRange(await m.Raise(Leitura(t, i), [s])); t = t.AddSeconds(70); }
        var mudou = w.Feitos.Count(x => x == "mudou");
        check("Limite: um passo que não encontra servidor não gasta uma das 4 mudanças em 10 min (as 4 fazem-se, a 5.ª não)",
            mudou == AutoEngine.ServerBudget && runs.Take(4).All(r => r.End == RunEnd.Done) && runs[^1].Result.Contains("moved you 4 times"),
            $"{mudou} mudanças; " + string.Join(" | ", runs.Select(r => r.Result)));

        // uma entrada que falhou, ou o servidor onde já se está, também não é uma mudança; uma que não se sabe conta
        foreach (var (nome, feito, conta) in new[]
        {
            ("que falhou", new AutoDone(false, "x"), false), ("para onde já estavas", new AutoDone(true, "x") { Finish = true, Moved = false }, false),
            ("que parou depois de o CS2 sair", new AutoDone(false, "x") { Stop = true, Moved = true }, true),
        })
        {
            t = new DateTime(2026, 12, 14, 21, 0, 0);
            var w2 = new Mundo(_ => feito);
            var m2 = new AutoEngine(w2, () => t);
            // duas automations, para as falhas seguidas de uma não a pararem antes do limite
            var a = Staff(); a.Steps.RemoveAt(1);
            var b = Staff(); b.Steps.RemoveAt(1); b.Id = "staff2";
            for (var i = 1; i <= 5; i++) { await m2.Raise(Leitura(t, i), [i % 2 == 0 ? a : b]); t = t.AddSeconds(70); }
            check($"Limite: uma mudança {nome} {(conta ? "conta" : "não conta")}", w2.Feitos.Count == (conta ? AutoEngine.ServerBudget : 5), w2.Feitos.Count.ToString());
        }
    }

    static async Task RazoesDaEspera(Action<string, bool, string> check)
    {
        // quatro mudanças seguidas; no servidor a que chega está outro staff, lido de 5 em 5 s durante 6 min
        var t = new DateTime(2026, 12, 14, 20, 4, 0);
        var w = new Mundo(_ => new AutoDone(true, "mudou") { Finish = true });
        var m = new AutoEngine(w, () => t);
        var s = Staff();
        for (var i = 1; i <= 4; i++) { await m.Raise(Leitura(t, i), [s]); t = t.AddSeconds(61); }
        t = t.AddSeconds(-21);   // 40 s depois da última
        var ditas = new List<string>();
        for (var i = 0; i < 72; i++) { ditas.AddRange((await m.Raise(Leitura(t, 5), [s])).Select(r => r.Result)); t = t.AddSeconds(5); }
        check("Espera: a 2.ª razão (já te mudou 4 vezes) também se diz, e cada uma só uma vez",
            ditas.Count == 2 && ditas[0].Contains("between runs") && ditas[1].Contains("moved you 4 times"), string.Join(" | ", ditas));
        // passados os 10 min da primeira mudança, corre
        for (var i = 0; i < 60 && w.Feitos.Count == 4; i++) { await m.Raise(Leitura(t, 5), [s]); t = t.AddSeconds(5); }
        check("Espera: com o staff ainda lá, corre assim que o limite deixa", w.Feitos.Count == 5, w.Feitos.Count.ToString());
    }

    // ------------------------------------------------------------ O CS2 no menu não é um CS2 sem consola

    /// <summary>A janela sem o construtor, com o que a vigia do servidor lê; uma automation de servidor ligada.</summary>
    internal static MainWindow JanelaDaVigia()
    {
        var w = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        F("_s").SetValue(w, new Settings
        {
            Automations = [new AutoSetup { Id = "s1", On = true, Trigger = AutoTrigger.PlayerJoined, Steps = [new() { Action = AutoCatalog.Notify }] }],
        });
        foreach (var name in new[] { "_watchSaid", "_kicks", "_askBackoff", "_servers", "_autoJoinFlow", "_toasts" })
            F(name).SetValue(w, Activator.CreateInstance(F(name).FieldType));
        return w;
    }

    /// <summary>Uma volta da vigia com o CS2 aberto (uma lista de processos partilhada que só tem o cs2).</summary>
    static void Vigia(MainWindow w)
    {
        F("_autoWatchLookedAt").SetValue(w, default(DateTime));
        ComCs2(() => ((Task)typeof(MainWindow).GetMethod("AutoWatchServer", Inst)!.Invoke(w, null)!).GetAwaiter().GetResult());
    }

    static List<string> Ditas(Action run)
    {
        var ditas = new List<string>();
        void On(LogEntry e) { lock (ditas) if (e.Text.Contains("console", StringComparison.OrdinalIgnoreCase)) ditas.Add(e.Text); }
        Log.Added += On;
        try { run(); }
        finally { Log.Added -= On; }
        lock (ditas) return ditas.ToList();
    }

    static void ConsolaEMenu(Action<string, bool, string> check)
    {
        // o CS2 aberto há 20 min, com a consola lida (ligou-se ao menu ou a um servidor): sem servidor, está no menu
        var w = JanelaDaVigia();
        F("_cs2StartedAt").SetValue(w, DateTime.Now.AddMinutes(-20));
        F("_cs2Flags").SetValue(w, true);
        F("_cs2MenuSeen").SetValue(w, true);
        var menu = Ditas(() => { Vigia(w); Vigia(w); });
        check("Consola: com a consola a funcionar e o CS2 no menu, a vigia não diz nada", menu.Count == 0, string.Join(" | ", menu));

        // a carregar: abriu há 20 s e a consola ainda não disse nada
        w = JanelaDaVigia();
        F("_cs2StartedAt").SetValue(w, DateTime.Now.AddSeconds(-20));
        F("_cs2Flags").SetValue(w, true);
        var carrega = Ditas(() => Vigia(w));
        check("Consola: com o CS2 ainda a carregar, a vigia não diz nada", carrega.Count == 0, string.Join(" | ", carrega));

        // sem -condebug, com a automation ligada só depois do aviso: a vigia diz o motivo, uma vez
        w = JanelaDaVigia();
        F("_cs2StartedAt").SetValue(w, DateTime.Now.AddMinutes(-20));
        F("_cs2Flags").SetValue(w, false);
        var sem = Ditas(() => { Vigia(w); Vigia(w); });
        check("Consola: um CS2 sem -condebug continua a ser dito, uma vez", sem.Count == 1 && sem[0].Contains("-condebug"), string.Join(" | ", sem));

        // sem -condebug e com a automation já ligada: o aviso do CS2 sem consola já diz que as automations param, e a vigia não repete
        w = JanelaDaVigia();
        F("_cs2StartedAt").SetValue(w, DateTime.Now.AddMinutes(-20));
        F("_cs2Flags").SetValue(w, false);
        var um = Ditas(() =>
        {
            // o aviso no ecrã precisa da janela desenhada; a linha do Log sai antes dele
            try { typeof(MainWindow).GetMethod("OnCs2WithoutConsole", Inst)!.Invoke(w, null); } catch (TargetInvocationException) { }
            Vigia(w);
        });
        check("Consola: um CS2 sem consola dá uma linha só, a que diz que as automations de servidor param",
            um.Count == 1 && um[0].Contains(MainWindow.NoConsoleAutosText), string.Join(" | ", um));

        ConsoleState E(bool placed, bool? writes, bool morta, int? seg) => MainWindow.ConsoleStateOf(placed, writes, morta, seg is int x ? TimeSpan.FromSeconds(x) : null);
        check("Consola: cada caso tem o seu estado (sem ela, ficheiro que não cresce, a carregar, a funcionar, calada desde que a app abriu)",
            E(false, false, true, 600) == ConsoleState.Off && E(false, null, true, 600) == ConsoleState.Off && E(false, true, true, 600) == ConsoleState.Unread
            && E(false, true, false, 10) == ConsoleState.Loading && E(false, null, false, null) == ConsoleState.Loading
            && E(true, true, true, 600) == ConsoleState.Placed && E(false, true, false, 600) == ConsoleState.Quiet, "");
        check("Consola: a app aberta a meio de uma partida, sem a consola ter dito o servidor, diz que é na próxima entrada e não pede para reiniciar",
            MainWindow.NoServerWhy(ConsoleState.Quiet).Contains("next join") && !MainWindow.NoServerWhy(ConsoleState.Quiet).Contains("restart"), "");
    }
}
