using SRT.Core;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SRT;

// What may open over what. The window's layers, top first:
//   1. the question (Dialog): always on top, whatever opened before it;
//   2. the other layers of the window (Phone setup, Ideas, Feedback, the first start's pages, the tour): the last one opened is on top,
//      never hidden under one that was there before;
//   3. a page's own layers (Page settings, the Regions strip), under all of them.
// While a layer of the window is open the top bar doesn't act (search, bell, state chip, the running command's pill, Next account
// and its menu): only minimize, maximize, close and dragging the window do. Before, its clicks went through over a question and
// changed the page under it (a notice opened Accounts behind "Update Pickroute"). The keys go to the layer on top: an open menu of
// the top bar keeps its own, Esc closes only the top layer, and Enter answers a question only with the keyboard in it.
// A layer that opens closes the top bar's menus (the bell's list, the search, Quick actions), which would sit over it.
public partial class MainWindow
{
    /// <summary>The question's place: over every other layer of the window.</summary>
    public const int QuestionZ = 1000;

    int _layerZ;

    /// <summary>The window's own layers in the order of MainWindow.xaml (the order they are drawn in when their places are equal).</summary>
    FrameworkElement[] RootLayers => [SetupPane, IdeasPane, FeedbackPane, SafePane, StartPane, Dialog, TourPane];

    /// <summary>
    /// The layer on top: the highest place (Panel.ZIndex), and among equal places the one that comes last in the window. -1 with
    /// none open. Each layer: open, its place, its order in the window.
    /// </summary>
    public static int TopLayerOf(IReadOnlyList<(bool Open, int Z)> layers)
    {
        var top = -1;
        for (var i = 0; i < layers.Count; i++)
            if (layers[i].Open && (top < 0 || layers[i].Z >= layers[top].Z)) top = i;
        return top;
    }

    /// <summary>The place a layer gets as it opens: the question's, or just over every layer opened before it.</summary>
    public static int LayerPlace(bool question, int last) => question ? QuestionZ : last + 1;

    /// <summary>The top bar acts only with no layer of the window open.</summary>
    public static bool TopBarActs(bool layerOpen) => !layerOpen;

    /// <summary>An open menu of the top bar (the search, Quick actions) keeps its keys: Enter and Esc are its own, not a question's under it.</summary>
    public static bool MenuOwnsKeys(bool searchOpen, bool quickOpen) => searchOpen || quickOpen;

    /// <summary>A question that opens by itself (an automation's) waits for the one on screen instead of taking its place.</summary>
    public static bool AutoAskWaits(bool forAuto, bool questionOpen) => forAuto && questionOpen;

    /// <summary>The state the window comes back to from the taskbar or the tray: maximized when it was maximized before.</summary>
    public static WindowState RestoreTo(bool wasMaximized) => wasMaximized ? WindowState.Maximized : WindowState.Normal;

    /// <summary>The window was maximized before it was minimized (ShowFromTray brings it back so).</summary>
    bool _wasMaximized;

    /// <summary>The layer on top now, or null.</summary>
    FrameworkElement TopLayer()
    {
        var all = RootLayers;
        var i = TopLayerOf(all.Select(l => (l.Visibility == Visibility.Visible, Panel.GetZIndex(l))).ToList());
        return i < 0 ? null : all[i];
    }

    bool LayerOpen() => TopLayer() != null;

