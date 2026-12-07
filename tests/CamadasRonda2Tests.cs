using System.IO;
using SRT;

// A segunda ronda das camadas (Views/MainWindow.Layers.cs): a tua pergunta nunca é fechada por um comando que começa, nada vem por
// cima do jogo, a entrada de uma automação é só dela, a pergunta em fila volta a ver o estado, o Tour não tapa os botões da janela,
// e a bandeja e os atalhos param quando a app fecha. Um teste por cada ponto.
static class CamadasRonda2Tests
{
    static string Read(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo() }.Concat(p).ToArray())).Replace("\r\n", "\n");

    static string Between(string s, string from, string to)
    {
        var a = s.IndexOf(from, StringComparison.Ordinal);
        if (a < 0) return "";
        var b = s.IndexOf(to, a + from.Length, StringComparison.Ordinal);
        return b < 0 ? s[a..] : s[a..b];
    }

    static int At(string s, string what) => s.IndexOf(what, StringComparison.Ordinal);

    public static void Run(Action<string, bool, string> check)
    {
        var layers = Read("src", "Views", "MainWindow.Layers.cs");
        var fb = Read("src", "Views", "MainWindow.Feedback.cs");
        var act = Read("src", "Views", "MainWindow.Activity.cs");
        var win = Read("src", "Views", "MainWindow.Window.cs");
        var tray = Read("src", "Views", "MainWindow.Tray.cs");
        var srv = Read("src", "Views", "MainWindow.AutomationServer.cs");
        var xaml = Read("src", "MainWindow.xaml");
        var ask = Between(fb, "Task<bool> Ask(string title", "/// <summary>\n    /// The last dialog's second button");

        // a) Um comando que começa nunca fecha a tua pergunta (uma nota a meio): o atalho e a bandeja trazem-na com "Answer this first",
        //    o passo de uma automação espera por ela até ao seu tempo e, sem resposta, o Log diz porque não correu
        check("Camadas 2 (a): de quem é a pergunta: automação, oferta, do comando que corre, ou tua",
            MainWindow.KindOf(true, true, true) == MainWindow.AskKind.Auto && MainWindow.KindOf(false, true, true) == MainWindow.AskKind.Offer
            && MainWindow.KindOf(false, false, true) == MainWindow.AskKind.Command && MainWindow.KindOf(false, false, false) == MainWindow.AskKind.User, "");
        check("Camadas 2 (a): um comando que começa fecha ofertas, perguntas de automação e as do comando; nunca a tua",
            !MainWindow.CommandClosesQuestion(MainWindow.AskKind.User) && MainWindow.CommandClosesQuestion(MainWindow.AskKind.Offer)
            && MainWindow.CommandClosesQuestion(MainWindow.AskKind.Auto) && MainWindow.CommandClosesQuestion(MainWindow.AskKind.Command), "");
        check("Camadas 2 (a): o Ask marca de quem é (a do comando só dentro do código do comando; uma nota aberta com um comando a correr é tua) e tira a linha antiga",
            ask.Contains("_dialogKind = KindOf(forAuto, offer, _commandFlow.Value && _command != null);") && ask.Contains("DialogFirst.Visibility = Visibility.Collapsed;")
            && act.Contains("_commandFlow.Value = true;   // the questions the work asks are this command's")
            && At(act, "_commandFlow.Value = true;") > At(act, "if (!BeginCommand(name, firstStep)) return false;"), "");
        var run = Between(act, "async Task<bool> RunCommand(", "CancellationTokenSource _commandCts;");
        check("Camadas 2 (a): o passo de automação espera pela tua pergunta, o atalho não começa nada; tudo antes do take-over (que parava o comando a correr sem o novo começar)",
            At(run, "if (_autoStep.Value && !await AutoWaitsForQuestion(name)) return false;") is var w and > 0
            && At(run, "if (UserQuestionOpen()) { AnswerFirst(name); return false; }") is var u && u > w
            && At(run, "await TakeOver(name);") > u, "");
        var begin = Between(act, "bool BeginCommand(string name, string step)", "_command = name;");
        check("Camadas 2 (a): o BeginCommand só fecha a pergunta que não é tua; a tua fica e diz o que não começou",
            begin.Contains("if (!CommandClosesQuestion(_dialogKind)) { AnswerFirst(name); return false; }"), "");
        check("Camadas 2 (a): o take-over e o Cancel da pílula também não fecham a tua pergunta",
            Between(act, "async Task TakeOver(string name)", "bool BeginCommand(").Contains("if (Dialog.Visibility == Visibility.Visible && CommandClosesQuestion(_dialogKind))")
            && Between(act, "void CancelFromPill()", "public static string StepForLog").Contains("if (Dialog.Visibility == Visibility.Visible && CommandClosesQuestion(_dialogKind))"), "");
        var first = Between(layers, "void AnswerFirst(string name)", "/// <summary>\n    /// An automation's step while");
        check("Camadas 2 (a): \"Answer this first\" na pergunta, o som de ocupado, a linha no Log, a pergunta trazida (ou a piscar com o CS2 à frente) e o teclado nela",
            first.Contains("Loc.F(\"Answer this first: {0} didn't start.\", name)") && first.Contains("DialogFirst.Visibility = Visibility.Visible;")
            && first.Contains("Sound(Tones.Kind.Busy);") && first.Contains("Log.Info(") && first.Contains("Cs2Launch.InFront(), answerFirst: true)") && first.Contains("FocusTopLayer();"), "");
        check("Camadas 2 (a): a linha é uma linha Warn por cima do texto da pergunta, escondida até ser precisa",
            Between(xaml, "x:Name=\"DialogFirst\"", "/>").Contains("Foreground=\"{StaticResource Warn}\"") && Between(xaml, "x:Name=\"DialogFirst\"", "/>").Contains("Visibility=\"Collapsed\"")
            && At(xaml, "x:Name=\"DialogFirst\"") < At(xaml, "x:Name=\"DialogText\""), "");
        var wait = Between(layers, "async Task<bool> AutoWaitsForQuestion(string name)", "/// <summary>How a question gets to you");
        check("Camadas 2 (a): o passo espera no máximo o tempo de uma pergunta de automação; sem resposta não corre, e o Log e o registo dizem qual pergunta",
            wait.Contains("var until = DateTime.Now + AutoQuestionWait;") && wait.Contains("Task.WhenAny(open.Task, Task.Delay(left))")
            && wait.Contains("_autoTimedOut = title;") && wait.Contains("didn't run:") && wait.Contains("if (!UserQuestionOpen()) return true;"), "");
        check("Camadas 2 (a): só o código de um passo de automação espera (o passo marca-se antes de correr)",
            At(Read("src", "Views", "MainWindow.Automation.cs"), "w._autoStep.Value = true;") is var m and > 0
            && m < At(Read("src", "Views", "MainWindow.Automation.cs"), "if (await w.ServerRun(step, s, e) is { } server) return server;"), "");
        check("Camadas 2 (a): a oferta depois de um kick ou ban e a de seguir um jogador são ofertas (um comando responde-lhes não)",
            Read("src", "Views", "MainWindow.Kick.cs").Split("offer: true)").Length == 3 && Read("src", "Views", "MainWindow.Players.cs").Contains("Loc.T(\"Stay\"), offer: true)"), "");

        // b) Na bandeja, com o CS2 à frente, uma pergunta não puxa a janela por cima do jogo: notificação e piscar. Ofertas com tempo limite
        check("Camadas 2 (b): na bandeja com o CS2 à frente a pergunta fica atrás do jogo; sem ele a janela volta",
            MainWindow.ShowFor(true, false, false, true) == MainWindow.QuestionShow.BehindGame && MainWindow.ShowFor(true, false, false, false) == MainWindow.QuestionShow.Bring
            && MainWindow.ShowFor(true, true, false, true, answerFirst: true) == MainWindow.QuestionShow.BehindGame, "");
        check("Camadas 2 (b): minimizada pisca (como na 1.ª ronda); um atalho traz a sua pergunta, menos com o CS2 à frente; à vista e ativa fica como está",
            MainWindow.ShowFor(false, true, false, true) == MainWindow.QuestionShow.Flash && MainWindow.ShowFor(false, true, false, false) == MainWindow.QuestionShow.Flash
            && MainWindow.ShowFor(false, true, false, false, answerFirst: true) == MainWindow.QuestionShow.Bring
            && MainWindow.ShowFor(false, true, false, true, answerFirst: true) == MainWindow.QuestionShow.Flash
            && MainWindow.ShowFor(false, false, false, true, answerFirst: true) == MainWindow.QuestionShow.Flash
            && MainWindow.ShowFor(false, false, false, false, answerFirst: true) == MainWindow.QuestionShow.Bring
            && MainWindow.ShowFor(false, false, true, true, answerFirst: true) == MainWindow.QuestionShow.AsIs
            && MainWindow.ShowFor(false, false, false, true) == MainWindow.QuestionShow.AsIs, "");
        var behind = Between(layers, "case QuestionShow.BehindGame:", "break;");
        check("Camadas 2 (b): atrás do jogo a janela aparece minimizada sem ativar (o jogo fica com o teclado), pisca e a bandeja avisa",
            At(behind, "ShowActivated = false;") is var sa and > 0 && At(behind, "WindowState = WindowState.Minimized;") > sa
            && At(behind, "Show();") > At(behind, "WindowState = WindowState.Minimized;") && behind.Contains("ShowActivated = activated;")
            && behind.Contains("FlashTaskbar();") && behind.Contains("_tray.Balloon(\"Pickroute\", notice)") && behind.Contains("_balloons.Allow(notice, DateTime.Now)"), "");
        check("Camadas 2 (b): o Ask já não chama ShowFromTray direto: passa pela mesma regra, com o CS2 à frente lido do Windows",
            !ask.Contains("ShowFromTray();") && ask.Contains("Loc.F(\"Pickroute asks: {0}\", Loc.T(title))")
            && Read("src", "Core", "Steam", "Cs2Launch.cs").Contains("var h = GetForegroundWindow();")
            && Read("src", "Core", "Steam", "Cs2Launch.cs").Contains("string.Equals(p.ProcessName, ProcessName, StringComparison.OrdinalIgnoreCase)"), "");
        check("Camadas 2 (b): uma oferta tem o mesmo tempo à vista, minimizada ou na bandeja, diz-o, e fecha como não com uma linha no Log",
            MainWindow.OfferWait == MainWindow.AutoQuestionWait && MainWindow.OfferNote().Contains("2 min")
            && ask.Contains("else if (offer) _ = OfferTimeout(_dialogTcs, title);") && ask.Contains("else if (offer) text = Loc.T(text) + \"\\n\\n\" + OfferNote();")
            && Between(layers, "async Task OfferTimeout(", "/// <summary>Once the close").Contains("q.TrySetResult(false);"), "");

        // c) A entrada de uma automação é só do seu código; Quit durante ela pára-a e fecha
        check("Camadas 2 (c): _autoJoining é do código de cada entrada (AsyncLocal), nunca da app inteira",
            srv.Contains("readonly AsyncLocal<bool> _autoJoinFlow = new();") && srv.Contains("bool _autoJoining => _autoJoinFlow.Value;")
            && !srv.Contains("_autoJoining = true") && !srv.Contains("_autoJoining = false"), "");
        var join = Between(srv, "async Task<AutoDone> AutoJoin(", "public static string JoinFailedText");
        check("Camadas 2 (c): cada entrada conta-se (o Quit sabe que corre) e volta a deixar o fecho parar a seguinte",
            join.Contains("_autoJoinFlow.Value = true;") && join.Contains("_autoJoinsRunning++;") && join.Contains("finally { _autoJoinsRunning--; }")
            && join.Contains("_joinStoppedForClose = false;"), "");
        check("Camadas 2 (c): o Quit pára a entrada uma vez por fecho, nunca quando o Windows desliga",
            MainWindow.CloseStopsJoin(true, false, false) && !MainWindow.CloseStopsJoin(true, true, false) && !MainWindow.CloseStopsJoin(true, false, true)
            && !MainWindow.CloseStopsJoin(false, false, false), "");
        var closing = Between(win, "async void OnClosing(", "// An account switch");
        check("Camadas 2 (c): Quit durante a entrada: cancela-a (a pergunta dela é um não), espera que acabe e fecha; antes da bandeja não",
            At(closing, "HideToTray();") < At(closing, "CloseStopsJoin(_autoJoinsRunning > 0, _joinStoppedForClose, _sessionEnding)")
            && closing.Contains("e.Cancel = true;\n            _joinStoppedForClose = true;") && closing.Contains("_commandCts?.Cancel();")
            && closing.Contains("CommandClosesQuestion(_dialogKind)) { CloseDialog(); _dialogTcs?.TrySetResult(false); }")
            && closing.Contains("for (var i = 0; i < 50 && _command != null; i++) await Task.Delay(100);") && closing.Contains("Close();\n            return;"), "");

        // d) A tua pergunta em fila atrás de uma de automação volta a ver o estado antes de aparecer
        check("Camadas 2 (d): a pergunta em fila cai se o comando que a fez acabou ou parou, se é uma oferta e há um comando a correr, ou se a app fecha",
            MainWindow.QueuedAskDrops(false, false, false, false, false) == null && MainWindow.QueuedAskDrops(false, true, true, true, false) == null
            && MainWindow.QueuedAskDrops(false, true, false, false, false) != null && MainWindow.QueuedAskDrops(true, false, false, true, false) != null
            && MainWindow.QueuedAskDrops(true, false, false, false, false) == null && MainWindow.QueuedAskDrops(false, false, false, false, true) != null
            && MainWindow.QueuedAskDrops(false, false, false, true, false) == null, "");
        var queued = Between(ask, "if (!forAuto && _autoQuestion is { Task.IsCompleted: false } pending)", "// ...and an automation's question");
        check("Camadas 2 (d): volta a ver no momento em que vem (não quando entrou na fila), leva o \"é oferta\" e o Log diz porque caiu",
            queued.Contains("pending.Task.ContinueWith(_ =>\n                QueuedAskDrops(offer, inCommand,") && queued.Contains("CommandBusy, _closingDone || _removing) is { } why")
            && queued.Contains("? QueuedAskDropped(title, why)") && queued.Contains("choices, image, offer)")
            && Between(layers, "Task<bool> QueuedAskDropped(", "/// <summary>How long an offer").Contains("Log.Info("), "");

        // e) O Tour fica 40 px abaixo do topo, como as perguntas: minimizar, maximizar e fechar à vista e a funcionar
        check("Camadas 2 (e): o Tour não tapa os botões da janela (40 px do topo, como a pergunta) e o DESIGN.md diz",
            Between(xaml, "<Grid x:Name=\"TourPane\"", ">").Contains("Margin=\"0,40,0,0\"") && Between(xaml, "<Grid x:Name=\"Dialog\"", ">").Contains("Margin=\"0,40,0,0\"")
            && Between(Read("docs", "DESIGN.md"), "- **The tour** (`TourPane`", "- **How Pickroute works**").Contains("40 px from the top"), "");

        // f) A bandeja e os atalhos não começam nada com o fecho ou o Remove everything a correr
        check("Camadas 2 (f): com o fecho ou o Remove everything a correr nada novo começa",
            MainWindow.TakesCommands(false, false) && !MainWindow.TakesCommands(true, false) && !MainWindow.TakesCommands(false, true), "");
        check("Camadas 2 (f): a bandeja (menos Open e Quit), os atalhos e o Jump List olham para _closingDone e _removing antes de tudo",
            At(Between(tray, "void TrayCommand(string key)", "void ShowFromTray()"), "if (!TakesCommands(_closingDone, _removing) && key is not (\"open\" or \"quit\"))") is var tg and > 0
            && tg < At(Between(tray, "void TrayCommand(string key)", "void ShowFromTray()"), "key = TrayDoes(key, PhoneKnown);")
            && At(Between(win, "IntPtr WndProc(", "/// <summary>The first close"), "if (msg == WM_HOTKEY && !TakesCommands(_closingDone, _removing))") is var hk and > 0
            && hk < At(Between(win, "IntPtr WndProc(", "/// <summary>The first close"), "Telemetry.Click(\"Hotkey_Switch\");")
            && At(Read("src", "Views", "MainWindow.Commands.cs"), "if (!TakesCommands(_closingDone, _removing))") is var jl and > 0
            && jl < At(Read("src", "Views", "MainWindow.Commands.cs"), "case CommandKind.ChangeIp:"), "");

        // B12 (análise de UI): toasts lidos pelo leitor de ecrã, foco a entrar e a voltar no Ideas e no painel da página,
        // botões em pílula no sino e nos toasts, o relatório de crash numa caixa Mono
        check("Camadas 2 (B12): um aviso ou um erro interrompe o leitor de ecrã; OK e notas esperam a vez",
            MainWindow.ToastLive("Warn") == System.Windows.Automation.AutomationLiveSetting.Assertive
            && MainWindow.ToastLive("Error") == System.Windows.Automation.AutomationLiveSetting.Assertive
            && MainWindow.ToastLive("Ok") == System.Windows.Automation.AutomationLiveSetting.Polite
            && MainWindow.ToastLive("Info") == System.Windows.Automation.AutomationLiveSetting.Polite, "");
        var show = Between(fb, "void ShowToasts()", "if (prev == null)");
        var say = Between(fb, "void AnnounceToast(ToastItem t)", "/// <summary>ToastPrev 8 px above");
        check("Camadas 2 (B12): cada toast novo (ou as mesmas palavras outra vez) é anunciado: região viva no texto e o evento ao Windows",
            At(show, "AnnounceToast(newest);") > At(show, "FillToast(newest,") && show.Contains("_toastSaid.Item != newest || _toastSaid.Count != newest.Count")
            && say.Contains("SetLiveSetting(ToastText, ToastLive(t.Tone))") && say.Contains("RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged)"), "");
        check("Camadas 2 (B12): um painel que fecha devolve o teclado só se o tinha e o controlo ainda lá está",
            MainWindow.GivesFocusBack(true, true) && !MainWindow.GivesFocusBack(false, true) && !MainWindow.GivesFocusBack(true, false), "");
        var hook = Between(layers, "void HookLayers()", "/// <summary>A pane that closes gives");
        check("Camadas 2 (B12): o Ideas e o painel da página guardam quem tinha o teclado, o painel toma-o ao abrir (Tab fica dentro) e ambos o devolvem ao fechar",
            hook.Contains("KeyboardNavigation.SetTabNavigation(PagePanel, KeyboardNavigationMode.Cycle);")
            && hook.Contains("new FrameworkElement[] { IdeasPane, PagePanel }") && hook.Contains("PaneFocus(p, p.Visibility == Visibility.Visible)")
            && hook.Contains("_focusBeforePane[pane] = now;") && hook.Contains("pane.MoveFocus(new TraversalRequest(FocusNavigationDirection.First))")
            && hook.Contains("Keyboard.Focus(back);")
            && Read("src", "Views", "MainWindow.Ideas.cs").Contains("Keyboard.Focus(IdeaInput)"), "");
        check("Camadas 2 (B12): o sino e os dois toasts têm Look.Round (os botões são as pílulas das páginas)",
            Between(xaml, "<Popup x:Name=\"NoticePop\"", "<Border.Resources>").Contains("local:Look.Round=\"True\"")
            && Between(xaml, "<Border x:Name=\"ToastPrev\"", "<DockPanel>").Contains("local:Look.Round=\"True\"")
            && Between(xaml, "<Border x:Name=\"ToastBox\"", "<DockPanel>").Contains("local:Look.Round=\"True\""), "");
        var nw = Read("src", "Views", "NoticeWindow.xaml");
        check("Camadas 2 (B12): o relatório de crash vai numa caixa Mono só de leitura (era texto Muted colado à explicação)",
            Between(nw, "<TextBox x:Name=\"MoreCode\"", "/>").Contains("IsReadOnly=\"True\"") && Between(nw, "<TextBox x:Name=\"MoreCode\"", "/>").Contains("FontFamily=\"{StaticResource Mono}\"")
            && Read("src", "Views", "NoticeWindow.xaml.cs").Contains("MoreCode.Text = more;") && Read("src", "Views", "NoticeWindow.xaml.cs").Contains("MoreCode.Visibility = Visibility.Visible;"), "");
    }
}
