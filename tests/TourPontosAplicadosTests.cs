using System.IO;
using System.Text.RegularExpressions;
using SRT;
using SRT.Core;

// O caminho de um jogador novo, segunda parte (7 dez.): a visita abre a página de cada paragem e volta à de partida, Pick my regions
// faz algo que se vê, o fim do Phone setup diz o passo seguinte, o passo a fazer é âmbar (vermelho só numa falha), o cabo com a
// partilha ligada à mão não espera pela depuração USB, Game only só diz "bloqueados" quando é verdade, o README e o site sem
// promessas que a app não cumpre, erros com o que fazer, o ⋯ nas contas e o teclado preso no tour e no Phone setup.
static class TourPontosAplicadosTests
{
    static string Repo => SecurityTests.Repo();
    static string Read(params string[] p) => File.ReadAllText(Path.Combine(new[] { Repo }.Concat(p).ToArray()));

    public static void Run(Action<string, bool, string> check)
    {
        Visita(check);
        Regioes(check);
        PhoneSetupFim(check);
        CaboSemDepuracao(check);
        GameOnly(check);
        Promessas(check);
        Erros(check);
        Contas(check);
        Teclado(check);
        Traducoes(check);
    }

    static void Visita(Action<string, bool, string> check)
    {
        check("Tour pontos: no fim volta à página de partida; com Open Phone setup fica na Connection",
            MainWindow.TourEndPage(MainWindow.TourEnd.Skip, "Settings", true) == "Settings"
            && MainWindow.TourEndPage(MainWindow.TourEnd.Later, "Accounts", true) == "Accounts"
            && MainWindow.TourEndPage(MainWindow.TourEnd.Setup, "Regions", true) == "Connection", "");
        check("Tour pontos: a página de partida desligada entretanto, ou nenhuma, volta a Regions (sempre ligada)",
            MainWindow.TourEndPage(MainWindow.TourEnd.Skip, "Configs", false) == "Regions" && MainWindow.TourEndPage(MainWindow.TourEnd.Later, null, true) == "Regions", "");
        var tour = Read("src", "Views", "MainWindow.Tour.cs");
        var stop = Regex.Match(tour, @"void ShowTourStop\(int i\)[\s\S]*?\n    }").Value;
        check("Tour pontos: cada paragem abre a sua página (Regions, Accounts, Automations; o resto na Connection)",
            stop.Contains("var page = TourPage(stop);") && stop.Contains("if (_page != page) ShowPage(page);"), stop);
        check("Tour pontos: a visita guarda a página de partida ao abrir e volta a ela ao fechar",
            tour.Contains("_tourFrom = _page;") && tour.Contains("var back = TourEndPage(end, _tourFrom,"), "");
        check("Tour pontos: a nota de Regions não abre por trás da visita (abre quando ela volta a Regions)",
            tour.Contains("if (TourPane.Visibility == Visibility.Visible) return;") && tour.Contains("else if (back == \"Regions\") ShowRegionsPitch();"), "");
    }

    static void Regioes(Action<string, bool, string> check)
    {
        var said = MainWindow.RegionsFirstBlockText(true, true, true, "Chicago");
        check("Pick my regions: a primeira região desligada a seguir é dita pelo nome", said == string.Format(Texts.RegionsFirstBlocked, "Chicago"), said);
        check("Pick my regions: nada a dizer sem a porta, a ligar uma região ou quando a regra falhou",
            MainWindow.RegionsFirstBlockText(false, true, true, "Chicago") == null && MainWindow.RegionsFirstBlockText(true, false, true, "Chicago") == null
            && MainWindow.RegionsFirstBlockText(true, true, false, "Chicago") == null, "");
        var start = Read("src", "Views", "MainWindow.Start.cs");
        var door = Regex.Match(start, @"void DoorRegions_Click[\s\S]*?\n    }").Value;
        check("Pick my regions: diz o que fazer e põe o teclado no primeiro visto da lista",
            door.Contains("_regionsFirstPick = true;") && door.Contains("Toast(Loc.T(Texts.RegionsDoorHint), Tone.Info);") && door.Contains("FirstRegionTick()?.Focus()"), door);
        var toggle = Regex.Match(Read("src", "Views", "MainWindow.Regions.cs"), @"void RegionToggle_Click[\s\S]*?\n    }").Value;
        check("Pick my regions: o visto espera pela regra e só depois diz o nome, uma vez",
            toggle.Contains("var applied = await SetBlocked(set, keepUnknown: true);") && toggle.Contains("RegionsFirstBlockText(_regionsFirstPick, blocking, applied, r.City)")
            && toggle.Contains("_regionsFirstPick = false;"), toggle);
    }

