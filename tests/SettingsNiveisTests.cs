using System.IO;
using System.Text.RegularExpressions;
using SRT;

// Settings em três níveis: as definições da app numa secção de cada vez, as de cada página no painel da página, os módulos à
// parte. Nada sai: cada opção de hoje continua lá, num sítio só.
static class SettingsNiveisTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray()));

    // every option that Settings had, by its name in the XAML
    static readonly string[] Options =
    [
        "LockCs2Box", "UseOffBox", "ProtectOnStartBox", "CleanupBox", "SteamEgressBox", "KeepOffBox", "AutoModeBox", "DataWarnBox",
        "MethodCombo", "OffSecondsBox", "AttemptsBox", "New16Box", "GoodLinkBox", "SwIpBox", "SwAccountBox", "SwRejoinBox", "SwOpenWithBox",
        "HotkeySwitchBox", "HotkeyRejoinBox", "SoundsBox", "OpenWithList", "FlagList", "AutoJoinBox", "ApiKeyPwd", "ApiKeyBox", "LaunchOptsBox",
        "LaunchOptsBtn", "OptStreamer", "AutoStreamerBox", "StatsBox", "StatsSeeBtn", "PartPhoneBox", "PartAccountsBox", "PartConfigsBox",
        "PartProfilesBox", "SideModeBox", "LanguageBox", "StartWithWindowsBox", "CloseToTrayBox", "CheckUpdatesBox", "CountUpdatesBox",
        "TestVersionsBox", "CheckNowBtn",
    ];

    public static void Run(Action<string, bool, string> check)
    {
        var xaml = Src("MainWindow.xaml");
        var start = xaml.IndexOf("x:Name=\"SetGroups\"");
        var end = xaml.IndexOf("x:Name=\"StatusLine\"", start);
        var groups = Regex.Matches(xaml[start..end], "<HeaderedContentControl[^>]*Header=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToList();

        check("Settings em níveis: a app tem 8 secções, pela ordem aprovada",
            MainWindow.SettingsSections.Select(s => s.Name).SequenceEqual(new[] { "General", "Appearance", "Quick actions and keys", "Steam and CS2", "Privacy", "Updates", "Maintenance", "About" }), "");
        // the page panel is one place: a group shown on two pages (Protection on Connection and Servers) lives in it once
        var placed = MainWindow.SettingsSections.SelectMany(s => s.Groups).Concat(MainWindow.ModuleGroups).Concat(MainWindow.PageSettingsGroups.Values.SelectMany(g => g).Distinct()).ToList();
        check("Settings em níveis: cada grupo do Settings tem um sítio só (uma secção, os módulos ou o painel de uma página)",
            groups.Count >= 16 && groups.All(g => placed.Count(p => p == g) == 1) && placed.All(groups.Contains), string.Join(", ", groups.Where(g => placed.Count(p => p == g) != 1)));
        check("Settings em níveis: nenhuma opção de hoje desapareceu, e cada uma existe uma só vez",
            Options.All(o => Regex.Matches(xaml, $"x:Name=\"{o}\"").Count == 1), string.Join(", ", Options.Where(o => Regex.Matches(xaml, $"x:Name=\"{o}\"").Count != 1)));
        check("Settings em níveis: os botões da Maintenance, o tour e o Remove continuam",
            new[] { "Click=\"OpenData_Click\"", "Click=\"OpenFirewall_Click\"", "Click=\"RemoveAll_Click\"", "Click=\"TourAgain_Click\"", "Click=\"CheckNow_Click\"" }.All(xaml.Contains), "");

        // the list: the 8 sections, then the pages' and the modules
        var nav = Regex.Matches(xaml, "Click=\"SetNav_Click\" Tag=\"([^\"]+)\"").Select(m => m.Groups[1].Value);
        check("Settings em níveis: a lista tem as 8 secções", nav.SequenceEqual(MainWindow.SettingsSections.Select(s => s.Name)), string.Join(", ", nav));
        var pages = Regex.Matches(xaml, "Tag=\"([a-z]+)\" Click=\"SetPageNav_Click\"").Select(m => m.Groups[1].Value);
        check("Settings em níveis: por baixo, Page and module settings leva à Connection, Servers, Accounts e Modules",
            pages.SequenceEqual(new[] { "net", "servers", "accounts", "modules" }) && xaml.Contains("Text=\"PAGE AND MODULE SETTINGS\""), "");
        check("Settings em níveis: cada grupo cai na sua secção (Remove Pickroute com a Maintenance, Open with CS2 com o Steam)",
            MainWindow.SectionOf("Remove Pickroute") == "Maintenance" && MainWindow.SectionOf("Open with CS2") == "Steam and CS2"
            && MainWindow.SectionOf("Hotkeys and sounds") == "Quick actions and keys" && MainWindow.SectionOf("Pages") == "Modules"
            && MainWindow.SectionOf("Protection") == null && MainWindow.SectionGroups("Modules").SequenceEqual(new[] { "Pages" }), "");
        check("Settings em níveis: as atualizações saíram do General e o Check now veio para Updates",
            Group(xaml, "Updates").Contains("x:Name=\"CheckUpdatesBox\"") && Group(xaml, "Updates").Contains("x:Name=\"CheckNowBtn\"")
            && !Group(xaml, "General").Contains("CheckUpdatesBox") && Group(xaml, "Appearance").Contains("x:Name=\"SideModeBox\""), "");
        check("Settings em níveis: Privacy diz onde está o Count my daily update check, com um link",
            Group(xaml, "Privacy").Contains("Text=\"Settings > Updates > Count my daily update check: a count per day, with no ID and no IP kept.\""), "");

        // the page level: the panel on the page
        check("Page settings: a Connection tem o que passa pelo telemóvel, a proteção e o Change IP; Servers as Player flags; Accounts a vista",
            MainWindow.PageSettingsGroups["net"].SequenceEqual(new[] { "Protection", "Mobile data", "Change IP" })
            && MainWindow.PageSettingsGroups["servers"].SequenceEqual(new[] { "Protection", "Player flags" }) && MainWindow.PageSettingsGroups["accounts"].SequenceEqual(new[] { "View" })
            && MainWindow.PageOfGroup("Protection") == "net" && MainWindow.PageOfGroup("General") == null, "");
        check("Page settings: as definições da app que mexem na página ficam como links no painel (Configs e Profiles abrem o Settings)",
            MainWindow.PageSettingsAlso["accounts"].SequenceEqual(new[] { "Quick actions and keys", "Steam and CS2", "Privacy" })
            && !MainWindow.PageSettingsGroups.ContainsKey("configs") && MainWindow.PageSettingsAlso["configs"][0] == "Steam and CS2"
            && MainWindow.PageSettingsAlso.Values.SelectMany(v => v).All(s => MainWindow.SectionGroups(s) != null), "");
        var ctor = Src("MainWindow.xaml.cs");
        check("Page settings: os grupos da página vão para o painel antes de traduzir os textos",
            ctor.IndexOf("MovePageGroups();") > ctor.IndexOf("InitializeComponent();") && ctor.IndexOf("MovePageGroups();") < ctor.IndexOf("Loc.Apply(this);"), "");
        var panel = Regex.Match(xaml, "<Border x:Name=\"PagePanel\"[\\s\\S]*?<!-- Toast -->").Value;
        check("Page settings: o painel abre na página, fechado por defeito, com X, os grupos e os links para o Settings",
            panel.Contains("Visibility=\"Collapsed\"") && panel.Contains("x:Name=\"PagePanelGroups\"") && panel.Contains("Click=\"PagePanelClose_Click\"")
            && panel.Contains("x:Name=\"PagePanelLinks\""), "");
        check("Page settings: a página por trás escurece enquanto o painel está aberto, e um clique nela fecha-o",
            xaml.Contains("<Border x:Name=\"PagePanelShade\" Grid.Row=\"1\" Background=\"#80000000\" Visibility=\"{Binding Visibility, ElementName=PagePanel}\"")
            && xaml.Contains("MouseLeftButtonDown=\"PagePanelShade_Down\"") && xaml.IndexOf("x:Name=\"PagePanelShade\"") < xaml.IndexOf("x:Name=\"PagePanel\" ")
            && Src("Views", "MainWindow.PagePanel.cs").Contains("void PagePanelShade_Down(object sender, System.Windows.Input.MouseButtonEventArgs e) { ClosePagePanel(); e.Handled = true; }"), "");
        check("About: os links têm contorno de botão e o Remove Pickroute… é vermelho, como no Maintenance",
            !Group(xaml, "About").Contains("StaticResource LinkBtn") && Group(xaml, "About").Contains("Style=\"{StaticResource Danger}\" Margin=\"24,0,0,0\" VerticalAlignment=\"Center\" Tag=\"Maintenance\""), "");
        check("Page settings: Esc fecha o painel (não com um diálogo por cima), e mudar de página fecha-o",
            MainWindow.PagePanelEsc(true, false, System.Windows.Input.Key.Escape) && !MainWindow.PagePanelEsc(true, true, System.Windows.Input.Key.Escape)
            && !MainWindow.PagePanelEsc(false, false, System.Windows.Input.Key.Escape) && MainWindow.PanelStays("net", "Connection")
            && !MainWindow.PanelStays("net", "Servers") && !MainWindow.PanelStays(null, "Connection")
            && Src("Views", "MainWindow.Window.cs").Contains("if (!PanelStays(_panelPage, id)) ClosePagePanel();"), "");
        var find = Src("Views", "MainWindow.SettingsFind.cs");
        check("Page settings: Find a setting e Ctrl+K encontram também as opções das páginas e abrem-nas no painel",
            find.Contains("foreach (var g in AllSettingGroups())") && find.Contains("OpenPagePanel(PageOfGroup(name));")
            && Src("Views", "MainWindow.Search.cs").Contains("d != PagePanelGroups"), "");

        // About: "is it safe?" in one place, each line checkable outside the app
        var about = Group(xaml, "About");
        check("About: versão e canal, onde está, e as linhas de \"é seguro?\" pela ordem do que preocupa primeiro",
            new[] { "What it does as admin", "What it changed on this PC", "Source code", "Build attestation", "VirusTotal", "License", "How to uninstall" }
                .Select(t => about.IndexOf($"Text=\"{t}\"")).Aggregate((ok: true, at: -1), (a, i) => (a.ok && i > a.at, i)).ok
            && about.Contains("x:Name=\"AboutVersion\"") && about.Contains("Not open source: all rights reserved.") && about.Contains("No Authenticode signature"), "");
        check("About: See all abre o que a app mudou, e o uninstall leva ao Remove da Maintenance",
            about.Contains("Click=\"AppChanges_Click\" Content=\"See all\"") && about.Contains("Tag=\"Maintenance\" Click=\"SetSectionLink_Click\""), "");
        check("About: a versão diz o canal (1.1.2 estável, 1.2.0-beta.1 de teste)",
            MainWindow.AboutVersionText("1.1.2+abc", false).EndsWith("1.1.2 · stable") && MainWindow.IsTestBuild("1.2.0-beta.1") && !MainWindow.IsTestBuild("1.1.2+abc")
            && MainWindow.AboutPlaceText(@"C:\Program Files\Pickroute\Pickroute.exe", true).Contains(@"C:\Program Files\Pickroute"), "");
        check("About: o demo (capturas, site) mostra a pasta de instalação normal, nunca a do PC onde foi feito",
            MainWindow.DemoExe == @"C:\Program Files\Pickroute\Pickroute.exe" && Src("Views", "MainWindow.About.cs").Contains("var exe = _demo ? DemoExe : Environment.ProcessPath"), "");
        check("About: os links só abrem as páginas do projeto e o VirusTotal, e o VirusTotal leva o hash deste ficheiro",
            MainWindow.AboutUrlOk("https://github.com/Sepd0x/pickroute/attestations") && !MainWindow.AboutUrlOk("https://github.com/someone/else")
            && !MainWindow.AboutUrlOk("http://github.com/Sepd0x/pickroute") && MainWindow.AboutUrlOk(MainWindow.VirusTotalUrl("AB12"))
            && MainWindow.VirusTotalUrl("AB12") == "https://www.virustotal.com/gui/file/ab12"
            && Regex.Matches(about, "Tag=\"(https://[^\"]+)\"").All(m => MainWindow.AboutUrlOk(m.Groups[1].Value)), "");

        // Accounts: Table | Cards with their names, and the View in Page settings
        check("Accounts: Table e Cards com nome (não dois ícones) e a vista Automatic, Always table ou Always cards no Page settings",
            xaml.Contains("x:Name=\"AccTableBtn\"") && xaml.Contains("Content=\"Table\"") && xaml.Contains("x:Name=\"AccCardsBtn\"") && xaml.Contains("Content=\"Cards\"")
            && !xaml.Contains("AccViewSwitch") && Group(xaml, "View").Contains("<ComboBoxItem Content=\"Always table\"/>"), "");
        check("Accounts: a vista do Page settings guarda o mesmo que os botões (null, rows, cards)",
            MainWindow.AccViewOf(0) == null && MainWindow.AccViewOf(1) == "rows" && MainWindow.AccViewOf(2) == "cards"
            && Enumerable.Range(0, 3).All(i => MainWindow.AccViewIndex(MainWindow.AccViewOf(i)) == i)
            && MainWindow.ShowRows(3, MainWindow.AccViewOf(1)) && !MainWindow.ShowRows(30, MainWindow.AccViewOf(2)), "");

        // Texts that pointed at the old place: a page's own group is "Connection > Page settings > X" (or "Page settings > X" on
        // the page itself), the pages on and off are "Settings > Modules"
        var langs = new[] { "pt-BR", "es", "ru", "tr" }.ToDictionary(c => c, c => System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(Src("Lang", c + ".json")));
        var old = new Regex("Settings > (Protection|Mobile data|Change IP|Player flags|Pages|Use the app with protection off)");
        var code = string.Join("\n", Directory.GetFiles(Path.Combine(SecurityTests.Repo(), "src"), "*.*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".cs") || f.EndsWith(".xaml")) && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && !f.Contains("Privado"))
            .Select(f => string.Join("\n", File.ReadAllLines(f).Where(l => !l.TrimStart().StartsWith("//") && !l.TrimStart().StartsWith("///") && !l.TrimStart().StartsWith("<!--")))));
        var stale = langs["pt-BR"].Keys.Where(k => old.IsMatch(k)).Concat(old.Matches(code).Select(m => m.Value)).Distinct().ToList();
        check("Textos: nenhum texto aponta para um grupo de página no Settings (Protection, Mobile data, Change IP, Player flags, Pages)",
            stale.Count == 0, string.Join(" | ", stale));
        var moved = langs["pt-BR"].Keys.Where(k => k.Contains("Page settings > ")).ToList();
        check("Textos: os que apontam para o Page settings dizem-no nas 4 línguas (Configurações da página, Configuración de la página, ...)",
            moved.Count >= 10 && moved.All(k => langs["pt-BR"][k].Contains("Configurações da página > ") && langs["es"][k].Contains("Configuración de la página > ")
                && langs["ru"][k].Contains("Настройки страницы > ") && langs["tr"][k].Contains("Sayfa ayarları > ")),
            string.Join(" | ", moved.Where(k => !langs["pt-BR"][k].Contains("Configurações da página > "))));
        var names = new[] { "Protection", "Mobile data", "Change IP", "Turn off protection when closing the app", "Use the app with protection off", "Modules", "Privacy" };
        check("Textos: o Open Settings de um aviso abre o sítio novo (Connection > Page settings > X, Page settings > X, Settings > Modules)",
            MainWindow.SettingsLinkIn("To change it: Connection > Page settings > Protection > Turn off protection when closing the app.", names) == "Protection"
            && MainWindow.SettingsLinkIn("(Connection > Page settings > Mobile data).", names) == "Mobile data"
            && MainWindow.SettingsLinkIn("Turn it on (or Page settings > Use the app with protection off).", names) == "Use the app with protection off"
            && MainWindow.SettingsLinkIn("Idle and Achievements are off in Settings > Modules.", names) == "Modules"
            && MainWindow.SettingsLinkIn("Open Windows Settings > Privacy & security.", names) == null, "");
    }

    // the body of a group, from its header to the next group
    static string Group(string xaml, string header)
    {
        var i = xaml.IndexOf($"Header=\"{header}\"");
        if (i < 0) return "";
        var j = xaml.IndexOf("<HeaderedContentControl", i + 1);
        return j < 0 ? xaml[i..] : xaml[i..j];
    }
}
