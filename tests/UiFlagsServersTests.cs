using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using SRT;
using SRT.Core;

// Player flags e Servers na 1.2.0: a barra da lista sempre em duas linhas, a linha de baixo de cada marca curta, o jogador marcado
// com o teclado, flag e label com palavras certas, números na língua da app, o tempo como no Idle, o link "Player flags (N)" ao lado
// de Page settings, a lista da altura do painel, a cor que segue a etiqueta e "Flag as Cheater". Só funções puras e o texto do código.
static class UiFlagsServersTests
{
    static string Read(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo() }.Concat(p).ToArray())).Replace("\r\n", "\n");

    static string Between(string s, string from, string to)
    {
        var a = s.IndexOf(from, StringComparison.Ordinal);
        if (a < 0) return "";
        var b = s.IndexOf(to, a + from.Length, StringComparison.Ordinal);
        return b < 0 ? s[a..] : s[a..b];
    }

    public static void Run(Action<string, bool, string> check)
    {
        var xaml = Read("src", "MainWindow.xaml");
        var players = Read("src", "Views", "MainWindow.Players.cs");
        var panel = Read("src", "Views", "MainWindow.PagePanel.cs");
        var chip = Between(xaml, "<DataTemplate x:Key=\"PlayerChip\">", "</DataTemplate>");
        var group = Between(xaml, "Header=\"Player flags\">", "</HeaderedContentControl>");

        // A10: com 43 ou 20 003 marcas a barra partia em 2 ou 3 linhas e o número ficava a meio
        var bar = Between(group, "<StackPanel x:Name=\"FlagSearchRow\"", "<!-- Select several on:");
        var search = Regex.Match(bar, "<TextBox x:Name=\"FlagSearch\"[^>]*>").Value;
        var grid = Between(bar, "<Grid>", "</Grid>");
        check("Marcas: a barra tem sempre duas linhas: a pesquisa sozinha em toda a largura, depois ordem, etiqueta, número e ⋯",
            search.Length > 0 && !search.Contains("Width=") && bar.IndexOf("x:Name=\"FlagSearch\"", StringComparison.Ordinal) < bar.IndexOf("<Grid>", StringComparison.Ordinal)
            && !bar.Contains("WrapPanel") && new[] { "FlagSortBox", "FlagLabelFilter", "FlagCount", "FlagMoreBtn" }.All(n => grid.Contains($"x:Name=\"{n}\"")), search);
        check("Marcas: as duas caixas encolhem antes de o número e o ⋯ caírem para baixo (colunas * com máximo, o resto à direita)",
            grid.Contains("<ColumnDefinition Width=\"*\" MaxWidth=\"136\"/>") && grid.Contains("<ColumnDefinition Width=\"*\" MaxWidth=\"128\"/>")
            && grid.Contains("<ColumnDefinition Width=\"Auto\"/>") && grid.Contains("Grid.Column=\"3\""), "");

        // A11: "SteamID 76561198000000000 · Add…" cortava a data
        var now = new DateTime(2026, 12, 7, 20, 0, 0);
        var withId = new PlayerFlag { Name = "kestrel", Label = "Staff", SteamId = "76561198000000042", Added = new DateTime(2026, 12, 6, 10, 0, 0) };
        var byName = new PlayerFlag { Name = "orbit", Label = "Cheater", Added = new DateTime(2025, 3, 2, 10, 0, 0) };
        var d1 = PlayerFlags.Detail(withId, now);
        var d2 = PlayerFlags.Detail(byName, now);
        check("Marcas: a linha de baixo diz Steam profile ou Name only e a data curta, sem os 17 algarismos",
            d1 == "Steam profile · Added 6 Dec" && d2 == "Name only · Added 2 Mar 2025" && !d1.Contains("7656"), d1 + " | " + d2);
        check("Marcas: o SteamID fica na dica e no Copy SteamID64",
            PlayerFlags.Info(withId, now).Contains("76561198000000042") && group.Contains("Header=\"Copy SteamID64\""), PlayerFlags.Info(withId, now).Replace("\n", " / "));

        // A23: o jogador da lista aberta só se marcava com o rato
        var border = Regex.Match(chip, "<Border Margin=\"0,0,22,0\"[^>]*>").Value;
        check("Servers: o cartão do jogador para no Tab, tem o anel de foco e o nome do jogador para o leitor (Shift+F10 abre o menu)",
            border.Contains("Focusable=\"True\"") && border.Contains("FocusVisualStyle=\"{StaticResource FocusRing}\"") && border.Contains("AutomationProperties.Name=\"{Binding Name}\"")
            && chip.Contains("<Border.ContextMenu>"), border);

        // A31: flag = a marca, label = a palavra; em alemão o campo dizia o verbo "Markieren"
        check("Marcas: o campo da etiqueta nos diálogos diz Label (chave própria), nunca Flag",
            Regex.Matches(players, "label[12]: Loc\\.T\\(\"Label\"\\)").Count == 3 && !Regex.IsMatch(players, "label[12]: Loc\\.T\\(\"Flag\"\\)"), "");
        check("Marcas: o menu diz Change label…, como a barra do Select several",
            group.Contains("Header=\"Change label…\"") && !xaml.Contains("Change label of the ticked") && MainWindow.PickBarText(2).Contains("Change label"), "");
        check("Marcas: a explicação do nome só uma vez em cada sítio (lista do servidor curta, painel numa frase, dica sem repetir)",
            xaml.Contains("<TextBlock Text=\"Right-click a player to flag them.\"") && !xaml.Contains("Servers only share names, so a flag matches")
            && group.Contains("Text=\"A flag without a Steam profile matches anyone with that name.\"") && !group.Contains("marks anyone who uses that name"), "");

        // A32: "20 003 flags" saía no formato do Windows
        var had = CultureInfo.CurrentCulture;
        string count, some;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            count = MainWindow.FlagCountText(20_003, 20_003, false);
            some = MainWindow.FlagCountText(12, 20_003, true);
        }
        finally { CultureInfo.CurrentCulture = had; }
        check("Marcas: o número das marcas sai na língua da app, mesmo num Windows francês", count == "20,003 flags" && some == "12 of 20,003", count + " | " + some);
        check("Marcas: o aviso da lista cheia também", PlayerFlag.FullText().Contains("50,000"), PlayerFlag.FullText());

        // A33: "1h 14m" e "54m" ao lado do "1:24" do Idle
        string T(double min) => PlayerRow.ShortTime(TimeSpan.FromMinutes(min));
        check("Servers: o tempo do jogador como os relógios do Idle",
            T(74) == "1:14" && T(54) == "0:54" && T(0.5) == "0:00" && T(600) == "10:00" && T(100 * 60) == "99h+" && T(74) == MainWindow.IdleClock(TimeSpan.FromMinutes(74)),
            $"{T(74)} {T(54)} {T(0.5)} {T(600)} {T(6000)}");

        // B1: um caminho rápido até às marcas, sem tirar o Protection de primeiro
        check("Servers: o link diz Player flags e quantas há (no formato da app), sem número quando não há nenhuma",
            MainWindow.FlagsLinkText(0) == "Player flags" && MainWindow.FlagsLinkText(43) == "Player flags (43)" && MainWindow.FlagsLinkText(20_003) == "Player flags (20,003)",
            MainWindow.FlagsLinkText(20_003));
        var header = Between(xaml, "<TextBlock Text=\"Servers\" FontFamily=\"{StaticResource DisplayFont}\"", "x:Name=\"ServerCount\"");
        check("Servers: o link fica logo a seguir a Page settings, com o mesmo estilo",
            header.IndexOf("Tag=\"servers\" Content=\"Page settings\"", StringComparison.Ordinal) is var a && a > 0
            && header.IndexOf("<Button x:Name=\"FlagsLink\" Style=\"{StaticResource PageSettingsLink}\" Content=\"Player flags\" Click=\"FlagsLink_Click\"", StringComparison.Ordinal) > a, "");
        check("Servers: o link abre o painel do Servers já em Player flags, e o Protection continua em primeiro",
            players.Contains("void FlagsLink_Click(object sender, RoutedEventArgs e) => OpenPanelAt(\"servers\", \"Player flags\");")
            && Between(panel, "void OpenPanelAt(", "public const double PanelGroupGap").Contains("ScrollToVerticalOffset(PanelGroupOffset(")
            && MainWindow.PageSettingsGroups["servers"].SequenceEqual(new[] { "Protection", "Player flags" }), "");
        check("Servers: o grupo sobe ao topo com 12 px por cima, e nunca acima do início", MainWindow.PanelGroupOffset(500) == 488 && MainWindow.PanelGroupOffset(5) == 0, "");
        check("Servers: o número do link segue as marcas", Between(players, "void UpdateFlagsEmpty()", "FillLabelFilter();").Contains("FlagsLink.Content = FlagsLinkText(_flags.Count);"), "");

        // B1: a lista com MaxHeight 540 era uma caixa pequena dentro do painel; sem limite fazia as 20 000 linhas (38 s, 2 GB)
        check("Marcas: a lista ocupa o que o painel mostra por baixo da barra (menos 12 por cima e 8 por baixo)",
            MainWindow.FlagListMaxHeight(700, 150) == 530 && MainWindow.FlagListMaxHeight(320, 150) == MainWindow.FlagListMin, MainWindow.FlagListMaxHeight(700, 150).ToString());
        check("Marcas: a lista tem sempre um limite (antes de o painel ser medido também), para só fazer as linhas à vista",
            new[] { 0, -1, double.NaN, double.PositiveInfinity }.All(v => MainWindow.FlagListMaxHeight(v, 100) is var h && double.IsFinite(h) && h >= MainWindow.FlagListMin)
            && double.IsFinite(MainWindow.FlagListMaxHeight(800, double.NaN)) && Regex.Match(xaml, "<ItemsControl x:Name=\"FlagList\" MaxHeight=\"(\\d+)\"").Groups[1].Value is var x && x.Length > 0 && x != "540", "");
        check("Marcas: o limite refaz-se quando o painel abre, a janela muda ou a barra cresce",
            players.Contains("PagePanelScroll.ScrollChanged += (_, e) => { if (e.ViewportHeightChange != 0 || e.ExtentHeightChange != 0) FitFlagList(); };")
            && Between(players, "void FitFlagList()", "static T FindAncestor").Contains("FlagList.MaxHeight = h;"), "");

        // B3: três "Cheater" com três cores; a cor nova segue a etiqueta, as que existem ficam
        var list = new List<PlayerFlag>
        {
            new() { Name = "a", Label = "Cheater", Color = "#E3BF4B", Added = new DateTime(2026, 12, 1) },
            new() { Name = "b", Label = "cheater ", Color = "#7CC95A", Added = new DateTime(2026, 12, 5) },
            new() { Name = "c", Label = "Cheater", Color = "not a colour", Added = new DateTime(2026, 12, 6) },
            new() { Name = "d", Label = "Friend", Color = "#5BA8F0", Added = new DateTime(2026, 12, 6) },
        };
        check("Marcas: uma marca nova fica com a cor da mais recente com a mesma etiqueta (sem maiúsculas, cores más de fora)",
            PlayerFlags.LabelColor(list, "CHEATER", PlayerFlag.StaffColor) == "#7CC95A" && PlayerFlags.LabelColor(list, " Friend", PlayerFlag.StaffColor) == "#5BA8F0", "");
        check("Marcas: uma etiqueta nova fica com a cor de sempre",
            PlayerFlags.LabelColor(list, "Staff", PlayerFlag.StaffColor) == PlayerFlag.StaffColor && PlayerFlags.LabelColor(list, "  ", "#9B9B9B") == "#9B9B9B"
            && PlayerFlags.LabelColor(null!, "Cheater", PlayerFlag.StaffColor) == PlayerFlag.StaffColor, "");
        check("Marcas: nada se recolore (a cor de cada marca fica)", list[0].Color == "#E3BF4B" && list[1].Color == "#7CC95A", "");
        check("Marcas: a etiqueta vazia guarda-se como Staff", MainWindow.LabelTyped("") == "Staff" && MainWindow.LabelTyped("  Cheater ") == "Cheater", "");
        var edit = Between(players, "async Task EditFlag(", "async Task<string> ResolveProfile(");
        check("Marcas: no diálogo de uma marca nova a cor segue o que se escreve até se escolher uma à mão; uma marca que existe fica com a sua",
            edit.Contains("var unhook = existing == null ? ColorFollowsLabel(DialogInput) : null;") && edit.Contains("color: existing?.Color ?? NewFlagColor(DialogInput.Text)")
            && edit.Contains("DialogColors.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, picked);")
            && edit.Contains("if (!byHand) ProposeColor(NewFlagColor(input.Text));")
            && Between(players, "async void FlagAdd_Click", "// ----").Contains("var unhook = ColorFollowsLabel(DialogInput2);"), "");

        // B4: Cheater num clique, como o Staff
        var staff = chip.IndexOf("<MenuItem Header=\"Flag as Staff\"", StringComparison.Ordinal);
        var cheater = chip.IndexOf("<MenuItem Header=\"Flag as Cheater\" Tag=\"&#xF8B0;\" Click=\"PlayerCheater_Click\"/>", StringComparison.Ordinal);
        var between = staff >= 0 && cheater > staff ? chip[staff..cheater] : "";
        check("Servers: Flag as Cheater logo a seguir a Flag as Staff no menu do jogador",
            cheater > staff && staff >= 0 && Regex.Matches(between, "<MenuItem").Count == 1, "");
        check("Servers: Flag as Cheater faz o mesmo que o Staff com a etiqueta Cheater, amarelo enquanto não houver outra cor",
            players.Contains("QuickFlag(Pl(sender), \"Cheater\", CheaterColor)") && players.Contains("QuickFlag(Pl(sender), \"Staff\", PlayerFlag.StaffColor)")
            && PlayerFlag.Colors.Contains(MainWindow.CheaterColor) && MainWindow.CheaterColor != PlayerFlag.StaffColor, "");
    }
}