    static void PhoneSetupFim(Action<string, bool, string> check)
    {
        var on = MainWindow.SetupNextText(true, true, "Ctrl+Shift+F10");
        check("Phone setup fim: com proteção diz para abrir o CS2, o Change IP e a tecla do jogo",
            on.StartsWith(Texts.SetupNextOn) && on.Contains(Texts.SetupNextChangeIp) && on.Contains("Ctrl+Shift+F10"), on);
        var off = MainWindow.SetupNextText(false, true, "");
        check("Phone setup fim: sem proteção o passo seguinte é Turn on protection; sem tecla não fala dela",
            off.StartsWith(Texts.SetupNextOff) && off.Contains(Texts.SetupNextChangeIp) && !off.Contains("In game"), off);
        var noAdb = MainWindow.SetupNextText(true, false, "Ctrl+Shift+F10");
        check("Phone setup fim: sem o telemóvel no ADB não promete o Change IP", noAdb == Texts.SetupNextOn, noAdb);
        var phone = Read("src", "Views", "MainWindow.Phone.cs");
        check("Phone setup fim: o rodapé com tudo feito diz o passo seguinte antes das dicas de lag",
            phone.Contains(": now == null ? SetupNextText(_protOn, st.Iphone || st.AdbState == \"device\", _s.HotkeyRejoin)"), "");

        check("Phone setup cores: falhas (ADB que falhou, driver, telemóvel sem responder) são as únicas vermelhas",
            PhoneSetup.IsFailure(new(PhoneStep.AdbFailed, "t", PhoneSetup.StepState.Todo, "d", "Try again"))
            && PhoneSetup.IsFailure(new(PhoneStep.UsbDriverError, "t", PhoneSetup.StepState.Todo, "d", null))
            && PhoneSetup.IsFailure(new(PhoneStep.Offline, "t", PhoneSetup.StepState.Todo, "d", null))
            && PhoneSetup.IsFailure(new(PhoneStep.NoAdbTool, "t", PhoneSetup.StepState.Todo, "d", Texts.AdbTryAgain))
            && !PhoneSetup.IsFailure(new(PhoneStep.NoUsbDebugging, "t", PhoneSetup.StepState.Todo, "d", null))
            && !PhoneSetup.IsFailure(new(PhoneStep.TetherOff, "t", PhoneSetup.StepState.Todo, "d", "Turn on"))
            && !PhoneSetup.IsFailure(new(PhoneStep.NoUsb, "t", PhoneSetup.StepState.Todo, "d", null)), "");
        check("Phone setup cores: o passo a fazer é âmbar (losango), com faixa âmbar; vermelho só quando falhou",
            phone.Contains("PhoneSetup.StepState.Todo => Failed && Busy == null ? Ui.Bad : Ui.Warn") && phone.Contains("Failed ? Ui.BadSoft : Ui.WarnSoft")
            && !phone.Contains("Do the red step"), "");
        var xaml = Read("src", "MainWindow.xaml");
        var rows = Regex.Match(xaml, @"<ItemsControl x:Name=""SetupSteps"">[\s\S]*?</ItemsControl>").Value;
        check("Phone setup: os títulos dos passos partem a linha com 12 px de folga (em russo colavam ao Готово) e o passo atual tem aresta de 2 px",
            rows.Contains("Text=\"{Binding Title}\"") && Regex.IsMatch(rows, @"Text=""\{Binding Title\}""[^>]*TextWrapping=""Wrap"" Margin=""0,0,12,0""")
            && rows.Contains("<Rectangle Width=\"2\"") && rows.Contains("AutomationProperties.Name=\"{Binding SpokenName}\""), "");
        check("Phone setup: o resumo é anunciado quando muda (o leitor de ecrã ouve o passo seguinte)",
            xaml.Contains("x:Name=\"SetupSummary\"") && Regex.IsMatch(xaml, @"x:Name=""SetupSummary""[^>]*AutomationProperties.LiveSetting=""Polite""")
            && phone.Contains("if (summary != SetupSummary.Text)") && phone.Contains("AutomationEvents.LiveRegionChanged"), "");
    }

