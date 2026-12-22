using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SRT.Core;

namespace SRT;

// Every click answers where it was made: slow work greys its button and says what it is doing, quick work that changes nothing
// you can see gets a short "✓ Saved" or "✓ Copied" beside the control. A toast is for news you may not be looking at; a sound
// only where there was one already (commands, an alert) or where the action is heard in game.
public partial class MainWindow
{
    readonly HashSet<ButtonBase> _working = new();

    /// <summary>
    /// Slow work behind a button: the button greys at once and, when it shows text, says <paramref name="doing"/> ("Checking…")
    /// until the work ends, then is as it was. A second click while it runs does nothing.
    /// </summary>
    async Task Working(object sender, string doing, Func<Task> work)
    {
        if (sender is ButtonBase b && _working.Contains(b)) return;
        using (Busy(sender, doing)) await work();
    }

    /// <summary>
    /// The same from a point inside the work (after its question was answered): greyed and saying <paramref name="doing"/> until
    /// the returned value is disposed. Anything but a button (a menu line, the tray, a hotkey): nothing.
    /// </summary>
    IDisposable Busy(object sender, string doing)
    {
        if (sender is not ButtonBase button || !_working.Add(button)) return new Undo(null);
        var (content, hit, opacity, min) = (button.Content, button.IsHitTestVisible, button.ReadLocalValue(OpacityProperty), button.MinWidth);
        // Working, not off: the button keeps its colour a little dimmed (BusyOpacity) and takes no click or key until the end;
        // a greyed button reads as "can't be used", which is not what is happening
        button.IsHitTestVisible = false;
        button.Opacity = BusyOpacity;
        button.PreviewKeyDown += SwallowKey;
        if (content is string && doing != null)
        {
            button.MinWidth = Math.Max(min, button.ActualWidth);   // the row doesn't jump when the shorter words go in
            button.Content = Loc.T(doing);
        }
        return new Undo(() =>
        {
            button.Content = content;
            button.MinWidth = min;
            button.IsHitTestVisible = hit;
            if (opacity == DependencyProperty.UnsetValue) button.ClearValue(OpacityProperty); else button.Opacity = (double)opacity;
            button.PreviewKeyDown -= SwallowKey;
            _working.Remove(button);
        });
    }

    /// <summary>How a working button looks: its own colours, a little dimmed (a greyed one reads as "can't be used").</summary>
    public const double BusyOpacity = 0.8;

    static void SwallowKey(object sender, KeyEventArgs e) => e.Handled = true;

    /// <summary>
    /// The app is closing but has network work to finish first (1 to 10 s): the busy cursor and the X greyed, and what it is
    /// doing in a toast, on any page (the progress line is only on Connection). Before, the window just sat there.
    /// </summary>
    void ClosingShows(string text)
    {
        WaitCursor();
        CloseBtn.IsEnabled = false;
        Toast(text, Tone.Info);
    }

    bool _sayingError;

    /// <summary>
    /// An error no click caught: it went to the Log only, and the click looked dead. Now a toast says it (never one about itself:
    /// a toast that fails doesn't make another).
    /// </summary>
    internal void SayError(string message)
    {
        if (_sayingError || !IsLoaded) return;
        _sayingError = true;
        try { Toast(ErrorText(message), Tone.Error); }
        catch { }
        finally { _sayingError = false; }
    }

    /// <summary>"That didn't work: the message. The Log has the details." One line, at most 160 characters of the message.</summary>
    public static string ErrorText(string message)
    {
        var m = PlainText.Cut((message ?? "").ReplaceLineEndings(" ").Trim(), 160);
        if (m.Length == 0) m = Loc.T("unknown error");
        if (!m.EndsWith('.') && !m.EndsWith('…') && !m.EndsWith('!') && !m.EndsWith('?')) m += ".";
        return Loc.F("That didn't work: {0} The Log has the details.", m);
    }

