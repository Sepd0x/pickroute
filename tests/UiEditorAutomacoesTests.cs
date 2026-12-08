using System.IO;
using SRT;
using SRT.Core;

// O editor das automações (Views/MainWindow.AutomationEdit.cs, MainWindow.xaml AutoEditor): o "senão" da cadeia à vista, a largura
// fixa, os plurais, os nomes dos modelos, as teclas (Esc, Enter, setas), o foco que não se perde, o rodapé sempre no ecrã, os
// favoritos como cadeia e os mapas com * ou da Workshop. Um teste por mudança.
static class UiEditorAutomacoesTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    static string Between(string s, string from, string to)
    {
        var a = s.IndexOf(from, StringComparison.Ordinal);
        if (a < 0) return "";
        var b = s.IndexOf(to, a + from.Length, StringComparison.Ordinal);
        return b < 0 ? s[a..] : s[a..b];
    }

    public static void Run(Action<string, bool, string> check)
    {
        var ed = Src("Views", "MainWindow.AutomationEdit.cs");
        var xaml = Src("MainWindow.xaml");
        var editor = Between(xaml, "<StackPanel x:Name=\"AutoEditor\"", "<ItemsControl x:Name=\"AutoMineBelow\"");
        var srv = Src("Views", "MainWindow.AutomationServer.cs");

        // A1: os passos depois da cadeia só correm se nenhum servidor servir: o editor diz isso antes deles
        check("Editor: depois de Next server of a chain vem \"If no server fits:\", depois de esperar vaga \"If no slot opens:\", senão nada",
            MainWindow.ElseLine(AutoCatalog.NextServer) == "If no server fits:" && MainWindow.ElseLine(AutoCatalog.WaitSlot) == "If no slot opens:"
            && MainWindow.ElseLine(AutoCatalog.CloseCs2) == null && MainWindow.ElseLine(null) == null, "");
        check("Editor: a linha do senão é posta pelo editor antes do passo, e é verdade (a cadeia que acha servidor acaba ali, a que não acha segue)",
            Between(ed, "void FillAutoSteps()", "void RefocusStep").Contains("ElseLine(d.Steps[i - 1]?.Action)")
            && srv.Contains("joined.Ok ? joined with { Finish = true } : joined") && srv.Contains("{ Else = true }"), "");

        // A2: a linha do que a cadeia salta, à esquerda e certa (as marcas só contam quando é um jogador marcado a começar)
        check("Editor: com um jogador marcado a começar, salta os que baniram, aquele onde estás ou que deixaste e os que têm um jogador dessas marcas",
            MainWindow.ChainSkipsText(AutoTrigger.PlayerJoined) == "Skips servers that banned this account, the one you are on or just left, and ones with a player of these flags.", "");
        check("Editor: com outro gatilho a linha não fala de marcas (não contam aí)",
            MainWindow.ChainSkipsText(AutoTrigger.FewPlayers) is { } outra && !outra.Contains("flag") && outra.Contains("banned"), "");
        check("Editor: a linha do que a cadeia salta fica à esquerda (estava centrada: Stretch com MaxWidth)",
            Between(ed, "Text = ChainSkipsText(", "return panel;").Contains("HorizontalAlignment = HorizontalAlignment.Left"), "");

        // A3 e A4: a caixa do editor não muda de largura com o modelo, e a caixa dos passos é mais larga
        check("Editor: a caixa ocupa a largura da página até 900 (uma coluna de 930 com a margem de 30), não a do que tem dentro",
            editor.Contains("<ColumnDefinition Width=\"*\" MaxWidth=\"930\"/>") && editor.Contains("x:Name=\"AutoEdFrameBox\" Style=\"{StaticResource AutoEditFrame}\" HorizontalAlignment=\"Stretch\""), "");
        check("Editor: a caixa de cada passo tem 280 (\"Wait for a free slot and join\" não corta), e a do quando também",
            ed.Contains("Width = 280, ItemsSource = AutoActionChoices()") && editor.Contains("x:Name=\"AutoEdTrigger\" Style=\"{StaticResource FieldCombo}\" Width=\"280\""), "");

        // A5: "1 free slots" e "1 players" passam ao singular, com as formas que a app já usa para contar
        check("Editor: 1 free slot e 2 free slots, 1 player and e 4 players and",
            MainWindow.NoCount(1, Fmt.Count(1, "free slot", "free slots")) == "free slot" && MainWindow.NoCount(3, Fmt.Count(3, "free slot", "free slots")) == "free slots"
            && MainWindow.NoCount(1, Fmt.Count(1, "player and", "players and")) == "player and" && MainWindow.NoCount(4, Fmt.Count(4, "player and", "players and")) == "players and", "");
        check("Editor: a palavra muda quando se muda o número (na cadeia e na condição)",
            ed.Contains("slotsWord.Text = NoCount(v, Fmt.Count(v, \"free slot\", \"free slots\"))") && ed.Contains("word.Text = After(v)")
            && !ed.Contains("Word(Loc.T(\"free slots\"))"), "");

        // A6: o gatilho dos kicks diz o que apanha (bans, VPN, AFK, servidor cheio)
        check("Editor: o gatilho é \"A server kicks or blocks me\"",
            ed.Contains("Loc.T(\"A server kicks or blocks me\")") && !ed.Contains("bans or VPN-blocks me"), "");

        // A7: o modelo escolhido fica marcado
        check("Editor: o modelo escolhido tem o aspeto de escolhido (Surface3, como o Seg) e o leitor ouve Chosen",
            xaml.Contains("<Style x:Key=\"AutoPillOn\" TargetType=\"Button\" BasedOn=\"{StaticResource Pill}\">")
            && Between(xaml, "x:Key=\"AutoPillOn\"", "</Style>").Contains("Background=\"{StaticResource Surface3}\"")
            && ed.Contains("on ? \"AutoPillOn\" : \"Pill\"") && ed.Contains("SetItemStatus(b, on ? Loc.T(\"Chosen\") : \"\")"), "");

        // A8: cadeia vazia em aviso, e o Save diz ali porque não guarda
        check("Editor: a cadeia vazia é uma linha em Warn, e depois do Save diz o que falta ali mesmo",
            MainWindow.ChainEmptyText(false).StartsWith("No servers in the chain yet", StringComparison.Ordinal)
            && MainWindow.ChainEmptyText(true).StartsWith("Pick the servers of this chain to save", StringComparison.Ordinal)
            && Between(ed, "if (chain.Count == 0)", "var adds =").Contains("Foreground = Ui.Warn")
            && ed.Contains("if (ChainMissing(t)) { _autoChainSaveTried = true; FillAutoEditor(); return; }")
            && !ed.Contains("Toast(Loc.T(\"Pick the servers of the chain for the step that uses one.\")"), "");

        // A9: as etiquetas do jogador marcado sem o "flagged" repetido
        check("Editor: \"Only these labels:\" antes das caixas e \"None ticked: any flag.\" depois",
            ed.Contains("Word(Loc.T(\"Only these labels:\"))") && !ed.Contains("Word(Loc.T(\"flagged\"))") && !ed.Contains("Each community has its own rules."), "");

        // A21: mudar a ação de um passo, ou ↑ ↓ ×, devolve o foco ao mesmo controlo
        check("Editor: ↑ ↓ × e a caixa do passo devolvem o foco ao mesmo sítio depois de refazer os passos",
            ed.Contains("b.Click += (_, _) => { click(); FillAutoEditor(); RefocusStep(i, what); };") && ed.Contains("if (had) RefocusStep(i, \"action\");")
            && ed.Contains("Tag = $\"step-action-{i}\"") && ed.Contains("Tag = $\"step-{what}-{i}\""), "");

        // A22: Esc cancela, Enter no Name guarda, só sem nada por cima; os modelos são uma paragem de Tab
        check("Editor: as teclas só agem sem camada nem lista aberta",
            MainWindow.EditorKeyActs(false, false) && !MainWindow.EditorKeyActs(true, false) && !MainWindow.EditorKeyActs(false, true), "");
        var keys = Between(ed, "void AutoEditor_PreviewKeyDown", "bool InOpenList");
        check("Editor: Esc é o Cancel (e o foco volta ao Edit ou ao New automation), Enter no Name é o Save",
            editor.Contains("PreviewKeyDown=\"AutoEditor_PreviewKeyDown\"") && keys.Contains("LayerOpen() || NoticePop.IsOpen || SearchPop.IsOpen || QuickMenu.IsOpen")
            && keys.Contains("AutoEdCancel_Click(this, null);") && keys.Contains("FocusAfterEditor(key, wasNew);")
            && keys.Contains("Keyboard.FocusedElement == AutoEdName") && keys.Contains("AutoEdSave_Click(AutoEdSave, null);"), "");
        check("Editor: os modelos são uma paragem de Tab e as setas andam entre eles",
            editor.Contains("x:Name=\"AutoEdFrom\" Margin=\"0,0,0,12\" KeyboardNavigation.TabNavigation=\"Once\" KeyboardNavigation.DirectionalNavigation=\"Cycle\""), "");

        // A24 e A26: nomes das horas e títulos para o leitor
        check("Editor: as caixas das horas chamam-se From e To", ed.Contains("Loc.In(\"From::time\")") && ed.Contains("Loc.In(\"To::time\")")
            && Loc.In("To::time") == "To" && Loc.In("From::time") == "From", "");
        check("Editor: WHEN, ONLY IF e DO são títulos para o leitor de ecrã",
            Between(xaml, "<Style x:Key=\"AutoEdLabel\"", "</Style>").Contains("<Setter Property=\"AutomationProperties.HeadingLevel\" Value=\"Level2\"/>"), "");

        // A29: o "(asks once)" sai dos passos; a linha amarela diz uma vez; a caixa diz "antes de cada vez"
        var acoes = Between(ed, "static List<Choice<string>> AutoActionChoices()", "public static string ElseLine");
        check("Editor: nenhum passo diz \"(asks once)\"", !acoes.Contains("asks once") && acoes.Contains("Loc.T(\"Wait for a free slot and join\")"), "");
        check("Editor: a linha \"Some steps close CS2 or change your IP…\" e a caixa \"Ask me before every run\"",
            editor.Contains("Text=\"Some steps close CS2 or change your IP. The app asks you once, when you save or turn this on.\"")
            && editor.Contains("Content=\"Ask me before every run\"") && !editor.Contains("A step cuts the connection"), "");

        // A30: os modelos "Situação: ação", até ~40 caracteres, player e não friend, e o gatilho de quem segues
        var nomes = AutoCatalog.Templates.Select(t => t.Name).Concat(AutoCatalog.Ideas.Select(i => i.Name)).ToList();
        var maus = nomes.Where(n => n.Length > 41 || !n.Contains(": ") || n.Contains("friend", StringComparison.OrdinalIgnoreCase)).ToList();
        // 1.2.1: mais 3, uma por gatilho novo (ligação perdida, lag do servidor, servidor cheio com lugar)
        check("Editor: os 17 modelos no molde \"Situação: ação\", até 41 caracteres, sem \"friend\"", nomes.Count == 17 && maus.Count == 0, string.Join(" | ", maus));
        check("Editor: o gatilho de quem segues diz \"A player I follow is on one of my servers\"",
            ed.Contains("Loc.T(\"A player I follow is on one of my servers\")") && !ed.Contains("is on another server\")"), "");

        // B7: depois de escolher, os modelos fecham numa linha; Name e Save ficam sempre no ecrã
        check("Editor: escolhido um modelo, o bloco fecha em \"Template: … · Change\" e Change volta a abri-lo",
            editor.Contains("x:Name=\"AutoEdFromChosen\"") && editor.Contains("Text=\"Template:\"") && editor.Contains("Click=\"AutoEdFromChange_Click\"")
            && Between(ed, "void FillAutoFrom()", "Add(Loc.T(\"Start from scratch\")").Contains("_autoFromOpen = false;")
            && Between(ed, "void AutoEdFromChange_Click", "void ShowAutoFrom()").Contains("_autoFromOpen = true;"), "");
        check("Editor: o rodapé não sobe enquanto cabe na página", MainWindow.FootShift(300, 50, 600, 0) == 0, "");
        check("Editor: o rodapé abaixo da página sobe até ao fundo dela", MainWindow.FootShift(700, 50, 600, 0) == 150, MainWindow.FootShift(700, 50, 600, 0).ToString());
        check("Editor: o rodapé nunca sobe por cima do topo do editor (com o editor quase fora, vai com ele)",
            MainWindow.FootShift(700, 50, 600, 690) == 0 && MainWindow.FootShift(700, 50, 600, 600) == 52, MainWindow.FootShift(700, 50, 600, 600).ToString());
        check("Editor: o rodapé tem Surface por baixo e mexe-se com a página (ScrollChanged)",
            editor.Contains("<Border x:Name=\"AutoEdFoot\" Background=\"{StaticResource Surface}\"") && xaml.Contains("x:Name=\"AutoScroll\" Padding=\"0\" VerticalScrollBarVisibility=\"Auto\" ScrollChanged=\"AutoScroll_ScrollChanged\""), "");

        // B8: os favoritos como cadeia, e mapas com * ou da Workshop (no motor)
        var lista = new (string Key, string Name, string Label, bool Favorite)[]
        {
            ("192.0.2.12:27015", "[EU] EXAMPLE.GG • Retakes #12", null, true),
            ("192.0.2.2:27015", "[EU] EXAMPLE.GG • Retakes #2", null, true),
            ("192.0.2.3:27015", "[EU] EXAMPLE.GG • Retakes #3", null, false),
            ("198.51.100.1:27015", null, null, true),
        };
        var fav = MainWindow.FavoriteChain(lista);
        check("Cadeia: My favorites (★) põe só os com estrela, por comunidade e número, e os sem nome no fim",
            fav.SequenceEqual(["192.0.2.2:27015", "192.0.2.12:27015", "198.51.100.1:27015"]), string.Join(",", fav));
        var muitos = MainWindow.FavoriteChain(Enumerable.Range(1, 20).Select(i => ($"203.0.113.{i}:27015", $"[EU] X • DM #{i}", (string)null, true)));
        check("Cadeia: no máximo os que uma cadeia leva", muitos.Count == AutoStepSetup.MaxChain, muitos.Count.ToString());
        check("Cadeia: o link My favorites (★) só aparece com favoritos", ed.Contains("if (favorites.Count > 0)") && ed.Contains("Loc.T(\"My favorites (★)\")"), "");

        check("Mapas: * vale por quaisquer letras", AutoCatalog.MapMatches("de_*", "de_mirage") && !AutoCatalog.MapMatches("de_*", "cs_office")
            && AutoCatalog.MapMatches("*_dust2", "de_dust2") && !AutoCatalog.MapMatches("de_*", "xde_mirage"), "");
        check("Mapas: um mapa da Workshop compara pelo nome (workshop/123/surf_mesa, com ou sem .vpk)",
            AutoCatalog.MapMatches("surf_mesa", "workshop/3070244931/surf_mesa") && AutoCatalog.MapMatches("surf_*", "workshop/3070244931/surf_mesa.vpk")
            && AutoCatalog.MapBase("Workshop\\3070244931\\Surf_Mesa") == "surf_mesa", "");
        check("Mapas: a condição aceita * e guarda o nome de um mapa da Workshop sem o caminho",
            AutoCatalog.ServerCond("map-not:surf_*,de_*") != null && AutoCatalog.MapsCond(AutoCatalog.MapIs, ["workshop/3070244931/surf_mesa"]) == "map-is:surf_mesa"
            && AutoCatalog.ServerCond("map-is:*") == null && AutoCatalog.ServerCond("map-is:de mirage") == null, "");
        var aqui = new AutoCatalog.ServerNow("Retakes #2", 10, 2, "workshop/3070244931/surf_mesa", null);
        check("Mapas: as condições do servidor usam o * e a Workshop",
            AutoCatalog.CheckServer("map-is:surf_*", aqui) is { Ok: true } && AutoCatalog.CheckServer("map-not:surf_*", aqui) is { Ok: false }
            && AutoCatalog.CheckServer("map-not:de_*", aqui) is { Ok: true } && AutoCatalog.CheckServer("map-is:de_mirage", aqui with { Map = "de_mirage" }) is { Ok: true }, "");
    }
}