    static void CaboSemDepuracao(Action<string, bool, string> check)
    {
        var st = new PhoneSetupState { AdbTool = true, AdbState = "none", Usb = new(true, null, "Google"), Tethered = true };
        var steps = PhoneSetup.Steps(st);
        var debug = steps.First(i => i.Step == PhoneStep.NoUsbDebugging);
        check("Cabo sem depuração: com a partilha USB ligada à mão a depuração espera (só para o Change IP) e não trava o pronto",
            PhoneSetup.CableWithoutAdb(st) && debug.State == PhoneSetup.StepState.Waiting && debug.Detail == Texts.CableOnlyChangeIp && PhoneSetup.Current(steps) == null,
            string.Join(" | ", steps.Select(s => s.Step + ":" + s.State)));
        var sum = MainWindow.SetupSummaryText(steps, null, false, false, PhoneSetup.CableWithoutAdb(st));
        check("Cabo sem depuração: o resumo diz que se pode jogar e o que falta (proteção)", sum.StartsWith(Texts.CableReady) && sum.Contains("Turn on protection"), sum);
        var tool = PhoneSetup.Steps(st with { AdbTool = false }).First(i => i.Step == PhoneStep.NoAdbTool);
        check("Cabo sem depuração: a ferramenta do telemóvel a descer também espera", tool.State == PhoneSetup.StepState.Waiting, tool.State.ToString());
        var noTether = PhoneSetup.Steps(st with { Tethered = false }).First(i => i.Step == PhoneStep.NoUsbDebugging);
        check("Cabo sem depuração: sem partilha ligada a depuração continua a ser o passo a fazer", noTether.State == PhoneSetup.StepState.Todo, noTether.State.ToString());
        var asking = st with { AdbState = "unauthorized" };
        check("Cabo sem depuração: com o telemóvel a perguntar Allow, o Allow continua a ser um passo (um toque)",
            !PhoneSetup.CableWithoutAdb(asking) && PhoneSetup.Steps(asking).First(i => i.Step == PhoneStep.Unauthorized).State == PhoneSetup.StepState.Todo, "");
        check("Cabo sem depuração: no hotspot e no iPhone fica como estava",
            !PhoneSetup.CableWithoutAdb(st with { Hotspot = true }) && !PhoneSetup.CableWithoutAdb(st with { Iphone = true }), "");
    }

    static void GameOnly(Action<string, bool, string> check)
    {
        check("Game only: \"bloqueados\" só com CS2 only through the phone ligado; desligado diz que os outros veem o IP de casa",
            MainWindow.GameOnlySub(true).Contains("blocked") && !MainWindow.GameOnlySub(false).Contains("blocked") && MainWindow.GameOnlySub(false).Contains("home IP"), "");
        check("Game only: a linha do cartão segue a definição (ao abrir e a cada mudança)",
            Read("src", "MainWindow.xaml").Contains("x:Name=\"ModeServersSub\"") && Read("src", "Views", "MainWindow.ConnectionCards.cs").Contains("ModeServersSub.Text = Loc.T(GameOnlySub(_s.LockCs2));"), "");
    }