    /// <summary>Copies <paramref name="text"/> and says <paramref name="done"/>; a clipboard another program holds says so.</summary>
    void Copy(string text, string done)
    {
        try { Clipboard.SetText(text); Toast(done, true); }
        catch { Toast(Loc.T("Couldn't copy. Try again."), false); }
    }

    /// <summary>The busy cursor over this window only (a window it opens at the end, what was left, has the normal one).</summary>
    void WaitCursor()
    {
        Cursor = Cursors.Wait;
        ForceCursor = true;
    }

    /// <summary>True when the progress line of Connection can't be seen: what it says has to come another way.</summary>
    bool ProgressHidden => !IsVisible || _page != "Connection";

    /// <summary>
    /// A program the click opens (Explorer, the browser, Steam) takes a few seconds to show: Windows' "starting" cursor meanwhile,
    /// as Explorer does for its own clicks.
    /// </summary>
    static void Starting(int ms = 2500)
    {
        Mouse.OverrideCursor = Cursors.AppStarting;
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        t.Tick += (_, _) => { t.Stop(); if (Mouse.OverrideCursor == Cursors.AppStarting) Mouse.OverrideCursor = null; };
        t.Start();
    }

    /// <summary>
    /// Lock CS2 and Steam through the phone change the rules in the background (1 to 5 s): "✓ Applied" on the switch once they
    /// are in place, so the switch flipping isn't the only sign.
    /// </summary>
    async Task SyncThenMark(FrameworkElement control)
    {
        await SyncNow(force: true);
        Mark(control, "Applied");
    }

    /// <summary>
    /// What a number box says when you leave it: "Saved" when the value changed, where it stopped when it was out of range
    /// ("Set to 60 (max 60)"), "Numbers only" when it wasn't a number (the box goes back to the value). Null: nothing changed.
    /// </summary>
    public static (string Text, bool Ok)? FieldMark(string typed, int parsed, int now, int was, int min, int max)
    {
        if (!int.TryParse(typed?.Trim(), out _)) return (Loc.T("Numbers only"), false);
        if (parsed > max) return (Loc.F("Set to {0} (max {1})", now, max), false);
        if (parsed < min) return (Loc.F("Set to {0} (min {1})", now, min), false);
        return now != was ? (Loc.T("Saved"), true) : null;
    }

    sealed class Undo(Action undo) : IDisposable
    {
        Action _undo = undo;
        public void Dispose() { _undo?.Invoke(); _undo = null; }
    }

    /// <summary>How long a mark stays before it fades (ms): a "✓ Copied" is read at a glance, a refusal needs reading.</summary>
    public const int MarkHoldMs = 1400, MarkWarnHoldMs = 3500;

    /// <summary>How far a mark rises as it comes in (px): less than a toast, it is next to what you clicked.</summary>
    public const double MarkRise = 2;

    readonly Dictionary<UIElement, Adorner> _clickMarks = new();

