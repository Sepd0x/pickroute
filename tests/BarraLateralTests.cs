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
        check("Barra A: fixar junta no fim, desafixar tira", MainWindow.PinToggled(null, "Servers").SequenceEqual(new[] { "Connection", "Regions", "Accounts", "Servers" })
            && MainWindow.PinToggled(new[] { "Connection", "Regions", "Servers" }, "Regions").SequenceEqual(new[] { "Connection", "Servers" }), "");
        var models = Src("Models.cs");
        check("Barra A: as fixadas, os grupos fechados e o modo guardam-se", models.Contains("public List<string> PinnedPages { get; set; }")
            && models.Contains("public List<string> NavFolded { get; set; }") && models.Contains("public SideMode SideMode { get; set; }"), "");

        // O desenho (as medidas da imagem aprovada)
        var theme = Src("Theme.xaml");
        // até ao fim do estilo (o símbolo desenhado alongou o Nav e o NavRow), nunca menos de 2400
        string Style(string key) { var i = theme.IndexOf($"<Style x:Key=\"{key}\""); return theme.Substring(i, Math.Max(2400, theme.IndexOf("</Style>", i) - i)); }
        var row = Style("NavRow");
        check("Barra A: linhas de 30 px, ícone 16, nome 13, marca 3 x 16, Surface2 na escolhida",
            row.Contains("<Setter Property=\"Height\" Value=\"30\"/>") && row.Contains("FontSize=\"16\" Width=\"16\"") && row.Contains("<Setter Property=\"FontSize\" Value=\"13\"/>")
            && row.Contains("Width=\"3\" Height=\"16\"") && row.Contains("Value=\"{StaticResource Surface2}\"") && row.Contains("CornerRadius=\"8\""), "");
        var head = Style("NavHead");
        check("Barra A: títulos de grupo 34 px, 11 SemiBold em Faint, a contagem só fechado",
            head.Contains("<Setter Property=\"Height\" Value=\"34\"/>") && head.Contains("TextBlock.FontSize=\"11\" TextBlock.FontWeight=\"SemiBold\"")
            && head.Contains("<Setter Property=\"Foreground\" Value=\"{StaticResource Faint}\"/>") && head.Contains("<Setter TargetName=\"count\" Property=\"Visibility\" Value=\"Visible\"/>"), "");
        check("Barra A: as fichas dos grupos com 54 px e a contagem", Style("NavGroupTile").Contains("<Setter Property=\"Height\" Value=\"54\"/>") && MainWindow.NavTileRow == 54, "");

        // Uma só grelha na lista: logo, títulos, ícones e versão a 24 px, nomes a 52; título junto ao seu grupo; setas e estrelas numa coluna
        var navCode = Src("Views", "MainWindow.Nav.cs");
        check("Barra: na lista, títulos e ícones a 24 px e nomes a 52 (ícone 16 + 12)",
            MainWindow.SideInset == 24 && MainWindow.SideNameAt == 52 && row.Contains("Margin=\"24,0,30,0\"") && row.Contains("FontSize=\"16\" Width=\"16\"")
            && row.Contains("<ContentPresenter Margin=\"12,0,0,0\"") && head.Contains("<DockPanel Margin=\"24,0,24,4\" VerticalAlignment=\"Bottom\">"), "");
        check("Barra: a estrela na coluna da seta do título (24 px da borda, ao centro)",
            Style("NavStar").Contains("<Setter Property=\"Margin\" Value=\"0,0,17,0\"/>") && Style("NavStar").Contains("<Setter Property=\"Width\" Value=\"26\"/>"), "");
        check("Barra: na lista o logo de 24 e o nome na linha da barra de cima, que deixa de dizer \"Pickroute /\"",
            navCode.Contains("SideLogo.Width = SideLogo.Height = list ? 24 : 32;") && navCode.Contains("SideLogo.Margin = new Thickness(list ? SideInset - 1 : 0, list ? 8 : 14, 0, 0);")
            && navCode.Contains("CrumbApp.Visibility = CrumbSep.Visibility = list ? Visibility.Collapsed : Visibility.Visible;")
            && navCode.Contains("SideName.Visibility = list ? Visibility.Visible : Visibility.Collapsed;") && navCode.Contains("SideLook(_listNow);"), "");
        check("Barra: a versão à esquerda na lista e ao centro nas fichas, na letra da app",
            navCode.Contains("VersionText.Margin = new Thickness(list ? SideInset : 0, 0, 0, 0);")
            && System.Text.RegularExpressions.Regex.Match(Src("MainWindow.xaml"), "<TextBlock x:Name=\"VersionText\"[^>]*>").Value is var vt && vt.Length > 0 && !vt.Contains("Mono"), "");
        check("Barra: a versão em baixo lê a versão do projeto", File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "ServerRouteTool.csproj")) is var proj
            && AppInfo.Version.Split('+')[0] == System.Text.RegularExpressions.Regex.Match(proj, "<Version>([^<]+)</Version>").Groups[1].Value
            && Src("Views", "MainWindow.Dev.cs").Contains("var parts = AppInfo.Version.Split('+');"), AppInfo.Version);
        check("Barra: nas fichas a contagem e a seta lado a lado no canto (não empilhadas)",
            Style("NavGroupTile").Contains("<StackPanel Orientation=\"Horizontal\" HorizontalAlignment=\"Right\" VerticalAlignment=\"Top\" Margin=\"0,7,14,0\">"), "");
        check("Barra: as fichas contam o logo de 32 e os 20 px em baixo", MainWindow.SideEnds == 66 && Src("MainWindow.xaml").Contains("<Grid Margin=\"0,0,0,20\">"), "");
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
        foreach (var code in LocTests.Translated)
            check($"Barra A {code}: Pinned, Sidebar e os modos traduzidos", Loc.Load(code) is var t && new[] { "Pinned", "Sidebar", "Automatic", "Expanded", "Compact", "Pin to the top", "Unpin" }.All(t.ContainsKey), "");
        check("Barra A: Fixadas em português, Закреплённые em russo", Loc.Load("pt-BR")["Pinned"] == "Fixadas" && Loc.Load("ru")["Pinned"] == "Закреплённые", "");
        check("Barra A: o DESIGN.md tem a lista e as fichas", File.ReadAllText(Path.Combine(SecurityTests.Repo(), "docs", "DESIGN.md")).Contains("From 1336 px of window (in DIP"), "");

        // Integrations: o Discord não é do CS2, é a app a falar com o Discord; um grupo que cresce (Stream Deck depois)
        check("Barra: o Discord no grupo Integrations, o primeiro dele", PageRegistry.Find("Discord") is { Group: NavGroup.Integrations, Order: 0 }
            && !PageRegistry.All.Any(p => p.Group == NavGroup.CS2 && p.Id == "Discord"), "");
        check("Barra: Integrations depois de Automation, antes do pé (do núcleo para fora)",
            NavGroup.CS2 < NavGroup.Automation && NavGroup.Automation < NavGroup.Integrations && NavGroup.Integrations < NavGroup.Bottom, "");
        check("Barra: Integrations com o ícone de ficha (a corrente lia-se como link)", PageRegistry.GroupLook(NavGroup.Integrations) == ("Integrations", ""), "");
        foreach (var (code, word) in new[] { ("pt-BR", "Integrações"), ("es", "Integraciones"), ("ru", "Интеграции"), ("tr", "Entegrasyonlar") })
            check($"Barra {code}: Integrations traduzido", Loc.Load(code).TryGetValue("Integrations", out var w) && w == word, w);
        // O símbolo do Discord no lugar da bolha: o desenho oficial (discord.com/branding), sem o deformar
        var dc = PageRegistry.Find("Discord");
        check("Barra: o Discord tem o símbolo oficial (o caminho do SVG do Discord, viewBox 126.644 x 96)",
            dc.Mark == PageRegistry.DiscordSymbol && PageRegistry.DiscordSymbol.StartsWith("M81.15,0c-1.2376,2.1973") && PageRegistry.DiscordSymbol.EndsWith("-5.026,12.6535-11.3906,12.6535Z")
            && PageRegistry.DiscordSymbol.Length == 1012 && PageRegistry.All.Count(p => p.Mark != null) == 1, PageRegistry.DiscordSymbol.Length.ToString());
        var g = MainWindow.MarkOf(dc);
        check("Barra: o símbolo lê-se como desenho, na proporção do original (sem esticar)",
            g != null && g.IsFrozen && Math.Abs(g.Bounds.Width / g.Bounds.Height - 126.644 / 96) < 0.02 && MainWindow.MarkOf(PageRegistry.Find("Log")) == null, $"{g?.Bounds}");
        string Tpl(string key) => Style(key);
        // na cor dos outros ícones (segue o Foreground do carácter: Muted, Text com o rato, Accent na escolhida) e com a tinta deles:
        // medido a 2x, Regions 604 e Accounts 544 px² nas fichas de 22 px; o símbolo cheio a 16 px dá ~545 (a 26 dava 1441)
        check("Barra: as fichas desenham o símbolo a 16 px e a lista a 12 px, na cor dos ícones e Uniform (a forma do Discord intacta)",
            Tpl("Nav").Contains("<Path x:Name=\"mark\" Data=\"{TemplateBinding local:Look.Mark}\" Fill=\"{Binding Foreground, ElementName=icon}\" Stretch=\"Uniform\" Width=\"16\" Height=\"16\"")
            && Tpl("NavRow").Contains("<Path x:Name=\"mark\" Data=\"{TemplateBinding local:Look.Mark}\" Fill=\"{Binding Foreground, ElementName=icon}\" Stretch=\"Uniform\" Width=\"12\" Height=\"12\"")
            && Tpl("Nav").Contains("<Setter TargetName=\"icon\" Property=\"Foreground\" Value=\"{StaticResource Accent}\"/>") && Tpl("NavRow").Contains("<Setter TargetName=\"icon\" Property=\"Foreground\" Value=\"{StaticResource Accent}\"/>")
            && !theme.Contains("Fill=\"White\" Stretch=\"Uniform\"")
            && Tpl("Nav").Contains("<Trigger Property=\"local:Look.Mark\" Value=\"{x:Null}\">") && Tpl("NavRow").Contains("<Trigger Property=\"local:Look.Mark\" Value=\"{x:Null}\">")
            && !Tpl("Nav").Contains("TargetName=\"mark\" Property=\"Fill\"") && !Tpl("NavRow").Contains("TargetName=\"mark\" Property=\"Fill\""), "");
        check("Barra: com o símbolo a ficha não mostra o carácter, e a pesquisa mostra o símbolo em Muted a 11 px na coluna de 28",
            navCode.Contains("Tag = p.Mark != null ? \"\" : p.Glyph") && navCode.Contains("if (MarkOf(p) is { } mark) SRT.Look.SetMark(b, mark);")
            && Src("Views", "MainWindow.Search.cs").Contains("Mark: MarkOf(p)")
            && Src("Views", "MainWindow.Search.cs").Contains("Fill = Ui.Muted, Stretch = System.Windows.Media.Stretch.Uniform, Width = 11, Height = 11,")
            && Src("Views", "MainWindow.Search.cs").Contains("Margin = new Thickness(2, 0, 15, 0)") && !Src("Views", "MainWindow.Search.cs").Contains("Brushes.White"), "");
        // O grupo Steam com o símbolo da Steam (marca da Valve): o do logo STEAM do steam_brandAssets.eps oficial, só nas fichas
        check("Barra: o grupo Steam tem o símbolo oficial da Steam (os 4 contornos do EPS da Valve, preenchimento nonzero), os outros grupos não",
            PageRegistry.GroupMark(NavGroup.Steam) == PageRegistry.SteamSymbol && PageRegistry.SteamSymbol.StartsWith("F1 M38.316,0 C28.655,0.002 19.348,3.641")
            && PageRegistry.SteamSymbol.EndsWith("25.571,58.953 24.098,58.34 Z") && PageRegistry.SteamSymbol.Length == 2610 && PageRegistry.SteamSymbol.Split('M').Length == 5
            && new[] { NavGroup.Network, NavGroup.CS2, NavGroup.Automation, NavGroup.Integrations, NavGroup.Bottom }.All(x => PageRegistry.GroupMark(x) == null)
            && PageRegistry.GroupLook(NavGroup.CS2).Glyph == "", PageRegistry.SteamSymbol.Length.ToString());
        var sg = MainWindow.GroupMarkOf(NavGroup.Steam);
        check("Barra: o símbolo da Steam lê-se como desenho redondo (76,8 x 76,9), congelado, sem esticar",
            sg != null && sg.IsFrozen && Math.Abs(sg.Bounds.Width - 76.8) < 0.2 && Math.Abs(sg.Bounds.Height - 76.94) < 0.2 && MainWindow.GroupMarkOf(NavGroup.CS2) == null, $"{sg?.Bounds}");
        // na cor dos ícones dos grupos e com a tinta deles: medido a 2x, Network 712 e CS2 634 px²; a Steam a 17 px dá 654
        check("Barra: a ficha do grupo Steam desenha o símbolo a 17 px, na cor do ícone (Muted, Text, Accent aceso), sem o carácter",
            Style("NavGroupTile").Contains("<Path x:Name=\"mark\" Data=\"{TemplateBinding local:Look.Mark}\" Fill=\"{Binding Foreground, ElementName=icon}\" Stretch=\"Uniform\" Width=\"17\" Height=\"17\"")
            && Style("NavGroupTile").Contains("<Trigger Property=\"local:Look.Mark\" Value=\"{x:Null}\">")
            && navCode.Contains("Tag = mark != null ? \"\" : glyph") && navCode.Contains("if (mark != null) SRT.Look.SetMark(t, mark);")
            && navCode.Contains("if (lit) icon.Foreground = Ui.Accent; else icon.ClearValue(TextBlock.ForegroundProperty);"), "");
        check("Barra: um módulo de fora não traz desenho, só o carácter",
            PageRegistry.Invalid(new PageEntry("example.x", "X", "", NavGroup.Integrations, 1, null, "example.x", null, "M0,0 L1,1Z")) != null
            && PageRegistry.Invalid(new PageEntry("example.x", "X", "", NavGroup.Integrations, 1, null, "example.x")) == null, "");
        check("Barra: o CS2 fica com Configs e Crosshairs", PageRegistry.All.Where(p => p.Group == NavGroup.CS2).Select(p => p.Id).SequenceEqual(new[] { "Configs", "Crosshairs" }), "");

        // A 200 % (1080p, 960x508) a ficha nova ficava cortada debaixo do Log: Log e Settings lado a lado só quando as páginas fazem scroll
        check("Barra: Log e Settings lado a lado quando as fichas fazem scroll", MainWindow.NavFootSide(false, 420, 398, false, 44), "");
        check("Barra: um em cima do outro quando cabem (hoje a 200 %)", !MainWindow.NavFootSide(false, 398, 398, false, 44) && !MainWindow.NavFootSide(false, 380, 398, false, 44), "");
        check("Barra: lado a lado só voltam quando a fila do Log cabe com 16 px de folga (não saltam ao arrastar a borda)",
            MainWindow.FootSlack == 16 && MainWindow.NavFootSide(false, 380, 398, true, 44) && MainWindow.NavFootSide(false, 350, 398, true, 44)
            && !MainWindow.NavFootSide(false, 338, 398, true, 44), "");
        check("Barra: nunca na lista", !MainWindow.NavFootSide(true, 900, 300, false, 30) && !MainWindow.NavFootSide(true, 900, 300, true, 30), "");
        var window = Src("Views", "MainWindow.Window.cs");
        check("Barra: lado a lado, 52 px cada, o nome no tooltip e para o leitor de ecrã, a marca só na da esquerda",
            window.Contains("b.Width = on ? 52 : double.NaN;") && window.Contains("AutomationProperties.SetName(b, name);") && window.Contains("b.ToolTip = name;")
            && window.Contains("if (b != foot[0] && b.Template?.FindName(\"bar\", b) is FrameworkElement bar)"), "");
        check("Barra: medido depois de pôr as filas, não contado", window.Contains("var want = NavFootSide(_listNow, SideNavScroll.ExtentHeight, SideNavScroll.ViewportHeight, side, row);"), "");
        check("Barra: com as fichas em scroll, a página aberta fica à vista (ao mudar de página e ao mudar a altura)",
            window.Contains("tile.BringIntoView();")
            && System.Text.RegularExpressions.Regex.IsMatch(window, @"_footSide = want;\s+PageIntoView\(\);")
            && System.Text.RegularExpressions.Regex.IsMatch(Src("Views", "MainWindow.Nav.cs"), @"LightGroupTile\(head, lit\);\s+\}\s+PageIntoView\(\);"), "");
    }
}