    static void Promessas(Action<string, bool, string> check)
    {
        var readme = Read("README.md");
        var site = Read("site", "index.html");
        var pages = Read("tools", "site-pages.mjs");
        check("Promessas: README, site e guias não dizem que nunca tocam nos ficheiros do CS2 (a app põe lá o cfg do GSI)",
            !readme.Contains("its program files") && !site.Contains("its program files") && !pages.Contains("its program files") && !Read("site", "llms.txt").Contains("its program files")
            && readme.Contains("Game State Integration file Valve made for apps like this"), "");
        check("Promessas: a instalação não é \"num clique\" (são quatro passos)",
            !site.Contains("</code> in one click.") && !pages.Contains("install itself there in one click") && !pages.Contains("in that folder in one click") && site.Contains("in four short steps"), "");
        check("Promessas: \"It asks first\" diz a exceção (uma conta nova fecha e reabre o Steam e avisa)",
            Read("docs", "PRIVACY-AND-SECURITY.md").Contains("It asks first, except once when a new Steam account logs in"), "");
        check("Promessas: o site não diz que só pede admin para as regras (corre sempre como admin)",
            !site.Contains("It asks for admin only") && !pages.Contains("It asks for admin only"), "");
        check("Promessas: o Check this file diz porque o Windows mostrou Unknown publisher, sem insinuar assinatura do Windows",
            Texts.SafeCheckText.Contains("Unknown publisher") && Texts.SafeCheckText.Contains("no paid certificate") && Texts.SafeCheckText.Contains("VirusTotal")
            && Texts.SafeCheckText.Contains("attestation") && !Texts.SafeCheckText.Contains("signed on GitHub"), Texts.SafeCheckText);
        check("Promessas: o VAC no How Pickroute works diz o que a app faz ao CS2 (nunca a memória nem o código; rede, GSI e opções de arranque)",
            Texts.SafeVacText.Contains("never reads or changes CS2's memory or game code") && Texts.SafeVacText.Contains("Game State Integration")
            && Texts.SafeVacText.Contains("launch options") && !Texts.SafeVacText.Contains("only changes") && Read("src", "MainWindow.xaml").Contains("{x:Static local:Texts.SafeVacText}"), "");
    }

    static void Erros(Action<string, bool, string> check)
    {
        var prot = MainWindow.ProtectionErrorText("Access is denied");
        check("Erros: proteção que falha diz o que o Windows disse e o que fazer", prot.StartsWith("Access is denied. ") && prot.Contains("Turn protection off and on"), prot);
        var refused = MainWindow.CycleErrorText(Adb.Refused + "java.lang.SecurityException: Permission Denial");
        check("Erros: o telemóvel que recusa o Change IP manda trocar de método, sem o java do Android no ecrã",
            refused == MainWindow.PhoneRefusedText && !refused.Contains("java") && refused.Contains("Change IP > Method"), refused);
        var cmd = MainWindow.CommandErrorText("Change IP", "A task was canceled.");
        check("Erros: um comando que rebenta diz qual parou e o que fazer", cmd == "Change IP stopped: A task was canceled. Try again. The Log has the details.", cmd);
        check("Erros: um passo do Phone setup que falha diz o que tentar", MainWindow.SetupStepErrorText("no reply").StartsWith("This step didn't finish: no reply. Press its button again."), "");
        check("Erros: a frase acaba sempre num ponto antes do passo seguinte", MainWindow.EndSentence(" x ") == "x." && MainWindow.EndSentence("y?") == "y?" && MainWindow.EndSentence(null) == "", "");
        var phone = Read("src", "Views", "MainWindow.Phone.cs");
        check("Erros: sem \"Try reinstalling ADB\" (não há botão para isso) nem \"Something failed:\"",
            phone.Contains("Loc.T(\"Phone tool didn't start\"), Loc.T(AdbNoStartText)") && !phone.Contains("Loc.T(\"Try reinstalling ADB.\")") && !phone.Contains("Loc.T(\"Something failed:\")")
            && Read("src", "Views", "MainWindow.Protection.cs").Contains("Loc.T(\"Protection couldn't be applied\"), ProtectionErrorText(rep.Error)"), "");
    }

