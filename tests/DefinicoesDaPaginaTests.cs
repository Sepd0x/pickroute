using System.IO;
using SRT;

// "Page settings" abre só as definições daquela página (antes abria o Settings inteiro, e em Regions mostrava o grupo Protection).
static class DefinicoesDaPaginaTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray()));

    public static void Run(Action<string, bool, string> check)
    {
        var xaml = Src("MainWindow.xaml");
        check("Page settings: Regions tem a roda como as outras páginas, mas não leva a grupos do Settings (não tem definições próprias)",
            xaml.Contains("Tag=\"regions\" Content=\"Page settings\" Click=\"RegionsInfo_Click\"") && !MainWindow.PageSettingsGroups.ContainsKey("regions"), "");
        var strip = System.Text.RegularExpressions.Regex.Match(xaml, "<Border x:Name=\"RegionsInfo\"[\\s\\S]*?</Border>").Value;
        check("Page settings: a roda da Regions abre a faixa na página, fechada por defeito, com o que mexe nas regiões",
            strip.Contains("Visibility=\"Collapsed\"") && strip.Contains("Blocks stay until Allow all") && strip.Contains("Needs Windows Firewall on")
            && strip.Contains("Click=\"OpenFirewall_Click\"") && strip.Contains("Ping uses the same route as CS2") && strip.Contains("Click=\"RegionsInfoMode_Click\"")
            && strip.Contains("Click=\"RegionsInfo_Click\""), "");
        check("Page settings: Esc fecha a faixa da Regions só quando está aberta e a Regions está à vista",
            MainWindow.RegionsInfoEsc(true, true, System.Windows.Input.Key.Escape) && !MainWindow.RegionsInfoEsc(false, true, System.Windows.Input.Key.Escape)
            && !MainWindow.RegionsInfoEsc(true, false, System.Windows.Input.Key.Escape) && !MainWindow.RegionsInfoEsc(true, true, System.Windows.Input.Key.Enter), "");
        check("Page settings: só a Connection e a Servers levam ao grupo Protection (a Regions não)",
            MainWindow.PageSettingsGroups.Where(kv => kv.Key is not ("net" or "servers")).All(kv => !kv.Value.Contains("Protection")), "");
        // desde os três níveis: Servers tem o Protection (primeiro, como a página tinha antes) e as Player flags no seu painel;
        // Open with CS2 e Steam são da app (Steam and CS2), um link no painel. O grupo é um só: a procura abre-o na Connection
        check("Page settings: Servers leva ao Protection primeiro e às suas (Player flags), e liga ao Steam and CS2",
            MainWindow.PageSettingsGroups["servers"].SequenceEqual(new[] { "Protection", "Player flags" }) && MainWindow.PageSettingsAlso["servers"].SequenceEqual(new[] { "Steam and CS2" })
            && MainWindow.PageOfGroup("Protection") == "net", "");
        check("Page settings: só os grupos da página aparecem no painel; no Settings, só os da secção",
            MainWindow.GroupShown("Player flags", MainWindow.PageSettingsGroups["servers"]) && !MainWindow.GroupShown("Mobile data", MainWindow.PageSettingsGroups["servers"])
            && !MainWindow.GroupShown("General", MainWindow.SectionGroups("Privacy")) && MainWindow.GroupShown("General", null), "");
        var p = Src("Views", "MainWindow.PagePanel.cs");
        check("Page settings: o painel mostra os grupos da página e esconde os outros",
            p.Contains("h.Visibility = groups.Contains(Loc.En(h.Header as string)) ? Visibility.Visible : Visibility.Collapsed;"), "");
        check("Page settings: a procura abre uma definição da app na sua secção, e uma da página no painel",
            Src("Views", "MainWindow.Search.cs").Contains("if (!InPagePanel(s.Target)) NavSettings.IsChecked = true;"), "");
    }
}
