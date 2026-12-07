using System.IO;
using System.Windows;
using SRT;

// O que pode abrir por cima de quê (Views/MainWindow.Layers.cs): a pergunta em cima de tudo, a última camada aberta por cima das
// outras, a barra de cima parada com uma camada aberta, as teclas só para a camada de cima. Um teste por cada erro encontrado.
static class CamadasTests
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
        var layers = Read("src", "Views", "MainWindow.Layers.cs");
        var fb = Read("src", "Views", "MainWindow.Feedback.cs");
        var keys = Between(fb, "protected override void OnPreviewKeyDown", "public static bool EnterConfirms(object focused, object cancel, object close)");

        // 1. O caso do dono: com uma pergunta aberta, o sino (e a procura, o chip, a pílula, Next account) mudava a página por baixo dela
        check("Camadas: com uma camada da janela aberta a barra de cima não age; sem nenhuma age",
            !MainWindow.TopBarActs(true) && MainWindow.TopBarActs(false), "");
        check("Camadas: os cliques e o Enter/Espaço na barra de cima (procura, sino, pílula da atividade, chip, Next account) param com uma camada aberta",
            layers.Contains("new UIElement[] { TopBarLeft, (UIElement)SideStatusChip.Parent }") && layers.Contains("PreviewMouseLeftButtonDown += TopBarBlocked_Mouse")
            && layers.Contains("PreviewMouseLeftButtonUp += TopBarBlocked_Mouse") && layers.Contains("PreviewKeyDown += TopBarBlocked_Key"), "");
        check("Camadas: o Cancel do comando que corre continua a parar o comando por cima do Phone setup",
            Between(layers, "void TopBarBlocked_Mouse", "void TopBarBlocked_Key").Contains("ActivityCancel.IsAncestorOf(d)"), "");
        var guard = "if (!TopBarActs(LayerOpen()))";
        check("Camadas: o sino, a procura, a pílula e o menu ⋯ também param por teclado ou leitor de ecrã",
            Between(Read("src", "Views", "MainWindow.Notices.cs"), "void NoticeBell_Click", "NoticePop.IsOpen = true;").Contains(guard)
            && Between(Read("src", "Views", "MainWindow.Search.cs"), "void OpenSearch()", "SearchPop.IsOpen = true;").Contains(guard)
            && Between(Read("src", "Views", "MainWindow.QuickActions.cs"), "void SideQuick_Click", "QaNext_Click(sender, e)").Contains(guard)
            && Between(Read("src", "Views", "MainWindow.QuickActions.cs"), "void QuickMenu_Opened", "UpdateQuickInfo();").Contains(guard), "");
        check("Camadas: Ctrl+K e Ctrl+F não abrem por cima de nenhuma camada (antes só a pergunta os parava)",
            keys.Contains("e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control && !layerOpen")
            && keys.Contains("PageSettings.Visibility == Visibility.Visible && !layerOpen"), "");

        // 2. A ordem: a pergunta por cima de tudo (ficava debaixo do Tour), a última camada por cima (o Phone setup abria escondido)
        check("Camadas: a camada de cima é a de lugar mais alto; em lugares iguais a que vem depois na janela; nenhuma aberta dá -1",
            MainWindow.TopLayerOf([(true, 3), (true, 1), (false, 9)]) == 0 && MainWindow.TopLayerOf([(true, 0), (true, 0)]) == 1
            && MainWindow.TopLayerOf([(false, 0), (false, 2)]) == -1, "");
        check("Camadas: a pergunta fica sempre acima; cada outra camada abre por cima das que já lá estavam",
            MainWindow.LayerPlace(true, 5) == MainWindow.QuestionZ && MainWindow.LayerPlace(false, 5) == 6 && MainWindow.LayerPlace(false, 5) < MainWindow.QuestionZ, "");
        check("Camadas: todas as camadas da janela contam (Phone setup, Ideas, Feedback, Safe, portas, pergunta, Tour) e o lugar muda quando abrem",
            layers.Contains("[SetupPane, IdeasPane, FeedbackPane, SafePane, StartPane, Dialog, TourPane]")
            && layers.Contains("visibility.AddValueChanged(l, (_, _) => { if (l.Visibility == Visibility.Visible) LayerOpened(l); });")
            && Read("src", "MainWindow.xaml.cs").Contains("HookLayers();"), "");
        check("Camadas: abrir uma camada fecha o sino, a procura e o menu ⋯ (ficavam por cima dela e um aviso mudava a página por baixo)",
            Between(layers, "void LayerOpened(", "void TopBarBlocked_Mouse").Contains("CloseNoticePop();")
            && Between(layers, "void LayerOpened(", "void TopBarBlocked_Mouse").Contains("SearchPop.IsOpen = false")
            && Between(layers, "void LayerOpened(", "void TopBarBlocked_Mouse").Contains("QuickMenuBtn.IsChecked = false"), "");
        check("Camadas: o Tab dá a volta dentro da pergunta, do Phone setup e das Ideas (ia para a barra lateral debaixo da sombra)",
            layers.Contains("KeyboardNavigation.SetTabNavigation(l, KeyboardNavigationMode.Cycle)"), "");

        // 3. As teclas: um menu aberto fica com as suas; Esc só para a camada de cima; Enter só com o teclado na pergunta
        check("Camadas: a procura e o menu ⋯ abertos ficam com as suas teclas (o Enter na procura dizia sim à pergunta por baixo)",
            MainWindow.MenuOwnsKeys(true, false) && MainWindow.MenuOwnsKeys(false, true) && !MainWindow.MenuOwnsKeys(false, false)
            && keys.IndexOf("MenuOwnsKeys(SearchPop.IsOpen, QuickMenu.IsOpen)", StringComparison.Ordinal) is var m and > 0
            && m < keys.IndexOf("DialogCancel_Click", StringComparison.Ordinal), "");
        check("Camadas: o Enter só responde à pergunta com o teclado nela (vindo das Ideas ou da procura dizia sim a uma automação)",
            !MainWindow.EnterConfirms("x", "c", "k", false) && MainWindow.EnterConfirms("x", "c", "k", true)
            && !MainWindow.EnterConfirms("c", "c", "k", true) && !MainWindow.EnterConfirms("k", "c", "k", true)
            && keys.Contains("DialogBox.IsKeyboardFocusWithin"), "");
        var lk = Between(layers, "bool LayerKey(KeyEventArgs e)", "\n    }\n}");
        check("Camadas: Esc de cima para baixo: Tour, Safe, portas, Phone setup (não tinha Esc), Ideas, Feedback, e só depois o painel e a tira das Regions",
            lk.IndexOf("TourKey", StringComparison.Ordinal) is var t and > 0 && t < lk.IndexOf("SafeKey", StringComparison.Ordinal)
            && lk.Contains("SetupClose_Click(this, null);") && lk.Contains("IdeasPane_PreviewKeyDown(this, e)") && lk.Contains("FeedbackPane_PreviewKeyDown(this, e)")
            && lk.IndexOf("if (top != null) return false;", StringComparison.Ordinal) < lk.IndexOf("PagePanelEsc(", StringComparison.Ordinal)
            && keys.Contains("else if (LayerKey(e)) e.Handled = true;"), "");
        check("Camadas: o teclado volta onde estava quando a pergunta fecha (as Ideas e o Feedback perdiam o Esc)",
            Between(fb, "void CloseDialog()", "/// <summary>The X:").Contains("FocusAfterDialog();") && fb.Contains("_focusBeforeDialog = Keyboard.FocusedElement;"), "");

        // 4. Perguntas que abrem sozinhas: esperam pela que está aberta, nunca a trocam
        check("Camadas: a pergunta de uma automação espera pela que está no ecrã; as outras não mudam",
            MainWindow.AutoAskWaits(true, true) && !MainWindow.AutoAskWaits(true, false) && !MainWindow.AutoAskWaits(false, true), "");
        var aa = Between(layers, "async Task<bool> AutoAskAfter", "[System.Runtime.InteropServices.DllImport");
        check("Camadas: espera no máximo o tempo de uma pergunta de automação, depois conta como não e diz no Log; volta como pergunta de automação",
            aa.Contains("Task.WhenAny(open, Task.Delay(AutoQuestionWait))") && aa.Contains("_autoTimedOut = title;") && aa.Contains("_askingForAuto = true;")
            && fb.Contains("if (AutoAskWaits(forAuto, Dialog.Visibility == Visibility.Visible) && _dialogTcs is { Task.IsCompleted: false } open)"), "");
        check("Camadas: a oferta de voltar depois de um kick e a de seguir um jogador não abrem com um comando a correr",
            Read("src", "Views", "MainWindow.Kick.cs").Split("!_rejoining && _command == null) _ = OfferRejoin(d)").Length == 3
            && Read("src", "Views", "MainWindow.Players.cs").Contains("Dialog.Visibility == Visibility.Visible || _command != null) return;"), "");
        check("Camadas: o What's new e as páginas do primeiro arranque esperam por qualquer camada, painel ou janela própria (Steam, crash, Edit pinned)",
            Between(Read("src", "Views", "MainWindow.WhatsNew.cs"), "bool WhatsNewBusy()", ";").Contains("LayerOpen() || PagePanel.Visibility == Visibility.Visible || OwnedWindows.Count > 0")
            && Read("src", "Views", "MainWindow.Tour.cs").Contains("LayerOpen() || PagePanel.Visibility == Visibility.Visible || OwnedWindows.Count > 0"), "");

        // 5. A janela: minimizada a pergunta pisca na barra de tarefas; volta maximizada; Quit duas vezes não esconde a app
        check("Camadas: com a janela minimizada uma pergunta faz piscar o botão da barra de tarefas (antes ficava invisível)",
            MainWindow.ShowFor(false, true, false, false) == MainWindow.QuestionShow.Flash
            && fb.Contains("ShowQuestion(ShowFor(!IsVisible && _tray != null, WindowState == WindowState.Minimized, IsActive, Cs2Launch.InFront())"), "");
        check("Camadas: da bandeja ou da barra de tarefas a janela volta maximizada se estava maximizada",
            MainWindow.RestoreTo(true) == WindowState.Maximized && MainWindow.RestoreTo(false) == WindowState.Normal
            && Read("src", "Views", "MainWindow.Tray.cs").Contains("WindowState = RestoreTo(_wasMaximized);"), "");
        var close = Between(Read("src", "Views", "MainWindow.Window.cs"), "if (_profBusy && !_closingDone)", "_profCts?.Cancel();");
        check("Camadas: Quit duas vezes com os perfis a mudar fica com a primeira pergunta (a segunda escondia a app na bandeja em vez de fechar)",
            close.Contains("if (_closeAsking) return;") && close.Contains("_closeAsking = true;") && close.Contains("finally { _closeAsking = false; }"), "");
    }
}
