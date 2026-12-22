#nullable enable
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using SRT;
using SRT.Core;

// Steam pela rede de casa com "Steam through the phone" ligado, pelos dois caminhos que o deixavam lá:
// (a) o Change IP cortava as ligações da Steam logo que o IP novo chegava, com os blocos da Valve ainda fora do telemóvel (só voltam
//     depois de o IP ser verificado), e a Steam religava por casa num segundo;
// (b) ligar a proteção com a Steam já ligada por casa só avisava, e a Steam ficava por casa a sessão toda.
// A janela usa-se sem o construtor (que arrancaria o adb, a rede e a Firewall deste PC), como nos outros testes da janela. As ligações
// da Steam dos relatórios são de mentira e vazias: nada é cortado neste PC.
static class SteamPeloTelemovelTests
{
    const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");
    static MainWindow Window(Settings s) { var w = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow)); Set(w, "_s", s); return w; }
    static void Set(object o, string name, object? v) => o.GetType().GetField(name, Inst)!.SetValue(o, v);
    static object? Get(object o, string name) => o.GetType().GetField(name, Inst)!.GetValue(o);

    static string Body(string src, string from)
    {
        var at = src.IndexOf(from, StringComparison.Ordinal);
        if (at < 0) return "";
        var end = src.IndexOf("\n    }\n", at, StringComparison.Ordinal);
        return end < 0 ? src[at..] : src[at..end];
    }

    static readonly Adapter Phone = new() { Index = 7, Name = "Ethernet 4", Id = "{phone-steam}", Up = true, IsPhone = true, LocalIp = "192.168.42.47", Gateway = "192.168.42.129" };

    static int _homeIp;

    /// <summary>
    /// Um relatório com a Steam ligada à Valve pela rede de casa e os blocos da Valve no telemóvel (ou não). O IP de casa muda a cada
    /// relatório: o Log conta a mesma linha repetida dentro de um minuto em vez de a escrever, e o teste não a veria.
    /// </summary>
    static GuardReport HomeReport(bool? routesOk) => new()
    {
        Egress = Phone, Candidate = Phone, EffectiveMode = "game",
        Steam = new SteamLink { LocalIps = new() { $"192.0.2.{10 + Interlocked.Increment(ref _homeIp) % 200}" }, Keys = new() { "203.0.113.50:27017|50123" } },
        SteamOnEgress = false, SteamRoutesOk = routesOk,
    };

    static GuardReport PhoneReport() => new()
    {
        Egress = Phone, Candidate = Phone, EffectiveMode = "game",
        Steam = new SteamLink { LocalIps = new() { Phone.LocalIp! }, Keys = new() { "203.0.113.50:27017|50124" } },
        SteamOnEgress = true, SteamRoutesOk = true,
    };

    /// <summary>
    /// O TrackSteam da janela com um relatório: as linhas do Log e se mostrou um toast (sem ecrã, o toast lança). Só conta como toast
    /// o que lançou de dentro do PushToast; outro erro sobe e o cenário falha.
    /// </summary>
    static (List<string> Lines, bool Toast) Track(MainWindow w, GuardReport rep)
    {
        var lines = new List<string>();
        void Line(LogEntry e) { lines.Add(e.Text); }
        Log.Added += Line;
        try { typeof(MainWindow).GetMethod("TrackSteam", Inst)!.Invoke(w, new object[] { rep }); return (lines, false); }
        catch (TargetInvocationException ex) when (ex.InnerException?.StackTrace?.Contains("PushToast", StringComparison.Ordinal) == true) { return (lines, true); }
        finally { Log.Added -= Line; }
    }

    /// <summary>O que a Steam está a fazer neste teste, em vez do que corre neste PC (um CS2 aberto, a Steam a abrir).</summary>
    static MainWindow Use(MainWindow w, bool game = false, bool login = false, DateTime? started = null)
    {
        Set(w, "_steamUseNow", (Func<MainWindow.SteamUse>)(() => new MainWindow.SteamUse(game, login, started)));
        return w;
    }

    static bool CutIn(List<string> lines) => lines.Any(l => l.Contains("so it reconnects through the phone", StringComparison.Ordinal));
    static bool WarnIn(List<string> lines) => lines.Any(l => l.Contains("Restart Steam before playing", StringComparison.Ordinal));

    // ---------------- O limite de 3 cortes seguidos: depois de um corte a Steam fica uns segundos sem ligação ("off") e volta por casa
    static void Serie(Action<string, bool, string> check)
    {
        var w = Use(Window(new Settings { SteamOnEgress = true }));
        var off = new GuardReport { Egress = Phone, Candidate = Phone, EffectiveMode = "game", Steam = new SteamLink(), SteamRoutesOk = true };
        var cuts = 0;
        var warned = 0;
        for (var i = 0; i < 6; i++)
        {
            Set(w, "_steamCutAt", DateTime.Now.AddMinutes(-5));   // um minuto passou desde o último corte
            var (home, _) = Track(w, HomeReport(true));
            if (CutIn(home)) cuts++;
            if (WarnIn(home)) warned++;
            Track(w, off);   // a religar: sem ligação nenhuma à Valve por um momento
        }
        check("Steam que volta sempre por casa, com relatórios sem ligação pelo meio: corta no máximo 3 vezes", cuts == MainWindow.SteamCutsInRow, $"{cuts} cortes");
        check("Steam que volta sempre por casa: depois dos 3 cortes avisa para reiniciar a Steam, uma vez", warned == 1, $"{warned} avisos");
        Track(w, PhoneReport());
        check("Steam pelo telemóvel: a contagem volta a zero", (int)Get(w, "_steamCuts")! == 0 && !(bool)Get(w, "_steamHomeSaid")!, "");
    }

    /// <summary>Uma série falhada até ao aviso, com a Steam aberta a <paramref name="started"/>.</summary>
    static MainWindow SerieFalhada(DateTime started)
    {
        var w = Use(Window(new Settings { SteamOnEgress = true }), started: started);
        var off = new GuardReport { Egress = Phone, Candidate = Phone, EffectiveMode = "game", Steam = new SteamLink(), SteamRoutesOk = true };
        for (var i = 0; i <= MainWindow.SteamCutsInRow; i++)
        {
            Set(w, "_steamCutAt", DateTime.Now.AddMinutes(-5));
            Track(w, HomeReport(true));
            Track(w, off);
        }
        return w;
    }

    // ---------------- A Steam reiniciada depois de uma série falhada (o aviso pede isso): a contagem e o aviso voltam a zero
    static void Reiniciada(Action<string, bool, string> check)
    {
        var first = DateTime.Now.AddHours(-1);
        var w = SerieFalhada(first);
        Set(w, "_steamCutAt", DateTime.Now.AddMinutes(-5));
        var (same, sameToast) = Track(w, HomeReport(true));
        check("Steam por casa depois da série falhada, sem reiniciar: nem corta nem repete o aviso", same.Count == 0 && !sameToast, string.Join(" | ", same));

        // Reiniciada como o aviso pede, e de volta por casa: espera o login, depois corta outra vez (uma série nova, com o toast)
        var again = DateTime.Now.AddSeconds(-10);
        Use(w, login: true, started: again);
        var (login, loginToast) = Track(w, HomeReport(true));
        check("Steam reiniciada e por casa, a meio do login: nem corta nem avisa", login.Count == 0 && !loginToast, string.Join(" | ", login));
        Use(w, started: again);
        var (cut, cutToast) = Track(w, HomeReport(true));
        check("Steam reiniciada e por casa, login acabado: corta outra vez para religar pelo telemóvel, com o toast",
            CutIn(cut) && cutToast && (int)Get(w, "_steamCuts")! == 1, string.Join(" | ", cut) + $" cortes {Get(w, "_steamCuts")}");

        // Reiniciada com um jogo aberto: não corta, e o aviso volta a aparecer
        var game = SerieFalhada(first);
        Use(game, game: true, started: DateTime.Now.AddMinutes(-3));
        var (warn, warnToast) = Track(game, HomeReport(true));
        check("Steam reiniciada e por casa com um jogo aberto: o aviso para reiniciar a Steam volta a aparecer", WarnIn(warn) && warnToast && !CutIn(warn), string.Join(" | ", warn));

        // Sem a hora de arranque lida (Windows não a diz): fica como estava
        var unread = SerieFalhada(first);
        Use(unread, game: true);
        var (u, uToast) = Track(unread, HomeReport(true));
        check("Steam por casa sem a hora de arranque lida: não conta como reiniciada", u.Count == 0 && !uToast, string.Join(" | ", u));
    }

    // ---------------- A Steam a ser usada: outro jogo Steam, o Idle da app, Remote Play, o login (o PC a acordar)
    static void EmUso(Action<string, bool, string> check)
    {
        // Um jogo a correr na Steam (RunningAppID, o Idle da app): não corta, avisa como com o CS2 aberto
        var game = Use(Window(new Settings { SteamOnEgress = true }), game: true);
        var (g, gToast) = Track(game, HomeReport(true));
        check("Steam por casa com um jogo Steam a correr (outro jogo, o Idle da app, Remote Play): não corta e avisa como antes",
            !CutIn(g) && WarnIn(g) && gToast, string.Join(" | ", g));

        // A Steam a fazer login (acabou de abrir, ou o PC acordou): nem corta nem avisa; acabado o login, corta
        var login = Use(Window(new Settings { SteamOnEgress = true }), login: true);
        var (l, lToast) = Track(login, HomeReport(true));
        check("Steam por casa a meio do login (Steam a abrir, PC a acordar): não corta nem avisa", l.Count == 0 && !lToast, string.Join(" | ", l));
        Use(login);
        var (after, afterToast) = Track(login, HomeReport(true));
        check("Steam por casa com o login acabado: corta para religar pelo telemóvel e diz-o num toast", CutIn(after) && afterToast && !WarnIn(after), string.Join(" | ", after));

        // O toast só no primeiro corte da série (a Steam cai uns segundos de cada vez)
        Set(login, "_steamCutAt", DateTime.Now.AddMinutes(-5));
        var (second, secondToast) = Track(login, HomeReport(true));
        check("Steam por casa, segundo corte da série: corta sem outro toast (fica no Log)", CutIn(second) && !secondToast, string.Join(" | ", second));

        var now = DateTime.Now;
        check("Regra: qualquer jogo que a Steam diz a correr conta como aberto", MainWindow.SteamGameOpen(false, 0, 570, false), "");
        check("Regra: o Idle ou as conquistas da app a correr contam como jogo aberto", MainWindow.SteamGameOpen(false, 0, 0, true), "");
        check("Regra: CS2 ou um jogo com cadeado contam como antes", MainWindow.SteamGameOpen(true, 0, 0, false) && MainWindow.SteamGameOpen(false, 1, 0, false), "");
        check("Regra: nada a correr não conta", !MainWindow.SteamGameOpen(false, 0, 0, false), "");
        check("Regra: Steam aberta há menos de 2 minutos está a fazer login", MainWindow.SteamLoggingIn(now.AddSeconds(-30), null, now) && !MainWindow.SteamLoggingIn(now.AddMinutes(-3), null, now), "");
        check("Regra: o PC acordou há menos de 2 minutos: a Steam está a fazer login", MainWindow.SteamLoggingIn(now.AddHours(-5), now.AddSeconds(-40), now) && !MainWindow.SteamLoggingIn(now.AddHours(-5), now.AddMinutes(-3), now), "");
        check("Regra: sem Steam nem PC a acordar não há login, e um relógio que andou para trás não prende", !MainWindow.SteamLoggingIn(null, null, now) && !MainWindow.SteamLoggingIn(now.AddMinutes(10), null, now), "");
    }

    public static void Run(Action<string, bool, string> check)
    {
        Exception? error = null;
        var t = new Thread(() => { try { Janela(check); EmUso(check); Serie(check); Reiniciada(check); } catch (Exception ex) { error = ex.GetBaseException(); } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        check("Steam pelo telemóvel: os cenários da janela correram até ao fim", error == null, error?.ToString() ?? "");
        Regras(check);
        TrocaIp(check);
    }

    // ---------------- (b) A proteção ligada com a Steam já ligada por casa
    static void Janela(Action<string, bool, string> check)
    {
        // Sem jogo aberto nem login, seja o que for que corre neste PC (Use); com um jogo aberto a app só avisa, como antes
        var w = Use(Window(new Settings { SteamOnEgress = true }));
        var (lines, toast) = Track(w, HomeReport(true));
        var cutLine = CutIn(lines);
        {
            // O toast do corte é novo (a Steam cai uns segundos e só o Log dizia porquê)
            check("Steam por casa com os blocos da Valve no telemóvel: a app corta as ligações dela para religar pelo telemóvel, com um toast",
                cutLine && toast, string.Join(" | ", lines) + (toast ? " | toast" : ""));
            check("Steam por casa: não diz 'restart Steam' quando é a app que a manda para o telemóvel",
                !lines.Any(l => l.Contains("Restart Steam before playing", StringComparison.Ordinal)), string.Join(" | ", lines));

            // Ainda por casa no relatório seguinte (a Steam a religar): não corta outra vez antes de um minuto, nem avisa
            var (again, againToast) = Track(w, HomeReport(true));
            check("Steam por casa no relatório seguinte: espera um minuto antes de cortar outra vez e não avisa entretanto",
                again.Count == 0 && !againToast, string.Join(" | ", again));

            // Três cortes seguidos sem sair de casa: a app deixa de cortar e avisa como antes, uma vez
            Set(w, "_steamCuts", MainWindow.SteamCutsInRow);
            Set(w, "_steamCutAt", DateTime.Now.AddMinutes(-5));
            var (gaveUp, gaveUpToast) = Track(w, HomeReport(true));
            check("Steam por casa depois de três cortes: não corta mais e avisa para reiniciar a Steam",
                gaveUpToast && gaveUp.Any(l => l.Contains("Restart Steam before playing", StringComparison.Ordinal)) && !gaveUp.Any(l => l.Contains("so it reconnects", StringComparison.Ordinal)),
                string.Join(" | ", gaveUp));
            var (twice, twiceToast) = Track(w, HomeReport(true));
            check("Steam por casa depois de três cortes: o aviso não se repete a cada relatório", twice.Count == 0 && !twiceToast, string.Join(" | ", twice));

            // A Steam pelo telemóvel outra vez: a contagem volta a zero
            Track(w, PhoneReport());
            check("Steam pelo telemóvel outra vez: a contagem dos cortes volta a zero", (int)Get(w, "_steamCuts")! == 0, "");
        }
        var open = Use(Window(new Settings { SteamOnEgress = true }), game: true);
        var (op, opToast) = Track(open, HomeReport(true));
        check("Steam por casa com um jogo aberto: a app só avisa (não corta a Steam a meio de uma partida)",
            opToast && !CutIn(op) && WarnIn(op), string.Join(" | ", op));

        // Os blocos da Valve ainda não estão no telemóvel: cortar só a fazia religar por casa. Avisa como antes
        var noRoutes = Use(Window(new Settings { SteamOnEgress = true }));
        var (nr, nrToast) = Track(noRoutes, HomeReport(false));
        check("Steam por casa sem os blocos da Valve no telemóvel: não corta e avisa como antes",
            nrToast && !nr.Any(l => l.Contains("so it reconnects", StringComparison.Ordinal)), string.Join(" | ", nr));

        // A meio de um Change IP: nem corta nem avisa (a troca corta ela própria quando as rotas voltam)
        var changing = Use(Window(new Settings { SteamOnEgress = true }));
        Set(changing, "_ipChangeQuiet", true);
        var (ch, chToast) = Track(changing, HomeReport(true));
        check("Steam por casa a meio de um Change IP: não corta nem avisa", ch.Count == 0 && !chToast, string.Join(" | ", ch));

        // "Steam through the phone" desligado: a Steam pela rede de casa é o que se escolheu
        var off = Window(new Settings { SteamOnEgress = false });
        var (o, oToast) = Track(off, HomeReport(null));
        check("Steam through the phone desligado: não corta nem mostra toast (só a linha do Log, como antes)",
            !oToast && !o.Any(l => l.Contains("so it reconnects", StringComparison.Ordinal)), string.Join(" | ", o));
    }

    static void Regras(Action<string, bool, string> check)
    {
        var now = DateTime.Now;
        check("Regra: Steam por casa, blocos no telemóvel, sem jogo nem comando: corta",
            MainWindow.SteamBackToPhone(true, "home", true, false, false, 0, null, now), "");
        check("Regra: com um jogo aberto (CS2, Dota 2, Deadlock) não corta",
            !MainWindow.SteamBackToPhone(true, "home", true, false, true, 0, null, now), "");
        check("Regra: com o Change IP ou outro comando a correr não corta",
            !MainWindow.SteamBackToPhone(true, "home", true, true, false, 0, null, now), "");
        check("Regra: sem os blocos da Valve confirmados no telemóvel não corta",
            !MainWindow.SteamBackToPhone(true, "home", false, false, false, 0, null, now) && !MainWindow.SteamBackToPhone(true, "home", null, false, false, 0, null, now), "");
        check("Regra: com Steam through the phone desligado não corta",
            !MainWindow.SteamBackToPhone(false, "home", true, false, false, 0, null, now), "");
        check("Regra: Steam já pelo telemóvel, fechada ou por ler: não corta",
            !MainWindow.SteamBackToPhone(true, "egress", true, false, false, 0, null, now) && !MainWindow.SteamBackToPhone(true, "off", true, false, false, 0, null, now)
            && !MainWindow.SteamBackToPhone(true, "?", true, false, false, 0, null, now), "");
        check("Regra: um minuto entre cortes",
            !MainWindow.SteamBackToPhone(true, "home", true, false, false, 1, now.AddSeconds(-30), now) && MainWindow.SteamBackToPhone(true, "home", true, false, false, 1, now.AddSeconds(-61), now), "");
        check("Regra: o relógio que andou para trás não prende o corte", MainWindow.SteamBackToPhone(true, "home", true, false, false, 1, now.AddMinutes(10), now), "");
        check("Regra: três cortes seguidos e pára",
            MainWindow.SteamBackToPhone(true, "home", true, false, false, MainWindow.SteamCutsInRow - 1, null, now) && !MainWindow.SteamBackToPhone(true, "home", true, false, false, MainWindow.SteamCutsInRow, null, now), "");
    }

    // ---------------- (a) O Change IP corta as ligações da Steam só com os blocos da Valve de volta ao telemóvel
    static void TrocaIp(Action<string, bool, string> check)
    {
        check("Change IP: com Steam through the phone e os blocos da Valve de volta ao telemóvel, corta as ligações da Steam",
            MainWindow.CutSteamAfterChange(true, true, true), "");
        check("Change IP: com os blocos da Valve ainda fora do telemóvel (IP por verificar) não corta (religava por casa)",
            !MainWindow.CutSteamAfterChange(true, true, null) && !MainWindow.CutSteamAfterChange(true, true, false), "");
        check("Change IP: com Steam through the phone desligado corta como antes (Whole PC leva a Steam pelo telemóvel)",
            MainWindow.CutSteamAfterChange(true, false, null), "");
        check("Change IP: sem IP de volta não corta", !MainWindow.CutSteamAfterChange(false, true, true) && !MainWindow.CutSteamAfterChange(false, false, null), "");

        var change = Body(Src("Views", "MainWindow.Phone.cs"), "async Task<bool> ChangeIp(bool confirm)");
        var cut = change.IndexOf("if (CutSteamAfterChange(steamCut, _s.SteamOnEgress, _last?.SteamRoutesOk))", StringComparison.Ordinal);
        var lastSync = change.IndexOf("await SyncNow();   // waits for the sync that trust started", StringComparison.Ordinal);
        check("Change IP: o corte da Steam vem depois da verificação do IP novo e da sync que põe os blocos da Valve no telemóvel",
            cut > 0 && lastSync > 0 && cut > lastSync && cut > change.IndexOf("await RefreshPublicIps();", lastSync - 200, StringComparison.Ordinal)
            && change.IndexOf("ResetSteamAfterIpChange();", StringComparison.Ordinal) > lastSync, "");
        check("Change IP: já não corta a Steam no momento em que o IP chega", !change.Contains("if (got != null) ResetSteamAfterIpChange();"), "");
    }
}
