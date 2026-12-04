using System.IO;
using System.Text.RegularExpressions;
using SRT;
using SRT.Core;

// Correções da barra lateral A depois da crítica contra a 1.1.1: as fixadas da imagem aprovada, os grupos que se lembram, o
// Page settings de Servers inteiro, o teclado e o UI Automation nas peças novas, e as medidas das fichas.
static class BarraCorrecoesTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray()));

    public static void Run(Action<string, bool, string> check)
    {
        var nav = Src("Views", "MainWindow.Nav.cs");
        var models = Src("Models.cs");

        // H1: Connection, Regions e Accounts fixadas de origem (Accounts e Profiles a um clique, como na 1.1.1)
        check("Barra H1: fixadas de origem Connection, Regions e Accounts", PageRegistry.DefaultPinned.SequenceEqual(new[] { "Connection", "Regions", "Accounts" }), "");
        check("Barra H1: quem já escolheu as suas fica com elas", MainWindow.PinToggled(new[] { "Connection", "Regions", "Servers" }, "Configs").SequenceEqual(new[] { "Connection", "Regions", "Servers", "Configs" })
            && PageRegistry.PinnedShown(new[] { "Servers" }, _ => true).Select(p => p.Id).SequenceEqual(new[] { "Servers" }), "");
        check("Barra H1: as fichas abertas guardam-se entre arranques", models.Contains("public List<string> NavTilesOpen { get; set; }")
            && nav.Contains("_s.NavTilesOpen") && !nav.Contains("readonly HashSet<NavGroup> _tilesOpen"), "");
        check("Barra H1: abrir e fechar uma ficha guarda", MainWindow.TilesToggled(null, NavGroup.Steam, true).SequenceEqual(new[] { "Steam" })
            && MainWindow.TilesToggled(new[] { "Steam", "Network" }, NavGroup.Steam, false).SequenceEqual(new[] { "Network" })
            && MainWindow.TilesToggled(new[] { "Steam" }, NavGroup.Steam, true).SequenceEqual(new[] { "Steam" }), "");

        // H2: o Page settings de Servers volta a ter o Protection, em primeiro, como a página inteira tinha antes
        check("Barra H2: Page settings de Servers com o Protection em primeiro", MainWindow.PageSettingsGroups["servers"][0] == "Protection"
            && MainWindow.GroupShown("Protection", MainWindow.PageSettingsGroups["servers"]), "");

        // A5: Find a setting (Ctrl+F) procura em tudo depois de um Page settings; o título conta só os grupos à vista
        var find = Src("Views", "MainWindow.SettingsFind.cs");
        var changed = Regex.Match(find, @"void SetFind_Changed[\s\S]*?\n    }").Value;
        check("Barra A5: escrever no Find a setting mostra todos os grupos e procura em todos",
            changed.Contains("ShowOnlyGroups(null);") && changed.Contains("Where(s => ShownInSettings(s.Target))") && !changed.Contains("s.Target.IsVisible"), "");
        var thirteen = Enumerable.Range(1, 13).Select(i => "G" + i).Append("Protection").Append("Steam").ToList();
        check("Barra A5: o título conta os grupos à vista (todos sem página, os da página com ela)",
            MainWindow.GroupsShown(thirteen, null) == 15 && MainWindow.GroupsShown(thirteen, new[] { "Protection", "Steam", "Privacy" }) == 2
            && Regex.Match(find, @"void ShowOnlyGroups[\s\S]*?\n    }").Value.Contains("SetCount.Text = Loc.F(\"{0} groups\", GroupsShown("), "");

        // A4: os links do menu da pílula e o Open Settings das notificações chegam ao grupo mesmo com o Settings filtrado por uma página
        var search = Src("Views", "MainWindow.Search.cs");
        var all = Regex.Match(search, @"void AllSettingsGroups\(\)[\s\S]*?\n    }").Value;
        check("Barra A4: um sítio para mostrar todos os grupos outra vez", all.Contains("ShowOnlyGroups(null);") && all.Contains("SetNav.Visibility = Visibility.Visible;") && all.Contains("SetFound.Children.Clear();"), "");
        check("Barra A4: Steps of Next account, Keys (OpenSettingsAt), Open Settings e a procura mostram todos os grupos",
            Regex.Match(Src("Views", "MainWindow.Settings.cs"), @"void SwitchSteps_Click[\s\S]*?\n    }").Value.Contains("AllSettingsGroups();")
            && Regex.Match(find, @"void OpenSettingsAt[\s\S]*?\n    }").Value.Contains("AllSettingsGroups();")
            && Regex.Match(search, @"void OpenSetting\(SettingEntry s\)[\s\S]*?\n    }").Value.Contains("AllSettingsGroups();")
            && Src("Views", "MainWindow.QuickActions.cs").Contains("void QaKeys_Click(object sender, RoutedEventArgs e) => OpenSettingsAt(\"Hotkeys and sounds\");"), "");

        // B1 + C7: o menu das Quick actions pelo teclado e no UI Automation; fecha ao abrir a procura
        var qa = Src("Views", "MainWindow.QuickActions.cs");
        var opened = Regex.Match(qa, @"void QuickMenu_Opened[\s\S]*?\n    }").Value;
        check("Barra B1: as três linhas do menu têm nome (traduzido) e a linha dos passos no UI Automation",
            qa.Contains("AutomationProperties.SetName(QaNext, Loc.T(\"Next account\"));") && qa.Contains("AutomationProperties.SetName(QaRejoin, Loc.T(\"Change IP & rejoin\"));")
            && qa.Contains("AutomationProperties.SetName(QaChange, Loc.T(\"Change IP\"));") && qa.Contains("AutomationProperties.SetHelpText(QaNext, next.Plain);"), "");
        check("Barra B1: ao abrir, o foco vai para a primeira linha à vista; Tab e as setas dão a volta ao menu",
            opened.Contains("QuickMenuFirst() is { } first) { first.Focus();")
            && opened.Contains("KeyboardNavigation.SetTabNavigation(rows, KeyboardNavigationMode.Cycle);") && opened.Contains("KeyboardNavigation.SetDirectionalNavigation(rows, KeyboardNavigationMode.Cycle);"), "");
        check("Barra B1: Esc fecha o menu e devolve o foco à seta; fechado com o foco dentro, o foco volta à seta",
            opened.Contains("QuickMenu.Child.PreviewKeyDown += QuickMenu_Key;") && opened.Contains("QuickMenu.Closed += QuickMenu_Closed;")
            && Regex.Match(qa, @"void QuickMenu_Key[\s\S]*?\n    }").Value is var k && k.Contains("Key.Escape") && k.Contains("QuickMenuBtn.IsChecked = false;") && k.Contains("QuickMenuBtn.Focus();")
            && Regex.Match(qa, @"void QuickMenu_Closed[\s\S]*?\n    }").Value.Contains("IsKeyboardFocusWithin"), "");
        // B2: abrir ou fechar um grupo, ou fixar uma página, refaz a barra; o foco passa para o botão novo e não se perde
        check("Barra B2: o foco volta ao botão novo com o mesmo AutomationId (título, ficha, linha da estrela)",
            Regex.Matches(nav, @"BuildNav\(\);\s*RefocusNav\(""NavGroup_"" \+ (key|g)\);").Count == 2
            && nav.Contains("if (NavOf(id) is { } b) RefocusNav(AutomationProperties.GetAutomationId(b));")
            && Regex.Match(nav, @"void RefocusNav[\s\S]*?\n    }, ").Value.Contains("AutomationProperties.GetAutomationId(x) == automationId && x.IsVisible) is { } e) e.Focus();"), "");
        // A2 + B3: o Toggle do UI Automation abre o grupo (Accounts e Profiles chegam à árvore), e o grupo diz se está aberto
        check("Barra B3: os grupos abrem e fecham no Checked e no Unchecked, não no Click", !nav.Contains(".Click += (_, _) =>\n        {\n            var folded")
            && Regex.Matches(nav, @"OnToggled\((h|t), \(\) =>").Count == 2 && nav.Contains("t.Checked += h;") && nav.Contains("t.Unchecked += h;")
            && nav.Contains("RoutedEventHandler h = (_, _) => { if (!_folding) toggled(); };"), "");
        var fold = Regex.Match(nav, @"void Fold\([\s\S]*?\n    }").Value;
        check("Barra B3: desenhar não conta como clique, e o grupo diz aberto ou fechado",
            fold.Contains("_folding = true;") && fold.Contains("finally { _folding = false; }") && fold.Contains("AutomationProperties.SetItemStatus(head, Loc.T(folded ? \"closed\" : \"open\"));"), "");
        check("Barra B3: aberto e fechado traduzidos", new[] { "pt-BR", "es", "ru", "tr" }.All(c => Loc.Load(c) is var t && t.ContainsKey("open") && t.ContainsKey("closed"))
            && Loc.Load("pt-BR")["closed"] == "fechado", "");
        check("Barra B3: a Accounts fixada de origem fica sempre na árvore a 1240 (a cópia fixada leva o NavAccounts)",
            PageRegistry.DefaultPinned.Contains("Accounts") && PageRegistry.Find("Accounts").AutomationId == "NavAccounts", "");
        // B4: a visita aponta para a página na barra, ou para o seu grupo fechado, nunca para o Status longe da barra
        var tour = Regex.Match(Src("Views", "MainWindow.Tour.cs"), @"FrameworkElement TourTarget\(int i\)[\s\S]*?\n    }").Value;
        check("Barra B4: uma página dentro de um grupo fechado leva a visita ao título ou à ficha do grupo",
            tour.Contains("_navGroups.TryGetValue(p.Group, out var g) && g.Head.IsVisible) return g.Head;") && tour.IndexOf("return g.Head;") < tour.IndexOf("return Hero;"), "");
        check("Barra B4: as paragens da barra na visita são páginas do registo (Regions, Accounts)",
            Texts.Tour.Where(s => s.Target.StartsWith("Nav")).All(s => PageRegistry.All.Any(p => p.AutomationId == s.Target)), "");
        // C1 + B5: as fichas com 54 px a 1240 x 800: a conta das linhas só leva o que se vê (9 e não 13)
        var win = Src("Views", "MainWindow.Window.cs");
        check("Barra C1: a altura das fichas conta só as linhas à vista", win.Contains("var others = ShownIn(SideNavTop) + ShownIn(SideNavBottom) - tiles.Count;")
            && win.Contains("p.Children.OfType<UIElement>().Count(c => c.Visibility != Visibility.Collapsed)"), "");
        check("Barra C1: com as 9 linhas à vista a 1240 x 800 as fichas têm os 54 px (com as 13 de antes ficavam abaixo)",
            Math.Min(MainWindow.NavFit(750, 0, 9).Row, MainWindow.NavTileRow) == 54 && MainWindow.NavFit(750, 0, 13).Row < 54, "");
        // C2: nas fichas, a linha da imagem aprovada entre as fixadas e os grupos
        check("Barra C2: nas fichas, uma linha de 1 px em Line, 48 de largura, por baixo das fixadas",
            nav.Contains("else SideNavTop.Children.Add(new Border { Tag = PinnedRuleTag, Height = 1, Width = 48, Background = Ui.Line, Margin = new Thickness(0, PinnedRuleGap, 0, PinnedRuleGap) });")
            && MainWindow.PinnedRuleGap == 8, "");
        check("Barra C2: a linha não conta como uma linha de 54 px; a sua altura sai do espaço, e as fichas ficam com 54 a 1240 x 800",
            win.Contains("if (rule > 0) others--;") && win.Contains("NavFit(SideBar.ActualHeight, UpdateBtnRoom() + rule, tiles.Count + others)")
            && Math.Min(MainWindow.NavFit(750, 17, 9).Row, MainWindow.NavTileRow) == 54, "");
        // C5: a ficha do grupo fechado com a página aberta fica acesa como a página escolhida (como na 1.1.1)
        var light = Regex.Match(nav, @"void LightGroupTile[\s\S]*?\n    }").Value;
        check("Barra C5: a ficha do grupo com a página aberta acende: Surface2, ícone em Accent, nome branco SemiBold",
            nav.Contains("var lit = g == group && head.IsChecked != true && !litInPinned;") && nav.Contains("LightGroupTile(head, lit);")
            && light.Contains("icon.Foreground = Ui.Accent;") && light.Contains("b.Background = (System.Windows.Media.Brush)FindResource(\"Surface2\");")
            && light.Contains("head.Foreground = System.Windows.Media.Brushes.White;") && light.Contains("head.FontWeight = FontWeights.SemiBold;"), "");
        check("Barra C5: apagada, volta ao seu aspeto (o rato e o aberto continuam a mudar a ficha)",
            light.Contains("icon.ClearValue(TextBlock.ForegroundProperty);") && light.Contains("b.ClearValue(Border.BackgroundProperty);")
            && light.Contains("head.ClearValue(ForegroundProperty);") && light.Contains("head.ClearValue(FontWeightProperty);"), "");
        check("Barra C7: abrir a procura (Ctrl+K) fecha o menu das Quick actions",
            Regex.Match(Src("Views", "MainWindow.Search.cs"), @"void OpenSearch\(\)[\s\S]*?\n    }").Value.Contains("QuickMenuBtn.IsChecked = false;"), "");
    }
}