    static void Contas(Action<string, bool, string> check)
    {
        var xaml = Read("src", "MainWindow.xaml");
        check("Contas: um ⋯ no cartão e na linha, com o mesmo menu do clique direito",
            xaml.Contains("<Style x:Key=\"AccMore\"") && Regex.Matches(xaml, @"Style=""\{StaticResource AccMore\}"" Click=""AccMore_Click""").Count == 2, "");
        var acc = Regex.Match(Read("src", "Views", "MainWindow.Accounts.cs"), @"void AccMore_Click[\s\S]*?\n    }").Value;
        check("Contas: o ⋯ abre o menu do próprio cartão (AccMenu), por baixo do botão",
            acc.Contains("holder.ContextMenu is not ContextMenu m") && acc.Contains("m.DataContext = b.DataContext;") && acc.Contains("m.IsOpen = true;"), acc);
    }

    static void Teclado(Action<string, bool, string> check)
    {
        var layers = Read("src", "Views", "MainWindow.Layers.cs");
        check("Teclado: o Tab fica dentro do tour (a sombra só parava o rato)", !layers.Contains("l != TourPane") && layers.Contains("KeyboardNavigation.SetTabNavigation(l, KeyboardNavigationMode.Cycle);"), "");
        var phone = Read("src", "Views", "MainWindow.Phone.cs");
        var open = Regex.Match(phone, @"async Task RunPhoneSetup\(\)[\s\S]*?\n    }").Value;
        check("Teclado: o Phone setup abre com o teclado lá dentro e devolve-o ao botão que o abriu",
            open.Contains("_focusBeforeSetup = Keyboard.FocusedElement;") && open.Contains("FocusTopLayer();") && phone.Contains("Keyboard.Focus(back);"), "");
        check("Teclado: as linhas só se redesenham quando mudam (o foco caía de 2 em 2 s)",
            !MainWindow.SetupRowsChanged(new[] { "a", "b" }, new[] { "a", "b" }) && MainWindow.SetupRowsChanged(new[] { "a" }, new[] { "b" }) && MainWindow.SetupRowsChanged(new string[0], new[] { "a" }), "");
        var tour = Read("src", "Views", "MainWindow.Tour.cs");
        check("Teclado: o Back que se esconde passa o teclado ao Next", tour.Contains("if (backHadFocus && !view.Back) TourNextBtn.Focus();"), "");
    }

    static void Traducoes(Action<string, bool, string> check)
    {
        var keys = new[] { Texts.CableOnlyChangeIp, Texts.CableReady, Texts.SetupNextOn, Texts.SetupNextOff, Texts.SetupNextChangeIp, Texts.SetupNextHotkey,
            Texts.RegionsDoorHint, Texts.RegionsFirstBlocked, Texts.SafeCheckText, Texts.DebugTodo, Texts.DebugStillRed, MainWindow.PhoneRefusedText, MainWindow.AdbNoStartText,
            MainWindow.GameOnlySub(false), "Protection couldn't be applied", "Phone tool didn't start", "More actions for this account", "More: the same as a right-click" };
        foreach (var code in LocTests.Translated)
        {
            var json = File.ReadAllText(Path.Combine(Repo, "src", "Lang", code + ".json"));
            var missing = keys.Where(k => !json.Contains(System.Text.Json.JsonSerializer.Serialize(k, new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + ": \"")).ToList();
            check($"Tour pontos: {code} tem os textos novos", missing.Count == 0, string.Join(" | ", missing));
        }
    }
}
