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
        "TestVersionsBox", "CheckNowBtn", "AutoUpdateRadio", "AskUpdateRadio",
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
            && MainWindow.SectionOf("Protection") == null && MainWindow.SectionGroups("Modules").SequenceEqual(new[] { "Pages", "More pages" }), "");
        check("Settings em níveis: as atualizações saíram do General e o Check now veio para Updates",
            Group(xaml, "Updates").Contains("x:Name=\"CheckUpdatesBox\"") && Group(xaml, "Updates").Contains("x:Name=\"CheckNowBtn\"")
            && !Group(xaml, "General").Contains("CheckUpdatesBox") && Group(xaml, "Appearance").Contains("x:Name=\"SideModeBox\""), "");
        check("Settings em níveis: Privacy diz onde está o Count daily update checks, com um link",
            Group(xaml, "Privacy").Contains("Text=\"Settings > Updates > Count daily update checks: an anonymous signal with no ID.\""), "");

        // the page level: the panel on the page
        check("Page settings: a Connection tem o que passa pelo telemóvel, a proteção e o Change IP; Servers as Player flags; Accounts a vista e os drops semanais",
            MainWindow.PageSettingsGroups["net"].SequenceEqual(new[] { "Protection", "Mobile data", "Change IP" })
            && MainWindow.PageSettingsGroups["servers"].SequenceEqual(new[] { "Protection", "Player flags" }) && MainWindow.PageSettingsGroups["accounts"].SequenceEqual(new[] { "View", "Weekly drops" })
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
        check("About: os links têm contorno de botão e o Undo system changes… é vermelho, como o Remove no Maintenance",
            !Group(xaml, "About").Contains("StaticResource LinkBtn") && Group(xaml, "About").Contains("x:Name=\"UndoSystemBtn\" DockPanel.Dock=\"Right\" Style=\"{StaticResource Danger}\""), "");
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
            new[] { "What it does as admin", "What it changed on this PC", "Check this file", "Source code", "Build attestation", "VirusTotal", "License", "How to uninstall" }
                .Select(t => about.IndexOf($"Text=\"{t}\"")).Aggregate((ok: true, at: -1), (a, i) => (a.ok && i > a.at, i)).ok
            && about.Contains("x:Name=\"AboutVersion\"") && about.Contains("Not open source: all rights reserved.") && about.Contains("No Authenticode signature"), "");
        // One section at a time won the tie (a second opinion): it opens where you left it, and the page links say they go elsewhere
        check("Settings: abre na última secção aberta, também depois de reiniciar; o demo e uma secção que já não existe abrem na General",
            MainWindow.LastSection("Updates", false) == "Updates" && MainWindow.LastSection("Modules", false) == "Modules"
            && MainWindow.LastSection("Updates", true) == "General" && MainWindow.LastSection("Pages", false) == "General" && MainWindow.LastSection(null, false) == "General"
            && Src("Views", "MainWindow.Settings.cs").Contains("if (!_demo && _s.SettingsSection != name) { _s.SettingsSection = name; SaveSettings(); }")
            && new Settings().SettingsSection == null, "");
        var pageNav = Regex.Matches(xaml, "<Button Style=\"\\{StaticResource SetFoundItem\\}\" Tag=\"(\\w+)\" Click=\"SetPageNav_Click\"[\\s\\S]*?</Button>")
            .ToDictionary(m => m.Groups[1].Value, m => m.Value);
        // A linha do que lá está parte em duas quando não cabe (cortada, perdia "Change IP" já em inglês; o polaco e o russo são maiores)
        check("Settings: os itens das páginas têm a marca de abrir noutro sítio e a linha parte em vez de cortar; o Modules (abre aqui) não tem",
            new[] { "net", "servers", "accounts" }.All(p => pageNav[p].Contains("Text=\"&#xE8A7;\"") && pageNav[p].Contains("TextWrapping=\"Wrap\"") && !pageNav[p].Contains("TextTrimming"))
            && !pageNav["modules"].Contains("&#xE8A7;") && xaml.Contains("<ColumnDefinition Width=\"*\" MaxWidth=\"850\"/>"), "");

        // Project config: the news switch next to the update check, and About says what the project can turn off (as the README does)
        var updates = Group(xaml, "Updates");
        check("Project news: interruptor em Settings > Updates, o último (a seguir ao Check now), ligado ao _s.ProjectNews e à faixa",
            updates.IndexOf("x:Name=\"ProjectNewsBox\"") > updates.IndexOf("x:Name=\"CheckNowBtn\"") && updates.IndexOf("x:Name=\"CheckNowBtn\"") > 0
            && updates.Contains("Click=\"ProjectNews_Click\"") && updates.Contains("Text=\"Project news\"")
            && Regex.IsMatch(Src("Views", "MainWindow.ProjectConfig.cs"), @"_s\.ProjectNews = ProjectNewsBox\.IsChecked == true;\s*SaveSettings\(\);[\s\S]{0,200}ShowProjectBand\(\);")
            && new Settings().ProjectNews, "");
        check("About: diz o que o projeto pode desligar, nunca ligar (a mesma lista do README), sem botão",
            about.Contains("Text=\"What the project can turn off\"")
            && about.Contains("If a part breaks for everyone, the project can turn it off (Idle, Achievements, Discord, Feature ideas, crash reports, applying crosshairs, CS2 match info, Automations or Steam cleanup) and show a notice. It can't turn anything on, and never touches protection, routes or the firewall.")
            && File.ReadAllText(Path.Combine(SecurityTests.Repo(), "README.md")).Contains("Idle, Achievements, Discord, Feature ideas, crash reports, applying crosshairs"), "");
        check("About: See all abre o que a app mudou; o uninstall diz onde está o Remove (Maintenance) e a License onde está o ficheiro",
            about.Contains("Click=\"AppChanges_Click\" Content=\"See all\"") && about.Contains("Remove Pickroute, at the end of Maintenance")
            && about.Contains("The LICENSE file is next to the source on GitHub."), "");
        check("About: no máximo 7 coisas para carregar (com Check this file e Undo system changes)",
            Regex.Matches(about, "<(Button|CheckBox|TextBox|ComboBox)\\b").Count <= 7, Regex.Matches(about, "<Button\\b").Count.ToString());

        // Check this file: the signature first, then the hash; a key made here (the build's key is never in the tests)
        using (var key = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256))
        {
            var pub = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
            var mine = new string('a', 64);
            byte[] Sha(string h) => System.Text.Encoding.UTF8.GetBytes(h + "  Pickroute.exe\n");
            string Sign(string v, byte[] f) => Convert.ToBase64String(key.SignData(SRT.Core.Updater.SignedMessage(v, f),
                System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.DSASignatureFormat.Rfc3279DerSequence));
            var good = Sha(mine);
            var other = Sha(new string('b', 64));
            check("Check this file: o hash da release assinado e igual é oficial; assinado e diferente é outro ficheiro; sem assinatura não compara",
                SRT.Core.FileCheck.Verdict(mine, "1.2.0", good, Sign("1.2.0", good), pub) == SRT.Core.FileCheckResult.Official
                && SRT.Core.FileCheck.Verdict(mine.ToUpperInvariant(), "1.2.0+abc", good, Sign("1.2.0", good), pub) == SRT.Core.FileCheckResult.Official
                && SRT.Core.FileCheck.Verdict(mine, "1.2.0", other, Sign("1.2.0", other), pub) == SRT.Core.FileCheckResult.Different
                && SRT.Core.FileCheck.Verdict(mine, "1.2.0", good, Sign("1.1.0", good), pub) == SRT.Core.FileCheckResult.NotSigned
                && SRT.Core.FileCheck.Verdict(mine, "1.2.0", good, "", pub) == SRT.Core.FileCheckResult.NotSigned
                && SRT.Core.FileCheck.Verdict(mine, "1.2.0", good, Sign("1.2.0", good), "") == SRT.Core.FileCheckResult.NotSigned, "");
        }
        check("Check this file: pede o .sha256 da release desta versão no GitHub do projeto, e cada resultado tem a sua frase",
            SRT.Core.FileCheck.ShaUrl("1.2.0+abc") == "https://github.com/Sepd0x/pickroute/releases/download/v1.2.0/Pickroute.exe.sha256"
            && Enum.GetValues<SRT.Core.FileCheckResult>().Select(r => SRT.Core.FileCheck.Text(r, "1.2.0")).Distinct().Count() == 5
            && SRT.Core.FileCheck.Text(SRT.Core.FileCheckResult.Official, "1.2.0").Contains("not that any program is risk-free")
            && MainWindow.FileCheckBrush(SRT.Core.FileCheckResult.Official) == "Good" && MainWindow.FileCheckBrush(SRT.Core.FileCheckResult.Different) == "Bad"
            && MainWindow.FileCheckBrush(SRT.Core.FileCheckResult.NoNetwork) == "Muted"
            && about.Contains("x:Name=\"AboutCheckFileBtn\" DockPanel.Dock=\"Right\" Style=\"{StaticResource Primary}\""), "");
        check("Check this file: 404 é sem release, sem rede é sem rede (nada se instala nem se envia)",
            SRT.Core.FileCheck.Run(new string('a', 64), "1.2.0", new FixedAnswer(System.Net.HttpStatusCode.NotFound)).GetAwaiter().GetResult() == SRT.Core.FileCheckResult.NoRelease
            && SRT.Core.FileCheck.Run(new string('a', 64), "1.2.0", new FixedAnswer(null)).GetAwaiter().GetResult() == SRT.Core.FileCheckResult.NoNetwork, "");

        // Undo system changes: the question says what goes, protection and what stays; nothing comes back by itself
        var aboutCs = Src("Views", "MainWindow.About.cs");
        check("Undo system changes: botão vermelho no fim da linha do What it changed, e a pergunta diz o que sai, a proteção e o que fica",
            Regex.IsMatch(about, "x:Name=\"UndoSystemBtn\" DockPanel.Dock=\"Right\" Style=\"\\{StaticResource Danger\\}\"[^>]*Click=\"UndoSystem_Click\"")
            && about.IndexOf("x:Name=\"UndoSystemBtn\"") < about.IndexOf("Content=\"See all\"")
            && MainWindow.UndoSystemText(true).Contains("Protection turns off now") && !MainWindow.UndoSystemText(false).Contains("Protection turns off now")
            && MainWindow.UndoSystemText(false).Contains("regions you blocked") && MainWindow.UndoSystemText(false).Contains("Stays: your accounts")
            && aboutCs.Contains("Ask(Loc.T(\"Undo system changes?\"), UndoSystemText(_protOn), Loc.T(\"Undo system changes\"), danger: true)"), "");
        check("Undo system changes: proteção desligada, regiões permitidas, RestoreAll sem regiões, tarefa fora, sem proteção ao abrir; nada volta até ligar a proteção",
            aboutCs.Contains("await TurnProtectionOff(ask: false);") && aboutCs.Contains("keepRegions: false") && aboutCs.Contains("await Autostart.TurnOff()")
            && aboutCs.Contains("_s.ProtectOnStart = false;") && aboutCs.Contains("state.Settings.BlockedRegions = new();") && aboutCs.Contains("_s.SystemUndone = true;")
            && aboutCs.IndexOf("_s.SystemUndone = true;") < aboutCs.IndexOf("await TurnProtectionOff(ask: false);")
            && Src("Views", "MainWindow.Kick.cs").Contains("if (_demo || _restored || _s.SystemUndone) return;")
            && Src("Views", "MainWindow.Protection.cs").Contains("if (_s.SystemUndone) { _s.SystemUndone = false; SaveSettings(); }")
            && !new Settings().SystemUndone, "");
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
        var langs = LocTests.Translated.ToDictionary(c => c, c => System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(Src("Lang", c + ".json")));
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

    /// <summary>GitHub's answer for Check this file: a status for every request, or (null) no network at all.</summary>
    sealed class FixedAnswer(System.Net.HttpStatusCode? status) : System.Net.Http.HttpMessageHandler
    {
        protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request, CancellationToken ct) =>
            status is { } s ? Task.FromResult(new System.Net.Http.HttpResponseMessage(s)) : throw new System.Net.Http.HttpRequestException("no network");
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
