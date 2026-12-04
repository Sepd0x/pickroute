using System.IO;
using SRT;

// "Page settings" abre só as definições daquela página (antes abria o Settings inteiro, e em Regions mostrava o grupo Protection).
static class DefinicoesDaPaginaTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray()));

    public static void Run(Action<string, bool, string> check)
    {
        var xaml = Src("MainWindow.xaml");
        check("Page settings: Regions não tem o link (não tem definições próprias)", !xaml.Contains("Tag=\"regions\" Content=\"Page settings\"") && !MainWindow.PageSettingsGroups.ContainsKey("regions"), "");
        check("Page settings: nenhuma página leva ao grupo Protection a não ser a Connection",
            MainWindow.PageSettingsGroups.Where(kv => kv.Key != "net").All(kv => !kv.Value.Contains("Protection")), "");
        check("Page settings: Servers leva às suas (Player flags, Open with CS2, Steam)", MainWindow.PageSettingsGroups["servers"].SequenceEqual(new[] { "Player flags", "Open with CS2", "Steam" }), "");
        check("Page settings: só os grupos da página aparecem, o resto volta com All groups ou ao sair",
            MainWindow.GroupShown("Player flags", MainWindow.PageSettingsGroups["servers"]) && !MainWindow.GroupShown("Protection", MainWindow.PageSettingsGroups["servers"])
            && !MainWindow.GroupShown("App", MainWindow.PageSettingsGroups["net"]) && MainWindow.GroupShown("App", null), "");
        var f = Src("Views", "MainWindow.SettingsFind.cs");
        check("Page settings: abrir mostra só esses grupos, All groups e sair mostram todos",
            f.Contains("ShowOnlyGroups(groups);") && f.Contains("SetNav.Visibility = Visibility.Visible; ShowOnlyGroups(null); };")
            && System.Text.RegularExpressions.Regex.IsMatch(f, @"void PageSettings_VisibleChanged[\s\S]*?ShowOnlyGroups\(null\);"), "");
        check("Page settings: a procura abre uma definição de outro grupo com todos os grupos de volta", Src("Views", "MainWindow.Search.cs").Contains("ShowOnlyGroups(null);"), "");
    }
}