    /// <summary>
    /// "✓ Saved" (or the text given) beside <paramref name="el"/> for a moment: the click did something you couldn't see
    /// (saved, copied, sent). Over a button, under a box. A new mark on the same control replaces the old.
    /// </summary>
    /// <param name="fallback">What a toast says when the control can't show the mark (a menu line that closed); the mark's text when null.</param>
    void Mark(FrameworkElement el, string text = "Saved", bool ok = true, string fallback = null)
    {
        if (!CanMark(el)) { Toast(fallback ?? Loc.T(text), ok); return; }
        var layer = AdornerLayer.GetAdornerLayer(el);
        if (_clickMarks.Remove(el, out var old)) layer.Remove(old);
        var pill = new MarkAdorner(el, MarkText(text, ok), ok ? Ui.Good : Ui.Warn, (Brush)FindResource("Surface3"), el is TextBoxBase or PasswordBox);
        layer.Add(pill);
        _clickMarks[el] = pill;
        Motion.FadeIn(pill, Motion.Enter, 0, MarkRise);
        pill.Announce();
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ok ? MarkHoldMs : MarkWarnHoldMs) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            Motion.FadeOut(pill, () => { layer.Remove(pill); if (_clickMarks.TryGetValue(el, out var a) && a == pill) { _clickMarks.Remove(el); pill.Quiet(); } });
        };
        t.Start();
    }

    /// <summary>A control on screen in this window, with a layer to draw the mark on (not a menu line, not a closed popup).</summary>
    static bool CanMark(FrameworkElement el) => el is { IsVisible: true } and not MenuItem && AdornerLayer.GetAdornerLayer(el) != null;

    /// <summary>
    /// A copy from a button: "✓ Copied" on it. From a menu line, a hotkey or a button with more to say: the toast
    /// <paramref name="done"/>, as before.
    /// </summary>
    void Copy(object sender, string text, string done)
    {
        try { Clipboard.SetText(text); }
        catch { Toast(Loc.T("Couldn't copy. Try again."), false); return; }
        if (sender is ButtonBase b && CanMark(b)) Mark(b, "Copied");
        else Toast(done, true);
    }

    /// <summary>The words of a mark: a tick and the text when it worked, the text alone when it didn't.</summary>
    public static string MarkText(string text, bool ok) => ok ? "✓ " + Loc.T(text) : Loc.T(text);

    /// <summary>
    /// Where a mark goes: on a button, over it, centred (the button itself seems to say "✓ Copied", nothing next to it is
    /// covered); under a box, from its left edge (the value typed stays in sight).
    /// </summary>
    public static Point MarkAt(Size control, Size mark, bool field) =>
        field ? new Point(2, control.Height + 3) : new Point((control.Width - mark.Width) / 2, (control.Height - mark.Height) / 2);

    sealed class MarkAdorner : Adorner
    {
        readonly Border _box;
        readonly bool _field;
        readonly string _text;

        public MarkAdorner(UIElement el, string text, Brush fg, Brush bg, bool field) : base(el)
        {
            _field = field;
            _text = text;
            IsHitTestVisible = false;
            var size = el.RenderSize;
            // A box's mark is a line of text under it, like a form's own message; a button's is a pill that covers the button
            _box = new Border
            {
                Background = field ? Brushes.Transparent : bg, CornerRadius = new CornerRadius(Math.Min(14, size.Height / 2)), Padding = field ? new Thickness(0) : new Thickness(8, 2, 8, 3),
                Child = new TextBlock { Text = text, Foreground = fg, FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center },
            };
            if (!field) { _box.MinWidth = size.Width; _box.Height = Math.Max(size.Height, 22); }
            AddVisualChild(_box);
        }

        /// <summary>
        /// Screen readers hear it too (not only a colour): the control's status says the mark's words and Windows is told it changed.
        /// </summary>
        public void Announce()
        {
            try
            {
                System.Windows.Automation.AutomationProperties.SetItemStatus(AdornedElement, _text);
                System.Windows.Automation.AutomationProperties.SetLiveSetting(AdornedElement, System.Windows.Automation.AutomationLiveSetting.Polite);
                System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(AdornedElement)
                    ?.RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged);
            }
            catch { }
        }

        /// <summary>The mark went: the control's status is its own again.</summary>
        public void Quiet()
        {
            AdornedElement.ClearValue(System.Windows.Automation.AutomationProperties.ItemStatusProperty);
            AdornedElement.ClearValue(System.Windows.Automation.AutomationProperties.LiveSettingProperty);
        }

        protected override int VisualChildrenCount => 1;
        protected override Visual GetVisualChild(int index) => _box;

        protected override Size MeasureOverride(Size constraint)
        {
            _box.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return _box.DesiredSize;
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var at = MarkAt(AdornedElement.RenderSize, _box.DesiredSize, _field);
            _box.Arrange(new Rect(at, _box.DesiredSize));
            return finalSize;
        }
    }
}
