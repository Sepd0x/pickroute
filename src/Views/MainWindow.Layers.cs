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
    }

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
