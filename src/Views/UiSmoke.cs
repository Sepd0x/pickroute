#if DEBUG
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace SRT;

/// <summary>
/// Debug builds only (tools/ui-smoke.ps1): with SRT_UI_SMOKE set to a file, the app writes there, every 400 ms, each text on screen
/// that doesn't fit the room it was given, and each data binding that failed. UI Automation can't see either from outside: a cut
/// TextBlock still reports its whole text. One line per new finding, tab separated: kind, where (the names of the elements around
/// it), the text. A text that shows its whole self as a tip while cut (<see cref="Look.TrimTipProperty"/>) is meant to be cut.
/// Never in a Release build: the released app reads no SRT_UI_SMOKE.
/// </summary>
static class UiSmoke
{
    static string _file;
    static readonly HashSet<string> Seen = new();
    static readonly object Lock = new();

    public static void Start()
    {
        _file = Environment.GetEnvironmentVariable("SRT_UI_SMOKE");
        if (string.IsNullOrEmpty(_file)) return;
        Write("start", "", SRT.Core.AppInfo.Version);
        System.Diagnostics.PresentationTraceSources.Refresh();
        System.Diagnostics.PresentationTraceSources.DataBindingSource.Switch.Level = System.Diagnostics.SourceLevels.Error;
        System.Diagnostics.PresentationTraceSources.DataBindingSource.Listeners.Add(new BindingListener());
        var t = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(400) };
        t.Tick += (_, _) =>
        {
            try { Scan(); }
            catch (Exception ex) { Write("probe", "", ex.GetType().Name + ": " + ex.Message); }
        };
        t.Start();
    }

    static bool _planted, _fatal;

    /// <summary>Every window and popup of the app (menus and drop-downs are popups, not windows).</summary>
    static void Scan()
    {
        if (!_planted && Environment.GetEnvironmentVariable("SRT_UI_SMOKE_BREAK") == "1" && Application.Current?.MainWindow is MainWindow { IsLoaded: true } mw)
            _planted = Plant(mw);
        // The crash test: an error nothing catches, on a thread of its own, 5 s after the window is up. The app must write
        // crash-report.json before it ends, and the next start must ask about it.
        if (!_fatal && Environment.GetEnvironmentVariable("SRT_UI_SMOKE_FATAL") == "1" && Application.Current?.MainWindow is MainWindow { IsLoaded: true })
        {
            _fatal = true;
            new Thread(() => { Thread.Sleep(5000); throw new InvalidOperationException("ui-smoke: the fatal error planted by the crash test"); }) { IsBackground = true }.Start();
        }
        var now = new HashSet<(TextBlock, string, double)>();
        foreach (var src in PresentationSource.CurrentSources.OfType<HwndSource>().ToList())
        {
            if (src.IsDisposed || src.RootVisual is not FrameworkElement root || !root.IsVisible) continue;
            var where = root is Window w ? w.GetType().Name : "Popup";
            Walk(root, where, now);
        }
        _lastCut = now;
    }

    // What was cut on the scan before: a text is written only when it is still cut, at the same width, on the next scan, so a toast
    // or a page in the middle of its animation (or of its first layout) isn't a cut text
    static HashSet<(TextBlock, string, double)> _lastCut = new();

    /// <summary>
    /// The proof (ui-smoke.ps1 -Proof, SRT_UI_SMOKE_BREAK=1): a page broken on purpose, next to the page title, so the smoke test must
    /// fail. A button with no text and no name, a text too long for its room that says the old name and a public IP (an example one,
    /// 5.6.7.8), and an error on the UI thread.
    /// </summary>
    static bool Plant(MainWindow mw)
    {
        if (mw.FindName("PageTitle") is not FrameworkElement title || VisualTreeHelper.GetParent(title) is not Panel panel) return false;
        var i = panel.Children.IndexOf(title) + 1;
        panel.Children.Insert(i, new Button { Name = "SmokeBrokenButton", Width = 16, Height = 16, Margin = new Thickness(8, 0, 0, 0), Content = new Border() });
        panel.Children.Insert(i + 1, new Border
        {
            Width = 40, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Name = "SmokeCutText", MaxWidth = 40, TextWrapping = TextWrapping.NoWrap, Text = SRT.Core.AppIds.LegacyDisplayName + " at 5.6.7.8: a text far too long for the room it has" },
        });
        mw.Dispatcher.BeginInvoke(new Action(() => throw new InvalidOperationException("ui-smoke: the error planted by -Proof")));
        return true;
    }

    static void Walk(DependencyObject d, string where, HashSet<(TextBlock, string, double)> now)
    {
        if (d is UIElement { IsVisible: false }) return;
        if (d is TextBlock tb && Cut(tb))
        {
            var key = (tb, tb.Text, Math.Round(tb.ActualWidth, 1));
            now.Add(key);
            if (_lastCut.Contains(key)) Write("cut", Where(tb, where), tb.Text, $"{tb.ActualWidth:0}x{tb.ActualHeight:0} px");
        }
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) Walk(VisualTreeHelper.GetChild(d, i), where, now);
    }

    /// <summary>The text doesn't fit and nothing shows the rest: no tip made for it on the text or the control it sits in.</summary>
    public static bool Cut(TextBlock tb)
    {
        if (tb.ActualWidth < 1 || tb.ActualHeight < 1 || string.IsNullOrWhiteSpace(tb.Text)) return false;
        var ft = new FormattedText(tb.Text, System.Globalization.CultureInfo.CurrentUICulture, tb.FlowDirection,
            new Typeface(tb.FontFamily, tb.FontStyle, tb.FontWeight, tb.FontStretch), tb.FontSize, Brushes.Black, VisualTreeHelper.GetDpi(tb).PixelsPerDip);
        if (!Clipped(tb, ft) && !Overflows(tb, ft)) return false;   // Overflows sets the width to wrap at: last
        for (DependencyObject d = tb; d != null; d = VisualTreeHelper.GetParent(d))
        {
            if (Look.GetTrimTip(d)) return false;
            if (d is Control) break;
        }
        return true;
    }

    /// <summary>
    /// Like <see cref="Look.Trimmed"/>, with one pixel to spare: layout rounding (UseLayoutRounding) gives a text a width up to a device
    /// pixel under what it measured, and the same text measured again at that width would wrap to one more line that the screen
    /// doesn't show.
    /// </summary>
    static bool Overflows(TextBlock tb, FormattedText ft)
    {
        if (tb.TextWrapping == TextWrapping.NoWrap) return ft.WidthIncludingTrailingWhitespace > tb.ActualWidth + 1;
        ft.MaxTextWidth = tb.ActualWidth + 1;
        if (!double.IsNaN(tb.LineHeight)) ft.LineHeight = tb.LineHeight;
        return ft.Height > tb.ActualHeight + 1;
    }

    /// <summary>
    /// The text fits its own box but the box doesn't fit where it was put: WPF lays a text out at its whole width and clips it
    /// (LayoutInformation.GetLayoutClip), on the text or on a panel around it. Up to the window, a popup or a scroll area
    /// (a text scrolled out of view isn't cut).
    /// </summary>
    static bool Clipped(TextBlock tb, FormattedText ft)
    {
        var w = Math.Min(tb.ActualWidth, ft.WidthIncludingTrailingWhitespace);
        var x = tb.TextAlignment switch { TextAlignment.Center => (tb.ActualWidth - w) / 2, TextAlignment.Right => tb.ActualWidth - w, _ => 0 };
        var text = new Rect(x, 0, w, tb.ActualHeight);
        for (var d = (DependencyObject)tb; d is FrameworkElement fe and not (Window or ScrollContentPresenter or ScrollViewer); d = VisualTreeHelper.GetParent(d))
        {
            var clip = LayoutInformation.GetLayoutClip(fe)?.Bounds;
            if (fe.ClipToBounds) clip = clip is Rect c ? Rect.Intersect(c, new Rect(fe.RenderSize)) : new Rect(fe.RenderSize);
            if (clip is not Rect r) continue;
            var inFe = tb.TransformToAncestor(fe).TransformBounds(text);
            var seen = Rect.Intersect(inFe, r);
            // All of it out of sight is hidden (a fold closing, a column at 0), not cut
            if (seen.IsEmpty) return false;
            if (seen.Width < inFe.Width - 1 || seen.Height < inFe.Height - 1) return true;
            if (VisualTreeHelper.GetParent(fe) is null) break;
        }
        return false;
    }

    /// <summary>The window and the nearest two names around the text (x:Name), nearest last: "MainWindow/PageSettings/SetNav".</summary>
    static string Where(FrameworkElement fe, string where)
    {
        var names = new List<string>();
        if (!string.IsNullOrEmpty(fe.Name)) names.Add(fe.Name);
        for (var d = VisualTreeHelper.GetParent(fe); d != null && names.Count < 2; d = VisualTreeHelper.GetParent(d))
            if (d is FrameworkElement { Name.Length: > 0 } p) names.Add(p.Name);
        names.Add(where);
        names.Reverse();
        return string.Join("/", names);
    }

    static void Write(string kind, string where, string text, string more = "")
    {
        text = (text ?? "").Replace("\r", " ").Replace("\n", " ").Replace("\t", " ");
        lock (Lock)
        {
            if (!Seen.Add(kind + "|" + where + "|" + text)) return;
            try { File.AppendAllText(_file, kind + "\t" + where + "\t" + text + "\t" + more + Environment.NewLine); }
            catch { }
        }
    }

    sealed class BindingListener : System.Diagnostics.TraceListener
    {
        public override void Write(string message) { }
        public override void WriteLine(string message) => UiSmoke.Write("binding", "", message);
    }
}
#endif
