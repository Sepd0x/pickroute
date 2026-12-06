using System.IO;
using SRT;
using SRT.Core;

// Next account só volta a um servidor onde acabaste de estar: o do CS2 aberto agora, um entrado desde que este CS2 abriu, ou um da
// última hora. Um servidor de há um mês já não é reentrado: a troca faz-se e o CS2 abre no menu. E quando o CS2 não abre por causa
// da proteção desligada, o Log diz porquê.
static class RejoinRecenteTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    public static void Run(Action<string, bool, string> check)
    {
        var now = new DateTime(2026, 12, 6, 15, 23, 38);
        const string last = "203.0.113.7:27019", other = "198.51.100.4:27015";
        var cs2Start = now.AddMinutes(-90);

        check("Rejoin recente: o teto é uma hora", MainWindow.RejoinRecentFor == TimeSpan.FromHours(1), MainWindow.RejoinRecentFor.ToString());
        check("Rejoin recente: um servidor de há um mês não conta", !MainWindow.RejoinRecent(last, now.AddDays(-30), null, null, now), "");
        check("Rejoin recente: de há um mês também não com o CS2 aberto desde há pouco", !MainWindow.RejoinRecent(last, now.AddDays(-30), null, now.AddMinutes(-5), now), "");
        check("Rejoin recente: há 10 min, com o CS2 já fechado, conta", MainWindow.RejoinRecent(last, now.AddMinutes(-10), null, null, now), "");
        check("Rejoin recente: no limite da hora conta, um minuto depois já não",
            MainWindow.RejoinRecent(last, now.AddHours(-1), null, null, now) && !MainWindow.RejoinRecent(last, now.AddMinutes(-61), null, null, now), "");
        check("Rejoin recente: entrado neste CS2 conta, mesmo há mais de uma hora", MainWindow.RejoinRecent(last, now.AddMinutes(-80), null, cs2Start, now), "");
        check("Rejoin recente: entrado antes deste CS2 e há mais de uma hora não conta", !MainWindow.RejoinRecent(last, now.AddMinutes(-100), null, cs2Start, now), "");
        check("Rejoin recente: o CS2 está nesse servidor agora, conta mesmo sem hora", MainWindow.RejoinRecent(last, null, last, cs2Start, now)
            && MainWindow.RejoinRecent(last, now.AddDays(-3), last, cs2Start, now), "");
        check("Rejoin recente: o CS2 está noutro servidor, não puxa para o antigo", !MainWindow.RejoinRecent(last, now.AddMinutes(-5), other, cs2Start, now), "");
        check("Rejoin recente: sem servidor ou sem hora não conta", !MainWindow.RejoinRecent(null, now, null, null, now) && !MainWindow.RejoinRecent(last, null, null, null, now), "");
        check("Rejoin recente: uma hora no futuro (relógio que andou para trás) não conta", !MainWindow.RejoinRecent(last, now.AddHours(2), null, null, now), "");

        var why = MainWindow.OldServerWhy(last, now.AddDays(-30));
        check("Rejoin recente: o aviso diz o servidor e a regra", why.Contains(last) && why.Contains("last hour") && why.StartsWith("No recent server to rejoin"), why);
        check("Rejoin recente: sem hora guardada o aviso não diz 'never'", MainWindow.OldServerWhy(last, null) is var w0 && w0.Contains("an earlier game") && !w0.Contains("never"), MainWindow.OldServerWhy(last, null));
        var nothing = MainWindow.NothingText(ipSkipped: true, serverMissing: true, serverOld: true);
        check("Rejoin recente: nada para fazer diz que não há servidor recente, não que saiu da lista",
            nothing.Contains("no recent server to rejoin") && !nothing.Contains("isn't in your list"), nothing);
        check("Rejoin recente: sem o servidor antigo, o texto de sempre fica igual",
            MainWindow.NothingText(true, true).Contains("isn't in your list"), MainWindow.NothingText(true, true));

        // O fluxo: só o Next account pede um servidor recente; Change IP & rejoin e os rejoins depois de um kick ou ban dizem o servidor
        var kick = Src("Views", "MainWindow.Kick.cs");
        var acc = Src("Views", "MainWindow.Accounts.cs");
        check("Rejoin recente: o Next account pede um servidor recente",
            acc.Contains("RunSwitch(steps, from, ipLeftOut: SwitchChoice.Ip && !steps.Ip ? IpLeftOutWhy : null, recentOnly: true)"), "");
        check("Rejoin recente: o RunSwitch larga o servidor antigo e o Log diz porquê",
            kick.Contains("else if (s != null && recentOnly && !LastServerRecent)") && kick.Contains("Next account only rejoins the server of the CS2 open now or one from the last hour."), "");
        check("Rejoin recente: a regra lê o servidor da consola e o arranque do CS2",
            kick.Contains("RejoinRecent(_s.LastServer, _s.LastServerAt, _consoleServer, _cs2StartedAt, DateTime.Now)"), "");
        check("Rejoin recente: Change IP & rejoin e os rejoins de kick e ban não mudam",
            kick.Contains("RunSwitch(new SwitchSteps(true, false, true, true), from)") && kick.Contains("RunSwitch(new SwitchSteps(true, true, true, true, Ban: true), from)")
            && kick.Contains("RunSwitch(new SwitchSteps(false, false, true, true), \"After the kick\")"), "");
        check("Rejoin recente: a linha do botão e a conta escolhida seguem a mesma regra",
            acc.Contains("var recent = c.Rejoin && LastServerRecent;") && acc.Contains("NextQuick(recent ? _servers.FirstOrDefault(x => x.Key == _s.LastServer) : null)"), "");
        check("Rejoin recente: sem servidor recente, a troca abre o CS2 no menu (cs2: s == null)",
            kick.Contains("SwitchTo(next, cs2: s == null, ask: false, openWith: steps.OpenWith)"), "");

        // Quando o CS2 não abre: o Log diz porquê
        check("CS2 fechado: o Log da troca diz porque não abriu o CS2",
            MainWindow.SwitchedTail(false, "protection is off") == ". CS2 wasn't opened: protection is off."
            && MainWindow.SwitchedTail(true, null) == " (CS2 opening)." && MainWindow.SwitchedTail(false, null) == ".", MainWindow.SwitchedTail(false, "protection is off"));
        check("CS2 fechado: a troca usa essa linha", acc.Contains("Log.Ok($\"Switched to {a.Name}\" + SwitchedTail(cs2, noCs2 == null ? null : Loc.En(noCs2)));"), "");
        check("CS2 fechado: dizer não a ligar a proteção no Join fica no Log",
            MainWindow.ProtectionOffNoJoin(last, false) == $"Not joining {last}: protection is off and wasn't turned on, so CS2 wasn't opened."
            && MainWindow.ProtectionOffNoJoin(last, true) == $"Not joining {last}: protection is off and wasn't turned on.", MainWindow.ProtectionOffNoJoin(last, false));
        check("CS2 fechado: o Connect escreve essa linha antes de desistir",
            Src("Views", "MainWindow.Servers.cs").Contains("Log.Info(ProtectionOffNoJoin(s.Key, Steam.Cs2Running));"), "");
    }
}
