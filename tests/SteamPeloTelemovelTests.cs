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

    /// <summary>Um relatório com a Steam ligada à Valve pela rede de casa e os blocos da Valve no telemóvel (ou não).</summary>
    static GuardReport HomeReport(bool? routesOk) => new()
    {
        Egress = Phone, Candidate = Phone, EffectiveMode = "game",
        Steam = new SteamLink { LocalIps = new() { "192.0.2.10" }, Keys = new() { "203.0.113.50:27017|50123" } },
        SteamOnEgress = false, SteamRoutesOk = routesOk,
    };

    static GuardReport PhoneReport() => new()
    {
        Egress = Phone, Candidate = Phone, EffectiveMode = "game",
        Steam = new SteamLink { LocalIps = new() { Phone.LocalIp! }, Keys = new() { "203.0.113.50:27017|50124" } },
        SteamOnEgress = true, SteamRoutesOk = true,
    };

    /// <summary>O TrackSteam da janela com um relatório: as linhas do Log e se mostrou um toast (sem ecrã, o toast lança).</summary>
    static (List<string> Lines, bool Toast) Track(MainWindow w, GuardReport rep)
    {
        var lines = new List<string>();
        void Line(LogEntry e) { lines.Add(e.Text); }
        Log.Added += Line;
        try { typeof(MainWindow).GetMethod("TrackSteam", Inst)!.Invoke(w, new object[] { rep }); return (lines, false); }
        catch (TargetInvocationException) { return (lines, true); }
        finally { Log.Added -= Line; }
    }

    public static void Run(Action<string, bool, string> check)
    {
        Exception? error = null;
        var t = new Thread(() => { try { Janela(check); } catch (Exception ex) { error = ex.GetBaseException(); } });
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
        // Um jogo aberto neste PC (o CS2 do dono) muda o esperado: com um jogo aberto a app só avisa, como antes
        var gameOpen = Steam.Cs2Running || Guard.OtherGamesOpen().Count > 0;
        var w = Window(new Settings { SteamOnEgress = true });
        var (lines, toast) = Track(w, HomeReport(true));
        var cutLine = lines.Any(l => l.Contains("so it reconnects through the phone", StringComparison.Ordinal));
        if (!gameOpen)
        {
            check("Steam por casa com os blocos da Valve no telemóvel: a app corta as ligações dela para religar pelo telemóvel",
                cutLine && !toast, string.Join(" | ", lines) + (toast ? " | toast" : ""));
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
        else check("Steam por casa com um jogo aberto neste PC: a app só avisa (não corta a Steam a meio de uma partida)",
            toast && !cutLine, string.Join(" | ", lines));

        // Os blocos da Valve ainda não estão no telemóvel: cortar só a fazia religar por casa. Avisa como antes
        var noRoutes = Window(new Settings { SteamOnEgress = true });
        var (nr, nrToast) = Track(noRoutes, HomeReport(false));
        check("Steam por casa sem os blocos da Valve no telemóvel: não corta e avisa como antes",
            nrToast && !nr.Any(l => l.Contains("so it reconnects", StringComparison.Ordinal)), string.Join(" | ", nr));

        // A meio de um Change IP: nem corta nem avisa (a troca corta ela própria quando as rotas voltam)
        var changing = Window(new Settings { SteamOnEgress = true });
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
