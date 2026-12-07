using System.Windows;

namespace SRT;

// The top bar's search field in a narrow window. It is 250 px wide, after "Pickroute / Page" and before the bell; at the 1020 px
// minimum, and on a laptop at 125 to 200 % scale, that left no room and the field ran under the state chip with the bell hidden
// under it. Now it gives up width first (the bell keeps its place), and drops the Ctrl+K box under 170 px so the words keep room.
// It also gives way to the activity pill after the bell: at 1240 px the pill got 74 px and read "Cha… Cancel" through a whole
// Change IP, and at 1366x768 and 125 % it got nothing at all.
public partial class MainWindow
{
    /// <summary>The field's widest, as drawn (docs/DESIGN.md), and its narrowest: the magnifier alone.</summary>
    public const double SearchMax = 250, SearchMin = 28, SearchKeyFrom = 170;

    void TopBar_SizeChanged(object sender, SizeChangedEventArgs e) => FitSearch();

    bool _bellWatched;

    void FitSearch()
    {
        if (TopBarLeft == null || SearchOpen == null || TopBarLeft.ActualWidth <= 0) return;
        // the bell's box widens when its badge comes (a toast's notice): the row fits again then too
        if (!_bellWatched && NoticeBell.Parent is FrameworkElement box) { _bellWatched = true; box.SizeChanged += TopBar_SizeChanged; }
        FitTopBar(TopBarLeft, CrumbApp, CrumbSep, PageTitle, NoticeBell, SearchOpen, SearchKey, ActivityPill, _command != null, !_listNow, _command,
            _changingIp || _command == Loc.T("Change IP") ? ChipGrows(SideState, SideIp) : 0);
    }

    /// <summary>
    /// How much wider the state chip's words get during a Change IP than they are now: its widest step title ("Reconnecting phone…
    /// attempt 3/3") against what it says now, its IP included (the IP is not shown while the IP changes). 0 when it is already that wide.
    /// </summary>
    public static double ChipGrows(System.Windows.Controls.TextBlock state, FrameworkElement ip = null)
    {
        if (state == null) return 0;
        double W(string s) => new System.Windows.Media.FormattedText(s, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new System.Windows.Media.Typeface(state.FontFamily, state.FontStyle, state.FontWeight, state.FontStretch), state.FontSize, System.Windows.Media.Brushes.White,
            System.Windows.Media.VisualTreeHelper.GetDpi(state).PixelsPerDip).WidthIncludingTrailingWhitespace;
        var widest = new[] { IpPhase.Changing, IpPhase.Reconnecting, IpPhase.Checking }.Max(p => W(PhaseTitle(p, "3", "3")));
        var ipNow = ip is { Visibility: Visibility.Visible } ? ip.ActualWidth : 0;
        return Math.Max(0, Math.Ceiling(widest - W(state.Text ?? "") - ipNow));
    }

