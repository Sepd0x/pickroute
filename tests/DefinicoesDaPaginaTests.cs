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
            && strip.Contains("Click=\"OpenFirewall_Click\"") && strip.Contains("Ping goes the way CS2 goes") && strip.Contains("Click=\"RegionsInfoMode_Click\"")
            && strip.Contains("Click=\"RegionsInfo_Click\""), "");
        check("Page settings: Esc fecha a faixa da Regions só quando está aberta e a Regions está à vista",
            MainWindow.RegionsInfoEsc(true, true, System.Windows.Input.Key.Escape) && !MainWindow.RegionsInfoEsc(false, true, System.Windows.Input.Key.Escape)
            && !MainWindow.RegionsInfoEsc(true, false, System.Windows.Input.Key.Escape) && !MainWindow.RegionsInfoEsc(true, true, System.Windows.Input.Key.Enter), "");
        check("Page settings: só a Connection e a Servers levam ao grupo Protection (a Regions não)",
            MainWindow.PageSettingsGroups.Where(kv => kv.Key is not ("net" or "servers")).All(kv => !kv.Value.Contains("Protection")), "");
        check("Page settings: Servers leva ao Protection primeiro, como antes, e depois às suas (Player flags, Open with CS2, Steam)",
            MainWindow.PageSettingsGroups["servers"].SequenceEqual(new[] { "Protection", "Player flags", "Open with CS2", "Steam" }), "");
        check("Page settings: só os grupos da página aparecem, o resto volta com All groups ou ao sair",
            MainWindow.GroupShown("Player flags", MainWindow.PageSettingsGroups["servers"]) && !MainWindow.GroupShown("Privacy", MainWindow.PageSettingsGroups["servers"])
            && !MainWindow.GroupShown("App", MainWindow.PageSettingsGroups["net"]) && MainWindow.GroupShown("App", null), "");
        var f = Src("Views", "MainWindow.SettingsFind.cs");
        check("Page settings: abrir mostra só esses grupos, All groups e sair mostram todos",
            f.Contains("ShowOnlyGroups(groups);") && f.Contains("SetNav.Visibility = Visibility.Visible; ShowOnlyGroups(null); };")
            && System.Text.RegularExpressions.Regex.IsMatch(f, @"void PageSettings_VisibleChanged[\s\S]*?ShowOnlyGroups\(null\);"), "");
        check("Page settings: a procura abre uma definição de outro grupo com todos os grupos de volta", Src("Views", "MainWindow.Search.cs").Contains("ShowOnlyGroups(null);"), "");
    }
}
