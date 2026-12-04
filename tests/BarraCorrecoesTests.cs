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
    }
}