    /// <summary>Once, when the window is made: the places, the top bar's guard, Tab going round inside each layer.</summary>
    void HookLayers()
    {
        var visibility = DependencyPropertyDescriptor.FromProperty(VisibilityProperty, typeof(UIElement));
        foreach (var layer in RootLayers)
        {
            var l = layer;
            visibility.AddValueChanged(l, (_, _) => { if (l.Visibility == Visibility.Visible) LayerOpened(l); });
            // Tab stays in the layer: from the question's X it went to the sidebar under the shade (Space then changed the page).
            // The tour too: its shade only stops the mouse, so Tab went on to the sidebar and Connection behind it
            KeyboardNavigation.SetTabNavigation(l, KeyboardNavigationMode.Cycle);
            KeyboardNavigation.SetControlTabNavigation(l, KeyboardNavigationMode.Cycle);
        }
        foreach (var bar in new UIElement[] { TopBarLeft, (UIElement)SideStatusChip.Parent })
        {
            bar.PreviewMouseLeftButtonDown += TopBarBlocked_Mouse;
            bar.PreviewMouseLeftButtonUp += TopBarBlocked_Mouse;
            bar.PreviewMouseRightButtonDown += TopBarBlocked_Mouse;
            bar.PreviewKeyDown += TopBarBlocked_Key;
        }
        StateChanged += (_, _) => { if (WindowState != WindowState.Minimized) _wasMaximized = WindowState == WindowState.Maximized; };
        // Feature ideas and a page's panel take the keyboard as they open and give it back to what opened them as they close
        // (Esc, Close, a click outside): before, the panel left it on the dimmed page and Tab went through the 12 servers behind it
        KeyboardNavigation.SetTabNavigation(PagePanel, KeyboardNavigationMode.Cycle);
        foreach (var pane in new FrameworkElement[] { IdeasPane, PagePanel })
        {
            var p = pane;
            visibility.AddValueChanged(p, (_, _) => PaneFocus(p, p.Visibility == Visibility.Visible));
        }
    }

    /// <summary>What had the keyboard before Feature ideas or a page's panel opened: it gets it back when they close.</summary>
    readonly Dictionary<FrameworkElement, IInputElement> _focusBeforePane = new();

