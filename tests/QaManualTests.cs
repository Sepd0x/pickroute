#nullable enable
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using SRT;
using SRT.Core;

// 28 nov., o QA à mão da 1.1.0 (publish/plano-28nov/QA-relatorio.md), um teste por achado corrigido: Q1 a caixa In rotation de uma conta
// escondida, Q2 o Show hidden sem mexer na barra, Q3 a dica de Start with Windows sem o nome antigo, Q4 o Log só em inglês, Q5 a Connection
// só diz regiões bloqueadas com a regra posta, Q8 o "200 ms" longe dos continentes, Q9 a linha repetida, Q11 o popup dos presets fecha,
// Q12 o nome do preset num lugar fixo, Q14 o rodapé com o espaço todo, Q15 os cortes, Q16 a ajuda do Steam name, Q17 a contagem com as
// escondidas à vista, Q18 "private" nas linhas, Q21 o porquê no sítio certo, Q23 as colunas de Servers maximizada, Q24 o Choose what shows.
static class QaManualTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    static string Body(string src, string from)
    {
        var at = src.IndexOf(from, StringComparison.Ordinal);
        if (at < 0) return "";
        var end = src.IndexOf("\n    }", at, StringComparison.Ordinal);
        return end < 0 ? src[at..] : src[at..end];
    }

    /// <summary>The XAML element that starts at <paramref name="start"/>, up to its matching closing tag.</summary>
    static string Element(string xaml, string start, string tag)
    {
        var at = xaml.IndexOf(start, StringComparison.Ordinal);
        if (at < 0) return "";
        var depth = 0;
        var re = new Regex($@"<(/?){tag}\b[^>]*?(/?)>");
        foreach (Match m in re.Matches(xaml, at))
        {
            if (m.Groups[1].Value == "/") depth--;
            else if (m.Groups[2].Value != "/") depth++;
            if (depth == 0) return xaml[at..(m.Index + m.Length)];
        }
        return "";
    }

    const string Ns = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";

    public static void Run(Action<string, bool, string> check)
    {
        var xaml = Src("MainWindow.xaml");
        var acc = Src("Views", "MainWindow.Accounts.cs");
        var before = Loc.Lang;
        try
        {
            Loc.Init("en");
            Contas(check, xaml, acc);
            Textos(check, xaml);
            Regioes(check, xaml);
            Paginas(check, xaml);
        }
        finally { Loc.Init(before); }

        Exception? error = null;
        var t = new Thread(() => { try { Medidas(check, xaml); } catch (Exception ex) { error = ex.GetBaseException(); } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        check("QA 28 nov.: as medidas com WPF correram até ao fim", error == null, error?.ToString() ?? "");
    }

    // ---------------- Q1, Q2, Q17, Q18: Accounts
    static void Contas(Action<string, bool, string> check, string xaml, string acc)
    {
        var meta = new Dictionary<string, AccountMeta> { ["1"] = new AccountMeta(), ["2"] = new AccountMeta { Hidden = true, ExcludeQuick = false } };
        var locals = new[] { new LocalAccount("1", "a", "A", false, 0), new LocalAccount("2", "b", "B", false, 0) };
        var hiddenItems = new List<AccountItem>();
        var items = MainWindow.AccountItems(locals, meta, null, false, out _, hiddenItems);
        var shown = items[0];
        var hidden = hiddenItems[0];
        check("QA Q1: uma conta escondida não muda a rotação pela caixa nem pelo menu, e o menu diz o mesmo que a caixa vazia",
            !hidden.RotationEditable && !hidden.InRotation && hidden.QuickMenuText == "Out of rotation while hidden"
            && shown.RotationEditable && shown.InRotation && shown.QuickMenuText == "Take out of rotation", hidden.QuickMenuText);
        check("QA Q1: a caixa do cartão e a da linha ficam desligadas numa escondida (com a dica a explicar) e o menu também",
            Regex.Matches(xaml, @"IsChecked=""\{Binding InRotation, Mode=OneWay\}"" Click=""AccToggleQuick_Click"" IsEnabled=""\{Binding RotationEditable\}"" ToolTipService\.ShowOnDisabled=""True""").Count == 2
            && xaml.Contains("<MenuItem Header=\"{Binding QuickMenuText}\" Tag=\"&#xE8AB;\" Click=\"AccToggleQuick_Click\" IsEnabled=\"{Binding RotationEditable}\"/>"), "");
        var toggle = Body(acc, "void AccToggleQuick_Click(");
        check("QA Q1: um clique que chegue mesmo assim não tira a escondida da rotação (antes mudava o ExcludeQuick)",
            toggle.IndexOf("if (!a.RotationEditable)", StringComparison.Ordinal) is > 0 and var g && g < toggle.IndexOf("a.Meta.ExcludeQuick = !a.Meta.ExcludeQuick", StringComparison.Ordinal), "");

        var btn = Element(xaml, "<Button x:Name=\"AccUnhideBtn\"", "Button");
        check("QA Q2: o Show hidden tem o lugar guardado (Hidden, não Collapsed) e as duas palavras no mesmo sítio",
            btn.Contains("Visibility=\"Hidden\"") && btn.Contains("x:Name=\"AccUnhideShow\" Text=\"Show hidden\"") && btn.Contains("x:Name=\"AccUnhideHide\" Text=\"Hide hidden\" Visibility=\"Hidden\"")
            && acc.Contains("AccUnhideBtn.Visibility = ShowUnhide(_accHidden) ? Visibility.Visible : Visibility.Hidden;") && !acc.Contains("AccUnhideBtn.Content ="), "");

        check("QA Q17: com Show hidden a contagem diz que as escondidas estão na lista (\"3 of 3 · 1 hidden on the list\" com 4 cartões)",
            MainWindow.HiddenCountText(0, 0) == null && MainWindow.HiddenCountText(1, 0) == "1 hidden" && MainWindow.HiddenCountText(1, 1) == "1 hidden on the list"
            && MainWindow.HiddenCountText(3, 1) == "1 of 3 hidden on the list"
            && acc.Contains("var hid = HiddenCountText(_accHidden, _showHidden ? _accShown.Count(a => a.Meta.Hidden) : 0);"), MainWindow.HiddenCountText(1, 1) ?? "");

        var row = Element(xaml, "<DataTemplate x:Key=\"AccountRow\">", "DataTemplate");
        check("QA Q18: a vista em linhas diz \"private\" como a grelha", row.Contains("Text=\"private\" Visibility=\"{Binding Private, Converter={StaticResource Vis}}\""), "");
    }

    // ---------------- Q3, Q4, Q9, Q21: textos
    static void Textos(Action<string, bool, string> check, string xaml)
    {
        var box = Regex.Match(xaml, @"<CheckBox x:Name=""StartWithWindowsBox""(?:[^>""]|""[^""]*"")*>").Value;
        check("QA Q3: a dica de Start with Windows sem o nome antigo, sem a pasta partida e sem --restore",
            box.Contains("ToolTip=\"A scheduled task opens the app") && !box.Contains("CS2 IP Changer") && !box.Contains("--restore") && !box.Contains("C:\\"), box.Length.ToString());
        var tip = Regex.Match(box, "ToolTip=\"([^\"]*)\"").Groups[1].Value.Replace("&gt;", ">");
        foreach (var code in new[] { "pt-BR", "es", "ru", "tr" })
        {
            var t = Loc.Load(code);
            check($"QA Q3: {code} tem a dica nova, sem CS2 IP Changer", t.TryGetValue(tip, out var v) && !v.Contains("CS2 IP Changer") && !v.Contains("--restore"), "");
        }

        Loc.Init("pt-BR");
        try
        {
            check("QA Q4: as contagens do Log ficam em inglês noutra língua (era \"4 Conta Steam on this PC.\")",
                Fmt.CountEn(4, "Steam account") == "4 Steam accounts" && Fmt.CountEn(1, "Steam account") == "1 Steam account" && Fmt.Count(4, "Steam account") != "4 Steam accounts"
                && MainWindow.AddedText(3).Contains("for 3 Steam accounts that logged in"), Fmt.Count(4, "Steam account"));
            check("QA Q9: a linha repetida fica em inglês noutra língua", Log.RepeatedText("x", 2) == "(\"x\" repeated 2 more times)", Log.RepeatedText("x", 2));
        }
        finally { Loc.Init("en"); }
        // nenhuma chamada ao Log com Fmt.Count (a que traduz): todas com Fmt.CountEn
        var bad = new List<string>();
        foreach (var f in Directory.GetFiles(Path.Combine(SecurityTests.Repo(), "src"), "*.cs", SearchOption.AllDirectories))
        {
            if (f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) || f.Contains(Path.DirectorySeparatorChar + "Privado" + Path.DirectorySeparatorChar)) continue;
            var s = File.ReadAllText(f);
            foreach (Match m in Regex.Matches(s, @"\bLog\.(Info|Warn|Error|Ok)\("))
            {
                var end = s.IndexOf(";", m.Index, StringComparison.Ordinal);
                if (end > 0 && s[m.Index..end].Contains("Fmt.Count(")) bad.Add(Path.GetFileName(f) + ": " + s.Substring(m.Index, Math.Min(70, end - m.Index)));
            }
        }
        check("QA Q4: nenhuma linha do Log conta com Fmt.Count (traduzido), só com Fmt.CountEn", bad.Count == 0, string.Join(" | ", bad.Take(3)));

        var line = Log.RepeatedText("Regions: cs2.exe wasn't found.", 1);
        var longer = Log.RepeatedText(new string('a', 100), 3);
        check("QA Q9: a linha repetida diz que linha conta, sem \"above\" (o Log mostra o mais recente em cima)",
            line == "(\"Regions: cs2.exe wasn't found.\" repeated 1 more time)" && !line.Contains("above") && longer.Length < 90 && longer.Contains("…\" repeated 3 more times")
            && Src("Core", "Util.cs").Contains("Text = RepeatedText(_lastText, _repeats)"), line);

        var pages = MainWindow.PartLogText(AppPart.Phone, false, "Settings > Pages");
        check("QA Q21: o porquê vem logo a seguir a \"are off\", e o Phone setup acaba a frase",
            pages.StartsWith("Phone features (Connection, Servers) are off (Settings > Pages): no adb") && pages.EndsWith("or open Phone setup.")
            && MainWindow.PartLogText(AppPart.Phone, false, null).StartsWith("Phone features (Connection, Servers) are off: no adb")
            && MainWindow.PartLogText(AppPart.Configs, true, "Configs opened") == "Configs is on (Configs opened).", pages);
    }

    // ---------------- Q5, Q8, Q11, Q12: Regions e Connection
    static void Regioes(Action<string, bool, string> check, string xaml)
    {
        check("QA Q5: só conta como bloqueado com a regra posta e sem erro",
            MainWindow.BlockingNow(3, false, null) == 0 && MainWindow.BlockingNow(3, true, null) == 3 && MainWindow.BlockingNow(3, true, "failed") == 0 && MainWindow.BlockingNow(0, true, null) == 0, "");
        check("QA Q5: sem o CS2 (regra não escrita) a Connection diz que nada está bloqueado",
            MainWindow.OffSeen(false, MainWindow.BlockingNow(30, false, null)) == "CS2 and every server see your home IP, and nothing is blocked."
            && Src("Views", "MainWindow.Protection.cs").Contains("var regions = BlockingNow(_s.BlockedRegions?.Count ?? 0, _cs2Regions?.RuleOn == true, _cs2Regions?.Error);"), "");

        // Q8: as medidas do mostrador (centro a 288, anéis 50 + 0,62 px/ms, arco a 180, nomes a partir de 190)
        double P(int ms) => (50 + ms * 0.62) * 0.7071;
        const double W200 = 40, W150 = 20, H = 14;   // "200 ms" e "150" em Cascadia Mono a 11 px, com folga
        var reach = RegionDial.ScaleLabelReach(P(200), W200, H);
        var reachRu = RegionDial.ScaleLabelReach(P(200), 46, H);
        check("QA Q8: o \"200 ms\" fica dentro do arco, a pelo menos 8 px dos nomes dos continentes (antes chegava a 189)",
            reach <= 180 && reachRu <= 180, $"{reach:0.0} / {reachRu:0.0}");
        var top200 = P(200) - H / 2;
        var bottom150 = P(150) + H / 2;
        check("QA Q8: os outros números ficam no anel, e o \"200 ms\" não toca no \"150\"",
            Math.Abs(RegionDial.ScaleLabelLeft(P(50), 14, H) - (P(50) - 7)) < 0.01 && Math.Abs(RegionDial.ScaleLabelLeft(P(150), W150, H) - (P(150) - W150 / 2)) < 0.01
            && bottom150 < top200, $"{bottom150:0} < {top200:0}");

        // Q13: a 1240 x 800 a coluna da roda tem ~639 px para uma roda de 576; maximizada sobram ~450 px ao lado
        check("QA Q13: a 1240 a roda fica onde estava; maximizada fica a meio do espaço; pelo meio desliza sem saltar",
            MainWindow.DialLeft(639, 576) == 0 && MainWindow.DialLeft(576 + MainWindow.DialSlack, 576) == 0
            && Math.Abs(MainWindow.DialLeft(1620, 1170) - 225) < 0.01 && Math.Abs(MainWindow.DialLeft(576 + 2 * MainWindow.DialSlack, 576) - MainWindow.DialSlack) < 0.01
            && MainWindow.DialLeft(576 + 105, 576) is > 0 and < 52.5 && MainWindow.DialLeft(500, 900) == 0 && MainWindow.DialLeft(0, 0) == 0
            && xaml.Contains("IsVisibleChanged=\"PageRegions_VisibleChanged\"\n                          SizeChanged=\"RegionDialRoom_SizeChanged\">"),
            MainWindow.DialLeft(1620, 1170).ToString("0.0"));

        var presets = Src("Views", "MainWindow.RegionPresets.cs");
        var edit = Body(presets, "async Task EditRegionPreset(");
        var remove = Body(presets, "async void RegionPresetRemove_Click(");
        check("QA Q11: Save, Rename e Remove fecham o popup dos presets antes da pergunta",
            edit.IndexOf("RegionPresetsPanel.IsExpanded = false;", StringComparison.Ordinal) is > 0 and var e1 && e1 < edit.IndexOf("await Ask(", StringComparison.Ordinal)
            && remove.IndexOf("RegionPresetsPanel.IsExpanded = false;", StringComparison.Ordinal) is > 0 and var r1 && r1 < remove.IndexOf("await Ask(", StringComparison.Ordinal), "");

        var pill = Element(xaml, "<Style x:Key=\"PresetPill\"", "Style");
        check("QA Q12: o nome do preset num lugar de 96 px, com \"...\" e a dica, para os botões ao lado não andarem",
            pill.Contains("<TextBlock Text=\"{Binding Tag, RelativeSource={RelativeSource AncestorType=Expander}}\" FontWeight=\"SemiBold\"\n")
            && Regex.IsMatch(pill, @"AncestorType=Expander\}\}"" FontWeight=""SemiBold""\s+Width=""96"" TextTrimming=""CharacterEllipsis"" local:Look\.TrimTip=""True""/>"), "");
    }

    // ---------------- Q15, Q16, Q23, Q24: páginas
    static void Paginas(Action<string, bool, string> check, string xaml)
    {
        check("QA Q15: país, dica de Regions, lista de Settings e etiquetas de Profiles mostram o texto inteiro na dica quando cortam",
            xaml.Contains("Text=\"{Binding Country}\" Foreground=\"{StaticResource Muted}\" VerticalAlignment=\"Center\" TextTrimming=\"CharacterEllipsis\" Margin=\"0,0,10,0\" local:Look.TrimTip=\"True\"/>")
            && xaml.Contains("Text=\"Just one region? Point at it: Only this region\" Foreground=\"{StaticResource Faint}\" HorizontalAlignment=\"Right\" Margin=\"12,0,0,0\" TextTrimming=\"CharacterEllipsis\" local:Look.TrimTip=\"True\"/>")
            && Element(xaml, "<Style x:Key=\"SetNavItem\"", "Style").Contains("<Setter Property=\"local:Look.TrimTip\" Value=\"True\"/>")
            && Element(xaml, "<Style x:Key=\"TplLabel\"", "Style").Contains("<Setter Property=\"local:Look.TrimTip\" Value=\"True\"/>"), "");
        check("QA Q15: as etiquetas da privacidade passam a duas linhas (\"Detalhes de jogos\", \"Игровая информация\")",
            Regex.Matches(xaml, @"Style=""\{StaticResource TplLabel\}"" Width=""90""[^/]*TextWrapping=""Wrap"" LineHeight=""14"" LineStackingStrategy=""BlockLineHeight"" MaxHeight=""28""/>").Count == 5, "");
        check("QA Q15: o Custom URL cabe na janela mínima, o exemplo foi para a dica",
            xaml.Contains("Tag=\"Empty = removed\" TextChanged=\"TplField_Changed\"") && xaml.Contains("use {n} when you pick more than one, e.g. nightfall{n}.\"/>")
            && !xaml.Contains("e.g. nightfall{n}\" TextChanged"), "");
        check("QA Q15: Configs dá o resto à coluna da conta (nome e mira) a partir dos 1240: Last change até 180 e Sync status até 200, nas três grelhas",
            Regex.Matches(xaml, @"<ColumnDefinition Width=""326\*"" MinWidth=""110"" MaxWidth=""600""/>").Count == 3 && Regex.Matches(xaml, @"<ColumnDefinition Width=""220\*"" MaxWidth=""180""/>").Count == 3
            && Regex.Matches(xaml, @"<ColumnDefinition Width=""230\*"" MaxWidth=""200""/>").Count == 3 && !xaml.Contains("MaxWidth=\"230\""), "");

        var label = Element(xaml, "<Style x:Key=\"TplLabel\"", "Style");
        var w = int.Parse(Regex.Match(label, @"Property=""Width"" Value=""(\d+)""").Groups[1].Value);
        var right = int.Parse(Regex.Match(label, @"Property=""Margin"" Value=""0,0,(\d+),0""").Groups[1].Value);
        var help = Regex.Match(xaml, @"<TextBlock Text=""\{\}\{name\} = current name, \{n\} = 1, 2, 3…""[^>]*Margin=""(\d+),-2,0,6""([^>]*)/>");
        check("QA Q16: a ajuda do Steam name começa onde começa a caixa (etiqueta + margem) e parte em duas linhas em vez de cortar",
            help.Success && int.Parse(help.Groups[1].Value) == w + right && help.Groups[2].Value.Contains("TextWrapping=\"Wrap\""), help.Groups[1].Value + " vs " + (w + right));

        var row = Element(xaml, "<DataTemplate x:Key=\"ServerRow\">", "DataTemplate");
        check("QA Q23: na linha de Servers o \"—\" do mapa sai na letra mono, como o dos jogadores e do ping",
            Regex.IsMatch(row, @"<DataTrigger Binding=""\{Binding Map\}"" Value=""—"">\s*<Setter Property=""FontFamily"" Value=""\{StaticResource Mono\}""/>")
            && row.Contains("<Button Grid.Column=\"7\" Style=\"{StaticResource JoinBtn}\""), "");

        var door = xaml.IndexOf("x:Name=\"DoorChooseBtn\"", StringComparison.Ordinal);
        var ticks = xaml.IndexOf("<Border x:Name=\"DoorTicksPane\"", StringComparison.Ordinal);
        check("QA Q24: o Choose what shows abre por baixo de si (a linha dos botões antes das caixas)", door > 0 && ticks > door, $"{door} / {ticks}");
    }

    // ---------------- Q2, Q14, Q15, Q23 medidos com WPF
    static void Medidas(Action<string, bool, string> check, string xaml)
    {
        // Q15: Look.Trimmed diz se o texto cabe
        TextBlock Tb(string text, double width, TextWrapping wrap = TextWrapping.NoWrap)
        {
            var tb = new TextBlock { Text = text, Width = width, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = wrap };
            tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            tb.Arrange(new Rect(tb.DesiredSize));
            return tb;
        }
        check("QA Q15: Look.Trimmed vê um texto cortado e um que cabe",
            Look.Trimmed(Tb("United Arab Emirates", 60)) && !Look.Trimmed(Tb("Spain", 60)) && !Look.Trimmed(Tb("", 10)), "");

        // Q2: o botão tem sempre a largura da palavra maior, qualquer que esteja à vista
        double Width(bool showing)
        {
            var g = new Grid();
            g.Children.Add(new TextBlock { Text = "Show hidden", FontSize = 12.5, Visibility = showing ? Visibility.Hidden : Visibility.Visible });
            g.Children.Add(new TextBlock { Text = "Hide hidden - a longer word", FontSize = 12.5, Visibility = showing ? Visibility.Visible : Visibility.Hidden });
            g.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return g.DesiredSize.Width;
        }
        check("QA Q2: Show hidden e Hide hidden ocupam a mesma largura (a barra não salta 4 px ao trocar)", Math.Abs(Width(true) - Width(false)) < 0.01, $"{Width(true)} / {Width(false)}");

        // Q14: o rodapé, como está no MainWindow.xaml, com textos no lugar dos bindings
        var detail = "Connected to W-LAN. With Wi-Fi on, the PC may get your home network instead of mobile data.";
        var block = Element(xaml, "<DockPanel x:Name=\"StatusLeft\"", "DockPanel");
        var plain = Regex.Replace(block, @"<local:StatusMark [^>]*/>", "<Border DockPanel.Dock=\"Left\" Width=\"10\"/>");
        plain = plain.Replace("{Binding Text, ElementName=PhoneState}", "Phone Wi-Fi is on").Replace("{Binding Text, ElementName=PhoneDetail}", detail)
            .Replace("{Binding Text, ElementName=DataUsage}", "Mobile data: 312 MB");
        plain = Regex.Replace(plain, @"\s(Visibility|local:Look\.TrimTip)=""[^""]*""", "");
        plain = Regex.Replace(plain, @"\{StaticResource [^}]+\}", "Gray");
        plain = plain.Replace("<DockPanel x:Name=\"StatusLeft\"", $"<DockPanel {Ns} x:Name=\"StatusLeft\"");
        var dock = (DockPanel)XamlReader.Parse(plain);
        TextBlock Detail() => dock.Children.OfType<TextBlock>().Single(t => t.Text == detail);
        TextBlock Data() => dock.Children.OfType<TextBlock>().Single(t => t.Text.StartsWith("Mobile data"));
        void Lay(double width) { dock.Measure(new Size(width, 28)); dock.Arrange(new Rect(0, 0, width, 28)); dock.UpdateLayout(); }
        Lay(2200);
        var wide = !Look.Trimmed(Detail()) && !Look.Trimmed(Data());
        var wideAt = Data().TranslatePoint(new Point(), dock).X;
        Lay(560);
        var narrow = Look.Trimmed(Detail()) && !Look.Trimmed(Data());
        check("QA Q14: com espaço o rodapé mostra a linha do telemóvel inteira (antes parava nos 440 px) e os dados logo a seguir; apertado só a linha corta",
            wide && narrow && wideAt < 900 && !block.Contains("MaxWidth=\"440\""), $"{wide} {narrow} {wideAt:0}");

        // Q23: o cabeçalho de Servers maximizado: o nome até 560 px, as colunas a seguir, o resto antes do Join
        var head = Element(xaml, "<Grid x:Name=\"ServerHeader\"", "Grid");
        head = Regex.Replace(head, @"\{StaticResource [^}]+\}", "Gray").Replace("<Grid x:Name=\"ServerHeader\"", $"<Grid {Ns} x:Name=\"ServerHeader\"");
        var grid = (Grid)XamlReader.Parse(head);
        double[] Cols(double width) { grid.Measure(new Size(width, 30)); grid.Arrange(new Rect(0, 0, width, 30)); grid.UpdateLayout(); return grid.ColumnDefinitions.Select(c => c.ActualWidth).ToArray(); }
        var max = Cols(2380);
        var normal = Cols(1080);
        check("QA Q23: maximizada o Map fica a 592 px do início (não a 1400) e o Join continua à direita; na janela normal nada muda",
            grid.ColumnDefinitions.Count == 8 && Math.Abs(max[1] - 560) < 0.5 && max[6] > 1000 && Math.Abs(normal[1] - (1080 - 32 - 116 - 140 - 78 - 112 - 80)) < 0.5 && normal[6] < 0.5,
            string.Join(",", max.Select(v => v.ToString("0"))) + " | " + string.Join(",", normal.Select(v => v.ToString("0"))));
    }
}
