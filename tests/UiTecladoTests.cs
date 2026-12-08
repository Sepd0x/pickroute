using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using SRT;

// Teclado e leitor de ecrã: nomes por linha (Follow, In rotation, Players, Vote, Game), a dica da caixa como nome, os títulos de
// grupo como títulos, o contraste da borda com foco e do "Won't do", o Ctrl+F para a pesquisa da página e o Tab uma vez nas listas
// grandes. Contrastes calculados das cores do Theme.xaml; o resto pelas funções puras e pelo texto do XAML e do código.
static class UiTecladoTests
{
    static string Read(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo() }.Concat(p).ToArray())).Replace("\r\n", "\n");

    static string Between(string s, string from, string to)
    {
        var a = s.IndexOf(from, StringComparison.Ordinal);
        if (a < 0) return "";
        var b = s.IndexOf(to, a + from.Length, StringComparison.Ordinal);
        return b < 0 ? s[a..] : s[a..b];
    }

    /// <summary>A colour of Theme.xaml by key (a Color or a SolidColorBrush with a literal colour): A, R, G, B from 0 to 1.</summary>
    static (double A, double R, double G, double B) Color(string theme, string key)
    {
        var m = Regex.Match(theme, "<Color x:Key=\"" + key + "\">#([0-9A-Fa-f]{6,8})</Color>");
        if (!m.Success) m = Regex.Match(theme, "<SolidColorBrush x:Key=\"" + key + "\" Color=\"#([0-9A-Fa-f]{6,8})\"");
        if (!m.Success) return (0, 0, 0, 0);
        var h = m.Groups[1].Value;
        if (h.Length == 6) h = "FF" + h;
        double P(int i) => int.Parse(h.Substring(i, 2), NumberStyles.HexNumber) / 255.0;
        return (P(0), P(2), P(4), P(6));
    }

    static double Lum(double r, double g, double b)
    {
        static double L(double c) => c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        return 0.2126 * L(r) + 0.7152 * L(g) + 0.0722 * L(b);
    }

    /// <summary>WCAG contrast of a colour drawn at <paramref name="opacity"/> (and its own alpha) over an opaque background.</summary>
    static double Contrast((double A, double R, double G, double B) fg, (double A, double R, double G, double B) bg, double opacity = 1)
    {
        var a = fg.A * opacity;
        double Mix(double f, double b) => Math.Round((f * a + b * (1 - a)) * 255) / 255;
        var l1 = Lum(Mix(fg.R, bg.R), Mix(fg.G, bg.G), Mix(fg.B, bg.B));
        var l2 = Lum(bg.R, bg.G, bg.B);
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }

    public static void Run(Action<string, bool, string> check)
    {
        var theme = Read("src", "Theme.xaml");
        var xaml = Read("src", "MainWindow.xaml");
        var keys = Read("src", "Views", "MainWindow.Keys.cs");
        var ctor = Read("src", "MainWindow.xaml.cs");
        var models = Read("src", "Models.cs");
        string F(double d) => d.ToString("0.00", CultureInfo.InvariantCulture);

        // A27: a borda da caixa com foco estava a 3,0:1 (o accent a 55 %), no limite do mínimo de 3:1
        var focus = Color(theme, "FieldFocus");
        var onField = Contrast(focus, Color(theme, "Field"));
        var onSurface2 = Contrast(focus, Color(theme, "Surface2"));
        check("Teclado: a borda da caixa com foco passa os 3:1 com folga no Field e no Surface2", onField >= 3.5 && onSurface2 >= 3.5, F(onField) + " / " + F(onSurface2));
        var boxStyles = Between(theme, "<!-- ============================================================ Fields -->", "<Style TargetType=\"ComboBox\">");
        check("Teclado: TextBox, FieldBox, PasswordBox e FieldPwd usam a FieldFocus com o teclado, nenhuma a AccentDim",
            Regex.Matches(boxStyles, "<Trigger Property=\"IsKeyboardFocused\" Value=\"True\">\\s*<Setter TargetName=\"b\" Property=\"BorderBrush\" Value=\"\\{StaticResource FieldFocus\\}\"/>").Count == 4
            && !boxStyles.Contains("AccentDim"), "");
        check("Teclado: a caixa da bio (TplArea) também", Between(xaml, "<Style x:Key=\"TplArea\"", "</Style>").Contains("Value=\"{StaticResource FieldFocus}\""), "");

        // A27: "Won't do" e "· Yours" em Faint a 70 % davam 3,47:1; a linha do estado já não se apaga
        var faint = Contrast(Color(theme, "Faint"), Color(theme, "SurfaceColor"));
        check("Teclado: o Faint inteiro passa os 4,5:1 no Surface das Feature ideas", faint >= 4.5, F(faint));
        var idea = Between(xaml, "<ItemsControl x:Name=\"IdeasList\"", "</ItemsControl>");
        var state = Between(idea, "<StackPanel Grid.Column=\"1\"", "</StackPanel>");
        check("Teclado: nas Feature ideas o 70 % fica nos votos e na ideia, não na linha do estado",
            !Regex.IsMatch(idea, "<Border [^>]*Opacity=\"\\{Binding Dim\\}\"") && Regex.Matches(idea, "Opacity=\"\\{Binding Dim\\}\"").Count == 2
            && state.Contains("<TextBlock Text=\"{Binding Text}\" TextWrapping=\"Wrap\" LineHeight=\"18\" Opacity=\"{Binding Dim}\"/>")
            && Regex.IsMatch(state, "<TextBlock Margin=\"0,4,0,0\" FontSize=\"11\">"), "");

        // A25: 42 caixas sem nome (o leitor dizia só "editar"): o Tag passa a nome; um nome posto na caixa ganha
        var box = Between(theme, "<Style TargetType=\"TextBox\">", "</Style>");
        check("Teclado: o estilo das caixas liga o nome ao Tag (o FieldBox herda)",
            box.Contains("<Setter Property=\"AutomationProperties.Name\" Value=\"{Binding Tag, RelativeSource={RelativeSource Self}, Converter={x:Static local:IconNames.TextOnly}}\"/>")
            && theme.Contains("<Style x:Key=\"FieldBox\" TargetType=\"TextBox\" BasedOn=\"{StaticResource {x:Type TextBox}}\">"), "");
        var conv = IconNames.TextOnly;
        check("Teclado: o nome vem só de texto (um Tag que não é texto dá nome vazio)",
            (string)conv.Convert("Search accounts", typeof(string), null, CultureInfo.InvariantCulture) == "Search accounts"
            && (string)conv.Convert(42, typeof(string), null, CultureInfo.InvariantCulture) == ""
            && (string)conv.Convert(null, typeof(string), null, CultureInfo.InvariantCulture) == "", "");

        // A26: os títulos dos grupos e das zonas como títulos para o leitor (tecla H do Narrador)
        var group = Between(theme, "<Style x:Key=\"Group\" TargetType=\"HeaderedContentControl\">", "</Style>\n");
        check("Teclado: o título de um Group é um título (HeadingLevel no texto do cabeçalho)",
            Regex.IsMatch(group, "<ContentPresenter ContentSource=\"Header\"[\\s\\S]*?<Setter Property=\"AutomationProperties.HeadingLevel\" Value=\"Level2\"/>"), "");
        check("Teclado: o título de uma zona (ZoneTitle) também",
            Between(theme, "<Style x:Key=\"ZoneTitle\"", "</Style>").Contains("<Setter Property=\"AutomationProperties.HeadingLevel\" Value=\"Level2\"/>"), "");

        // A24: os controlos de cada linha dizem de quem são
        var flag = new PlayerFlag { Name = "kestrel" };
        check("Teclado: Player flags diz o jogador em Follow, Edit, Remove flag, Select e na cor",
            flag.FollowName == Loc.F("Follow {0}", "kestrel") && flag.EditName == Loc.F("Edit {0}", "kestrel") && flag.RemoveName == Loc.F("Remove flag: {0}", "kestrel")
            && flag.SelectName == Loc.F("Select {0}", "kestrel") && flag.ColorName == Loc.F("Color of {0}", "kestrel"), flag.FollowName);
        flag.Persona = "vortex";
        check("Teclado: o nome segue o nome Steam do jogador", flag.FollowName.Contains("vortex") && !flag.FollowName.Contains("kestrel"), flag.FollowName);
        var flags = Between(xaml, "<ItemsControl x:Name=\"FlagList\"", "</ItemsControl>");
        check("Teclado: a linha da marca liga os cinco nomes",
            new[] { "FollowName", "EditName", "RemoveName", "SelectName", "ColorName" }.All(n => flags.Contains("AutomationProperties.Name=\"{Binding " + n + "}\"")), "");
        check("Teclado: a caixa In rotation da conta (linha e cartão) diz a conta",
            Regex.Matches(xaml, "IsChecked=\"\\{Binding InRotation, Mode=OneWay\\}\"[^>]*AutomationProperties.Name=\"\\{Binding RotationName\\}\"").Count == 2
            && models.Contains("public string RotationName => Loc.F(\"In rotation: {0}\", Name);"), "");
        var srv = new ServerItem { PlayersText = "14/16" };
        var closed = srv.PlayersStatus;
        srv.Expanded = true;
        check("Teclado: o botão dos jogadores diz \"Players 14/16\" e se a lista está aberta",
            srv.PlayersName == Loc.F("Players {0}", "14/16") && closed == Loc.T("closed") && srv.PlayersStatus == Loc.T("open")
            && xaml.Contains("AutomationProperties.Name=\"{Binding PlayersName}\" AutomationProperties.ItemStatus=\"{Binding PlayersStatus}\""), srv.PlayersName);
        var row = new MainWindow.IdeaRow { Text = "Dark map", State = "new" };
        check("Teclado: Vote e Voted dizem a ideia",
            row.VoteName == Loc.F("Vote: {0}", "Dark map") && row.VotedName == Loc.F("Voted: {0}", "Dark map")
            && idea.Contains("AutomationProperties.Name=\"{Binding VoteName}\"") && idea.Contains("AutomationProperties.Name=\"{Binding VotedName}\""), row.VoteName);
        check("Teclado: o botão do jogo em Achievements diz o jogo aberto",
            MainWindow.AchGameButtonName("Portal 2") == Loc.F("Game: {0}. Pick another", "Portal 2") && MainWindow.AchGameButtonName(null) == Loc.T("Pick a game")
            && Read("src", "Views", "MainWindow.Achievements.cs").Contains("AutomationProperties.SetName(AchGameBtn, AchGameButtonName(_achGame));"), "");

        // A28: Ctrl+F para a pesquisa da página aberta
        bool All(string _) => true;
        check("Teclado: Ctrl+F escolhe a pesquisa de cada página que a tem",
            MainWindow.PageFindBox("Accounts", All) == "AccSearch" && MainWindow.PageFindBox("Servers", All) == "ServerSearch"
            && MainWindow.PageFindBox("Idle", All) == "IdleSearch" && MainWindow.PageFindBox("Log", All) == "LogSearch"
            && MainWindow.PageFindBox("Crosshairs", n => n != "XhApplyPanel") == "XhSearch"
            && MainWindow.PageFindBox("Achievements", n => n != "AchHistoryPanel") == "AchSearch", "");
        check("Teclado: Ctrl+F não faz nada numa página sem pesquisa nem com a caixa escondida",
            MainWindow.PageFindBox("Connection", All) == null && MainWindow.PageFindBox("Regions", All) == null
            && MainWindow.PageFindBox("Accounts", n => n != "AccSearch") == null, "");
        check("Teclado: com um painel da página aberto (History, Apply to accounts, Compare) Ctrl+F fica quieto; Copy config tem o seu filtro",
            MainWindow.PageFindBox("Achievements", All) == null && MainWindow.PageFindBox("Crosshairs", All) == null
            && MainWindow.PageFindBox("Configs", n => n != "CfgCopyPanel") == null
            && MainWindow.PageFindBox("Configs", n => n != "CfgComparePanel") == "CfgToSearch"
            && MainWindow.PageFindBox("Configs", n => n is not ("CfgCopyPanel" or "CfgComparePanel")) == "CfgAccSearch", "");
        var names = new[] { "AccSearch", "ServerSearch", "IdleSearch", "LogSearch", "XhSearch", "AchSearch", "CfgAccSearch", "CfgToSearch", "SetFind" };
        var missing = names.Where(n => !Regex.IsMatch(xaml, "<TextBox x:Name=\"" + n + "\"")).ToList();
        check("Teclado: cada caixa do Ctrl+F existe no XAML", missing.Count == 0, string.Join(", ", missing));
        var handler = Between(keys, "void PageFindKey", "\n    }\n");
        check("Teclado: Ctrl+F não rouba a tecla a uma camada, ao painel da página, ao sino nem aos menus da barra",
            handler.Contains("if (e.Handled") && handler.Contains("LayerOpen()") && handler.Contains("PagePanel.Visibility == Visibility.Visible")
            && handler.Contains("NoticePop.IsOpen") && handler.Contains("MenuOwnsKeys(SearchPop.IsOpen, QuickMenu.IsOpen)")
            && ctor.Contains("PreviewKeyDown += PageFindKey;"), "");

        // A28: nas listas grandes o Tab entra uma vez e as setas mudam de linha
        var lists = new[] { "AccountsPanel", "FlagList", "IdleList", "AchList" };
        var notOnce = lists.Where(n => !Regex.IsMatch(xaml, "<ItemsControl x:Name=\"" + n + "\"[^>]*Focusable=\"False\"[^>]*KeyboardNavigation.TabNavigation=\"Once\" KeyboardNavigation.DirectionalNavigation=\"Contained\"")).ToList();
        check("Teclado: Accounts, Player flags, Idle e Achievements param o Tab uma vez e andam com as setas", notOnce.Count == 0, string.Join(", ", notOnce));
    }
}