    void PaneFocus(FrameworkElement pane, bool open)
    {
        if (open)
        {
            var now = Keyboard.FocusedElement;
            if (now is not DependencyObject d || !pane.IsAncestorOf(d)) _focusBeforePane[pane] = now;
            // after layout: a control that was collapsed a moment ago can't take focus yet (Ideas puts it in its box itself)
            if (pane == PagePanel)
                Dispatcher.BeginInvoke(() => { if (pane.IsVisible && !pane.IsKeyboardFocusWithin) pane.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)); },
                    System.Windows.Threading.DispatcherPriority.Input);
            return;
        }
        _focusBeforePane.Remove(pane, out var back);
        var focused = Keyboard.FocusedElement;
        var lost = focused == null || focused == this || focused is UIElement { IsVisible: false } || focused is DependencyObject f && pane.IsAncestorOf(f);
        if (GivesFocusBack(lost, back is UIElement { IsVisible: true, IsEnabled: true, Focusable: true } u && (TopLayer() is not { } top || top.IsAncestorOf(u))))
            Keyboard.Focus(back);
    }

    /// <summary>A pane that closes gives the keyboard back only when it had it (nothing else took it meanwhile) and the control is still there.</summary>
    public static bool GivesFocusBack(bool focusLost, bool backUsable) => focusLost && backUsable;

    /// <summary>A layer opened: over the ones before it (the question over all), and the top bar's menus close.</summary>
    void LayerOpened(FrameworkElement layer)
    {
        if (layer == Dialog) Panel.SetZIndex(Dialog, QuestionZ);
        else Panel.SetZIndex(layer, _layerZ = LayerPlace(false, _layerZ));
        CloseNoticePop();
        if (SearchPop.IsOpen) SearchPop.IsOpen = false;
        if (QuickMenuBtn.IsChecked == true) QuickMenuBtn.IsChecked = false;
    }

    void TopBarBlocked_Mouse(object sender, MouseButtonEventArgs e)
    {
        // the running command's Cancel still stops it (Phone setup open over Turn on protection): it never opens anything
        if (TopBarActs(LayerOpen()) || (e.OriginalSource is DependencyObject d && (d == ActivityCancel || ActivityCancel.IsAncestorOf(d)))) return;
        e.Handled = true;
        if (e.ButtonState == MouseButtonState.Pressed) FocusTopLayer();
    }

    void TopBarBlocked_Key(object sender, KeyEventArgs e)
    {
        if (TopBarActs(LayerOpen()) || e.Key is not (Key.Enter or Key.Space)) return;
        e.Handled = true;
        FocusTopLayer();
    }

    /// <summary>The keyboard back in the layer on top (a click on the top bar under a question lands there).</summary>
    void FocusTopLayer()
    {
        if (TopLayer() is not { } top) return;
        if (top == Dialog) Keyboard.Focus(DialogInput.Visibility == Visibility.Visible ? DialogInput : DialogOk);
        else if (!top.IsKeyboardFocusWithin) top.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }

    /// <summary>
    /// An automation's question behind the one on screen: asked once that one is answered, still as an automation's (its time
    /// starts when it shows); a no, said in the Log, when the other one waits longer than an automation's question would.
    /// </summary>
    async Task<bool> AutoAskAfter(Task open, string title, Func<Task<bool>> ask)
    {
        if (await Task.WhenAny(open, Task.Delay(AutoQuestionWait)) != open)
        {
            _autoTimedOut = title;
            Log.Info($"Automation question \"{Loc.En(title)}\" wasn't asked: another question stayed open {AutoQuestionWait.TotalMinutes:0} min, so it counts as a no.");
            return false;
        }
        _askingForAuto = true;
        try { return await ask(); }
        finally { _askingForAuto = false; }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool FlashWindowEx(ref FlashInfo info);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct FlashInfo { public uint Size; public IntPtr Hwnd; public uint Flags; public uint Count; public uint Timeout; }

    /// <summary>The taskbar button flashes until the window comes to the front (FLASHW_TRAY | FLASHW_TIMERNOFG).</summary>
    void FlashTaskbar()
    {
        try
        {
            var info = new FlashInfo { Hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle, Flags = 0x2 | 0xC };
            info.Size = (uint)System.Runtime.InteropServices.Marshal.SizeOf(info);
            if (info.Hwnd != IntPtr.Zero) FlashWindowEx(ref info);
        }
        catch (Exception ex) { Log.WarnOnce("flash", "The taskbar button couldn't flash (" + ex.Message + ")."); }
    }

    /// <summary>Where the keyboard was before a question opened: it goes back there once the question closes.</summary>
    IInputElement _focusBeforeDialog;

    void FocusAfterDialog()
    {
        var back = _focusBeforeDialog as UIElement;
        _focusBeforeDialog = null;
        if (back is { IsVisible: true, Focusable: true, IsEnabled: true } && (TopLayer() is not { } top || top.IsAncestorOf(back))) Keyboard.Focus(back);
        else FocusTopLayer();
    }

    // ------------------------------------------------------------ Whose question it is

    /// <summary>
    /// Who asked the question on screen. Yours (a note being typed, Remove everything, closing the app) is never closed by a hotkey,
    /// the notification area or an automation's step; an offer (rejoin after a kick, join the player you follow), an automation's
    /// question and a running command's own question are, by the command that answers them instead.
    /// </summary>
    public enum AskKind { User, Offer, Auto, Command }

    public static AskKind KindOf(bool forAuto, bool offer, bool commandAsks) =>
        forAuto ? AskKind.Auto : offer ? AskKind.Offer : commandAsks ? AskKind.Command : AskKind.User;

    /// <summary>A command that starts closes the question on screen (a "no") only when it isn't yours.</summary>
    public static bool CommandClosesQuestion(AskKind kind) => kind != AskKind.User;

    AskKind _dialogKind;

    /// <summary>Your own question is on screen: a hotkey or an automation's step waits for it.</summary>
    bool UserQuestionOpen() => Dialog.Visibility == Visibility.Visible && !CommandClosesQuestion(_dialogKind);

    /// <summary>
    /// A question the app opens by itself for a new account (Restart Steam?, New account) waits while another question is on screen or
    /// a command runs: opened now it would close the one on screen and answer no for it, and a command's next question would close it.
    /// </summary>
    bool OwnQuestionWaits() => Dialog.Visibility == Visibility.Visible || _command != null;

    /// <summary>
    /// Before a question asked after a wait (Profiles' next new account after the last one's sign in, Update after GitHub answers,
    /// Turn on protection now? after the rules, Phone hotspot after the Wi-Fi scan): one that opened meanwhile (a new account's
    /// Restart Steam?, an offer) is answered first and this one comes after it, instead of closing it with a no. The same rule as
    /// <see cref="OwnQuestionWaits"/>; inside a command it doesn't wait for the command (its own).
    /// </summary>
    async Task OpenQuestionFirst()
    {
        while (OwnQuestionWaits() && !_commandFlow.Value)
        {
            if (Dialog.Visibility == Visibility.Visible && _dialogTcs is { Task.IsCompleted: false } open) await open.Task;
            else await Task.Delay(250);
            await Task.Yield();   // the answer's own code runs first: a question that follows it comes before this one
        }
    }

    /// <summary>The code that runs inside a command (RunCommand's work): its questions are the command's.</summary>
    readonly AsyncLocal<bool> _commandFlow = new();

    /// <summary>The code that runs an automation's step: its command waits for your question instead of being refused.</summary>
    readonly AsyncLocal<bool> _autoStep = new();

    /// <summary>
    /// A hotkey, the notification area or the Jump List while your question is open: nothing starts, the question comes to the
    /// front (or flashes, with CS2 in front) and a line in it says what didn't start.
    /// </summary>
    void AnswerFirst(string name)
    {
        Sound(Tones.Kind.Busy);
        var line = Loc.F("Answer this first: {0} didn't start.", name);
        DialogFirst.Text = line;
        DialogFirst.Visibility = Visibility.Visible;
        Log.Info($"{Loc.En(name)} didn't start: \"{Loc.En(DialogTitle.Text)}\" is open in the app, answer it first.");
        ShowQuestion(ShowFor(!IsVisible && _tray != null, WindowState == WindowState.Minimized, IsActive, Cs2Launch.InFront(), answerFirst: true), line);
        FocusTopLayer();
    }

    /// <summary>
    /// An automation's step while your question is open: it waits for your answer, as long as it would wait for its own question.
    /// False when the time is up: the step doesn't run, and the Log and its record say why.
    /// </summary>
    async Task<bool> AutoWaitsForQuestion(string name)
    {
        if (!UserQuestionOpen()) return true;
        var title = DialogTitle.Text;
        Log.Info($"{Loc.En(name)} from an automation waits: \"{Loc.En(title)}\" is open in the app.");
        var until = DateTime.Now + AutoQuestionWait;
        while (UserQuestionOpen() && _dialogTcs is { Task.IsCompleted: false } open)
        {
            var left = until - DateTime.Now;
            if (left <= TimeSpan.Zero || await Task.WhenAny(open.Task, Task.Delay(left)) != open.Task) break;
            await Task.Yield();   // the answer's own code runs first (a question that follows it is yours too)
        }
        if (!UserQuestionOpen()) return true;
        _autoTimedOut = title;
        Log.Info($"{Loc.En(name)} from an automation didn't run: \"{Loc.En(title)}\" stayed open {AutoQuestionWait.TotalMinutes:0} min without an answer.");
        return false;
    }

    /// <summary>How a question gets to you: as it is, the taskbar button flashing, the window brought up, or behind the game.</summary>
    public enum QuestionShow { AsIs, Flash, Bring, BehindGame }

    /// <summary>
    /// A question that opens (or <paramref name="answerFirst"/>: one a hotkey ran into). With CS2 in front it never pulls the
    /// window over the game: from the notification area the window comes back minimized, its taskbar button flashes and a Windows
    /// notification says it; minimized, it flashes. Otherwise from the notification area the window comes back, and a hotkey
    /// brings up the question it ran into.
    /// </summary>
    public static QuestionShow ShowFor(bool hidden, bool minimized, bool active, bool cs2InFront, bool answerFirst = false) =>
        hidden ? (cs2InFront ? QuestionShow.BehindGame : QuestionShow.Bring)
        : minimized ? (answerFirst && !cs2InFront ? QuestionShow.Bring : QuestionShow.Flash)
        : answerFirst && !active ? (cs2InFront ? QuestionShow.Flash : QuestionShow.Bring)
        : QuestionShow.AsIs;

    void ShowQuestion(QuestionShow how, string notice)
    {
        switch (how)
        {
            case QuestionShow.Bring: ShowFromTray(); break;
            case QuestionShow.Flash: FlashTaskbar(); break;
            case QuestionShow.BehindGame:
                // on the taskbar, minimized and not activated (SW_SHOWMINNOACTIVE): the game keeps the keyboard
                var activated = ShowActivated;
                ShowActivated = false;
                WindowState = WindowState.Minimized;
                Show();
                ShowActivated = activated;
                FlashTaskbar();
                if (_tray != null && _balloons.Allow(notice, DateTime.Now)) _tray.Balloon("Pickroute", notice);
                Log.Info("A question waits in the app: CS2 is in front, so the window stays minimized and its taskbar button flashes.");
                break;
        }
    }

    /// <summary>
    /// Your question waited behind an automation's: before it shows, is it still worth asking? Null: yes. Otherwise why not (for
    /// the Log): the command that asked it ended or was stopped, an offer would now open inside a command, the app is closing.
    /// </summary>
    public static string QueuedAskDrops(bool offer, bool askedInCommand, bool sameCommandRuns, bool busy, bool closing) =>
        closing ? "the app is closing"
        : askedInCommand && !sameCommandRuns ? "the command that asked it isn't running any more"
        : offer && busy ? "another command runs now"
        : null;

    Task<bool> QueuedAskDropped(string title, string why)
    {
        _dialogCancelClicked = false;
        Log.Info($"\"{Loc.En(title)}\" wasn't asked after the automation's question: {why}.");
        return Task.FromResult(false);
    }

    /// <summary>How long an offer (rejoin after a kick, join the player you follow) waits for an answer, on screen or minimized.</summary>
    public static readonly TimeSpan OfferWait = AutoQuestionWait;

    public static string OfferNote() => Loc.F("It waits {0} for your answer, then counts it as a no.", Fmt.Left(OfferWait));

    /// <summary>The offer had no answer in its time: it closes as a no, and the Log says so.</summary>
    async Task OfferTimeout(TaskCompletionSource<bool> q, string title)
    {
        await Task.Delay(OfferWait);
        if (q.Task.IsCompleted || !ReferenceEquals(_dialogTcs, q)) return;
        Log.Info($"\"{Loc.En(title)}\" had no answer in {OfferWait.TotalMinutes:0} min: counted as a no.");
        CloseDialog();
        q.TrySetResult(false);
    }

    /// <summary>Once the close is under way (or Remove runs) the notification area's commands and the hotkeys start nothing.</summary>
    public static bool TakesCommands(bool closingDone, bool removing) => !closingDone && !removing;

    /// <summary>
    /// Quit (or the X) while an automation's join runs: the join stops first, then the close goes on as always. Once per close, and
    /// never while Windows shuts down (nothing may hold that up).
    /// </summary>
    public static bool CloseStopsJoin(bool autoJoinRuns, bool stoppedAlready, bool sessionEnding) => autoJoinRuns && !stoppedAlready && !sessionEnding;

    /// <summary>
    /// The keys of the layer on top. True when one took the key. A question is handled by OnPreviewKeyDown before this; here the
    /// others, top first: the tour, the first start's pages, Phone setup, Ideas, Feedback, then a page's panel and the Regions strip.
    /// </summary>
    bool LayerKey(KeyEventArgs e)
    {
        var top = TopLayer();
        if (top == TourPane) return TourKey(e.Key);
        if (top == SafePane) return SafeKey(e.Key);
        if (top == StartPane) return DoorsKey(e.Key);
        if (top == SetupPane)
        {
            if (e.Key != Key.Escape) return false;
            SetupClose_Click(this, null);
            return true;
        }
        if (top == IdeasPane) { IdeasPane_PreviewKeyDown(this, e); return e.Handled; }
        if (top == FeedbackPane) { FeedbackPane_PreviewKeyDown(this, e); return e.Handled; }
        if (top != null) return false;
        if (PagePanelEsc(PagePanel.Visibility == Visibility.Visible, false, e.Key)) { ClosePagePanel(); return true; }
        if (RegionsInfoEsc(RegionsInfo.Visibility == Visibility.Visible, _page == "Regions", e.Key)) { RegionsInfo.Visibility = Visibility.Collapsed; return true; }
        return false;
    }
}
