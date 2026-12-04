using System.IO;
using System.Text.RegularExpressions;
using SRT;
using SRT.Core;

// As páginas dos módulos: as peças comuns no Theme.xaml (zona, bloco de erro, vazio centrado, confirmação no ecrã) e a página
// Crosshairs (src/Views/MainWindow.Crosshairs.cs): colar um código, From an account…, a lista, Apply to accounts e o vazio.
static class PaginasModulosTests
{
    static string Repo(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo() }.Concat(p).ToArray())).Replace("\r\n", "\n");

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
        check("Crosshairs: Page settings abre os grupos da página", MainWindow.PageSettingsGroups.ContainsKey("crosshairs") && xaml.Contains("Tag=\"crosshairs\" Content=\"Page settings\""), "");

        // ---------------- a página (as medidas das imagens aprovadas)
        var page = xaml.Substring(At("x:Name=\"PageCrosshairs\""), At("x:Name=\"PageLog\"") - At("x:Name=\"PageCrosshairs\""));
        check("Crosshairs: moldura 24,16,24,18, Add crosshair a azul, a barra com a procura de 200, From an account… e ⋯",
            page.Contains("<ScrollViewer x:Name=\"XhScroll\" Padding=\"24,16,24,18\"") && Regex.IsMatch(page, @"x:Name=""XhAddBtn""[^>]*Style=""\{StaticResource PrimaryFill\}""")
            && page.Contains("<Grid Width=\"200\">") && page.Contains("Tag=\"Search crosshairs\"") && page.Contains("Content=\"From an account…\"")
            && page.Contains("Header=\"Import a list…\"") && page.Contains("Header=\"Export the list…\""), "");
        check("Crosshairs: colunas 50 | nome | código 220 | 36 | 30, linhas de 54 com a mira a 36",
            Regex.Matches(page, @"<ColumnDefinition Width=""50""/>\s*<ColumnDefinition Width=""\*""/>\s*<ColumnDefinition Width=""220""/>\s*<ColumnDefinition Width=""36""/>\s*<ColumnDefinition Width=""30""/>").Count == 2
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
            MainWindow.XhPasteCheck("CSGO-VbOad-mY3Fr-SNbeB-YQtG").Error == "This code is cut short: a crosshair code is CSGO- and five groups of 5 letters."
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
        check("Aplicar: o rodapé diz quantas mudam, o backup e o Undo last sync", MainWindow.XhApplyHint(3, false) == ("3 accounts will change.", " A backup is made first; Undo last sync takes it back.")
            && MainWindow.XhApplyHint(1, false).Lead == "1 account will change." && MainWindow.XhApplyHint(2, true).Tail.Contains("CS2 is open")
            && MainWindow.XhApplyButton(3) == "Apply to 3 accounts" && MainWindow.XhApplyButton(0) == "Apply", "");
        check("Aplicar: o aviso no fim diz o que aconteceu", MainWindow.XhAppliedText("drift", 3, 0, 0) == "drift is on 3 accounts. Undo last sync takes it back."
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
    }
}