    /// <summary>
    /// Fits the top bar's row: the search field's width (and its Ctrl+K box), and the width the activity pill asks for. The row
    /// must have been laid out once. <paramref name="running"/>: a command is running (the field then only narrows).
    /// <paramref name="crumbsWanted"/>: "Pickroute /" belongs before the page's name (the sidebar's tiles; the list has the name).
    /// </summary>
    public static void FitTopBar(FrameworkElement row, FrameworkElement crumbApp, FrameworkElement crumbSep, FrameworkElement pageTitle,
        FrameworkElement bellButton, FrameworkElement search, UIElement SearchKey, FrameworkElement pill, bool running, bool crumbsWanted = true, string command = null, double chipGrows = 0)
    {
        // what sits beside the field in the same row: the crumbs (the separator's 8 px each side), the field's 24 px gap, the bell
        // and its 8 px gap, and the activity pill after it while it shows: the field gives up width so the pill reads whole
        // While a command runs what stepped aside stays aside: the state chip changes width at each step of a Change IP, and
        // "Pickroute /" or the field coming back and going again moved the bell and the pill 23 to 75 px sideways each time
        var crumbsWereOff = crumbApp.Visibility != Visibility.Visible;
        var searchWasOff = search.Visibility != Visibility.Visible;
        crumbApp.Visibility = crumbSep.Visibility = crumbsWanted ? Visibility.Visible : Visibility.Collapsed;
        var app = 0.0;
        if (crumbsWanted)
        {
            crumbApp.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            crumbSep.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            app = crumbApp.DesiredSize.Width + crumbSep.DesiredSize.Width;
        }
        var crumbs = app + pageTitle.ActualWidth;
        pill.MinWidth = 0;
        var need = pill.Visibility == Visibility.Visible ? PillNeed(pill) : 0;
        var bell = bellButton.Parent is FrameworkElement box ? box.ActualWidth + box.Margin.Left + box.Margin.Right : bellButton.ActualWidth + 8;
        // At the 1020 px minimum, on the longest step of an IP change, not even that was enough: "Pickroute /" steps aside too
        // while the pill shows (the page's name stays)
        // What steps aside is decided against the row as it will be when the chip is at its widest (chipGrows: a Change IP's
        // "Reconnecting phone… attempt 3/3"), so it happens once as the pill comes and not in the middle of the change
        var room = row.ActualWidth - Math.Max(0, chipGrows);
        if (app > 0 && need > 0 && (room - crumbs - bell - need < 0 || running && crumbsWereOff))
        {
            crumbApp.Visibility = crumbSep.Visibility = Visibility.Collapsed;
            crumbs -= app;
        }
        var width = SearchWidth(need > 0 ? room : row.ActualWidth, crumbs, bell, need);
        // while a command runs the field only narrows: the state chip changes width at each step, and the field following it
        // back and forth moved the whole row four times in one Change IP
        if (need > 0 && running && search.ActualWidth > 0) width = Math.Min(width, search.Width);
        if (double.IsNaN(search.Width) || Math.Abs(search.Width - width) >= 0.5) search.Width = width;
        // Not even the magnifier fits beside the pill (1366x768 at 125 % with a long page name, or the sidebar's list): the field
        // steps aside while the pill shows; Ctrl+K still opens the search
        var hide = need > 0 && (room - crumbs - bell - need - 24 < SearchMin || running && searchWasOff);
        search.Visibility = hide ? Visibility.Collapsed : Visibility.Visible;
        // and the pill asks for that width itself: the row measures it a few px narrower than it lays it out, which trimmed it by
        // 5 px ("Change I…") with the room there; never more than the row has
        // never under the command's name whole and " · …": with too little room only the step is shortened ("Turn on protection · conn…",
        // not "Turn on pro…")
        if (need > 0) pill.MinWidth = Math.Max(0, Math.Max(PillFloor(pill, command, need), Math.Min(need, row.ActualWidth - crumbs - bell - (hide ? 0 : 24 + width))) - pill.Margin.Left - pill.Margin.Right);
        SearchKey.Visibility = width < SearchKeyFrom ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>
    /// The search field's width in a top bar row of <paramref name="row"/> px: 250 when it fits, else the magnifier's 28, never in
    /// between: a field cut to "Sea…" read as broken (FitTopBar hides it when not even the magnifier fits beside the pill).
    /// <paramref name="pill"/> is what the activity pill needs to read whole (0 when it is not there).
    /// </summary>
    public static double SearchWidth(double row, double crumbs, double bell, double pill = 0) => Math.Floor(row - crumbs - 24 - bell - pill) >= SearchMax ? SearchMax : SearchMin;

    /// <summary>The width the activity pill needs to show its words whole (its margin and its 440 px most included).</summary>
    public static double PillNeed(FrameworkElement pill)
    {
        // measured again from its words: a pill measured a moment ago (Cancel in, new words) would give its old size back
        Invalidate(pill);
        pill.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        // one px more: rounded to whole pixels its words got 58 px of the 58.13 they need, and that is already "Change…"
        return Math.Ceiling(pill.DesiredSize.Width) + 1;
    }

    /// <summary>
    /// The least the pill takes while its words are "<paramref name="command"/> · step": the name whole and " · …" (its icon, Cancel
    /// and padding as <paramref name="need"/> has them). 0 when the words are the name alone or something else.
    /// </summary>
    public static double PillFloor(FrameworkElement pill, string command, double need)
    {
        if (string.IsNullOrEmpty(command) || Words(pill) is not { } t || t.Text is not { } text || !text.StartsWith(command + " · ", StringComparison.Ordinal)) return 0;
        double W(string s) => new System.Windows.Media.FormattedText(s, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new System.Windows.Media.Typeface(t.FontFamily, t.FontStyle, t.FontWeight, t.FontStretch), t.FontSize, System.Windows.Media.Brushes.White,
            System.Windows.Media.VisualTreeHelper.GetDpi(t).PixelsPerDip).WidthIncludingTrailingWhitespace;
        return Math.Ceiling(need - W(text) + W(command + " · …")) + 1;
    }

    /// <summary>The pill's words: its TextBlock that trims (the icon and Cancel don't).</summary>
    static System.Windows.Controls.TextBlock Words(DependencyObject d)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = System.Windows.Media.VisualTreeHelper.GetChild(d, i);
            if (c is System.Windows.Controls.TextBlock { TextTrimming: not TextTrimming.None } t) return t;
            if (Words(c) is { } found) return found;
        }
        return null;
    }

    static void Invalidate(DependencyObject d)
    {
        if (d is UIElement e) e.InvalidateMeasure();
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(d); i++) Invalidate(System.Windows.Media.VisualTreeHelper.GetChild(d, i));
    }
}
