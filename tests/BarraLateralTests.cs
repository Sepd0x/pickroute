using System.IO;
using SRT;
using SRT.Core;

// A barra lateral A: a lista de 200 px a partir de 1336 px (com folga), grupos que fecham, fixadas com estrela, as fichas por baixo
// do limite e a opção Automatic, Expanded ou Compact.
static class BarraLateralTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray()));

    public static void Run(Action<string, bool, string> check)
    {
        // O limite, em DIP, com folga
        check("Barra A: Automatic mostra a lista a partir de 1336", PageRegistry.ShowList(SideMode.Automatic, 1336, false) && !PageRegistry.ShowList(SideMode.Automatic, 1335, false), "");
        check("Barra A: com a lista à vista, fica até 1312 (não salta ao arrastar)", PageRegistry.ShowList(SideMode.Automatic, 1320, true) && PageRegistry.ShowList(SideMode.Automatic, 1312, true)
            && !PageRegistry.ShowList(SideMode.Automatic, 1311, true), "");
        check("Barra A: a janela de 1240 de hoje mostra as fichas", !PageRegistry.ShowList(SideMode.Automatic, 1240, false), "");
        check("Barra A: Expanded e Compact ignoram a largura", PageRegistry.ShowList(SideMode.Expanded, 1020, false) && !PageRegistry.ShowList(SideMode.Compact, 2560, true), "");
        check("Barra A: a largura mede-se com o zoom da janela", Src("Views", "MainWindow.Nav.cs").Contains("PageRegistry.ShowList(_s?.SideMode ?? SideMode.Automatic, ActualWidth / _zoom, _listNow)"), "");

        // Fixadas
        check("Barra A: fixar junta no fim, desafixar tira", MainWindow.PinToggled(null, "Accounts").SequenceEqual(new[] { "Connection", "Regions", "Servers", "Accounts" })
            && MainWindow.PinToggled(new[] { "Connection", "Regions", "Servers" }, "Regions").SequenceEqual(new[] { "Connection", "Servers" }), "");
        var models = Src("Models.cs");
        check("Barra A: as fixadas, os grupos fechados e o modo guardam-se", models.Contains("public List<string> PinnedPages { get; set; }")
            && models.Contains("public List<string> NavFolded { get; set; }") && models.Contains("public SideMode SideMode { get; set; }"), "");

        // O desenho (as medidas da imagem aprovada)
        var theme = Src("Theme.xaml");
        string Style(string key) => theme.Substring(theme.IndexOf($"<Style x:Key=\"{key}\""), 2400);
        var row = Style("NavRow");
        check("Barra A: linhas de 30 px, ícone 16, nome 13, marca 3 x 16, Surface2 na escolhida",
            row.Contains("<Setter Property=\"Height\" Value=\"30\"/>") && row.Contains("FontSize=\"16\" Width=\"16\"") && row.Contains("<Setter Property=\"FontSize\" Value=\"13\"/>")
            && row.Contains("Width=\"3\" Height=\"16\"") && row.Contains("Value=\"{StaticResource Surface2}\"") && row.Contains("CornerRadius=\"8\""), "");
        var head = Style("NavHead");
        check("Barra A: títulos de grupo 28 px, 11 SemiBold em Faint, a contagem só fechado",
            head.Contains("<Setter Property=\"Height\" Value=\"28\"/>") && head.Contains("TextBlock.FontSize=\"11\" TextBlock.FontWeight=\"SemiBold\"")
            && head.Contains("<Setter Property=\"Foreground\" Value=\"{StaticResource Faint}\"/>") && head.Contains("<Setter TargetName=\"count\" Property=\"Visibility\" Value=\"Visible\"/>"), "");
        check("Barra A: as fichas dos grupos com 54 px e a contagem", Style("NavGroupTile").Contains("<Setter Property=\"Height\" Value=\"54\"/>") && MainWindow.NavTileRow == 54, "");
        var nav = Src("Views", "MainWindow.Nav.cs");
        check("Barra A: 200 px a lista, 104 as fichas", nav.Contains("SideColumn.Width = new GridLength(_listNow ? 200 : 104);"), "");
        check("Barra A: um grupo de uma página só é essa ficha", nav.Contains("if (!_listNow && pages.Count == 1) { SideNavTop.Children.Add(NavItem(pages[0], main: true)); continue; }"), "");
        check("Barra A: um grupo fechado guarda os botões (o código abre a página na mesma)", nav.Contains("foreach (var i in items) i.Visibility = folded ? Visibility.Collapsed : Visibility.Visible;"), "");
        check("Barra A: a estrela à vista com o rato ou na página aberta fixada", nav.Contains("bool StarShown(RadioButton b) => _stars.TryGetValue(b, out var s) && s.Pinned && b.IsChecked == true;"), "");
        check("Barra A: o nome antigo (NavRegions) fica na cópia sempre à vista, a fixada, para o teste real e a visita",
            nav.Contains("var holdsName = main ? !_pinnedIds.Contains(p.Id) : true;") && nav.Contains("holdsName ? p.AutomationId ?? \"Nav_\" + p.Id : \"Grp_\" + p.Id"), "");
        check("Barra A: Log e Settings em baixo, sem estrela", nav.Contains("if (!_listNow || p.Group == NavGroup.Bottom) return b;"), "");

        // Settings > Pages > Sidebar
        var xaml = Src("MainWindow.xaml");
        check("Barra A: Settings > Pages > Sidebar com Automatic, Expanded e Compact", xaml.Contains("x:Name=\"SideModeBox\"") && xaml.Contains("<ComboBoxItem Content=\"Automatic\"/>")
            && xaml.Contains("<ComboBoxItem Content=\"Expanded\"/>") && xaml.Contains("<ComboBoxItem Content=\"Compact\"/>") && Src("Views", "MainWindow.Settings.cs").Contains("SideModeBox.SelectedIndex = (int)_s.SideMode;"), "");
        check("Barra A: as páginas que não cabem fazem scroll", xaml.Contains("<ScrollViewer x:Name=\"SideNavScroll\""), "");
        foreach (var code in new[] { "pt-BR", "es", "ru", "tr" })
            check($"Barra A {code}: Pinned, Sidebar e os modos traduzidos", Loc.Load(code) is var t && new[] { "Pinned", "Sidebar", "Automatic", "Expanded", "Compact", "Pin to the top", "Unpin" }.All(t.ContainsKey), "");
        check("Barra A: Fixadas em português, Закреплённые em russo", Loc.Load("pt-BR")["Pinned"] == "Fixadas" && Loc.Load("ru")["Pinned"] == "Закреплённые", "");
        check("Barra A: o DESIGN.md tem a lista e as fichas", File.ReadAllText(Path.Combine(SecurityTests.Repo(), "docs", "DESIGN.md")).Contains("From 1336 px of window (in DIP"), "");
    }
}
