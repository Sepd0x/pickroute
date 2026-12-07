using System.IO;
using System.Text.RegularExpressions;

// Consistência visual (docs/DESIGN.md > Shape and space, The page): o mesmo controlo tem o mesmo aspeto em toda a app.
// Falha quando volta uma caixa de marcar quadrada ao lado de uma arredondada, um rádio quadrado, uma caixa de texto ou lista no
// estilo antigo, uma página ou janela com botões quadrados, um menu sem os cantos dos outros, um X do Windows num diálogo,
// outra opacidade para o desligado, ou uma cópia de um estilo que já está no Theme.xaml.
static class ConsistenciaVisualTests
{
    public static void Run(Action<string, bool, string> check)
    {
        var repo = SecurityTests.Repo();
        string Txt(params string[] rel) => File.ReadAllText(Path.Combine(new[] { repo, "src" }.Concat(rel).ToArray())).Replace("\r\n", "\n");
        var theme = Txt("Theme.xaml");
        var mw = Txt("MainWindow.xaml");
        var notice = Txt("Views", "NoticeWindow.xaml");
        var steam = Txt("Views", "SteamLoginWindow.xaml");
        var setup = Txt("Views", "SetupWindow.cs");
        var whatsNew = Txt("Views", "WhatsNewWindow.cs");
        var pinned = Txt("Views", "PinnedWindow.cs");

        string StyleOf(string text, string key)
        {
            var a = text.IndexOf($"<Style x:Key=\"{key}\"", StringComparison.Ordinal);
            if (a < 0) return "";
            var b = text.IndexOf("</Style>", a, StringComparison.Ordinal);
            var selfClosed = text.IndexOf("/>", a, StringComparison.Ordinal);
            var head = text.IndexOf('>', a);
            return selfClosed >= 0 && selfClosed < head + 1 ? text.Substring(a, selfClosed + 2 - a) : text.Substring(a, b + 8 - a);
        }

        // ---------------- caixas de marcar e rádios
        var sw = StyleOf(theme, "Switch");
        var ck = StyleOf(theme, "Check");
        const string box = "CornerRadius=\"3\" BorderBrush=\"{StaticResource RouteOff}\" BorderThickness=\"1.5\"";
        check("Caixas: Switch e Check têm a mesma caixa (14 px, cantos 3, aro 1,5 RouteOff)",
            sw.Contains("<Grid Width=\"14\" Height=\"14\"") && ck.Contains("<Grid Width=\"14\" Height=\"14\"") && sw.Contains(box) && ck.Contains(box)
            && !sw.Contains("BoxFill") && !sw.Contains("Width=\"13\""), "");
        check("Caixas: o mesmo visto no Switch e no Check", sw.Contains("Data=\"M 4.3,7.1 L 6.2,9 L 9.9,5\"") && ck.Contains("Data=\"M 4.3,7.1 L 6.2,9 L 9.9,5\""), "");
        check("Caixas: Regions usa a caixa quadrada das outras (a redonda lia-se como escolha de um só) e a redonda saiu do Theme",
            !theme.Contains("x:Key=\"RoundCheck\"") && !mw.Contains("RoundCheck")
            && mw.Contains("<CheckBox Grid.Column=\"1\" Style=\"{StaticResource Check}\" IsChecked=\"{Binding Allowed}\" Click=\"RegionToggle_Click\""), "");
        var choice = StyleOf(theme, "Choice");
        check("Rádios: Choice é redondo em toda a app (14 px, aro 1,5 RouteOff, ponto de 6)",
            choice.Contains("<Border x:Name=\"box\" CornerRadius=\"7\" BorderBrush=\"{StaticResource RouteOff}\" BorderThickness=\"1.5\"/>")
            && choice.Contains("Width=\"6\" Height=\"6\" CornerRadius=\"3\"") && choice.Contains("<Trigger Property=\"IsEnabled\" Value=\"False\">"), "");
        check("Rádios: o instalador já não arredonda o Choice à mão", !setup.Contains("new CornerRadius(6.5)") && !setup.Contains("new CornerRadius(2.5)"), "");

        // nenhuma CheckBox sem estilo (sairia a caixa branca do Windows), a não ser debaixo de um estilo implícito de CheckBox
        var lines = mw.Split('\n');
        var bare = new List<int>();
        for (var i = 0; i < lines.Length; i++)
        {
            if (!Regex.IsMatch(lines[i], @"<CheckBox(\s|>|$)")) continue;
            var tag = lines[i];
            for (var j = i + 1; j < lines.Length && !tag.Contains('>'); j++) tag += lines[j];
            if (tag.Contains("Style=")) continue;
            // its style as a property element (<CheckBox.Style>) right under the tag, or an implicit CheckBox style above it
            var own = lines.Skip(i + 1).Take(10).TakeWhile(l => !l.Contains("</CheckBox>")).Any(l => l.Contains("<CheckBox.Style>"));
            var implicitStyle = Enumerable.Range(Math.Max(0, i - 40), i - Math.Max(0, i - 40)).Any(k => lines[k].Contains("<Style TargetType=\"CheckBox\" BasedOn="));
            if (!own && !implicitStyle) bare.Add(i + 1);
        }
        check("Caixas: nenhuma CheckBox sem estilo no MainWindow.xaml", bare.Count == 0, string.Join(", ", bare));
        var csBare = Directory.GetFiles(Path.Combine(repo, "src", "Views"), "*.cs")
            .SelectMany(f => File.ReadAllLines(f).Select((l, i) => (f, l, i)))
            .Where(x => x.l.Contains("new CheckBox") && !x.l.Contains("Style =") && !x.l.Contains("FindResource"))
            .Where(x => !File.ReadAllLines(x.f).Skip(x.i + 1).Take(2).Any(n => n.Contains("SetResourceReference(StyleProperty")))
            .Select(x => Path.GetFileName(x.f) + ":" + (x.i + 1)).ToList();
        check("Caixas: cada CheckBox feita em código tem estilo", csBare.Count == 0, string.Join(", ", csBare));
        check("Caixas: Edit pinned pages usa o Check, como o DESIGN.md diz", pinned.Contains("tick.SetResourceReference(StyleProperty, \"Check\")"), "");

        // ---------------- o interruptor 32 x 18: um só desenho
        check("Interruptor: um só desenho no Theme (Toggle e SwitchRow), sem cópias no MainWindow.xaml",
            Regex.Matches(theme, "x:Name=\"track\"").Count == 2 && !mw.Contains("x:Name=\"track\"")
            && mw.Contains("<Style x:Key=\"CfgSwitch\" TargetType=\"CheckBox\" BasedOn=\"{StaticResource Toggle}\"/>")
            && mw.Contains("<Style x:Key=\"DcSwitch\" TargetType=\"CheckBox\" BasedOn=\"{StaticResource SwitchRow}\"/>")
            && mw.Contains("<Style x:Key=\"Switch\" TargetType=\"CheckBox\" BasedOn=\"{StaticResource SwitchRow}\"/>"), "");
        check("Interruptor: ligado e com o rato por cima fica AccentHover nos dois desenhos",
            Regex.Matches(theme, "<Setter TargetName=\"track\" Property=\"Background\" Value=\"\\{StaticResource AccentHover\\}\"/>").Count == 2, "");

        // ---------------- campos e listas
        foreach (var t in new[] { "TextBox", "PasswordBox" })
        {
            var a = theme.IndexOf($"<Style TargetType=\"{t}\">", StringComparison.Ordinal);
            var s = a < 0 ? "" : theme.Substring(a, theme.IndexOf("</Style>", a, StringComparison.Ordinal) - a);
            check($"Campos: a {t} base tem o aspeto do campo (Field, Line, cantos 6)",
                s.Contains("Value=\"{StaticResource Field}\"") && s.Contains("CornerRadius=\"6\"") && !s.Contains("x:Name=\"in\"") && !s.Contains("Surface2"), "");
        }
        var combo = theme.Substring(theme.IndexOf("<Style TargetType=\"ComboBox\">", StringComparison.Ordinal));
        combo = combo.Substring(0, combo.IndexOf("</Style>", StringComparison.Ordinal));
        check("Campos: a ComboBox base tem o aspeto do FieldCombo e o FieldCombo só muda a letra",
            combo.Contains("Background=\"{StaticResource Field}\" BorderBrush=\"{StaticResource Line}\" BorderThickness=\"1\" CornerRadius=\"6\"")
            && !theme.Contains("x:Key=\"ComboToggle\"") && !StyleOf(theme, "FieldCombo").Contains("Template"), "");
        check("Campos: NetCombo é a ComboBox base", StyleOf(mw, "NetCombo").Contains("BasedOn=\"{StaticResource {x:Type ComboBox}}\"") && !StyleOf(mw, "NetCombo").Contains("Template"), "");
        check("Campos: a palavra-passe do Sign in to Steam é um FieldPwd", steam.Contains("<PasswordBox x:Name=\"Pwd\" Style=\"{StaticResource FieldPwd}\""), "");

        // ---------------- menus e o que abre: Surface, LineStrong, cantos 10
        var menu = theme.Substring(theme.IndexOf("<ControlTemplate TargetType=\"ContextMenu\">", StringComparison.Ordinal), 300);
        check("Menus: o menu do botão direito como o do Quick actions (Surface, LineStrong, cantos 10)",
            menu.Contains("Background=\"{StaticResource Surface}\" BorderBrush=\"{StaticResource LineStrong}\" BorderThickness=\"1\" CornerRadius=\"10\""), "");
        check("Menus: as listas das ComboBox abrem com o mesmo aspeto",
            combo.Contains("<Border Background=\"{StaticResource Surface}\" BorderBrush=\"{StaticResource LineStrong}\" BorderThickness=\"1\" CornerRadius=\"10\""), "");
        var pops = Regex.Matches(mw, @"<Popup\b[\s\S]*?<Border\b([^>]*)>").Select(m => m.Groups[1].Value).ToList();
        var offPops = pops.Where(b => !b.Contains("CornerRadius=\"10\"") || !b.Contains("{StaticResource Surface}") || !b.Contains("{StaticResource LineStrong}")).ToList();
        check("Menus: cada Popup do MainWindow.xaml tem Surface, LineStrong e cantos 10", pops.Count >= 6 && offPops.Count == 0, string.Join(" | ", offPops.Take(3)));

        // ---------------- botões
        var pages = Regex.Matches(mw, "<(?:Grid|ScrollViewer) x:Name=\"Page(\\w+)\" Grid.Row=\"1\"([^>]*)>").ToList();
        var square = pages.Where(m => !m.Groups[2].Value.Contains("local:Look.Round=\"True\"")).Select(m => m.Groups[1].Value).ToList();
        check("Botões: todas as páginas com Look.Round (pílulas)", pages.Count >= 15 && square.Count == 0, string.Join(", ", square));
        check("Botões: as janelas de aviso e do Steam com Look.Round e o título dentro da caixa (DialogGroup)",
            notice.Contains("local:Look.Round=\"True\"") && steam.Contains("local:Look.Round=\"True\"")
            && notice.Contains("Style=\"{StaticResource DialogGroup}\"") && steam.Contains("Style=\"{StaticResource DialogGroup}\"")
            && !notice.Contains("{StaticResource Group}") && !steam.Contains("{StaticResource Group}"), "");
        foreach (var (name, cs) in new[] { ("SetupWindow", setup), ("WhatsNewWindow", whatsNew), ("PinnedWindow", pinned) })
            check($"Botões: {name} com Look.Round e DialogGroup",
                cs.Contains("Look.SetRound(frame, true);") && cs.Contains("SetResourceReference(StyleProperty, \"DialogGroup\")")
                && cs.Contains("SetResourceReference(StyleProperty, \"DialogTitle\")") && !cs.Contains("SetResourceReference(StyleProperty, \"Group\")"), "");
        check("Botões: 8 px entre botões (Btn)", StyleOf(theme, "Btn").Contains("<Setter Property=\"Margin\" Value=\"0,0,8,0\"/>"), "");
        var pill = StyleOf(theme, "Pill");
        check("Botões: Pill e Btn redondo com o mesmo véu por cima e 13 px de lado",
            pill.Contains("<Setter TargetName=\"hov\" Property=\"Opacity\" Value=\"0.06\"/>") && StyleOf(theme, "Btn").Contains("<Setter Property=\"Padding\" Value=\"13,0\"/>")
            && pill.Contains("<Setter Property=\"Padding\" Value=\"13,0\"/>"), "");
        check("Botões: o anel do teclado é redondo à volta das pílulas",
            theme.Contains("<Style x:Key=\"PillFocusRing\">") && pill.Contains("{StaticResource PillFocusRing}") && StyleOf(theme, "PrimaryFill").Contains("{StaticResource PillFocusRing}")
            && StyleOf(theme, "LinkBtn").Contains("{StaticResource PillFocusRing}") && StyleOf(theme, "Btn").Contains("<Setter Property=\"FocusVisualStyle\" Value=\"{StaticResource PillFocusRing}\"/>"), "");
        check("Botões: a palavra (LinkBtn) fica Text por cima, não branco puro", !StyleOf(theme, "LinkBtn").Contains("Value=\"White\""), "");
        check("Botões: um só botão vermelho (Danger no Theme, aro BadEdge), sem cópia em Settings",
            StyleOf(theme, "Danger").Contains("BorderBrush=\"{StaticResource BadEdge}\"") && !mw.Contains("x:Key=\"Danger\"") && !mw.Contains("x:Key=\"BadEdge\""), "");
        check("Botões: os quadrados de 28 px dos Configs, Crosshairs e Achievements partem do SqBtn",
            theme.Contains("<Style x:Key=\"SqBtn\" TargetType=\"Button\">") && new[] { "CfgSq", "XhSq", "AchSq" }.All(k => StyleOf(mw, k).Contains("BasedOn=\"{StaticResource SqBtn}\"") && !StyleOf(mw, k).Contains("Template")), "");

        // ---------------- escolher um: a cápsula
        var segs = Regex.Matches(mw + steam, "Style=\"\\{StaticResource Seg\\}\"").Count;
        var inCapsule = Regex.Matches(mw + steam, "<Border Style=\"\\{StaticResource Capsule\\}\"[^>]*>\\s*<StackPanel Orientation=\"Horizontal\">\\s*<RadioButton [^>]*Style=\"\\{StaticResource Seg\\}\"[^>]*/>\\s*<RadioButton [^>]*Style=\"\\{StaticResource Seg\\}\"").Count;
        check("Cápsula: Problem/Idea e Password/QR numa cápsula, como os filtros", segs == 4 && inCapsule == 2, $"{segs} {inCapsule}");
        check("Cápsula: os filtros de Achievements e Idle são a mesma cápsula (Side, Line, abas de 24 px)",
            !mw.Contains("<Border Height=\"28\" Padding=\"2\" BorderBrush=\"{StaticResource LineStrong}\" BorderThickness=\"1\" CornerRadius=\"14\"")
            && new[] { "AchFilterBtn", "IdleFilterBtn" }.All(k => StyleOf(mw, k).Contains("Height=\"24\" Padding=\"12,0\" CornerRadius=\"12\"")), "");

        // ---------------- estados
        var disabled = Regex.Matches(theme + mw, "<Trigger Property=\"IsEnabled\" Value=\"False\">\\s*(?:<Setter [^>]*/>\\s*)*?<Setter (?:TargetName=\"\\w+\" )?Property=\"Opacity\" Value=\"([0-9.]+)\"/>")
            .Select(m => m.Groups[1].Value).Where(v => v != "0.45").ToList();
        check("Estados: desligado a 0,45 em todos os estilos", disabled.Count == 0, string.Join(", ", disabled));
        check("Estados: os campos, as listas, os rádios e os quadrados têm o desligado",
            new[] { "FieldPwd", "SqBtn", "Choice" }.All(k => StyleOf(theme, k).Contains("<Trigger Property=\"IsEnabled\" Value=\"False\">"))
            && StyleOf(mw, "TplSq").Contains("<Trigger Property=\"IsEnabled\" Value=\"False\">") && combo.Contains("<Trigger Property=\"IsEnabled\" Value=\"False\">"), "");

        // ---------------- por cima e carregado: o véu das pílulas, também na cheia; o vermelho e os quadrados com o seu carregado
        check("Estados: PrimaryFill com o véu das pílulas (6 % por cima, 11 % carregado), não um azul mais claro só seu",
            StyleOf(theme, "PrimaryFill").Contains("<Setter TargetName=\"hov\" Property=\"Opacity\" Value=\"0.11\"/>") && !StyleOf(theme, "PrimaryFill").Contains("AccentHover"), "");
        check("Estados: os vermelhos e os quadrados mostram o carregado",
            new[] { "Danger", "DangerLink" }.All(k => StyleOf(theme, k).Contains("<Setter TargetName=\"wash\" Property=\"Opacity\" Value=\"0.14\"/>"))
            && StyleOf(theme, "SqBtn").Contains("{StaticResource InfoPressed}"), "");
        check("Estados: o botão vermelho desligado é um botão cinzento como os outros (Text a 0,45), não cinzento apagado outra vez",
            StyleOf(theme, "Danger").Contains("<Setter Property=\"Foreground\" Value=\"{StaticResource Text}\"/>") && !StyleOf(theme, "Danger").Contains("Faint"), "");

        // ---------------- o mesmo ícone com o mesmo tamanho
        var more = Regex.Matches(mw, "<TextBlock Text=\"&#xE712;\"[^>]*FontSize=\"([0-9.]+)\"").Select(m => m.Groups[1].Value).Distinct().ToList();
        check("Ícones: o … (E712) é sempre o nosso, a 13 px", more.SequenceEqual(new[] { "13" }) && !mw.Contains("<Ellipse Width=\"3\" Height=\"3\""), string.Join(", ", more));
        check("Ícones: o fecho dos painéis é o nosso X (E711), não um X desenhado", !mw.Contains("<Path Data=\"M 0,0 L 12,12 M 12,0 L 0,12\""), "");
        var links = Regex.Matches(mw, "<Hyperlink [^>]*Foreground=\"\\{StaticResource (\\w+)\\}\"").Select(m => m.Groups[1].Value).Distinct().ToList();
        check("Ligações: uma ligação numa frase é Info", links.SequenceEqual(new[] { "Info" }), string.Join(", ", links));

        // ---------------- o X de um diálogo é o nosso (E711); o do Windows só nos botões da janela
        check("Ícones: só o fecho da janela usa o X do Windows (E8BB)", Regex.Matches(mw, "&#xE8BB;").Count == 1 && mw.Contains("x:Name=\"CloseBtn\" Style=\"{StaticResource Chrome}\" Tag=\"close\" Content=\"&#xE8BB;\""), "");
    }
}
