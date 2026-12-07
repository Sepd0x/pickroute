using System.IO;
using System.Text.RegularExpressions;
using SRT;
using SRT.Core;

// As páginas dos módulos: as peças comuns no Theme.xaml (zona, bloco de erro, vazio centrado, confirmação no ecrã) e a página
// Crosshairs (src/Views/MainWindow.Crosshairs.cs): colar um código, From an account…, a lista, Apply to accounts e o vazio.
static class PaginasModulosTests
{
    static string Repo(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo() }.Concat(p).ToArray())).Replace("\r\n", "\n");

    /// <summary>The page's frame 24,16,24,18 on its content and none on the ScrollViewer: the list runs down to the status bar (no slice cut over it).</summary>
    static bool Framed(string page, string scroll) =>
        Regex.IsMatch(page, $@"<ScrollViewer x:Name=""{scroll}"" Padding=""0"" VerticalScrollBarVisibility=""Auto"">\s*(<!--[^>]*-->\s*)?<StackPanel TextElement\.FontSize=""13"" Margin=""24,16,24,18"">");

    public static void Run(Action<string, bool, string> check)
    {
        var theme = Repo("src", "Theme.xaml");
        var xaml = Repo("src", "MainWindow.xaml");
        var design = Repo("docs", "DESIGN.md");
        var code = Repo("src", "Views", "MainWindow.Crosshairs.cs");
        string Style(string key) => Regex.Match(theme, $@"<Style x:Key=""{key}""[\s\S]*?</Style>").Value;
        bool Has(string style, params string[] setters) => setters.All(s => style.Contains(s));

        // ---------------- as peças comuns (como o CSS das imagens aprovadas: .zone, .errb, .emptyc, .opts/.opt, .ask.danger)
        check("Módulos: a zona tem título 14 Display SemiBold, contagem mono Faint e a linha por baixo",
            Has(Style("Zone"), "Value=\"28\"", "Value=\"0,20,0,0\"", "Value=\"0,0,0,6\"", "Value=\"{StaticResource Line}\"", "Value=\"0,0,0,1\"")
            && Has(Style("ZoneTitle"), "DisplayFont", "Value=\"14\"", "SemiBold") && Has(Style("ZoneCount"), "Mono", "Value=\"11.5\"", "Faint", "Value=\"8,0,0,0\""), "");
        check("Módulos: o bloco de erro é Field com o vermelho a 35 % à volta, cantos 8, título vermelho",
            theme.Contains("<SolidColorBrush x:Key=\"BadLine\" Color=\"#59EF6461\"/>")
            && Has(Style("ErrorBlock"), "Value=\"16,14\"", "Value=\"{StaticResource Field}\"", "Value=\"{StaticResource BadLine}\"", "<Setter Property=\"CornerRadius\" Value=\"8\"/>")
            && Has(Style("ErrorTitle"), "Value=\"14\"", "Value=\"{StaticResource Bad}\"") && Has(Style("ErrorText"), "Value=\"12.5\"", "Muted", "Value=\"0,3,0,12\""), "");
        check("Módulos: o vazio é centrado, 520 no máximo, 110 por cima, título 16 e a lista de entradas com as linhas",
            Has(Style("EmptyCentre"), "Value=\"520\"", "Value=\"0,110,0,0\"", "Value=\"Center\"") && Has(Style("EmptyTitle"), "Value=\"16\"", "TextAlignment")
            && Has(Style("EmptyText"), "Value=\"13\"", "Value=\"0,6,0,16\"") && Has(Style("EmptyOpts"), "Value=\"0,1,0,0\"", "Line")
            && Has(Style("EmptyOpt"), "Value=\"0,10\"", "LineSoft", "Value=\"0,0,0,1\""), "");
        check("Módulos: a confirmação no ecrã é Field com LineStrong, a de perigo com o vermelho a 50 %",
            theme.Contains("<SolidColorBrush x:Key=\"BadAskLine\" Color=\"#80EF6461\"/>") && Has(Style("Ask"), "Value=\"12,10\"", "Field", "LineStrong", "Value=\"8\"")
            && Style("AskDanger").Contains("BasedOn=\"{StaticResource Ask}\"") && Style("AskDanger").Contains("BadAskLine"), "");
        check("Módulos: o DESIGN.md tem as regras do erro, do vazio, da zona e da pergunta no ecrã",
            design.Contains("An error on a page is") && design.Contains("An empty page is") && design.Contains("A zone is") && design.Contains("A question asked on the page")
            && design.Contains("| Crosshairs | `PageCrosshairs` |") && design.Contains("- **Crosshairs:**"), "");

        // ---------------- o registo e a navegação
        var xh = PageRegistry.Find("Crosshairs");
        check("Crosshairs: no grupo CS2, a seguir a Configs, com o seu módulo e ícone", xh != null && xh.Group == NavGroup.CS2 && xh.Order == 1
            && xh.Module == "pickroute.crosshairs" && xh.Glyph == ((char)0xE710).ToString() && xh.AutomationId == "NavCrosshairs" && xh.Translated, "");
        var nav = Repo("src", "Views", "MainWindow.Nav.cs");
        check("Crosshairs: PageOf e ShowPage abrem-na", nav.Contains("\"Crosshairs\" => PageCrosshairs") && nav.Contains("RadioButton NavCrosshairs => NavOf(\"Crosshairs\");")
            && Repo("src", "Views", "MainWindow.Window.cs").Contains("if (id == \"Crosshairs\") ShowCrosshairs();"), "");
        int At(string s) => xaml.IndexOf(s, StringComparison.Ordinal);
        check("Crosshairs: o XAML fica entre Profiles e Log", At("x:Name=\"PageProfiles\"") < At("x:Name=\"PageCrosshairs\"") && At("x:Name=\"PageCrosshairs\"") < At("x:Name=\"PageLog\""), "");
        check("Crosshairs: Page settings abre o Steam and CS2 (Steam e Open with CS2)", MainWindow.PageSettingsAlso["crosshairs"].SequenceEqual(new[] { "Steam and CS2" }) && xaml.Contains("Tag=\"crosshairs\" Content=\"Page settings\""), "");

        // ---------------- a página (as medidas das imagens aprovadas)
        // até à página seguinte (Achievements)
        var page = xaml.Substring(At("x:Name=\"PageCrosshairs\""), At("x:Name=\"PageAchievements\"") - At("x:Name=\"PageCrosshairs\""));
        check("Crosshairs: moldura 24,16,24 e os 18 de baixo no conteúdo (a lista corre até à barra), Add crosshair a azul, a barra com a procura de 200, From an account… e ⋯",
            Framed(page, "XhScroll") && Regex.IsMatch(page, @"x:Name=""XhAddBtn""[^>]*Style=""\{StaticResource PrimaryFill\}""")
            && page.Contains("<Grid Width=\"200\">") && page.Contains("Tag=\"Search crosshairs\"") && page.Contains("Content=\"From an account…\"")
            && page.Contains("Header=\"Import a list…\"") && page.Contains("Header=\"Export the list…\""), "");
        check("Crosshairs: colunas 50 | nome | código 220 | Apply… (partilhada) | 36 | 30, linhas de 54 com a mira a 36",
            Regex.Matches(page, @"<ColumnDefinition Width=""50""/>\s*<ColumnDefinition Width=""\*""/>\s*<ColumnDefinition Width=""220""/>\s*<ColumnDefinition Width=""Auto"" SharedSizeGroup=""XhApply""/>\s*<ColumnDefinition Width=""36""/>\s*<ColumnDefinition Width=""30""/>").Count == 2
            && page.Contains("<Setter Property=\"Height\" Value=\"54\"/>") && page.Contains("<Image Source=\"{Binding Image}\" Width=\"36\" Height=\"36\""), "");
        check("Crosshairs: o ⋯ da linha tem Rename, Copy code, Copy console commands e Remove em último",
            Regex.IsMatch(page, @"Header=""Rename…""[\s\S]*Header=""Copy code""[\s\S]*Header=""Copy console commands""[\s\S]*<Separator/>\s*<MenuItem Header=""Remove"""), "");
        check("Crosshairs: Apply to accounts é o painel de 440 da direita, com os três grupos e Apply to N accounts",
            page.Contains("<Grid x:Name=\"XhApplyPanel\" Width=\"440\" HorizontalAlignment=\"Right\"") && page.Contains("Text=\"Can change\"") && page.Contains("Text=\"Already has it\"")
            && page.Contains("Text=\"Needs one CS2 launch\"") && Regex.IsMatch(page, @"x:Name=""XhApplyBtn"" Style=""\{StaticResource PrimaryFill\}"""), "");
        check("Crosshairs: o vazio usa as peças comuns, com as três entradas",
            page.Contains("Style=\"{StaticResource EmptyCentre}\"") && page.Contains("Style=\"{StaticResource EmptyOpts}\"") && Regex.Matches(page, @"Style=""\{StaticResource EmptyOpt\}""").Count == 3
            && page.Contains("Text=\"Paste a code\"") && page.Contains("Content=\"Import a list…\""), "");
        check("Crosshairs: com o CS2 aberto, Apply to accounts espera", page.Contains("Text=\"Apply to accounts waits until CS2 closes, then applies by itself.\"")
            && code.Contains("XhCs2Note.Visibility = cs2 && !empty"), "");
        check("Configs: o ⋯ de cada conta guarda a mira na lista e copia o código", xaml.Contains("Header=\"Save crosshair to library\" Tag=\"&#xE710;\" Click=\"CfgRowSaveXh_Click\"")
            && xaml.Contains("Header=\"Copy crosshair code\" Tag=\"&#xE8C8;\" Click=\"CfgRowCopyXh_Click\""), "");
        check("Crosshairs: as capturas pedem a página", Repo("tools", "shots.mjs").Contains("crosshairs: 'crosshairs'"), "");

        // ---------------- colar um código
        const string cs2 = "CSvbPubOq37zTGqtsPTP5QTrp5CB4xFXiKRLfzJsm49ZRe", old = "CSGO-MnUCC-89iG7-2cVar-wy7Yn-amCpF";
        var (c1, e1, v1) = MainWindow.XhPasteCheck(cs2);
        check("Colar: um código do CS2 entra como está", c1 == cs2 && e1 == null && !v1, $"{c1} {e1}");
        var (c2, e2, v2) = MainWindow.XhPasteCheck("k1ng's crosshair: " + old + " gl");
        check("Colar: a mensagem inteira serve, e o código antigo passa a CS2", c2 != null && CrosshairCode.IsCs2(c2) && e2 == null && v2
            && CrosshairCode.Decode(c2).Gap == CrosshairCode.ToCs2(CrosshairCode.Decode(old)).Gap, $"{c2} {e2}");
        check("Colar: um código cortado diz que está cortado (CSGO e CS2)",
            MainWindow.XhPasteCheck("CSGO-VbOad-mY3Fr-SNbeB-YQtG").Error == "This old CSGO code is cut short: it is CSGO- and five groups of 5 letters."
            && MainWindow.XhPasteCheck(cs2[..30]).Error == "This code is cut short: a CS2 crosshair code is CS and 44 letters.", "");
        check("Colar: texto sem código diz onde começa; vazio não diz nada; CS2 numa frase não é um código cortado",
            MainWindow.XhPasteCheck("hello there").Error == "No crosshair code in this text. It starts with CS or CSGO-."
            && MainWindow.XhPasteCheck("  ") == (null, null, false) && MainWindow.XhPasteCheck("my CS2 crosshair").Error.StartsWith("No crosshair code"), "");
        check("Colar: o nome vem das palavras à volta do código", MainWindow.XhNameFrom("k1ng's crosshair: " + old, old) == "k1ng's crosshair"
            && MainWindow.XhNameFrom(old, old) == "Crosshair" && MainWindow.XhNameFrom(new string('a', 50) + " " + old, old) == "Crosshair", "");

        // ---------------- Apply to accounts: os três grupos
        var x = CrosshairCode.Decode(cs2);
        var conv = Cs2Config.Crlf("\"config\"\n{\n\t\"convars\"\n\t{\n\t\t\"sensitivity\"\t\t\"1.25\"\n\t}\n}\n");
        var put = CrosshairCode.Apply(conv, x);
        CfgSet Set(string text) { var s = new CfgSet(); if (text != null) s.Files[CfgPart.Convars] = text; return s; }
        check("Aplicar: sem ficheiro de definições precisa de abrir o CS2; com a mira já tem; o resto pode mudar",
            put != null && MainWindow.XhFitOf(Set(null), x) == MainWindow.XhFit.NeedsLaunch && MainWindow.XhFitOf(Set(put), x) == MainWindow.XhFit.Has
            && MainWindow.XhFitOf(Set(conv), x) == MainWindow.XhFit.Can, "");
        check("Aplicar: o rodapé diz quantas mudam, o backup e o Undo last sync", MainWindow.XhApplyHint(3, false) == ("3 accounts will change.", " A backup is made first: Configs > Undo last sync takes it back.")
            && MainWindow.XhApplyHint(1, false).Lead == "1 account will change." && MainWindow.XhApplyHint(2, true).Tail.Contains("CS2 is open")
            && MainWindow.XhApplyButton(3) == "Apply to 3 accounts" && MainWindow.XhApplyButton(0) == "Apply", "");
        check("Aplicar: o aviso no fim diz o que aconteceu", MainWindow.XhAppliedText("drift", 3, 0, 0) == "drift is on 3 accounts. Configs > Undo last sync takes it back."
            && MainWindow.XhAppliedText("drift", 0, 2, 0).StartsWith("CS2 is open") && MainWindow.XhAppliedText("drift", 2, 0, 1).StartsWith("Some accounts"), "");
        check("Aplicar: com conta a mudar, vai pelo ApplyCrosshair (backup e Undo last sync) e o relatório da Configs",
            code.Contains("Cfg.ApplyCrosshair(r.Code, targets, NewSyncId(), r.Name)") && code.Contains("ReportCfg(results, CfgTrigger.Crosshair, false, jobs);"), "");

        // ---------------- o resumo, a procura, importar e exportar
        check("Página: o resumo diz guardadas, contas e o CS2", MainWindow.XhSummaryParts(6, 6, false).SequenceEqual(new[] { "6 saved", "6 accounts", "CS2 closed" })
            && MainWindow.XhSummaryParts(6, 1, true)[2] == "CS2 open" && MainWindow.XhSummaryParts(0, 6, false).SequenceEqual(new[] { "None saved yet", "6 accounts" }), "");
        var row = new XhRow { Name = "drift", Summary = "length 5 · gap 1", Code = cs2 };
        check("Página: a procura vê o nome, a linha e o código", MainWindow.XhMatches(row, "DRI") && MainWindow.XhMatches(row, "gap 1") && MainWindow.XhMatches(row, "CSvb")
            && !MainWindow.XhMatches(row, "vanta") && MainWindow.XhMatches(row, " "), "");
        var json = MainWindow.XhListJson(new[] { new SavedCrosshair { Name = "drift", Code = cs2, From = "nightfall" }, new SavedCrosshair { Name = "old", Code = old } });
        var back = MainWindow.XhParseList(json);
        check("Exportar e importar: nomes e códigos voltam, sem o nome da conta", back.SequenceEqual(new[] { ("drift", cs2), ("old", old) }) && !json.Contains("nightfall"), json);
        var lines = MainWindow.XhParseList((char)0xFEFF + "main: " + cs2 + "\r\nnothing here\r\n" + old + "\r\nCSGO-VbOad-mY3Fr\n");
        check("Importar: um texto com um código por linha também serve", lines.Count == 2 && lines[0] == ("main", cs2) && lines[1] == ("Crosshair", old), string.Join(";", lines));
        check("Importar: JSON partido ou vazio não dá nada", MainWindow.XhParseList("[{\"name\":1}]").Count == 0 && MainWindow.XhParseList("").Count == 0 && MainWindow.XhParseList(null).Count == 0, "");

        Achievements(check, xaml, design);
        Idle(check, xaml, design);
        NetworkTestPage(check, xaml, design);
        Criticos(check, xaml);
        EsconderRede(check, xaml);
    }

    // Hide usernames: o Show all dos Checks da Connection e o do Network test tapam o IP local e o nome do hotspot (ChecksView.Hidden)
    static void EsconderRede(Action<string, bool, string> check, string xaml)
    {
        const string ssid = "Rede Inventada 5G", all = "•••.•••.•••.•••";
        var nets = new[] { "Rede Inventada", ssid, null, " " };
        var on = $"Wi-Fi hotspot · 192.0.2.10 · {ssid}";
        var off = MainWindow.OffPhoneRow("USB", "198.51.100.7", true, Distrust.None);
        check("Esconder rede: Checks com Hide usernames, o IP local e o SSID ficam •••",
            ChecksView.Hidden(on, true, nets) == $"Wi-Fi hotspot · {all} · •••" && ChecksView.Hidden(off, true, nets) == off.Replace("198.51.100.7", all),
            ChecksView.Hidden(on, true, nets) + " | " + ChecksView.Hidden(off, true, nets));
        check("Esconder rede: Checks sem Hide usernames, tudo como está", ChecksView.Hidden(on, false, nets) == on && ChecksView.Hidden(off, false, nets) == off
            && ChecksView.Hidden("Pickroute 1.2.0 · 3 of 3", true, nets) == "Pickroute 1.2.0 · 3 of 3" && ChecksView.Hidden(null, true, nets) == null, "");

        // a janela: MaskChecks segue Hide usernames, e o Detail fica inteiro para o Network test
        var any = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var window = (MainWindow)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        var settings = new Settings { StreamerMode = true, AutoStreamer = false, EgressSsid = ssid };
        var item = new CheckItem { Title = "Phone connection", Detail = on };
        typeof(MainWindow).GetField("_s", any)!.SetValue(window, settings);
        typeof(MainWindow).GetField("_checks", any)!.SetValue(window, new System.Collections.ObjectModel.ObservableCollection<CheckItem> { item });
        void Mask() => typeof(MainWindow).GetMethod("MaskChecks", any)!.Invoke(window, null);
        Mask();
        var hidden = item.Detail;
        var whole = item.FullDetail;
        settings.StreamerMode = false;
        Mask();
        check("Esconder rede: a linha dos Checks tapa com o modo ligado e volta com ele desligado (o FullDetail fica inteiro)",
            hidden == $"Wi-Fi hotspot · {all} · •••" && whole == on && item.Detail == on && item.Masked == null, hidden + " | " + item.Detail);

        // Network test: a linha do Show all (a mesma função) e o Copy result (sempre sem IPs nem nomes de rede)
        var rows = Diagnosis.FromChecks(new[] { new DiagCheckRow("egress", "Phone connection", true, false, false, $"Phone (USB) · 203.0.113.5 · {ssid}") }, false);
        check("Esconder rede: Network test com Hide usernames, o IP local e o SSID ficam •••", MainWindow.NtLineDetail(rows[0], true, nets) == $"Phone (USB) · {all} · •••",
            MainWindow.NtLineDetail(rows[0], true, nets));
        check("Esconder rede: Network test sem Hide usernames, tudo como está", MainWindow.NtLineDetail(rows[0], false, nets) == $"Phone (USB) · 203.0.113.5 · {ssid}", "");
        var copied = MainWindow.DiagClean(Diagnosis.Text(rows), nets.Where(n => !string.IsNullOrWhiteSpace(n)));
        check("Esconder rede: o Copy result não leva o IP local nem o SSID", !copied.Contains("203.0.113.5") && !copied.Contains("Rede Inventada"), copied);

        // ligado: o Network test lê o texto inteiro e tapa-o ao desenhar; mudar Hide usernames redesenha as duas páginas
        var code = Repo("src", "Views", "MainWindow.Recording.cs");
        var nt = Repo("src", "Views", "MainWindow.NetworkTest.cs");
        check("Esconder rede: Hide usernames redesenha os Checks e o Network test aberto, que lê o FullDetail e tapa ao desenhar",
            xaml.Contains("Text=\"{Binding Detail}\" Foreground=\"{Binding DetailBrush}\" TextWrapping=\"Wrap\"/>")
            && code.Contains("MaskChecks();") && code.Contains("if (PageNetworkTest?.IsVisible == true) DrawNetworkTest();")
            && nt.Contains("c.Chosen, c.FullDetail)") && nt.Contains("Detail = NtLineDetail(i, hide, networks)")
            && Repo("src", "Views", "MainWindow.Report.cs").Contains("{c.Title}: {c.FullDetail}"), "");
    }

    // O que os três críticos acharam nas quatro páginas (visual, teclado e modo streamer, escala e línguas)
    static void Criticos(Action<string, bool, string> check, string xaml)
    {
        int At(string s) => xaml.IndexOf(s, StringComparison.Ordinal);
        string Page(string from, string to) => xaml.Substring(At($"x:Name=\"{from}\""), At($"x:Name=\"{to}\"") - At($"x:Name=\"{from}\""));
        var xh = Page("PageCrosshairs", "PageAchievements");
        var ach = Page("PageAchievements", "PageIdle");
        var idle = Page("PageIdle", "PageNetworkTest");
        var nt = Page("PageNetworkTest", "PageLog");
        var achCode = Repo("src", "Views", "MainWindow.Achievements.cs");
        var idleCode = Repo("src", "Views", "MainWindow.Idle.cs");
        var xhCode = Repo("src", "Views", "MainWindow.Crosshairs.cs");

        // ---------------- línguas: nenhum texto já traduzido volta a ser traduzido ("Network" é "Red" em es, e "Red" era "Rojo")
        var before = Loc.Lang;
        try
        {
            foreach (var lang in LocTests.Translated)
            {
                Loc.Init(lang);
                var table = Loc.Load(lang);
                var twice = table.Keys.Where(k => Loc.T(k) is var t && Loc.Again(t) != t).ToList();
                // um texto do XAML (outra cópia do inglês) continua a traduzir-se como sempre
                var lost = table.Keys.Where(k => Loc.Again(new string(k.ToCharArray())) != Loc.T(k)).ToList();
                check($"Línguas {lang}: nenhuma das {table.Count} traduções é traduzida outra vez, e o inglês do XAML traduz-se como antes",
                    twice.Count == 0 && lost.Count == 0, string.Join(" | ", twice.Concat(lost).Take(5)));
            }
            Loc.Init("es");
            check("Línguas es: o grupo Network da barra diz Red, e a cor Red das miras continua Rojo",
                Loc.Again(Loc.T("Network")) == "Red" && Loc.Again(new string("Red".ToCharArray())) == "Rojo", Loc.Again(Loc.T("Network")));
            check("Línguas es: All, Installed e Locked com o género de cada lista (as chaves partilhadas ficam como estavam)",
                Loc.In("All::games") == "Todos" && Loc.In("All::achievements") == "Todos" && Loc.T("All") == "Todas" && Loc.In("Installed::games") == "Instalados"
                && Loc.T("Installed") == "Instalado" && Loc.In("Locked::one achievement") == "Bloqueado" && Loc.T("Locked") == "Bloqueados", Loc.In("All::games"));
            check("Línguas es: com 1, o singular (do servidor do jogo, History)", MainWindow.AchSummaryParts(null, 10, 3, 1, 0, 0)[1] == "1 definido por los servidores del juego"
                && MainWindow.AchHistoryTitle(new HistoryEntry { Action = "set", Changes = { new() { Id = "a", On = true }, new() { Id = "b", On = false } } }) is var ht
                && ht.Contains("1 desbloqueado") && ht.Contains("1 bloqueado") && !ht.Contains("desbloqueados"), MainWindow.AchSummaryParts(null, 10, 3, 1, 0, 0)[1]);
            Loc.Init("pt-BR");
            check("Línguas pt-BR: All das conquistas é Todas, o dos jogos Todos; a linha trancada no singular",
                Loc.In("All::achievements") == "Todas" && Loc.In("All::games") == "Todos" && Loc.In("Locked::one achievement") == "Bloqueada" && Loc.In("Installed::games") == "Instalados", "");
            check("Línguas pt-BR: horas com vírgula", MainWindow.IdleHoursText(24756) == "412,6 h" && MainWindow.IdleHoursCell(1374) == "22,9" && MainWindow.IdleHoursText(45) == "45 min",
                MainWindow.IdleHoursText(24756));
            Loc.Init("ru");
            var ru = System.Globalization.CultureInfo.GetCultureInfo("ru");
            check("Línguas ru: horas, minutos e ms com as palavras e os números do russo", MainWindow.IdleHoursText(24756) == "412,6 ч"
                && MainWindow.IdleHoursText(77040) == 1284.ToString("#,0", ru) + " ч" && MainWindow.IdleHoursText(30) == "30 мин"
                && NetworkTest.Ms(39, false) == "39 мс" && NetworkTest.Ms(45, true) == "+45 мс" && NetworkTest.Ms(null, true) == "—", MainWindow.IdleHoursText(77040) + " " + NetworkTest.Ms(45, true));
            check("Línguas ru: as mudanças do resumo sem dois pontos seguidos", MainWindow.AchChangesText(2, 1) is var chru && chru.Count(c => c == ':') == 1 && chru.StartsWith("Изменений 3: "), MainWindow.AchChangesText(2, 1));
        }
        finally { Loc.Init(before); }
        check("Línguas: em inglês o contexto depois de :: nunca se vê", Loc.Lang != "en" || Loc.In("All::games") == "All" && Loc.In("Unlocked::date column") == "Unlocked" && Loc.In("Locked::one achievement") == "Locked", "");
        check("Línguas: as palavras com uso próprio põem-se pelo código, com o nome para o leitor de ecrã", achCode.Contains("AchFAllText.Text = Loc.In(\"All::achievements\");")
            && achCode.Contains("AchHeadUnlocked.Text = Loc.In(\"Unlocked::date column\");") && idleCode.Contains("IdleFAllText.Text = Loc.In(\"All::games\");")
            && idleCode.Contains("IdleFInstalledText.Text = Loc.In(\"Installed::games\");") && achCode.Contains("_ => Loc.In(\"Locked::one achievement\"),")
            && Repo("tools", "loc-keys.mjs").Contains(@"Loc\.(?:[TF]|Key|In)"), "");
        check("Línguas: 1 mudança e N mudanças num modelo só; em inglês como antes", MainWindow.AchChangesText(0, 1) == "1 change: 1 to lock" && MainWindow.AchChangesText(2, 1) == "3 changes: 2 to unlock, 1 to lock"
            && MainWindow.AchHistoryTitle(new HistoryEntry { Action = "lock-all", Changes = { new() { Id = "a", On = false } } }) == "Lock all: 1 locked", "");
        check("Línguas: o turco chama Bölgeler à página Regions (como nas outras frases do tr.json)", Loc.Load("tr").TryGetValue("Regions", out var trRegions) && trRegions == "Bölgeler", "");

        // ---------------- Achievements: só na conta em que a lista foi lida
        check("Conta: Apply, Lock all e Unlock all param se a Steam mudou de conta; mesma conta, sem conta lida ou Steam fechada, seguem",
            MainWindow.AchAccountProblem("76561190000000001", "76561190000000002") == "Steam is on another account now. Refresh the list first."
            && MainWindow.AchAccountProblem("76561190000000001", "76561190000000001") == null && MainWindow.AchAccountProblem(null, "76561190000000002") == null
            && MainWindow.AchAccountProblem("76561190000000001", null) == null, "");
        check("Conta: o SteamID guarda-se com a lista e vai como onlyAccount; a página lê de novo quando volta noutra conta",
            achCode.Contains("var account = Steam.InUseSteamId();") && achCode.Contains("_achSteamId = account;")
            && achCode.Contains("await g.SetAchievements(app, Steam.Cs2Running, changes, AchievementHistoryFile, _achGame, action, onlyAccount: account, progress: parts);")
            && Regex.IsMatch(achCode, @"if \(AchAccountProblem\(_achSteamId, Steam\.InUseSteamId\(\)\) is string other\) \{ Toast\(other, false\); return; \}[\s\S]{0,200}var account = _achSteamId;")
            && achCode.Contains("AchAccountProblem(_achSteamId, Steam.InUseSteamId()) != null) { _ = LoadAchievements(); return; }"), "");

        // ---------------- as caixas: Click, teclado e o Toggle do leitor de ecrã passam todos pela propriedade; a lista não se refaz
        var calls = 0;
        var row = new AchRow { Id = "a", Name = "a", Achieved = false };
        row.Ticked = _ => calls++;
        row.Target = true; row.Target = true; row.Target = false;
        var idleCalls = 0;
        var game = new IdleGameRow { AppId = 570, Name = "Dota 2", Picked = true, Ticked = _ => idleCalls++ };
        game.Picked = true; game.Picked = false;
        var accCalls = 0;
        var acc = new XhAccRow { SteamId = "1", Name = "atlas", Tick = true, Ticked = _ => accCalls++ };
        acc.Tick = false; acc.Tick = false;
        check("Caixas: cada mudança da caixa chama a página uma vez (o Toggle de UI Automation não faz Click); fazer a linha não chama", calls == 2 && idleCalls == 1 && accCalls == 1, $"{calls} {idleCalls} {accCalls}");
        check("Caixas: nenhuma usa Click; as mudanças redesenham sem trocar a lista (o foco fica na caixa)",
            !xaml.Contains("Click=\"AchTick_Click\"") && !xaml.Contains("Click=\"IdleTick_Click\"") && !xaml.Contains("Click=\"XhTick_Click\"")
            && achCode.Contains("r.Ticked = AchTicked;") && achCode.Contains("ShowAchievements(list: false); }, DispatcherPriority.Background);") && achCode.Contains("if (list) ShowAchList(loaded);")
            && idleCode.Contains("Ticked = IdleTicked,") && idleCode.Contains("ShowIdle(library: false); }, DispatcherPriority.Background);") && idleCode.Contains("if (library) ShowIdleLibrary(now, live);")
            && xhCode.Contains("Ticked = XhTicked,"), "");
        check("Caixas: a do Idle recusada (limite da Steam, CS2 aberto) desmarca-se depois de a ligação acabar de a escrever", idleCode.Contains("Dispatcher.BeginInvoke(() => r.Picked = false);"), "");
        check("Caixas: quando o motor refaz a Library, o teclado volta à caixa do mesmo jogo", idleCode.Contains("if (keep is uint k && shown.FindIndex(x => x.AppId == k) is var i && i >= _idleFirst && i < _idleLast) FocusRowTick(IdleList, i - _idleFirst);"), "");

        // ---------------- painéis e perguntas: Esc, o Tab fica dentro, o foco volta ao botão que os abriu
        var focus = Repo("src", "Views", "MainWindow.PageFocus.cs");
        check("Painéis: Apply to accounts e History com o Tab às voltas lá dentro e um nome no X",
            Regex.IsMatch(xh, @"x:Name=""XhApplyPanel""[^>]*KeyboardNavigation\.TabNavigation=""Cycle""") && Regex.IsMatch(ach, @"x:Name=""AchHistoryPanel""[^>]*KeyboardNavigation\.TabNavigation=""Cycle""")
            && xh.Contains("x:Name=\"XhCloseBtn\"") && ach.Contains("x:Name=\"AchHistoryCloseBtn\""), "");
        check("Painéis: Esc fecha Apply to accounts, History e a pergunta do Lock all",
            xh.Contains("KeyDown=\"PageCrosshairs_KeyDown\"") && ach.Contains("KeyDown=\"PageAchievements_KeyDown\"")
            && xhCode.Contains("if (e.Key == Key.Escape && XhApplyPanel.Visibility == Visibility.Visible) { ShowXhPanel(false); e.Handled = true; }")
            && achCode.Contains("if (AchHistoryPanel.Visibility == Visibility.Visible) { AchHistoryClose_Click(sender, e); e.Handled = true; }")
            && achCode.Contains("else if (AchAsk.Visibility == Visibility.Visible) { AchAskCancel_Click(sender, e); e.Handled = true; }"), "");
        check("Painéis: abertos, o foco entra (no X, no Cancel); fechados, volta ao ⋯ que os abriu",
            xhCode.Contains("if (open) FocusLater(XhCloseBtn);") && xhCode.Contains("else FocusLater(_xhOpener, XhAddBtn, XhSearch);") && xhCode.Contains("_xhOpener = OpenerOf(sender);")
            && achCode.Contains("_achOpener = OpenerOf(sender) ?? AchMoreBtn;") && achCode.Contains("FocusLater(AchHistoryCloseBtn);") && achCode.Contains("FocusLater(_achOpener, AchMoreBtn);")
            && achCode.Contains("FocusLater(AchAskCancel);") && Regex.IsMatch(achCode, @"void AchAskCancel_Click[\s\S]{0,220}FocusLater\(AchMoreBtn\);")
            && focus.Contains("sender is MenuItem { Parent: ContextMenu { PlacementTarget: IInputElement b } } ? b : sender as IInputElement")
            && focus.Contains("DispatcherPriority.ContextIdle"), "");
        check("Foco: perdido é em nada ou na janela; um controlo visível e ligado não é", MainWindow.FocusLost(null, null), "");
        check("Foco: depois de correr, carregar, aplicar, Stop e Save, o teclado continua na página", Repo("src", "Views", "MainWindow.NetworkTest.cs").Contains("FocusIfLost(PageNetworkTest, NtRunBtn, NtEmptyRunBtn);")
            && Repo("src", "Views", "MainWindow.NetworkTest.cs").Contains("FocusLater(NtEmptyRunBtn, NtRunBtn);") && achCode.Contains("FocusIfLost(PageAchievements, AchMoreBtn, AchGameBtn);")
            && idleCode.Contains("FocusIfLost(PageIdle, IdleSortBtn, IdleMoreBtn, IdleRefreshEmptyBtn);") && xhCode.Contains("FocusLater(XhAddBtn, XhSearch);"), "");

        // ---------------- nomes para o leitor de ecrã
        check("Nomes: o interruptor de Settings > Pages, os filtros, a ordem, as procuras e a caixa de cada conta",
            xaml.Contains("Tag=\"SteamGames\" AutomationProperties.Name=\"Show Idle\"") && xaml.Contains("Tag=\"Achievements\" AutomationProperties.Name=\"Show Achievements\"")
            && new[] { "AchFAll", "AchFUnlocked", "AchFLocked", "IdleFAll", "IdleFInstalled", "IdleFNever" }.All(n => Regex.IsMatch(xaml, $@"x:Name=""{n}""[^>]*AutomationProperties\.Name=""[^""]+"""))
            && idleCode.Contains("AutomationProperties.SetName(IdleSortBtn, Loc.F(\"Order: {0}\", IdleSortName.Text));")
            && new[] { "XhSearch", "AchSearch", "IdleSearch" }.All(n => Regex.IsMatch(xaml, $@"x:Name=""{n}""[^>]*AutomationProperties\.Name=""Search"))
            && xh.Contains("IsChecked=\"{Binding Tick}\" FontSize=\"13\" AutomationProperties.Name=\"{Binding Name}\""), "");
        check("Nomes: os botões repetidos dizem a que linha pertencem; a seta do Running now diz o que faz agora",
            new XhRow { Name = "drift" }.CopyName == "Copy the code of drift" && new XhRow { Name = "drift" }.MoreName == "More: drift"
            && new IdleRunRow { Name = "Hades" }.StopName == "Stop Hades" && new IdleAskRow { Name = "Hades" }.AnywayName == "Idle Hades anyway" && new IdleAskRow { Name = "Hades" }.DontName == "Don't idle Hades"
            && xh.Contains("AutomationProperties.Name=\"{Binding CopyName}\"") && xh.Contains("AutomationProperties.Name=\"{Binding MoreName}\"") && idle.Contains("AutomationProperties.Name=\"{Binding StopName}\"")
            && idleCode.Contains("AutomationProperties.SetName(IdleFoldBtn, (string)IdleFoldBtn.ToolTip);"), "");

        // ---------------- ficheiros com listas a null
        var dir = Path.Combine(Path.GetTempPath(), "pickroute-null-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var nf = Path.Combine(dir, NetworkHistory.FileName);
            File.WriteAllText(nf, "{\"Runs\":null}");
            var n1 = NetworkHistory.Load(nf);
            File.WriteAllText(nf, "{\"Runs\":[{\"Lines\":null,\"Seconds\":3},null]}");
            var n2 = NetworkHistory.Load(nf);
            check("Ficheiros: network-tests.json com Runs ou Lines a null abre com listas vazias", n1.Runs != null && n1.Runs.Count == 0 && n2.Runs.Count == 1 && n2.Runs[0].Lines != null
                && NetworkTest.Reason(n2.Runs[0]) is string && NetworkTest.TodoOf(n2.Runs[0], null) != null, "");
            var af = Path.Combine(dir, AchievementHistory.FileName);
            File.WriteAllText(af, "{\"Entries\":null}");
            var a1 = AchievementHistory.Load(af);
            File.WriteAllText(af, "{\"Entries\":[{\"AppId\":620,\"Action\":\"set\",\"Changes\":null},null]}");
            var a2 = AchievementHistory.Load(af);
            check("Ficheiros: achievements-history.json com Entries ou Changes a null abre, History e Undo não rebentam",
                a1.Entries != null && a1.Entries.Count == 0 && a1.For(620).Count == 0 && a2.Entries.Count == 1 && a2.For(620).Single().Changes != null
                && MainWindow.AchHistoryTitle(a2.Entries[0]) == "Apply" && AchievementHistory.Inverse(a2.Entries[0]).Count == 0, "");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }

        // ---------------- modo streamer
        check("Streamer: a mira guardada de uma conta tem o nome da Steam ou Crosshair, nunca o login, e não guarda From",
            MainWindow.XhNameForAccount("atlas") == "atlas" && MainWindow.XhNameForAccount(null) == "Crosshair" && MainWindow.XhNameForAccount("  ") == "Crosshair"
            && MainWindow.XhNameForAccount("ㅤ") == "Crosshair" && xhCode.Contains("XhLib.AddFromAccount(label, set, null)") && !xhCode.Contains("AddFromAccount(name, set, name)")
            && xhCode.Contains("?.SteamName);") && Repo("src", "Models.cs").Contains("public string Name => SteamName ?? LoginShown;"), "");
        check("Streamer: o Export diz o que leva (nome e código de cada mira)", xhCode.Contains("\"Exported to {0}. It has each crosshair's name and code, nothing else.\""), "");
        var rec = Repo("src", "Views", "MainWindow.Recording.cs");
        check("Streamer: Hide usernames redesenha Achievements, Idle e o painel Apply to accounts abertos; o nome da conta lê-se ao desenhar",
            rec.Contains("if (PageAchievements?.IsVisible == true) ShowAchievements(list: false);") && rec.Contains("if (PageIdle?.IsVisible == true) ShowIdle(library: false);")
            && rec.Contains("XhRefreshNames();") && achCode.Contains("AchSummaryParts(AchAccountShown(), total"), "");
        check("Streamer: Copy details do Idle e das Achievements passa pela limpeza do Copy result", achCode.Contains("text = DiagClean(text, PersonalWords().ToList());")
            && idleCode.Contains("text = DiagClean(text, PersonalWords().ToList());"), "");

        // ---------------- escala, larguras e o desenho
        check("Idle: Running now mostra poucas linhas e Show all N (2 com a página baixa, 5 noutra), para a Library ficar à vista",
            MainWindow.IdleRunCap(600) == 2 && MainWindow.IdleRunCap(800) == 5 && MainWindow.IdleRunCap(0) == 5 && idle.Contains("x:Name=\"IdleRunMoreBtn\"")
            && idleCode.Contains("IdleRunMoreBtn.Content = _idleRunAll ? Loc.T(\"Show less\") : Loc.F(\"Show all {0}\", _idleRunRows.Count);"), "");
        check("Achievements: Set by the game's servers fica também com a coluna da caixa (não tem caixa)", Regex.IsMatch(ach, @"<DataTrigger Binding=""\{Binding Protected\}"" Value=""True"">\s*<Setter Property=""Grid\.ColumnSpan"" Value=""2""/>"), "");
        check("Achievements: o nome do jogo no resumo corta a 280, e o ▾ não deixa buraco antes do ·", ach.Contains("x:Name=\"AchGameName\" FontWeight=\"SemiBold\" Foreground=\"{StaticResource Text}\" VerticalAlignment=\"Center\" MaxWidth=\"280\"")
            && ach.Contains("<Setter Property=\"Margin\" Value=\"-4,-1,-4,-1\"/>"), "");
        var empty = xh.Substring(xh.IndexOf("x:Name=\"XhEmpty\"", StringComparison.Ordinal));
        check("Crosshairs vazio: a primeira coluna cabe a entrada mais larga (Import a list… em russo), 150 no mínimo, igual nas três",
            empty.Contains("Grid.IsSharedSizeScope=\"True\"") && Regex.Matches(empty, @"<ColumnDefinition Width=""Auto"" MinWidth=""150"" SharedSizeGroup=""XhOpt""/>").Count == 3
            && !empty.Contains("Margin=\"164,8,0,0\"") && empty.Contains("x:Name=\"XhEmptyErr\" Grid.Row=\"1\" Grid.Column=\"2\""), "");
        check("Crosshairs: o campo e a mensagem falam do código CS de hoje, o CSGO só como antigo", xh.Contains("Tag=\"CS…\"") && !xh.Contains("CSGO-xxxxx")
            && xhCode.Contains("\"This old CSGO code is cut short: it is CSGO- and five groups of 5 letters.\""), "");
        check("Crosshairs: o ⋯ de cada linha encostado ao copiar, como na imagem", Regex.IsMatch(xh, @"AutomationProperties\.Name=""\{Binding MoreName\}""\s*Foreground=""\{StaticResource Faint\}"" HorizontalAlignment=""Left"" VerticalAlignment=""Center"" Margin=""-6,0,0,0"""), "");
        check("Idle: a seta do Running now a 12, como na imagem", idle.Contains("x:Name=\"IdleFoldGlyph\" Text=\"&#xE70E;\" FontFamily=\"{StaticResource Icons}\" FontSize=\"12\""), "");
        check("Network test: as linhas de Earlier runs com 31 de altura", nt.Contains("<Border Style=\"{StaticResource NtRow}\" Padding=\"0,7,0,6\">"), "");
        check("Idle: Stop e Stop all dizem quando falham e redesenham", Regex.IsMatch(idleCode, @"try \{ await _games\.Stop\(r\.AppId\); \}\s*catch \(Exception ex\)[^\n]*Toast[^\n]*\n\s*finally \{ ShowIdle\(\); \}")
            && Regex.IsMatch(idleCode, @"try \{ await _games\.StopIdle\(""Stopped\.""\); \}\s*catch \(Exception ex\)[^\n]*Toast[^\n]*\n\s*finally \{ ShowIdle\(\); \}"), "");
        check("Remove: depois de apagar o ficheiro, a janela não volta a gravar o histórico antigo", Repo("src", "Views", "MainWindow.Tray.cs").Contains("_ntHistory = null;   // its file is gone"), "");
    }

    // A página Network test (src/Views/MainWindow.NetworkTest.cs, src/Core/Network/NetworkTest.cs): o veredicto primeiro, o que fazer,
    // as provas, o histórico (os últimos 20, sem IPs), telemóvel contra casa e Steam; o Run diagnosis da Connection
    static void NetworkTestPage(Action<string, bool, string> check, string xaml, string design)
    {
        // ---------------- o registo e a navegação
        var nt = PageRegistry.Find("NetworkTest");
        check("Network test: no grupo Network, ordem 3 (depois de Regions), com o seu módulo e ícone", nt != null && nt.Group == NavGroup.Network && nt.Order == 3
            && nt.Name == "Network test" && nt.Module == "pickroute.network-test" && nt.Glyph == ((char)0xEC4A).ToString() && nt.AutomationId == "NavNetworkTest" && nt.Translated, "");
        check("Network test: aparece sempre, também com Connection and Servers desligado (nomes, relays e Steam não precisam do telemóvel)",
            MainWindow.PartOfPage("NetworkTest") == null && MainWindow.NavShown(Parts.All.With(AppPart.Phone, false), "NetworkTest"), "");
        var nav = Repo("src", "Views", "MainWindow.Nav.cs");
        check("Network test: PageOf e ShowPage abrem-na", nav.Contains("\"NetworkTest\" => PageNetworkTest") && nav.Contains("RadioButton NavNetworkTest => NavOf(\"NetworkTest\");")
            && Repo("src", "Views", "MainWindow.Window.cs").Contains("if (id == \"NetworkTest\") ShowNetworkTest();"), "");
        int At(string s) => xaml.IndexOf(s, StringComparison.Ordinal);
        check("Network test: o XAML fica entre Idle e Log", At("x:Name=\"PageIdle\"") < At("x:Name=\"PageNetworkTest\"") && At("x:Name=\"PageNetworkTest\"") < At("x:Name=\"PageLog\""), "");
        check("Network test: Page settings abre Mobile data no painel e liga ao Steam and CS2 (a chave do matchmaking) e Privacy", MainWindow.PageSettingsGroups.TryGetValue("networktest", out var g)
            && g.SequenceEqual(new[] { "Mobile data" }) && MainWindow.PageSettingsAlso["networktest"].SequenceEqual(new[] { "Steam and CS2", "Privacy" }) && xaml.Contains("Tag=\"networktest\" Content=\"Page settings\""), "");

        // ---------------- a página (as medidas da imagem aprovada)
        var page = xaml.Substring(At("x:Name=\"PageNetworkTest\""), At("x:Name=\"PageLog\"") - At("x:Name=\"PageNetworkTest\""));
        check("Network test: moldura 24,16,24 e os 18 de baixo no conteúdo; Copy result e Run again (a azul) à direita, só depois de correr",
            Framed(page, "NtScroll") && Regex.IsMatch(page, @"x:Name=""NtHeadRight""[^>]*Visibility=""Collapsed""")
            && Regex.IsMatch(page, @"x:Name=""NtRunBtn"" Style=""\{StaticResource PrimaryFill\}"" Content=""Run again""") && page.Contains("Content=\"Copy result\""), "");
        check("Network test: o veredicto é como o estado da Connection (marca, 18 Display SemiBold, a linha 12.5 Muted, a linha por baixo)",
            page.Contains("<local:StatusMark x:Name=\"NtVerdictMark\"") && page.Contains("<TextBlock x:Name=\"NtVerdictTitle\" FontFamily=\"{StaticResource DisplayFont}\" FontSize=\"18\" FontWeight=\"SemiBold\"")
            && page.Contains("<TextBlock x:Name=\"NtVerdictLine\" Margin=\"0,3,0,0\" FontSize=\"12.5\" Foreground=\"{StaticResource Muted}\""), "");
        check("Network test: duas colunas, 400 à direita e 44 entre elas, com as zonas da imagem por ordem",
            Regex.IsMatch(page, @"<ColumnDefinition Width=""\*""/>\s*<ColumnDefinition Width=""44""/>\s*<ColumnDefinition Width=""400""/>")
            && Regex.IsMatch(page, @"Text=""What to do""[\s\S]*Text=""Evidence""[\s\S]*Text=""Earlier runs""[\s\S]*Text=""Phone against home""[\s\S]*Text=""Steam"" Style=""\{StaticResource ZoneTitle\}"""), "");
        check("Network test: Test under load é uma pílula e Phone | Home têm 90 cada", Regex.IsMatch(page, @"x:Name=""NtLoadBtn""[^>]*Style=""\{StaticResource Pill\}"" Content=""Test under load""")
            && Regex.IsMatch(page, @"<ColumnDefinition Width=""\*""/>\s*<ColumnDefinition Width=""90""/>\s*<ColumnDefinition Width=""90""/>"), "");
        check("Network test: o vazio usa as peças comuns, com Run test, What it checks e Under load",
            Regex.IsMatch(page, @"x:Name=""NtEmpty"" Style=""\{StaticResource EmptyCentre\}""") && page.Contains("Text=\"Not run yet.\"") && page.Contains("Content=\"Run test\"")
            && page.Contains("Content=\"What it checks\"") && page.Contains("Text=\"Under load\"") && page.Contains("Style=\"{StaticResource EmptyOpt}\""), "");
        check("Network test: o ? de cada linha tem nome para o leitor de ecrã", page.Contains("AutomationProperties.Name=\"What this means\""), "");
        check("Network test: as capturas pedem a página nos seus estados", Repo("tools", "shots.mjs").Contains("'network-test': 'network-test'")
            && Repo("tools", "shots.mjs").Contains("network-test-vazio | network-test-erro"), "");
        check("Network test: o DESIGN.md tem a página (Page by page e a tabela)", design.Contains("- **Network test:**") && design.Contains("| Network test | `PageNetworkTest` | two columns |"), "");

        // ---------------- Connection > Checks > Run diagnosis (só este elemento na Connection)
        var net = xaml.Substring(At("x:Name=\"PageNet\""), At("x:Name=\"PageServers\"") - At("x:Name=\"PageNet\""));
        check("Network test: na Connection, no cabeçalho do Checks ao lado do Show all, uma palavra (LinkBtn) com o nome da página que abre",
            Regex.IsMatch(net, @"<Button x:Name=""RunDiagnosisBtn"" Style=""\{StaticResource LinkBtn\}"" Content=""Network test"" Click=""RunDiagnosis_Click""")
            && Regex.IsMatch(net, @"x:Name=""RunDiagnosisBtn""[\s\S]{0,300}x:Name=""ChecksToggle""")
            && Repo("src", "Views", "MainWindow.NetworkTest.cs").Contains("if (NavNetworkTest is { } nav) nav.IsChecked = true;"), "");

        // ---------------- o veredicto
        DiagItem I(string key, DiagLevel l, string detail = "", string fix = "") => new(key, key, l, detail, fix);
        var ok = new[] { I("phone", DiagLevel.Ok), I("firewall", DiagLevel.Ok) };
        check("Veredicto: nada a corrigir é Good; a corrigir ou a ver é Playable with issues",
            NetworkTest.VerdictOf(ok, false, SteamVerdict.AllGood) == NetVerdict.Good
            && NetworkTest.VerdictOf(ok.Append(I("relays", DiagLevel.Warn)), false, SteamVerdict.AllGood) == NetVerdict.Issues
            && NetworkTest.VerdictOf(ok.Append(I("firewall", DiagLevel.Bad)), false, SteamVerdict.AllGood) == NetVerdict.Issues, "");
        check("Veredicto: Broken quando nada responde, a Steam ou o CS2 caíram na Valve, ou os nomes da Steam não resolvem",
            NetworkTest.VerdictOf(ok, true, SteamVerdict.YourInternet) == NetVerdict.Broken && NetworkTest.VerdictOf(ok, false, SteamVerdict.SteamDown) == NetVerdict.Broken
            && NetworkTest.VerdictOf(ok, false, SteamVerdict.Cs2Down) == NetVerdict.Broken && NetworkTest.VerdictOf(ok.Append(I("dns", DiagLevel.Bad)), false, SteamVerdict.AllGood) == NetVerdict.Broken
            && NetworkTest.VerdictOf(ok, false, SteamVerdict.Cs2Slow) == NetVerdict.Good, "");
        var none = new[] { new DnsProbe("a", false, 3000, false) };
        check("Veredicto: nada responde só sem nomes, sem relays e sem a Steam", NetworkTest.NoInternet(none, new Dictionary<string, int> { ["fra"] = -1 }, SteamWebProbe.NoAnswer)
            && !NetworkTest.NoInternet(none, new Dictionary<string, int> { ["fra"] = 41 }, SteamWebProbe.NoAnswer)
            && !NetworkTest.NoInternet(new[] { new DnsProbe("a", true, 20, false) }, null, SteamWebProbe.NoAnswer)
            && !NetworkTest.NoInternet(none, null, new SteamWebProbe(true, true, 200, 80)), "");
        var t0 = new DateTime(2026, 11, 6, 16, 42, 0, DateTimeKind.Local);
        NetRun Run(bool noNet, SteamVerdict s, string via, int? relayMs, params DiagItem[] items) =>
            NetworkTest.RunOf(items, noNet, s, ServiceLevel.Unknown, true, 0, via, true, t0.ToUniversalTime(), 3, 180, relayMs);
        var issues = Run(false, SteamVerdict.AllGood, "usb", 96, I("relays", DiagLevel.Bad, "The closest allowed region is 96 ms away."), I("dns", DiagLevel.Warn, "Steam's names resolve slowly (180 ms)."), I("phone", DiagLevel.Ok));
        var broken = Run(true, SteamVerdict.YourInternet, "usb", null, I("data", DiagLevel.Bad), I("dns", DiagLevel.Bad), I("steamstatus", DiagLevel.Bad), I("firewall", DiagLevel.Ok));
        check("Veredicto: o título diz porquê quando é uma coisa", NetworkTest.Title(issues) == "Playable with issues" && NetworkTest.Title(broken) == "Broken: nothing on the internet answers"
            && NetworkTest.Title(Run(false, SteamVerdict.SteamDown, "usb", null, I("phone", DiagLevel.Ok))) == "Broken: Steam is down at Valve", NetworkTest.Title(broken));
        check("Veredicto: a linha diz sempre a ligação testada", NetworkTest.Line(issues, null).StartsWith("Phone, USB cable: the closest region you allow is far, so matches start at 96 ms.")
            && NetworkTest.Line(issues, null).EndsWith(" Fix 1 first.") && NetworkTest.Line(broken, null) == "Phone, USB cable: its mobile data is off, so CS2 and Steam can't connect."
            && NetworkTest.Line(Run(false, SteamVerdict.AllGood, "home", null, I("dns", DiagLevel.Ok)), null) == "Home network: nothing wrong found.", NetworkTest.Line(issues, null));
        check("Veredicto: as contas e o resumo da linha do título", NetworkTest.Counts(issues) == "3 checks · 1 to fix · 1 to watch" && NetworkTest.Counts(broken) == "4 checks · 3 to fix"
            && string.Join(" · ", NetworkTest.SummaryParts(issues, t0)) == "Last run 16:42 · 3 s · USB cable · protected"
            && string.Join(" · ", NetworkTest.SummaryParts(broken, t0)) == "Last run 16:42 · 3 s · no connection" && NetworkTest.SummaryParts(null, t0).Single() == "Not run yet", "");
        var before = Run(false, SteamVerdict.AllGood, "usb", 40, I("relays", DiagLevel.Skipped), I("dns", DiagLevel.Ok), I("phone", DiagLevel.Ok));
        before.Utc = t0.AddMinutes(-37).ToUniversalTime();
        check("Veredicto: o que mudou desde a vez anterior", NetworkTest.Changed(issues, before, t0) == "changed since 16:05: DNS slower"
            && NetworkTest.Changed(broken, issues, t0) == "changed since 16:42: phone offline" && NetworkTest.Changed(before, before, t0) == "same as 16:05"
            && NetworkTest.Changed(issues, null, t0) == "", NetworkTest.Changed(issues, before, t0));
        check("Veredicto: as horas de hoje, de ontem e de antes", NetworkTest.When(t0, t0) == "16:42" && NetworkTest.When(t0.AddDays(-1).AddHours(4.5), t0) == "Yesterday 21:12"
            && NetworkTest.When(t0.AddDays(-3), t0).EndsWith(" 16:42"), "");

        // ---------------- o que fazer, as provas, os anteriores
        var todo = NetworkTest.TodoOf(issues, new[] { I("relays", DiagLevel.Bad, "The closest allowed region is 96 ms away; Frankfurt answers in 41 ms.", "Allow a closer region on the Regions page."),
            I("dns", DiagLevel.Warn, "Steam's names resolve slowly (180 ms).", "Restart the router."), I("phone", DiagLevel.Ok) });
        check("O que fazer: a região longe abre Regions, o resto diz o que se achou e o que fazer, com o ?", todo.Count == 2
            && todo[0] == new NetworkTest.Todo("Allow a closer region", "The closest allowed region is 96 ms away; Frankfurt answers in 41 ms.", "regions")
            && todo[1] == new NetworkTest.Todo("Steam's names resolve slowly (180 ms)", "Restart the router.", null) && MainWindow.NtGoText("regions", false) == ("Open Regions", false), "");
        var off = NetworkTest.TodoOf(broken, null);
        check("O que fazer: sem nada a responder, os dados móveis com Phone setup a azul e Run it again no fim, sem repetir a Steam",
            off.Count == 3 && off[0].What == "Turn on mobile data on the phone" && off[0].Go == "phone" && MainWindow.NtGoText("phone", true) == ("Phone setup", true)
            && MainWindow.NtGoText("phone", false) == ("Phone setup", false) && off[1].What == "Addresses (DNS)" && off[2] == new NetworkTest.Todo("Run it again", "When the phone is back, to see the rest.", null, false), string.Join(" | ", off));
        var homeOff = Run(true, SteamVerdict.YourInternet, "home", null, I("dns", DiagLevel.Bad));
        check("O que fazer: pelo telemóvel é o telemóvel que volta; em casa, a ligação", NetworkTest.TodoOf(homeOff, null)[^1].How == "When the connection is back, to see the rest.", "");
        check("Provas: o que está bem numa linha, com o telemóvel e as quedas", NetworkTest.Evidence(issues, "Pixel 8 · o2 · 5G") == "Fine: phone ready (Pixel 8 · o2 · 5G), protected, no drops in 30 min."
            && NetworkTest.Evidence(Run(false, SteamVerdict.Unknown, "usb", null, I("dns", DiagLevel.Bad)), null) == "", NetworkTest.Evidence(issues, "Pixel 8 · o2 · 5G"));
        check("Anteriores: o porquê em duas palavras, sem nada a responder 'no connection'", NetworkTest.Reason(issues) == "region far, DNS slow" && NetworkTest.Reason(broken) == "no connection"
            && NetworkTest.Reason(before) == "", NetworkTest.Reason(issues));
        check("A região mais perto desligada entra no que se achou", NetworkTest.CloserHint("The closest allowed region is 96 ms away.", "Frankfurt", 41, 96) == "The closest allowed region is 96 ms away; Frankfurt answers in 41 ms."
            && NetworkTest.CloserHint("x.", "Frankfurt", 120, 96) == "x." && NetworkTest.CloserHint("x.", null, 10, 96) == "x.", "");

        // ---------------- telemóvel contra casa e Steam
        var phone = new NetLoad { Utc = t0.AddMinutes(-12).ToUniversalTime(), Via = "phone", Grade = BloatGrade.B, IdleMs = 39, DownMs = 45, UpMs = 31, Mb = 14, Protected = true };
        var home = new NetLoad { Utc = t0.AddDays(-1).AddHours(4.5).ToUniversalTime(), Via = "home", Grade = BloatGrade.D, IdleMs = 18, DownMs = 250, UpMs = 120, Protected = false };
        check("Contra casa: quem segura melhor o ping, quando foi testado e quanto usa", NetworkTest.Better(phone, home) == "phone" && NetworkTest.Better(phone, null) == null
            && NetworkTest.LoadAdvice(phone, home) == "The phone holds the ping better under load. Home: A download at home lags CS2: pause downloads and streams while you play, or turn on SQM in the router."
            && NetworkTest.LoadNote(phone, home, t0) == "Phone tested 16:30 (14 MB); home yesterday 21:12, with protection off. A test uses up to 16 MB on the phone and 48 MB at home, about 15 s each."
            && NetworkTest.Ms(45, true) == "+45 ms" && NetworkTest.Ms(null, false) == "—" && NetworkTest.Grade(phone) == "B" && NetworkTest.LoadMb == 16, NetworkTest.LoadNote(phone, home, t0));
        var slow = Run(false, SteamVerdict.Cs2Slow, "usb", null, I("steamstatus", DiagLevel.Ok));
        slow.Matchmaking = ServiceLevel.Slow;
        var rows = NetworkTest.SteamRows(slow);
        check("Steam: a Steam, o matchmaking (só com chave e resposta) e as quedas neste PC", rows.Count == 3 && rows[0] == new NetworkTest.SteamRow("Steam", "good", "Fine")
            && rows[1] == new NetworkTest.SteamRow("CS2 matchmaking", "warn", "Slow at Valve right now") && rows[2] == new NetworkTest.SteamRow("Steam on this PC", "good", "No drops in 30 min")
            && NetworkTest.SteamNote(slow, t0) == "Slow at Valve: a new IP won't help. Checked 16:42.", NetworkTest.SteamNote(slow, t0));
        broken.Drops = 3;
        var brows = NetworkTest.SteamRows(broken);
        check("Steam: sem resposta não se sabe, e as quedas avisam", brows.Count == 2 && brows[0] == new NetworkTest.SteamRow("Steam", "none", "Couldn't tell: Steam didn't answer.")
            && brows[1].Text == "Dropped 3 times in 30 min" && NetworkTest.SteamNote(broken, t0) == "Checked 16:42.", "");

        // ---------------- o histórico: 20, sem IPs nem nomes de rede, apagado pelo Remove everything e pelo --restore
        var h = new NetworkHistory();
        for (var i = 0; i < 25; i++) h.Add(Run(false, SteamVerdict.AllGood, "usb", i, I("phone", DiagLevel.Ok)));
        check("Histórico: só os últimos 20, o mais novo primeiro", h.Runs.Count == NetworkHistory.Max && NetworkHistory.Max == 20 && h.Runs[0].RelayMs == 24 && h.Runs[^1].RelayMs == 5, "");
        var dir = Path.Combine(Path.GetTempPath(), "pickroute-nt-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, NetworkHistory.FileName);
            var leak = new NetworkHistory();
            leak.Add(NetworkTest.RunOf(new[] { I("diff", DiagLevel.Bad, "Phone IP 198.51.100.23 is your home IP 203.0.113.9 on HomeNet-5G.", "Turn off the phone's Wi-Fi."),
                new DiagItem("odd-key 192.0.2.7", "Wi-Fi HomeNet-5G", DiagLevel.Warn, "192.0.2.7", "") }, false, SteamVerdict.AllGood, ServiceLevel.Unknown, true, 0, "192.0.2.7", true, DateTime.UtcNow, 3, 20, 40));
            leak.AddLoad(NetLoad.From(new BloatResult("phone", RegionQuality.From(new[] { 40, 41 }), null, null, "no-answer"), DateTime.UtcNow, true));
            leak.Save(file);
            var text = File.ReadAllText(file);
            check("Histórico: um IP de documentação ou o nome da rede postos na entrada não chegam ao ficheiro", text.Contains("\"Runs\"") && !text.Contains("198.51.100.23")
                && !text.Contains("203.0.113.9") && !text.Contains("192.0.2.7") && !text.Contains("HomeNet") && text.Contains("\"check\"") && text.Contains("\"none\""), text.Length.ToString());
            check("Histórico: volta a ler-se", NetworkHistory.Load(file).Runs.Single().Lines.Select(l => l.Key).SequenceEqual(new[] { "diff", "check" }), "");
            leak.Save(file);   // a segunda gravação deixa o .prev
            check("Histórico: Forget apaga o ficheiro e as cópias", File.Exists(file + ".prev") && NetworkHistory.Forget(file) && !File.Exists(file) && !File.Exists(file + ".prev"), "");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
        var uninstall = Repo("src", "Core", "Uninstall.cs");
        check("Histórico: o Remove everything apaga-o nas duas escolhas, antes de a rede decidir se a app fica",
            Regex.IsMatch(uninstall, @"Adb\.StopServer\(\);[\s\S]{0,200}NetworkHistory\.Forget\(Paths\.File\(NetworkHistory\.FileName\)\);[\s\S]{0,600}if \(KeepsApp\(network\)\)"), "");
        var app = Repo("src", "App.xaml.cs");
        var restore = app[app.IndexOf("void RestoreAndExit()", StringComparison.Ordinal)..app.IndexOf("void UninstallAndExit()", StringComparison.Ordinal)];
        check("Histórico: o --restore apaga-o também", restore.Contains("NetworkHistory.Forget(Paths.File(NetworkHistory.FileName));"), "");

        // ---------------- telemetria e contactos
        var code = Repo("src", "Views", "MainWindow.NetworkTest.cs");
        check("Network test: conta o diagnóstico, a Steam e a carga com os contadores que já existiam", code.Contains("Telemetry.CountDiagnosis(ordered);")
            && code.Contains("Telemetry.CountSteamStatus(steam);") && code.Contains("Telemetry.CountBufferbloat(via == \"phone\", r);"), "");
        check("Network test: o teste com carga e a Steam estão em What the app contacts", Contacts.All.Any(c => c.Hosts.Contains("stats.cs2ipchanger.workers.dev") && c.What.StartsWith("The test under load", StringComparison.Ordinal))
            && Contacts.All.Any(c => c.Hosts.Contains("api.steampowered.com") && c.What.Contains("Network test")), "");
        check("Network test: os textos estão nas 4 línguas", LocTests.Translated.All(l =>
        {
            var tr = Loc.Load(l);
            return new[] { "Network test", "Playable with issues", "Broken: nothing on the internet answers", "Phone against home", "Test under load", "Run test", "Earlier runs", MainWindow.WhatItChecks }
                .All(k => tr.TryGetValue(k, out var v) && v.Length > 0);
        }), "");
    }

    // A página Idle (src/Views/MainWindow.Idle.cs): três zonas, cada jogo numa só; vazio com a Steam fechada; erro do auxiliar
    static void Idle(Action<string, bool, string> check, string xaml, string design)
    {
        // ---------------- o registo e a navegação
        var idle = PageRegistry.Find("Idle");
        check("Idle: no grupo Steam, ordem 2 (antes de Achievements), com o módulo dos jogos e o relógio", idle != null && idle.Group == NavGroup.Steam && idle.Order == 2
            && idle.Module == "pickroute.steam-games" && idle.Glyph == ((char)0xE916).ToString() && idle.AutomationId == "NavIdle" && idle.Translated, "");
        var nav = Repo("src", "Views", "MainWindow.Nav.cs");
        check("Idle: PageOf e ShowPage abrem-na", nav.Contains("\"Idle\" => PageIdle") && nav.Contains("RadioButton NavIdle => NavOf(\"Idle\");")
            && Repo("src", "Views", "MainWindow.Window.cs").Contains("if (id == \"Idle\") ShowIdlePage();"), "");
        int At(string s) => xaml.IndexOf(s, StringComparison.Ordinal);
        check("Idle: o XAML fica entre Achievements e Log", At("x:Name=\"PageAchievements\"") < At("x:Name=\"PageIdle\"") && At("x:Name=\"PageIdle\"") < At("x:Name=\"PageLog\""), "");
        check("Idle: Page settings abre Steam and CS2, Modules (o Pages) e Privacy (o nome da conta)", MainWindow.PageSettingsAlso.TryGetValue("idle", out var g) && g.SequenceEqual(new[] { "Steam and CS2", "Modules", "Privacy" })
            && xaml.Contains("Tag=\"idle\" Content=\"Page settings\""), "");
        check("Idle: escondida de origem com Achievements", MainWindow.PartOfPage("Idle") == AppPart.SteamGames && !MainWindow.NavShown(Parts.All, "Idle")
            && MainWindow.NavShown(Parts.All.With(AppPart.SteamGames, true), "Idle"), "");

        // ---------------- a página (as medidas da imagem aprovada)
        var page = xaml.Substring(At("x:Name=\"PageIdle\""), At("x:Name=\"PageLog\"") - At("x:Name=\"PageIdle\""));
        check("Idle: moldura 24,16,24 e os 18 de baixo no conteúdo, e Start N games a azul, escondido sem jogos marcados",
            Framed(page, "IdleScroll") && Regex.IsMatch(page, @"x:Name=""IdleStartBtn""[^>]*Style=""\{StaticResource PrimaryFill\}""[^>]*Visibility=""Collapsed"""), "");
        check("Idle: o aviso cinzento da primeira vez, o mesmo de Achievements", page.Contains("Text=\"You use these at your own risk; Pickroute isn't responsible.\"")
            && page.Contains("Click=\"IdleGotIt_Click\"") && Repo("src", "Views", "MainWindow.Idle.cs").Contains("_s.SteamGamesNoticeSeen = true;"), "");
        check("Idle: três zonas com a peça Zone, título e contagem", Regex.Matches(page, @"<Border Style=""\{StaticResource Zone\}"">").Count == 3
            && new[] { "Running now", "Needs your OK", "Library" }.All(t => page.Contains($"<TextBlock Text=\"{t}\" Style=\"{{StaticResource ZoneTitle}}\"/>"))
            && new[] { "IdleRunCount", "IdleAskCount", "IdleLibCount" }.All(n => page.Contains($"x:Name=\"{n}\" Style=\"{{StaticResource ZoneCount}}\"")), "");
        check("Idle: Running now tem Stop all, a seta que a fecha e Stop por jogo; colunas 34 | nome | 200 | 150 | Stop (60 no mínimo, cresce com a língua), linhas de 36",
            page.Contains("Content=\"Stop all\"") && page.Contains("Click=\"IdleFold_Click\" AutomationProperties.Name=\"Fold Running now\"") && page.Contains("Click=\"IdleStop_Click\"")
            && Regex.IsMatch(page, @"<ColumnDefinition Width=""34""/>\s*<ColumnDefinition Width=""\*""/>\s*<ColumnDefinition Width=""200""/>\s*<ColumnDefinition Width=""150""/>\s*<ColumnDefinition Width=""Auto"" MinWidth=""60""/>")
            && page.Contains("Style=\"{StaticResource IdleRowBox}\" Height=\"36\""), "");
        check("Idle: Needs your OK pergunta na linha, com Idle anyway e Don't idle", page.Contains("Content=\"Idle anyway\"") && page.Contains("Content=\"Don't idle\"")
            && page.Contains("<Run Text=\"{Binding Bought, Mode=OneWay}\" Foreground=\"{StaticResource Warn}\"/>"), "");
        check("Idle: Library tem a procura de 200, All/Installed/Never played com contagens, a ordem e o ⋯; colunas 28 | 34 | nome | 110 | 140 | 300, linhas de 40",
            page.Contains("<Grid Width=\"200\" Margin=\"0,0,8,0\">") && page.Contains("Tag=\"Search games\"")
            && new[] { "IdleCountAll", "IdleCountInstalled", "IdleCountNever" }.All(n => page.Contains($"x:Name=\"{n}\" Style=\"{{StaticResource IdleFilterCount}}\""))
            && page.Contains("x:Name=\"IdleSortBtn\"") && page.Contains("Header=\"Most hours\"") && page.Contains("AutomationProperties.Name=\"More\"")
            && Regex.Matches(page, @"<ColumnDefinition Width=""28""/>\s*<ColumnDefinition Width=""34""/>\s*<ColumnDefinition Width=""\*""/>\s*<ColumnDefinition Width=""110""/>\s*<ColumnDefinition Width=""140""/>\s*<ColumnDefinition Width=""300""/>").Count == 2
            && page.Contains("Text=\"Game\"") && page.Contains("Text=\"Hours\"") && page.Contains("Text=\"Last played\"") && page.Contains("Height=\"40\""), "");
        check("Idle: o vazio é a Steam fechada, centrado, com Open Steam e Steam is open? Refresh", page.Contains("<StackPanel x:Name=\"IdleEmpty\" Style=\"{StaticResource EmptyCentre}\"")
            && page.Contains("Text=\"Steam isn't running.\"") && page.Contains("Text=\"Idle counts hours in your Steam games while you do something else. It needs Steam open and signed in.\"")
            && page.Contains("Content=\"Open Steam\"") && page.Contains("Content=\"Steam is open? Refresh\""), "");
        check("Idle: o erro é o ErrorBlock com Try again, How to turn UAC back on e Copy details", page.Contains("<Border x:Name=\"IdleErrorBox\" Style=\"{StaticResource ErrorBlock}\"")
            && page.Contains("Content=\"Try again\"") && page.Contains("Content=\"How to turn UAC back on\"") && page.Contains("Content=\"Copy details\""), "");
        check("Idle: as capturas pedem a página nos seus estados", Repo("tools", "shots.mjs").Contains("idle: 'idle'") && Repo("tools", "shots.mjs").Contains("idle-vazio | idle-erro"), "");
        check("Idle: o DESIGN.md tem a página", design.Contains("| Idle | `PageIdle` |") && design.Contains("- **Idle:**"), "");

        // ---------------- os textos (os da imagem aprovada)
        check("Resumo: a correr, horas desta sessão, a conta e quantos de 32", MainWindow.IdleSummaryParts(true, 4, TimeSpan.FromMinutes(313), "atlas", 4)
            .SequenceEqual(new[] { "4 running", "5.2 h this session", "Steam: atlas", "4 of 32 at once" }), string.Join(" | ", MainWindow.IdleSummaryParts(true, 4, TimeSpan.FromMinutes(313), "atlas", 4)));
        check("Resumo: nada a correr só diz isso e a conta; a Steam fechada só isso", MainWindow.IdleSummaryParts(true, 0, TimeSpan.Zero, "atlas", 0).SequenceEqual(new[] { "0 running", "Steam: atlas" })
            && MainWindow.IdleSummaryParts(false, 3, TimeSpan.FromHours(1), "atlas", 3).SequenceEqual(new[] { "Steam isn't running" }), "");
        check("Botão: Start 2 games, Start 1 game", MainWindow.IdleStartButton(2) == "Start 2 games" && MainWindow.IdleStartButton(1) == "Start 1 game", "");
        check("Tempo: horas:minutos", MainWindow.IdleClock(TimeSpan.FromMinutes(84)) == "1:24" && MainWindow.IdleClock(TimeSpan.FromSeconds(70)) == "0:01"
            && MainWindow.IdleClock(TimeSpan.FromHours(26)) == "26:00" && MainWindow.IdleClock(TimeSpan.FromSeconds(-5)) == "0:00", "");
        check("Horas: 412.6 h in all, 1,284 h in all, minutos abaixo de uma hora, nada sem número", MainWindow.IdleTotal(24756) == "412.6 h in all"
            && MainWindow.IdleTotal(77040) == "1,284 h in all" && MainWindow.IdleTotal(45) == "45 min in all" && MainWindow.IdleTotal(null) == ""
            && MainWindow.IdleHoursCell(1374) == "22.9" && MainWindow.IdleHoursCell(null) == "—", MainWindow.IdleTotal(77040));
        var now = new DateTime(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc);
        long Ago(double d) => new DateTimeOffset(now.AddDays(-d)).ToUnixTimeSeconds();
        var oct = new DateTimeOffset(new DateTime(2026, 10, 14, 20, 0, 0, DateTimeKind.Utc)).ToUnixTimeSeconds();
        check("Última vez: hoje, ontem, dias, a semana passada, semanas, depois o mês; nunca",
            MainWindow.IdleLastPlayed(Ago(0.2), now) == "Today" && MainWindow.IdleLastPlayed(Ago(1.5), now) == "Yesterday" && MainWindow.IdleLastPlayed(Ago(4), now) == "4 days ago"
            && MainWindow.IdleLastPlayed(Ago(9), now) == "Last week" && MainWindow.IdleLastPlayed(Ago(22), now) == "3 weeks ago"
            && MainWindow.IdleLastPlayed(oct, now) == DateTimeOffset.FromUnixTimeSeconds(oct).LocalDateTime.ToString("MMM yyyy", Loc.Culture) && MainWindow.IdleLastPlayed(0, now) == "Never", "");
        check("Letras: as dos jogos da imagem", new[] { "Dota 2", "Team Fortress 2", "Deep Rock Galactic", "Counter-Strike 2", "Left 4 Dead 2", "Half-Life 2", "Hades", "Terraria", "Rust", "App 12345" }
            .Select(MainWindow.IdleInitials).SequenceEqual(new[] { "D2", "TF", "DR", "CS", "L4", "HL", "HA", "TE", "RU", "A1" }) && MainWindow.IdleInitials("") == "?", "");
        check("Reembolso: comprado há 2 dias, hoje, ontem; sem data, menos de 14 dias", MainWindow.IdleBought((uint)Ago(2.3), now) == "Bought 2 days ago:"
            && MainWindow.IdleBought((uint)Ago(0.5), now) == "Bought today:" && MainWindow.IdleBought((uint)Ago(1.2), now) == "Bought yesterday:"
            && MainWindow.IdleBought(0, now) == "Bought less than 14 days ago:", "");
        const string uac = "Explorer itself runs as admin (UAC is off?), so the Steam helper can't start without admin.";
        check("Erro: o UAC desligado, como na imagem aprovada", MainWindow.IdleError(uac, 0)
            == ("Couldn't start the Steam helper", "Explorer runs as admin (UAC is off?), so the helper can't start without admin. No game is idling.", true), MainWindow.IdleError(uac, 0).Text);
        check("Erro: outro problema do auxiliar não fala do UAC; com jogos a correr não diz que nenhum está", !MainWindow.IdleError("Couldn't start the Steam helper", 2).Uac
            && MainWindow.IdleError("Couldn't start the Steam helper", 2).Text == "Windows didn't let it start." && MainWindow.IdleHelperError(uac)
            && MainWindow.IdleHelperError("The Steam helper didn't answer in 15 s.") && !MainWindow.IdleHelperError("This Steam account doesn't own the game.") && !MainWindow.IdleHelperError(null), "");
        check("Marcar: o limite da Steam e o CS2 aberto dizem porquê", MainWindow.IdleTickProblem(440, false, 30, 2) == "Steam counts at most 32 games at once."
            && MainWindow.IdleTickProblem(440, false, 30, 1) == null && MainWindow.IdleTickProblem(730, true, 0, 0) == "CS2 is open, so its hours already count.", "");

        // ---------------- a biblioteca: cada jogo numa zona só
        var games = new List<OwnedGame>
        {
            new() { AppId = 367520, Name = "Hollow Knight", Minutes = 1374, LastPlayed = Ago(9), Installed = true },
            new() { AppId = 413150, Name = "Stardew Valley", Minutes = 1860, LastPlayed = Ago(22) },
            new() { AppId = 570, Name = "Dota 2", Minutes = 24756, LastPlayed = Ago(0.1) },
            new() { AppId = 1145360, Name = "Hades", Minutes = 0 },
            new() { AppId = 730, Name = "Counter-Strike 2", Minutes = 77040, LastPlayed = Ago(0.1) },
            new() { AppId = 228980, Name = "Steamworks Common Redistributables" },
            new() { AppId = 12345, Minutes = 0 },
        };
        var lib = MainWindow.IdleLibrary(games, new HashSet<uint> { 570, 1145360 }, cs2Open: true);
        check("Biblioteca: sem os que correm, os que esperam o OK, o CS2 aberto e as ferramentas da Steam", lib.Select(x => x.AppId).SequenceEqual(new uint[] { 367520, 413150, 12345 })
            && MainWindow.IdleLibrary(games, new HashSet<uint>(), cs2Open: false).Any(x => x.AppId == 730) && MainWindow.IdleLibrary(null, new HashSet<uint>(), false).Count == 0, "");
        check("Biblioteca: filtros e procura", MainWindow.IdleMatches(games[0], "installed", "") && !MainWindow.IdleMatches(games[1], "installed", "")
            && MainWindow.IdleMatches(games[6], "never", "") && !MainWindow.IdleMatches(games[0], "never", "") && MainWindow.IdleMatches(games[1], "all", " stardew ")
            && MainWindow.IdleMatches(games[6], "all", "App 123") && !MainWindow.IdleMatches(games[0], "all", "zzz"), "");
        check("Biblioteca: por último jogado, por horas, por nome", MainWindow.IdleSorted(lib, "last").Select(x => x.AppId).SequenceEqual(new uint[] { 367520, 413150, 12345 })
            && MainWindow.IdleSorted(lib, "hours").First().AppId == 413150 && MainWindow.IdleSorted(lib, "name").Select(OwnedGames.Shown).SequenceEqual(new[] { "App 12345", "Hollow Knight", "Stardew Valley" })
            && MainWindow.IdleSortText("hours") == "Most hours" && MainWindow.IdleSortText("x") == "Last played", "");
        check("Biblioteca: um jogo que parou sozinho diz porquê; parado por ti, à espera do OK, a correr ou só das conquistas, não",
            MainWindow.IdleStopNote(true, GameRunState.Stopped, "Steam switched to another account.") == "Steam switched to another account."
            && MainWindow.IdleStopNote(true, GameRunState.Failed, "Steam was closed.") == "Steam was closed."
            && MainWindow.IdleStopNote(true, GameRunState.Stopped, "Stopped.") == null && MainWindow.IdleStopNote(true, GameRunState.Running, null) == null
            && MainWindow.IdleStopNote(true, GameRunState.Stopped, "Bought less than 14 days ago: idling can use up Steam's 2 hours for a refund.") == null
            && MainWindow.IdleStopNote(false, GameRunState.Stopped, "Done with the achievements.") == null, "");
        var row = new IdleRunRow { AppId = 730, Cs2 = true };
        check("Linha: o CS2 aberto conta sozinho, sem Stop nem relógio; a correr diz Running", row.StateText == "Counted by CS2 itself" && !row.ShowClock
            && new IdleRunRow { AppId = 570 }.StateText == "Running" && new IdleRunRow { AppId = 570, Starting = true }.StateText == "Starting…"
            && new IdleGameRow { Status = IdleStatus.Failed }.StatusText == "Didn't start" && new IdleGameRow().StatusText == "", "");

        // ---------------- o motor: no thread da UI, o relógio só com a página aberta
        var code = Repo("src", "Views", "MainWindow.Idle.cs");
        var games2 = Repo("src", "Views", "MainWindow.SteamGames.cs");
        check("Motor: o SteamGames.Changed passa para o thread da UI e só redesenha com a página aberta", games2.Contains("Dispatcher.BeginInvoke(IdleGamesChanged);")
            && code.Contains("void IdleGamesChanged() { if (PageIdle?.IsVisible == true) ShowIdle(); }"), "");
        check("Motor: o relógio só corre com a página aberta e um jogo a correr", code.Contains("var want = PageIdle.IsVisible && _idleRunRows.Any(r => !r.Cs2 && !r.Starting);")
            && code.Contains("else if (!want && _idleClock.IsEnabled) _idleClock.Stop();") && page.Contains("IsVisibleChanged=\"PageIdle_VisibleChanged\""), "");
        check("Motor: arranca pelo StartIdle, o sim do reembolso pelo refundOk, para pelo Stop e StopAll", code.Contains("await g.StartIdle(a, cs2, refundOk)")
            && code.Contains("await IdleStart(new List<uint> { r.AppId }, refundOk: true);") && code.Contains("await _games.Stop(r.AppId);") && code.Contains("await _games.StopIdle(\"Stopped.\");"), "");
        check("Motor: nada arranca sozinho ao abrir a página (só lê a biblioteca da conta)", Regex.Match(code, @"void ShowIdlePage\(bool force = false\)[\s\S]*?\n    \}").Value is var open
            && open.Contains("LibraryNow()") && open.Contains("RefreshLibrary(force)") && !open.Contains("StartIdle") && !open.Contains("Games is"), "");
    }

    // A página Achievements (src/Views/MainWindow.Achievements.cs) e a parte Idle e Achievements, escondida de origem
    static void Achievements(Action<string, bool, string> check, string xaml, string design)
    {
        // ---------------- o registo, a navegação e a parte escondida de origem
        var ach = PageRegistry.Find("Achievements");
        check("Achievements: no grupo Steam, ordem 3, com o módulo dos jogos e a bandeira", ach != null && ach.Group == NavGroup.Steam && ach.Order == 3
            && ach.Module == "pickroute.steam-games" && ach.Glyph == ((char)0xE7C1).ToString() && ach.AutomationId == "NavAchievements" && ach.Translated, "");
        var nav = Repo("src", "Views", "MainWindow.Nav.cs");
        check("Achievements: PageOf e ShowPage abrem-na", nav.Contains("\"Achievements\" => PageAchievements") && nav.Contains("RadioButton NavAchievements => NavOf(\"Achievements\");")
            && Repo("src", "Views", "MainWindow.Window.cs").Contains("if (id == \"Achievements\") ShowAchievementsPage();"), "");
        int At(string s) => xaml.IndexOf(s, StringComparison.Ordinal);
        check("Achievements: o XAML fica entre Crosshairs e Log", At("x:Name=\"PageCrosshairs\"") < At("x:Name=\"PageAchievements\"") && At("x:Name=\"PageAchievements\"") < At("x:Name=\"PageLog\""), "");
        check("Achievements: Page settings abre Steam and CS2, Modules (o Pages) e Privacy (o nome da conta)", MainWindow.PageSettingsAlso.TryGetValue("achievements", out var g) && g.SequenceEqual(new[] { "Steam and CS2", "Modules", "Privacy" })
            && xaml.Contains("Tag=\"achievements\" Content=\"Page settings\""), "");
        // 1.2: Achievements é uma parte à parte (estava com o Idle); umas definições antigas seguem o Idle (InstaladorTests.cs)
        check("Parte: Idle é a parte SteamGames e Achievements a sua", MainWindow.PartOfPage("Achievements") == AppPart.Achievements && MainWindow.PartOfPage("Idle") == AppPart.SteamGames, "");
        check("Parte: escondida de origem, também com Parts.All (como a app sempre foi)", !Parts.All.SteamGames && !Parts.All.Achievements && !MainWindow.NavShown(Parts.All, "Achievements")
            && MainWindow.NavShown(Parts.All.With(AppPart.Achievements, true), "Achievements") && MainWindow.NavShown(new Parts(true, true, true, true, true), "Achievements") && MainWindow.NavShown(Parts.All, "Crosshairs")
            && Parts.All.With(AppPart.SteamGames, true).Has(AppPart.SteamGames) && Parts.All.With(AppPart.SteamGames, true).With(AppPart.SteamGames, false) == Parts.All, "");
        var fresh = new Settings();
        check("Parte: uma instalação nova e umas definições antigas abrem com ela desligada", !fresh.PartSteamGames && fresh.Parts == Parts.All
            && Store.TryParse("{\"PartPhone\":true,\"SteamGamesPreview\":true}", out Settings old) && !old.PartSteamGames && !old.Parts.SteamGames, "");
        var s = new Settings();
        s.SetPart(AppPart.SteamGames, true);
        check("Parte: o interruptor liga o Idle e o resto fica igual (o Achievements já tem valor seu)", s.PartSteamGames && s.Parts == Parts.All with { SteamGames = true } && s.PartAchievements == false, "");
        check("Parte: o Log diz Idle", MainWindow.PartLogText(AppPart.SteamGames, true, "Settings > Pages") == "Idle is on (Settings > Pages)."
            && MainWindow.PartLogText(AppPart.SteamGames, false, null) == "Idle is off." && MainWindow.PartLogText(AppPart.Achievements, true, null) == "Achievements is on.", "");
        var parts = Repo("src", "Views", "MainWindow.Parts.cs");
        check("Parte: os interruptores de Settings seguem as partes, as portas não as mudam, ligar não arranca nada e desligar para os jogos",
            parts.Contains("PartSteamGamesBox.IsChecked = p.SteamGames;") && parts.Contains("PartAchievementsBox.IsChecked = p.Achievements;") && !parts.Contains("FindName(\"PartSteamGamesBox\")")
            && parts.Contains("_s.PartSteamGames, DoorPartAccounts.IsChecked == true, _s.Parts.Achievements, _s.Parts.Crosshairs, _s.Parts.Discord);")
            && parts.Contains("part is AppPart.SteamGames or AppPart.Achievements or AppPart.Crosshairs or AppPart.Discord) return;")
            && parts.Contains("else if (part == AppPart.SteamGames || part == AppPart.Achievements && !_s.Parts.GamesEngine) SteamGamesOff();") && Repo("src", "Views", "MainWindow.SteamGames.cs").Contains("_games?.StopAll("), "");
        // Settings > Pages > Show Idle and Achievements: a seguir ao de Profiles, como os outros, desligado de origem (a definição nova é false)
        // desde os três níveis o grupo a seguir ao Pages (o Modules) é o Appearance
        var pagesGroup = xaml.Substring(At("Header=\"Pages\""), At("Header=\"Appearance\"") - At("Header=\"Pages\""));
        check("Parte: Settings > Pages tem Show Idle a seguir a Profiles e Show Achievements a seguir, com a linha de descrição",
            Regex.IsMatch(pagesGroup, @"Text=""The same look on several Steam accounts\."" Style=""\{StaticResource OptSub\}""/>\s*</StackPanel>\s*</CheckBox>\s*<CheckBox x:Name=""PartSteamGamesBox"" Style=""\{StaticResource Switch\}"" Click=""PartSwitch_Click"" Tag=""SteamGames"" AutomationProperties.Name=""Show Idle"">\s*<StackPanel>\s*<TextBlock Text=""Show Idle""/>\s*<TextBlock Text=""[^""]+"" Style=""\{StaticResource OptSub\}""/>")
            && Regex.IsMatch(pagesGroup, @"<CheckBox x:Name=""PartAchievementsBox"" Style=""\{StaticResource Switch\}"" Click=""PartSwitch_Click"" Tag=""Achievements"" AutomationProperties.Name=""Show Achievements"">")
            && !Regex.IsMatch(pagesGroup, @"x:Name=""Part(SteamGames|Achievements)Box""[^>]*IsChecked") && Enum.TryParse<AppPart>("SteamGames", out _) && !new Settings().PartSteamGames
            && design.Contains("`PartProfilesBox`, `PartSteamGamesBox`, `PartAchievementsBox` |"), "");
        check("Parte: o texto dos interruptores está nas 4 línguas", LocTests.Translated.All(l => Regex.IsMatch(Repo("src", "Lang", l + ".json"), @"""Show Idle"": ""[^""]+""")
            && Regex.IsMatch(Repo("src", "Lang", l + ".json"), @"""Show Achievements"": ""[^""]+""")
            && Repo("src", "Lang", l + ".json").Contains("\"Steam games idling for hours. Off from the start.\": \"")), "");
        check("Parte: o modo demo liga-a só no demo (src/Privado), nunca o código público", !Directory.GetFiles(Path.Combine(SecurityTests.Repo(), "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !Regex.IsMatch(f, @"[\\/](bin|obj|Privado)[\\/]")).Any(f => File.ReadAllText(f).Contains("PartSteamGames = true")), "");

        // ---------------- a página (as medidas da imagem aprovada)
        // até à página seguinte (Idle)
        var page = xaml.Substring(At("x:Name=\"PageAchievements\""), At("x:Name=\"PageIdle\"") - At("x:Name=\"PageAchievements\""));
        check("Achievements: moldura 24,16,24 e os 18 de baixo no conteúdo, Discard e Apply N changes à direita, só com mudanças",
            Framed(page, "AchScroll") && Regex.IsMatch(page, @"x:Name=""AchChangesBox""[^>]*Visibility=""Collapsed""")
            && page.Contains("Content=\"Discard\"") && Regex.IsMatch(page, @"x:Name=""AchApplyBtn"" Style=""\{StaticResource PrimaryFill\}"""), "");
        check("Achievements: o jogo escolhe-se no resumo, com a seta", Regex.IsMatch(page, @"x:Name=""AchGameBtn""[^>]*Click=""AchGame_Click""") && page.Contains("Text=\"&#xE70D;\"")
            && page.Contains("<TextBlock x:Name=\"AchSummary\" FontSize=\"12.5\""), "");
        check("Achievements: o aviso cinzento só da primeira vez, com Got it", page.Contains("Text=\"You use these at your own risk; Pickroute isn't responsible.\"")
            && page.Contains("Content=\"Got it\"") && Regex.IsMatch(page, @"x:Name=""AchNotice""[^>]*Visibility=""Collapsed""") && !new Settings().SteamGamesNoticeSeen, "");
        check("Achievements: a barra tem a procura de 200, a cápsula All/Unlocked/Locked com contagens e o ⋯",
            page.Contains("<Grid Width=\"200\" Margin=\"0,0,8,0\">") && page.Contains("Tag=\"Search achievements\"") && page.Contains("CornerRadius=\"14\"")
            && new[] { "AchCountAll", "AchCountUnlocked", "AchCountLocked" }.All(n => page.Contains($"x:Name=\"{n}\" Style=\"{{StaticResource AchFilterCount}}\"")), "");
        check("Achievements: o ⋯ tem Unlock all, Refresh, History e no fim, por baixo de uma linha, Lock all… a vermelho",
            Regex.IsMatch(page, @"Header=""Unlock all""[\s\S]*Header=""Refresh""[\s\S]*Header=""History""[\s\S]*<Separator/>\s*<MenuItem x:Name=""AchLockAllItem"" Header=""Lock all…""[^>]*Foreground=""\{StaticResource Bad\}"""), "");
        check("Achievements: colunas 44 | nome | Unlocked 190 | 40, linhas de 52, a imagem a 32",
            Regex.Matches(page, @"<ColumnDefinition Width=""44""/>\s*<ColumnDefinition Width=""\*""/>\s*<ColumnDefinition Width=""190""/>\s*<ColumnDefinition Width=""40""/>").Count == 2
            && page.Contains("<Setter Property=\"Height\" Value=\"52\"/>") && page.Contains("<Setter Property=\"Width\" Value=\"32\"/>") && page.Contains("Text=\"Achievement\"") && page.Contains("Text=\"Unlocked\""), "");
        check("Achievements: os do servidor do jogo têm o cadeado e não têm caixa", page.Contains("<DataTrigger Binding=\"{Binding Protected}\" Value=\"True\">\n                                                                        <Setter Property=\"Visibility\" Value=\"Collapsed\"/>")
            && page.Contains("Text=\"&#xE72E;\""), "");
        check("Achievements: Lock all pergunta no ecrã com a peça AskDanger e o botão vermelho", page.Contains("<Border x:Name=\"AchAsk\" Style=\"{StaticResource AskDanger}\"")
            && page.Contains("x:Name=\"AchAskBtn\" Style=\"{StaticResource AchDangerFill}\"") && page.Contains("<Border x:Name=\"b\" Background=\"{StaticResource Bad}\""), "");
        check("Achievements: o erro é o ErrorBlock com Try again, Open Steam e Copy details", page.Contains("<Border x:Name=\"AchErrorBox\" Style=\"{StaticResource ErrorBlock}\"")
            && page.Contains("Content=\"Try again\"") && page.Contains("Content=\"Open Steam\"") && page.Contains("Content=\"Copy details\""), "");
        check("Achievements: o vazio é centrado, com Pick a game e os recentes", page.Contains("<StackPanel x:Name=\"AchEmpty\" Style=\"{StaticResource EmptyCentre}\"")
            && page.Contains("Text=\"Pick a game to see its achievements.\"") && page.Contains("Text=\"Each one with the date it was unlocked. Unlock or lock them, then undo from History.\"")
            && page.Contains("Content=\"Pick a game\"") && page.Contains("Style=\"{StaticResource EmptyOpts}\"") && page.Contains("Text=\"Recent\""), "");
        check("Achievements: History é o painel de 440 da direita, com Undo", page.Contains("<Grid x:Name=\"AchHistoryPanel\" Width=\"440\" HorizontalAlignment=\"Right\"")
            && page.Contains("Click=\"AchUndo_Click\""), "");
        check("Achievements: o que é só ícone tem nome para o leitor de ecrã", page.Contains("AutomationProperties.Name=\"More\"") && page.Contains("AutomationProperties.Name=\"Close\"")
            && page.Contains("AutomationProperties.Name=\"Pick a game\""), "");
        check("Achievements: as capturas pedem a página nos seus estados", Repo("tools", "shots.mjs").Contains("achievements: 'achievements'")
            && Repo("tools", "shots.mjs").Contains("achievements-vazio | achievements-erro | achievements-perigo"), "");
        check("Achievements: o DESIGN.md tem a página", design.Contains("| Achievements | `PageAchievements` |") && design.Contains("- **Achievements:**"), "");

        // ---------------- os textos
        check("Resumo: conta da Steam, desbloqueadas, as do servidor do jogo e as mudanças",
            MainWindow.AchSummaryParts("atlas", 51, 31, 1, 2, 1).SequenceEqual(new[] { "Steam: atlas", "31 of 51 unlocked", "1 set by the game's servers", "3 changes: 2 to unlock, 1 to lock" })
            && MainWindow.AchSummaryParts(null, 10, 0, 0, 0, 0).SequenceEqual(new[] { "0 of 10 unlocked" }), "");
        check("Resumo: uma mudança, só para trancar", MainWindow.AchChangesText(0, 1) == "1 change: 1 to lock" && MainWindow.AchChangesText(0, 0) == null
            && MainWindow.AchApplyButton(3) == "Apply 3 changes" && MainWindow.AchApplyButton(1) == "Apply 1 change", "");
        check("Lock all: diz quantas, no jogo, e que o Undo volta a desbloquear com a data de hoje",
            MainWindow.AchLockAllText(31, "Portal 2") == ("Locks 31 achievements in Portal 2 now.", "⋯ > History unlocks them again, with today's date.", "Lock 31")
            && MainWindow.AchLockAllText(1, "Hades").Lead == "Locks 1 achievement in Hades now.", "");
        check("Erro: a Steam não mandou a tempo, como na imagem aprovada", MainWindow.AchError("Steam didn't send this game's stats in time.")
            == ("Steam didn't send this game's stats in time", "The achievements can't be shown or changed until Steam answers. Nothing was changed."), "");
        check("Erro: Steam fechada e outro erro dizem que nada mudou", MainWindow.AchError("Steam isn't open.").Title == "Steam isn't open"
            && MainWindow.AchError("This Steam account doesn't own the game.") == ("This Steam account doesn't own the game", "The achievements can't be shown or changed now. Nothing was changed.")
            && MainWindow.AchError("a\nb").Title == "a b" && MainWindow.AchError(null).Title.Length > 0, "");
        check("Aviso no fim: quantas mudaram, e as que a Steam recusou", MainWindow.AchAppliedText(3, 0) == "3 achievements changed. ⋯ > History takes it back."
            && MainWindow.AchAppliedText(1, 0).StartsWith("1 achievement changed") && MainWindow.AchAppliedText(2, 1).Contains("1 refused by Steam") && MainWindow.AchAppliedText(0, 0).StartsWith("Nothing changed"), "");
        check("Data: dia, mês, ano e hora no fuso deste PC; sem data, nada", MainWindow.AchDate(0) == ""
            && MainWindow.AchDate(1741813440) == DateTimeOffset.FromUnixTimeSeconds(1741813440).LocalDateTime.ToString("d MMM yyyy HH:mm", Loc.Culture), MainWindow.AchDate(1741813440));

        // ---------------- as linhas: uma caixa só marca
        AchRow Row(string id, bool on, bool prot = false) => new() { Id = id, Name = id, Desc = "line " + id, Achieved = on, Protected = prot, Date = on ? "12 Mar 2025 21:04" : "" };
        var a = Row("a", true); a.Target = true;
        var b = Row("b", false); b.Target = true;
        var c = Row("c", true); c.Target = false;
        var p = Row("p", false, true); p.Target = false;
        check("Linha: sem mudança mostra a data ou Locked; mudada diz Unlocks/Locks on Apply; a do servidor diz quem a põe",
            a.Show == AchShow.Date && a.StateText == "12 Mar 2025 21:04" && b.Show == AchShow.Unlocks && b.StateText == "Unlocks on Apply" && c.Show == AchShow.Locks
            && c.StateText == "Locks on Apply" && p.Show == AchShow.Servers && p.StateText == "Set by the game's servers" && Row("d", false).StateText == "Locked", "");
        check("Linha: a imagem acende como fica depois do Apply; a do servidor nunca muda", b.Lit && !c.Lit && !p.Lit && !p.Changed && p.Glyph == ((char)0xE72E).ToString()
            && a.Glyph == ((char)0xE7C1).ToString(), "");
        var changes = MainWindow.AchChanges(new[] { a, b, c, p });
        check("Apply: só as caixas mudadas vão, cada uma para o lado certo", changes.Count == 2 && changes[0].Id == "b" && changes[0].On && changes[1].Id == "c" && !changes[1].On, "");
        check("Filtro e procura: All, Unlocked e Locked pelo que a Steam tem agora; nome ou linha",
            MainWindow.AchMatches(c, "unlocked", "") && !MainWindow.AchMatches(b, "unlocked", "") && MainWindow.AchMatches(b, "locked", " ") && MainWindow.AchMatches(a, "all", "LINE A")
            && !MainWindow.AchMatches(a, "all", "zzz"), "");
        var games = new[]
        {
            new OwnedGame { AppId = 620, Name = "Portal 2", LastPlayed = 300 }, new OwnedGame { AppId = 730, Name = "Counter-Strike 2", LastPlayed = 999 },
            new OwnedGame { AppId = 1145360, Name = "Hades", LastPlayed = 200 }, new OwnedGame { AppId = 548430, Name = "Deep Rock Galactic", LastPlayed = 100 },
            new OwnedGame { AppId = 400, Name = "Portal" }, new OwnedGame { AppId = 12345 },
        };
        check("Jogos: o CS2 e os sem nome ficam de fora; os recentes pela última vez jogados",
            MainWindow.AchPickable(games).Select(x => x.AppId).SequenceEqual(new uint[] { 620, 1145360, 548430, 400 })
            && MainWindow.AchRecent(games).Select(x => x.Name).SequenceEqual(new[] { "Portal 2", "Hades", "Deep Rock Galactic" }) && MainWindow.AchRecent(null).Count == 0, "");
        var h = new HistoryEntry { Action = "lock-all", Changes = Enumerable.Range(0, 31).Select(i => new AchievementChange { Id = "x" + i, On = false }).ToList() };
        check("History: cada linha diz o que foi e quantas", MainWindow.AchHistoryTitle(h) == "Lock all: 31 locked"
            && MainWindow.AchHistoryTitle(new HistoryEntry { Action = "set", Changes = { new() { Id = "a", On = true }, new() { Id = "b", On = true }, new() { Id = "c", On = false } } }) == "Apply: 2 unlocked, 1 locked", "");
        var code = Repo("src", "Views", "MainWindow.Achievements.cs");
        check("Undo: só na conta da Steam em que foi feito, dito antes de abrir o jogo, e pelo SteamGames.Undo",
            code.Contains("SteamGames.UndoAccountProblem(h.SteamId, Steam.InUseSteamId())") && code.Contains("await g.Undo(h, Steam.Cs2Running, AchievementHistoryFile)")
            && code.Contains("_achievementHistory.Save(Paths.File(AchievementHistory.FileName))"), "");
        check("Unlock all só marca; Lock all vai depois da pergunta", code.Contains("foreach (var c in SteamGames.UnlockAll(_achItems)) _achPending[c.Id] = true;")
            && code.Contains("await AchSet(changes, \"lock-all\");"), "");

        // ---------------- as imagens da Steam: um endereço novo, só com a parte ligada, nada no demo
        check("Imagens: o endereço do CDN da Steam com o jogo e o ficheiro", Steam.AchievementIconUrl(620, "0123abcd.jpg") == "https://cdn.steamstatic.com/steamcommunity/public/images/apps/620/0123abcd.jpg"
            && Steam.AvatarUrl(Steam.AchievementIconUrl(620, "0123abcd.jpg")), "");
        check("Imagens: nada com pastas, outro tipo de ficheiro ou sem jogo", new[] { "../a.jpg", "a/b.jpg", "a.exe", "a.jpg?x=1", "", null }.All(f => Steam.AchievementIconUrl(620, f) == null)
            && Steam.AchievementIconUrl(0, "a.jpg") == null, "");
        var line = Contacts.All.Single(x => x.Hosts.Contains("cdn.steamstatic.com"));
        check("Imagens: o CDN está em What the app contacts, ligado só com Idle e Achievements", !line.On(new Contacts.State(true, true, true, true, true, true, true))
            && line.On(new Contacts.State(false, false, false, false, false, false, SteamGames: true)) && Repo("docs", "TELEMETRY.md").Contains("| Steam | `cdn.steamstatic.com` |"), "");
        check("Imagens: nenhuma no modo demo nem na gravação", code.Contains("if (_demo || Rec.On) return;"), "");
    }
}
