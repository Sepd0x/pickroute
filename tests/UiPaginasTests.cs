using System.IO;
using SRT;
using SRT.Core;

// Polimento das páginas Idle, Achievements, Feature ideas, Regions, o aviso do plano de dados e o relatório de crash:
// as horas alinhadas à direita com só o número em mono, a regra das 700 px refeita ao mudar o tamanho, a coluna Status,
// as ideias feitas no fim debaixo de Done, os textos curtos, o aviso dos 100 % a vermelho e a linha Last match da Regions.
static class UiPaginasTests
{
    static string Read(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo() }.Concat(p).ToArray())).Replace("\r\n", "\n");

    static string Between(string s, string from, string to)
    {
        var a = s.IndexOf(from, StringComparison.Ordinal);
        if (a < 0) return "";
        var b = s.IndexOf(to, a + from.Length, StringComparison.Ordinal);
        return b < 0 ? s[a..] : s[a..b];
    }

    public static void Run(Action<string, bool, string> check)
    {
        var xaml = Read("src", "MainWindow.xaml");
        var idleCode = Read("src", "Views", "MainWindow.Idle.cs");

        // ---------------- Idle: as horas
        check("Idle: as horas em três partes, só o número em mono (412.6, 1,284, minutos, nada sem número)",
            MainWindow.IdleTotalParts(24756) == ("", "412.6", " h in all") && MainWindow.IdleTotalParts(77040) == ("", "1,284", " h in all")
            && MainWindow.IdleTotalParts(45) == ("", "45", " min in all") && MainWindow.IdleTotalParts(null) == ("", "", ""), MainWindow.IdleTotalParts(24756).ToString());
        var same = new int?[] { 0, 45, 59, 60, 24756, 77040, null }.All(m => MainWindow.IdleTotalParts(m) is var (a, n, t) && a + n + t == MainWindow.IdleTotal(m));
        check("Idle: as três partes juntas dizem o mesmo que antes", same, "");
        var before = Loc.Lang;
        try
        {
            Loc.Init("ru");
            var ru = MainWindow.IdleTotalParts(24756);
            check("Idle ru: as palavras ficam onde a língua as põe (всего antes do número, ч depois)",
                ru.Lead == "всего " && ru.Number == "412,6" && ru.Tail == " ч" && ru.Lead + ru.Number + ru.Tail == MainWindow.IdleTotal(24756), ru.ToString());
        }
        finally { Loc.Init(before); }
        var run = Between(xaml, "x:Name=\"IdleRunList\"", "Click=\"IdleStop_Click\"");
        check("Idle: Running now alinha as horas à direita e só o número vai em mono",
            run.Contains("HorizontalAlignment=\"Right\" Margin=\"0,0,16,0\"") && run.Contains("<Run Text=\"{Binding TotalLead, Mode=OneWay}\"/>")
            && run.Contains("Text=\"{Binding TotalNumber, Mode=OneWay}\" FontFamily=\"{StaticResource Mono}\"/>") && run.Contains("<Run Text=\"{Binding TotalTail, Mode=OneWay}\"/>")
            && !run.Contains("Text=\"{Binding Total}\" FontFamily"), "");
        var lib = Between(xaml, "<TextBlock Grid.Column=\"3\" Text=\"Hours\"", "x:Name=\"IdleList\"") + Between(xaml, "x:Name=\"IdleList\"", "Text=\"{Binding Last}\"");
        check("Idle: na Library o título Hours e os números alinham à direita",
            lib.Contains("Text=\"Hours\" Style=\"{StaticResource IdleColHead}\" HorizontalAlignment=\"Right\" Margin=\"0,0,24,0\"")
            && System.Text.RegularExpressions.Regex.IsMatch(lib, @"Text=""\{Binding Hours\}""[^>]*HorizontalAlignment=""Right"" Margin=""0,0,24,0"""), "");

        // ---------------- Idle: a regra das 700 px também ao mudar o tamanho
        check("Idle: atravessar as 700 px refaz Running now; ficar do mesmo lado não",
            MainWindow.IdleRunRefit(5, 650) && MainWindow.IdleRunRefit(2, 800) && !MainWindow.IdleRunRefit(5, 900) && !MainWindow.IdleRunRefit(2, 600), "");
        check("Idle: a página ouve o tamanho e corta outra vez com a mesma conta",
            xaml.Contains("x:Name=\"PageIdle\"") && Between(xaml, "x:Name=\"PageIdle\"", ">").Contains("SizeChanged=\"PageIdle_SizeChanged\"")
            && idleCode.Contains("if (e.HeightChanged && PageIdle.IsVisible && IdleRunRefit(_idleRunCap, e.NewSize.Height)) IdleRunFit();")
            && idleCode.Contains("var cap = _idleRunCap = IdleRunCap(PageIdle.ActualHeight);"), "");

        // ---------------- Achievements: a coluna Status
        check("Achievements: a coluna chama-se Status (mostra datas, Locked e mudanças pendentes)",
            xaml.Contains("x:Name=\"AchHeadStatus\" Grid.Column=\"2\" Text=\"Status\"") && !xaml.Contains("Text=\"Unlocked\" Style=\"{StaticResource AchColHead}\""), "");
        var state = Between(xaml, "<Style x:Key=\"AchState\"", "</Style>");
        check("Achievements: a data vai em Muted (mono), não em Info",
            state.Contains("<DataTrigger Binding=\"{Binding Show}\" Value=\"Date\">\n                                        <Setter Property=\"FontFamily\" Value=\"{StaticResource Mono}\"/>\n                                        <Setter Property=\"Foreground\" Value=\"{StaticResource Muted}\"/>"), "");

        // ---------------- Feature ideas: as feitas no fim debaixo de Done
        var ideas = new[] { new Ideas.Idea(1, "a", "new", 41), new Ideas.Idea(2, "b", "done", 25), new Ideas.Idea(3, "c", "planned", 33), new Ideas.Idea(4, "d", "wont", 6), new Ideas.Idea(5, "e", "new", 12), new Ideas.Idea(6, "f", "done", 30) };
        var order = MainWindow.IdeasOrder(ideas);
        check("Ideias: as abertas por votos, depois Won't do, e as feitas no fim",
            order.Select(i => i.N).SequenceEqual(new[] { 1, 3, 5, 4, 6, 2 }), string.Join(",", order.Select(i => i.N)));
        check("Ideias: o título Done vai por cima da primeira feita; sem feitas não há título",
            MainWindow.IdeasDoneHead(order) == 4 && MainWindow.IdeasDoneHead(MainWindow.IdeasOrder(ideas.Where(i => i.S != "done"))) == -1, "");
        var tpl = Between(xaml, "x:Name=\"IdeasList\"", "</ItemsControl>");
        check("Ideias: o título Done em 11 px SemiBold Faint, só na linha que o leva",
            tpl.Contains("Text=\"{Binding DoneTitle, Mode=OneWay}\" FontSize=\"11\" FontWeight=\"SemiBold\" Foreground=\"{StaticResource Faint}\"")
            && tpl.Contains("Visibility=\"{Binding DoneHead, Converter={StaticResource Vis}}\"") && new MainWindow.IdeaRow().DoneTitle == "DONE", "");
        check("Ideias: o rodapé curto e emails sem hífen",
            xaml.Contains("Text=\"Works with usage stats off. Nothing is sent until you press a button. One vote per PC. No IP, name or account kept.\"")
            && xaml.Contains("Text=\"Links, emails, IPs and long numbers are taken out before it is sent.\"")
            && Read("src", "Views", "MainWindow.Ideas.cs").Contains("\"A link, email, IP or long number in it will be taken out.\"")
            && !Between(xaml, "x:Name=\"IdeasPane\"", "x:Name=\"FeedbackPane\"").Contains("e-mail"), "");

        // ---------------- Crash
        check("Crash: o texto diz que é tudo o que envia e o que sai, sem dois pontos a ligar duas ideias",
            Read("src", "Views", "MainWindow.CrashReport.cs").Contains("Loc.T(\"Send the report? It helps fix what went wrong. This is everything it sends. Your Windows user, accounts, Steam names and IPs are taken out. Nothing goes until you press Send.\")"), "");
        var dirty = "C:\\Users\\" + Environment.UserName + "\\x at 192.0.2.10 for " + Environment.UserName;
        var clean = CrashReport.Clean(dirty, new[] { "atlas" }) + CrashReport.Clean("account atlas", new[] { "atlas" });
        check("Crash: o que o texto promete é tirado mesmo (utilizador do Windows, contas, IPs)",
            !clean.Contains("192.0.2.10") && !clean.Contains("atlas") && (Environment.UserName.Length < 3 || !clean.Contains(Environment.UserName)), clean);

        // ---------------- Plano de dados: um nome e os 100 % a vermelho
        check("Plano: um nome só (Monthly data plan) no botão e no texto; os 100 % com o título à frente",
            MainWindow.DataPlanAction == "Monthly data plan" && xaml.Contains("<TextBlock Text=\"Monthly data plan\"/>")
            && MainWindow.DataWarnText(DataWarning.Near, 8_100_000_000, 10, false).Contains("monthly plan")
            && MainWindow.DataWarnText(DataWarning.Over, 10_000_000_000, 10, false).StartsWith("Configured mobile data limit reached. ")
            && !MainWindow.DataWarnText(DataWarning.Near, 8_100_000_000, 10, false).Contains("Configured"), "");
        var warn = Between(Read("src", "Views", "MainWindow.Tray.cs"), "void WarnData(", "public const string DataPlanAction");
        check("Plano: aos 100 % o toast é vermelho (Bad, o tom de erro); abaixo fica âmbar",
            warn.Contains("due == DataWarning.Over ? Tone.Error : Tone.Warn"), "");

        // ---------------- Regions: o aviso da partida e a linha Last match
        var place = new MatchPlace(new[] { "Stockholm" }, true, false, "Madrid");
        var relay = new MatchPlace(new[] { "Madrid" }, null, true, "Madrid");
        var notices = new[] { MatchRegion.Notice(place, true, 52), MatchRegion.Notice(place, true), MatchRegion.Notice(relay, true) };
        check("Regions: o aviso usa blocked (a palavra da página), sem relay, Firewall rule nem queue again",
            notices.All(n => n != null && n.Contains("a region you blocked") && !n.Contains("relay") && !n.Contains("Firewall") && !n.Contains("queue again") && !n.Contains("turned off")),
            string.Join(" | ", notices));
        check("Regions: o número do ping vai no próprio aviso",
            notices[0] == "This match is in Stockholm, a region you blocked. Before your next queue, set Max Acceptable Matchmaking Ping to 52 in CS2.", notices[0]);
        check("Regions: o número é o do conselho da página, e nenhum quando nenhum serve",
            MatchRegion.NoticePing(new MaxPingRange("Madrid", 40, "Stockholm", 64)) == new MaxPingRange("Madrid", 40, "Stockholm", 64).Pick
            && MatchRegion.NoticePing(new MaxPingRange("Madrid", 70, "Stockholm", 64)) == null && MatchRegion.NoticePing(new MaxPingRange("Madrid", 40, null, -1)) == null
            && MatchRegion.NoticePing(null) == null, "");
        check("Regions: a linha Last match diz o mesmo que o aviso, e nada quando a partida foi onde devia",
            MatchRegion.PageLine(place, true, 52) == "Last match: Stockholm, a region you blocked. Before your next queue, set Max Acceptable Matchmaking Ping to 52 in CS2."
            && MatchRegion.PageLine(relay, true)!.StartsWith("Last match: Madrid, a region you blocked.")
            && MatchRegion.PageLine(new MatchPlace(new[] { "Madrid" }, false, false, "Madrid"), true) == null && MatchRegion.PageLine(place, false) == null, "");
        check("Regions: a linha fica com as mesmas regiões bloqueadas (outra ordem conta igual) e some quando mudam",
            MatchRegion.PageLineStays(new[] { "a", "b" }, new[] { "b", "a" }) && !MatchRegion.PageLineStays(new[] { "a", "b" }, new[] { "a" })
            && !MatchRegion.PageLineStays(new[] { "a" }, new[] { "a", "c" }), "");
        var regions = Read("src", "Views", "MainWindow.Regions.cs");
        var check2 = Between(regions, "void CheckMatchRegion(", "void ShowLastMatch()");
        check("Regions: cada partida da Valve refaz a linha (a seguinte fora das bloqueadas apaga-a) e o aviso leva o número",
            check2.Contains("_lastMatch = MatchRegion.PageLine(place, anyOff, ping) is string line2 ? (line2, state.Settings.BlockedRegions.ToList()) : null;")
            && check2.Contains("MatchRegion.Notice(place, anyOff, ping)") && Between(regions, "void ShowRegionsStatus()", "bool _maxPingAlert;").Contains("ShowLastMatch();"), "");
        var page = Between(xaml, "x:Name=\"RegionsTipFold\"", "x:Name=\"RegionDialView\"");
        check("Regions: a linha Last match fica por baixo das dicas, escondida até haver o que dizer, com a marca de aviso",
            page.Contains("<DockPanel x:Name=\"RegionsLastMatch\" Margin=\"8,7,8,5\" Visibility=\"Collapsed\">") && page.Contains("x:Name=\"RegionsLastMatchText\"")
            && page.Contains("Stroke=\"{StaticResource Warn}\""), "");
        check("Regions: a faixa de Page settings diz Ping uses the same route as CS2",
            xaml.Contains("Text=\"Ping uses the same route as CS2\"") && !xaml.Contains("Ping goes the way CS2 goes"), "");

        // ---------------- DESIGN.md acompanha
        var design = Read("docs", "DESIGN.md");
        check("DESIGN: Feature ideas, Done no fim, a regra das 700 px ao redimensionar, Status, o plano a vermelho e Last match",
            design.Contains("- **Feature ideas:**") && design.Contains("under DONE") && design.Contains("crosses 700 px") && design.Contains("Status (190 px")
            && design.Contains("at 100 % red (`Bad`") && design.Contains("\"Last match: Madrid, a region you blocked."), "");
    }
}
