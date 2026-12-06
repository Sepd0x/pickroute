using System.IO;
using SRT;
using SRT.Core;

// Plano de dados, teste de rede, partilha e diagnóstico: o que a app diz bate com o que mediu e com o que fez.
static class PlanoDadosRedeTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    public static void Run(Action<string, bool, string> check)
    {
        static DateTime d(int y, int m, int day) => new(y, m, day, 12, 0, 0);
        var xaml = Src("MainWindow.xaml");

        // ---------------- Dia de renovação: a dica diz o que o código faz
        var later = MainWindow.DataRenewMoved("2026-12", 2_000_000_000, null, null, 1, 15, d(2026, 12, 20));
        var earlier = MainWindow.DataRenewMoved("2026-12", 2_000_000_000, null, null, 15, 1, d(2026, 12, 20));
        check("Renovação: um dia mais tarde começa do zero e um mais cedo conserva, e a dica diz isso mesmo",
            later.Bytes == 0 && earlier.Bytes == 2_000_000_000
            && xaml.Contains("Moving it to a later day starts the current period from zero; an earlier day keeps the count.")
            && !xaml.Contains("Changing this day does not reset current usage"), later.ToString());

        // ---------------- Partilha: uma cidade e uma data só quando os dois lados são da mesma medição
        var t = new DateTime(2026, 12, 7, 18, 0, 0, DateTimeKind.Utc);
        NetLoad L(string via, DateTime utc, string region) => new() { Via = via, Utc = utc, Region = region, IdleMs = 30, Grade = BloatGrade.A };
        var same = ShareCard.CompareOf(L("phone", t, "madrid-spain"), L("home", t.AddSeconds(20), "madrid-spain"));
        check("Partilha: o mesmo Test under load tem a cidade e a data", same == ("madrid-spain", t.AddSeconds(20)), same.ToString());
        var otherDay = ShareCard.CompareOf(L("phone", t.AddDays(-1), "madrid-spain"), L("home", t, "frankfurt-germany"));
        check("Partilha: telemóvel em Madrid num dia e casa em Frankfurt noutro não têm cidade nem data", otherDay == (null, null), otherDay.ToString());
        var sameCity = ShareCard.CompareOf(L("phone", t.AddDays(-1), "madrid-spain"), L("home", t, "madrid-spain"));
        check("Partilha: a mesma cidade em dias diferentes fica com a cidade e sem data", sameCity == ("madrid-spain", null), sameCity.ToString());
        var one = ShareCard.CompareOf(L("phone", t, "madrid-spain"), null);
        check("Partilha: com um lado só fica o dele", one == ("madrid-spain", t), one.ToString());
        check("Partilha: o cartão usa essa regra", Src("Views", "MainWindow.Share.cs").Contains("ShareCard.CompareOf(h.Phone, h.Home)"), "");

        // ---------------- Teste sob carga: menos de 1 MB não é "não começou"
        var budget = new BloatBudget(12_000_000, 4_000_000, TimeSpan.FromSeconds(6), 4);
        var little = Bufferbloat.Run("phone", () => 20, (b, s) => Task.FromResult(300_000L), (b, s) => Task.FromResult(300_000L), budget, CancellationToken.None,
            gapMs: 5, idleEchoes: 2).GetAwaiter().GetResult();
        var littleText = Bufferbloat.Text(little);
        check("Bufferbloat: transferiu pouco diz quanto usou e não que não começou", little.Error == "no-load"
            && littleText == "The download and upload moved too little to measure the ping under load (0.6 MB used). Try again.", littleText);
        var none = Bufferbloat.Run("phone", () => 20, (b, s) => Task.FromResult(0L), (b, s) => Task.FromResult(0L), budget, CancellationToken.None,
            gapMs: 5, idleEchoes: 2).GetAwaiter().GetResult();
        check("Bufferbloat: sem nenhum byte continua a dizer que não começou",
            Bufferbloat.Text(none) == "The download and upload didn't start. Check the connection and try again.", Bufferbloat.Text(none));

        // ---------------- Aviso do plano com o telemóvel desligado
        check("Plafond: o aviso espera em No phone e com as funções do telemóvel desligadas",
            MainWindow.DataWarnHeld(true, true) && MainWindow.DataWarnHeld(false, false) && !MainWindow.DataWarnHeld(false, true), "");
        check("Plafond: o WarnData usa essa regra", Src("Views", "MainWindow.Tray.cs").Contains("if (due == DataWarning.None || DataWarnHeld(_s.NoPhone, _s.PartPhone)) return;"), "");

        // ---------------- 16 MB pelo telemóvel, 48 MB em casa (uma linha de casa move 16 MB antes de um eco a poder ver)
        check("Teste sob carga: a nota da página diz 16 MB no telemóvel e 48 MB em casa", xaml.Contains("Uses up to 16 MB on the phone and 48 MB at home, so it runs only when you ask.")
            && !xaml.Contains("Uses up to 16 MB, so it runs") && !xaml.Contains("Uses up to 16 MB on each connection")
            && NetworkTest.LoadNote(null, null, DateTime.Now).EndsWith("A test uses up to 16 MB on the phone and 48 MB at home, about 15 s each."),
            NetworkTest.LoadNote(null, null, DateTime.Now));

        // ---------------- Um filtro de DNS local não é uma avaria da Valve
        var blocked = new[] { new DnsProbe("api.steampowered.com", true, 5, true), new DnsProbe("steamcommunity.com", true, 5, true) };
        var real = new[] { new DnsProbe("api.steampowered.com", true, 20, false) };
        var noPings = new int[] { -1, -1 };
        check("Steam: uma resposta de DNS local não prova internet", !NetworkTest.Internet(blocked, noPings) && NetworkTest.Internet(real, noPings)
            && NetworkTest.Internet(blocked, new[] { 40 }) && NetworkTest.LocalBlock(blocked) && !NetworkTest.LocalBlock(real), "");
        var steamBlocked = SteamStatus.Verdict(SteamWebProbe.NoAnswer, NetworkTest.Internet(blocked, noPings), null, 0, NetworkTest.LocalBlock(blocked));
        var pageBlocked = SteamStatus.Verdict(new SteamWebProbe(true, false, 403, 10), true, null, 0, localBlock: true);
        check("Steam: com o filtro local a Valve fica por saber, não em baixo", steamBlocked == SteamVerdict.Unknown && pageBlocked == SteamVerdict.Unknown
            && !SteamStatus.IsValves(steamBlocked), steamBlocked + " " + pageBlocked);
        check("Steam: sem filtro, a Valve calada com a internet a funcionar continua a ser a Valve",
            SteamStatus.Verdict(SteamWebProbe.NoAnswer, NetworkTest.Internet(real, noPings), null, 0, NetworkTest.LocalBlock(real)) == SteamVerdict.SteamDown, "");
        var nt = Src("Views", "MainWindow.NetworkTest.cs");
        check("Steam: o teste de rede passa o filtro local e a internet sem ele", nt.Contains("SteamStatus.Verdict(web, NetworkTest.Internet(dns, pings.All.Values), cs2, drops, NetworkTest.LocalBlock(dns))"), "");

        // ---------------- O diagnóstico pelo telemóvel diz quando a Steam respondeu por casa
        var steamLine = Diagnosis.Steam(SteamVerdict.AllGood, 0, true);
        var atHome = Diagnosis.CheckedAtHome(steamLine);
        check("Diagnóstico: a linha da Steam diz que foi vista por casa", atHome.Detail == "Steam is fine. Checked through the home network: Steam doesn't go through the phone in this mode."
            && atHome.Level == steamLine.Level && atHome.Key == "steamstatus" && Diagnosis.CheckedAtHome(null) == null, atHome.Detail);
        check("Diagnóstico: só quando o Windows manda a Steam por outro adaptador", nt.Contains("await Task.Run(() => NtSteamOffPhone(egress.Index)) ? Diagnosis.CheckedAtHome(steamLine) : steamLine")
            && nt.Contains("return via >= 0 && via != phoneIndex;"), "");

        // ---------------- Uma leitura falhada não apaga a referência
        var m = new DataMeter();
        var a0 = m.Add("a", 100_000_000);
        var fail = m.Add("a", -1);
        var a1 = m.Add("a", 115_000_000);
        check("Dados: uma leitura falhada guarda a última boa e o intervalo conta na seguinte", a0 == 0 && fail == 0 && a1 == 15_000_000 && m.Session == 15_000_000, a1.ToString());
        m.Add("a", -1);
        var other = m.Add("b", 9_000_000);
        var gone = m.Add(null, -1);
        var back = m.Add("b", 9_000_100);
        check("Dados: outro adaptador ou nenhum começam de novo", other == 0 && gone == 0 && back == 0 && m.Session == 15_000_000, m.Session.ToString());
    }
}
