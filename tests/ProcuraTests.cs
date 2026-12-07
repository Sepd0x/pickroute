using System.IO;
using SRT;
using SRT.Core;

// A procura Ctrl+K na barra de cima: páginas, Quick actions e definições numa lista só.
static class ProcuraTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray()));

    public static void Run(Action<string, bool, string> check)
    {
        var xaml = Src("MainWindow.xaml");
        check("Procura: o campo na barra de cima, a seguir ao nome da página, 250 x 26, Field, cantos 6",
            xaml.Contains("<Border x:Name=\"SearchOpen\" DockPanel.Dock=\"Left\" Width=\"250\" Height=\"26\"") && xaml.Contains("CornerRadius=\"6\" Background=\"{StaticResource Field}\"")
            && xaml.IndexOf("x:Name=\"SearchOpen\"") > xaml.IndexOf("x:Name=\"PageTitle\"") && xaml.Contains("Text=\"Search pages and actions\"") && xaml.Contains("Text=\"Ctrl+K\""), "");
        var keys = Src("Views", "MainWindow.Feedback.cs");
        check("Procura: Ctrl+K abre-a em qualquer página, não por cima de um diálogo nem de outra camada",
            keys.Contains("if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control && !layerOpen)") && keys.Contains("var layerOpen = LayerOpen();") && keys.Contains("OpenSearch();"), "");

        void Nop() { }
        var all = new List<MainWindow.SearchHit>
        {
            new("Connection", "Page", "Network", "Connection IP phone", "", Nop),
            new("Regions", "Page", "Network", "Regions matchmaking", "", Nop),
            new("Next account", "Action", "Ctrl+Shift+F9", "Next account switch account", "", Nop),
            new("Change IP & rejoin", "Action", "Ctrl+Shift+F10", "Change IP rejoin", "", Nop),
            new("Start with Windows", "Setting", "App", "startup boot", "", Nop, IsSetting: true),
            new("Language", "Setting", "App", "language idioma", "", Nop, IsSetting: true),
        };
        var empty = MainWindow.SearchResults("", all);
        check("Procura: vazia mostra as páginas e as ações, sem as definições", empty.Count == 4 && empty.All(h => !h.IsSetting), string.Join(",", empty.Select(h => h.Title)));
        check("Procura: uma página pelo nome", MainWindow.SearchResults("reg", all).First().Title == "Regions", "");
        check("Procura: uma ação pelo nome e pelas palavras", MainWindow.SearchResults("next", all).First().Title == "Next account" && MainWindow.SearchResults("rejoin", all).First().Title == "Change IP & rejoin", "");
        check("Procura: uma definição pelas palavras dela", MainWindow.SearchResults("startup", all).Single().Title == "Start with Windows", "");
        check("Procura: o nome primeiro, depois o resto", MainWindow.SearchResults("change", all).First().Title == "Change IP & rejoin", "");
        check("Procura: nada encontrado diz-se", MainWindow.SearchResults("zzzz", all).Count == 0 && xaml.Contains("Text=\"Nothing found. Try another word.\""), "");

        var s = Src("Views", "MainWindow.Search.cs");
        check("Procura: as páginas vêm do registo, só as que aparecem", s.Contains("foreach (var p in PageRegistry.Shown(PageOn))"), "");
        check("Procura: as Quick actions com as partes delas", s.Contains("if (_s?.Parts.Accounts != false)") && s.Contains("if (_s?.Parts.Phone != false)"), "");
        check("Procura: só as definições que se veem em Settings", s.Contains("foreach (var s in SettingsIndex().Where(s => ShownInSettings(s.Target)))"), "");
        check("Procura: setas, Enter e Esc", s.Contains("if (e.Key == Key.Escape) { SearchPop.IsOpen = false;") && s.Contains("if (e.Key == Key.Enter) { if (_searchShown.Count > 0) PickSearch(_searchAt);"), "");
        foreach (var code in LocTests.Translated)
            check($"Procura {code}: os textos traduzidos", Loc.Load(code) is var t && new[] { "Search pages and actions", "Search pages, actions and settings", "Page", "Action", "Setting", "Nothing found. Try another word." }.All(t.ContainsKey), "");
        check("Procura: em russo cabe numa linha (Поиск)", Loc.Load("ru")["Search pages and actions"] == "Поиск", "");
    }
}
