using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SRT.Core;

namespace SRT;

// The first-run tour: 5 short stops on the real controls, Skip at any time, once by itself,
// again from Settings > General. Texts in Texts.Tour.
public partial class MainWindow
{
    int _tourAt = -1;
    DispatcherTimer _tourWait;

    /// <summary>
    /// The tour opens by itself once: never seen, no phone ever checked on this PC (someone who already uses the phone knows the app),
    /// not in the demo. Seen is saved when it opens, so closing the app half way doesn't bring it back.
    /// </summary>
    public static bool TourDue(bool seen, bool phoneSeen, bool demo) => !seen && !phoneSeen && !demo;

    /// <summary>
    /// The tour waits for the window to be on screen and nothing else open on top (the first start's Steam and CS2 question, Phone
    /// setup, a running command), up to 2 minutes; then it waits for the next start.
    /// </summary>
    void StartTourWhenFree()
    {
        // Read again: the first sync may have seen a phone since the start page was picked
        _doorsDue = DoorsDue(_s.TourSeen, _s.PhoneSeen, _demo, Rec.On);
        if (!_doorsDue) return;
        var since = DateTime.UtcNow;
        _tourWait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _tourWait.Tick += (_, _) =>
        {
            if (DateTime.UtcNow - since > TimeSpan.FromMinutes(2)) { _tourWait.Stop(); _doorsDue = false; return; }
            // any layer of the window (a feedback form being written too), a page's settings or a window of its own: it waits
            if (!IsVisible || WindowState == WindowState.Minimized || LayerOpen() || PagePanel.Visibility == Visibility.Visible || OwnedWindows.Count > 0
                || _command != null || PhoneKnown) return;
            _tourWait.Stop();
            OpenFirstStart();   // How Pickroute works once (MainWindow.Safe.cs), then the two doors; the tour is behind Show me around (MainWindow.Start.cs)
        };
        _tourWait.Start();
    }

    void OpenTour(bool auto)
    {
        if (!_demo)
        {
            _s.TourSeen = true;
            try { SaveSettings(); } catch (Exception ex) { Log.Warn("Couldn't save that the tour was seen: " + ex.Message); }
            Telemetry.Count(auto ? "tour_shown" : "tour_again");
        }
        _tourFrom = _page;
        TourPane.Visibility = Visibility.Visible;
        _tourStops = TourStops(_s.Parts);
        ShowTourStop(_tourStops[0]);
        TourNextBtn.Focus();
    }

    /// <summary>
    /// What the box shows at a stop, in the app's language: its texts, whether the hint (last stop) and Back (not on the first)
    /// show, and the two buttons' texts (the last stop's are Later and Open Phone setup). The measure test draws the box from this.
    /// </summary>
    public sealed record TourView(string Title, string Count, string Text, bool Hint, bool Back, string Skip, string Next);

    public static TourView TourViewAt(int i) => TourViewAt(i, Enumerable.Range(0, Texts.Tour.Length).ToArray());

    /// <summary>
    /// The box at stop <paramref name="i"/> when only <paramref name="stops"/> are shown (TourStops): the count is the place among
    /// them, Back shows after the first, and the last one shown ends the tour. It ends with Open Phone setup only when that last one
    /// is the Phone setup stop; with the phone's pages off it ends with Done.
    /// </summary>
    public static TourView TourViewAt(int i, int[] stops)
    {
        var stop = Texts.Tour[i];
        var at = Array.IndexOf(stops, i);
        var last = at == stops.Length - 1;
        var setup = last && i == Texts.Tour.Length - 1;
        return new(Loc.T(stop.Title), Texts.TourCount(at + 1, stops.Length), Loc.T(stop.Text), last, at > 0,
            Loc.T(last ? Texts.TourLater : Texts.TourSkip), Loc.T(setup ? Texts.TourOpenSetup : last ? Texts.TourDone : Texts.TourNext));
    }

    /// <summary>The page a stop is on: a sidebar stop its own page, the others (Status, Change IP, Phone setup) Connection.</summary>
    public static string TourPage(Texts.TourStop stop) => PageRegistry.All.FirstOrDefault(p => p.AutomationId == stop.Target)?.Id ?? "Connection";

    /// <summary>
    /// The stops shown, in order: a page turned off (at the install or in Settings > Modules) has no stop, so the tour never talks
    /// about a page that isn't there nor opens Connection while it is off. Regions is always on, so there is always one.
    /// </summary>
    public static int[] TourStops(Parts parts) => Enumerable.Range(0, Texts.Tour.Length).Where(i => NavShown(parts, TourPage(Texts.Tour[i]))).ToArray();

    int[] _tourStops = [];

    void ShowTourStop(int i)
    {
        _tourAt = i;
        var stop = Texts.Tour[i];
        var view = TourViewAt(i, _tourStops);
        // Each stop opens its page behind the box: Regions, Accounts and Automations show what the text talks about (before,
        // only their sidebar button lit up and the page behind stayed where it was); Status, Change IP and Phone setup are on Connection
        var page = TourPage(stop);
        if (_page != page) ShowPage(page);
        TourTitle.Text = view.Title;
        TourText.Text = view.Text;
        TourHint.Visibility = view.Hint ? Visibility.Visible : Visibility.Collapsed;
        TourCount.Text = view.Count;
        // Back pressed on the second stop hides itself: the keyboard goes to Next instead of nowhere
        var backHadFocus = TourBackBtn.IsKeyboardFocused;
        TourBackBtn.Visibility = view.Back ? Visibility.Visible : Visibility.Collapsed;
        if (backHadFocus && !view.Back) TourNextBtn.Focus();
        TourSkipBtn.Content = view.Skip;
        TourNextBtn.Content = view.Next;
        // After the layout (the page may have just switched), so the hole lands on the control
        Dispatcher.BeginInvoke(PlaceTour, DispatcherPriority.Loaded);
    }

    /// <summary>
    /// The control a stop points at, as it is on screen now: a page inside a closed group of the sidebar points at its group's
    /// title or tile (not at Status, far from the sidebar); a hidden Change IP falls back to Status.
    /// </summary>
    FrameworkElement TourTarget(int i)
    {
        var t = FindName(Texts.Tour[i].Target) as FrameworkElement;
        if (t is { IsVisible: true }) return t;
        if (t is RadioButton r && _navId.TryGetValue(r, out var id) && PageRegistry.Find(id) is { } p
            && _navGroups.TryGetValue(p.Group, out var g) && g.Head.IsVisible) return g.Head;
        return Hero;
    }

    void PlaceTour()
    {
        if (_tourAt < 0 || TourPane.Visibility != Visibility.Visible) return;
        var target = TourTarget(_tourAt);
        var all = new Rect(0, 0, TourPane.ActualWidth, TourPane.ActualHeight);
        Rect hole;
        try { hole = target.TransformToVisual(TourPane).TransformBounds(new Rect(0, 0, target.ActualWidth, target.ActualHeight)); }
        catch (InvalidOperationException) { hole = Rect.Empty; }
        if (!hole.IsEmpty) hole.Inflate(6, 6);
        var shade = new GeometryGroup { FillRule = FillRule.EvenOdd };
        shade.Children.Add(new RectangleGeometry(all));
        if (!hole.IsEmpty) shade.Children.Add(new RectangleGeometry(hole));
        TourShade.Data = shade;
        TourRing.Visibility = hole.IsEmpty ? Visibility.Collapsed : Visibility.Visible;
        if (!hole.IsEmpty) { TourRing.Margin = new Thickness(hole.X, hole.Y, 0, 0); TourRing.Width = hole.Width; TourRing.Height = hole.Height; }
        TourBox.Measure(new Size(TourBox.Width, double.PositiveInfinity));
        var (x, y) = TourBoxAt(hole, TourBox.DesiredSize, all.Size);
        Canvas.SetLeft(TourBox, x);
        Canvas.SetTop(TourBox, y);
    }

    /// <summary>
    /// Where the box goes: to the right of the control when it fits, else under it, else above it, else to its left; always inside
    /// the window with 12 px to spare.
    /// </summary>
    public static (double X, double Y) TourBoxAt(Rect hole, Size box, Size window)
    {
        const double gap = 14, edge = 12;
        if (hole.IsEmpty) return ((window.Width - box.Width) / 2, (window.Height - box.Height) / 2);
        double cx(double x) => Math.Clamp(x, edge, Math.Max(edge, window.Width - box.Width - edge));
        double cy(double y) => Math.Clamp(y, edge, Math.Max(edge, window.Height - box.Height - edge));
        if (hole.Right + gap + box.Width + edge <= window.Width) return (hole.Right + gap, cy(hole.Top));
        if (hole.Bottom + gap + box.Height + edge <= window.Height) return (cx(hole.Left), hole.Bottom + gap);
        if (hole.Top - gap - box.Height >= edge) return (cx(hole.Left), hole.Top - gap - box.Height);
        return (cx(hole.Left - gap - box.Width), cy(hole.Top));
    }

    /// <summary>The stop shown <paramref name="by"/> places from this one (-1: none).</summary>
    int TourStep(int by)
    {
        var at = Array.IndexOf(_tourStops, _tourAt) + by;
        return at >= 0 && at < _tourStops.Length ? _tourStops[at] : -1;
    }

    void TourNext_Click(object sender, RoutedEventArgs e)
    {
        if (TourStep(1) is var next and >= 0) { ShowTourStop(next); return; }
        // The last stop shown: Phone setup opens it; with the phone's pages off the tour ends with Done
        if (_tourAt != Texts.Tour.Length - 1) { CloseTour(TourEnd.Later); return; }
        CloseTour(TourEnd.Setup);
        _ = RunPhoneSetup();
    }

    void TourBack_Click(object sender, RoutedEventArgs e) { if (TourStep(-1) is var back and >= 0) ShowTourStop(back); }

    void TourSkip_Click(object sender, RoutedEventArgs e) => CloseTour(TourStep(1) < 0 ? TourEnd.Later : TourEnd.Skip);

    public enum TourEnd { Skip, Later, Setup }

    /// <summary>
    /// The usage count when the tour closes: skipped at stop n (tour_skip_1..5), read to the end (tour_done), and Open Phone setup
    /// pressed at the end (tour_setup too).
    /// </summary>
    public static string[] TourCounts(TourEnd end, int stop) => end switch
    {
        TourEnd.Skip => new[] { $"tour_skip_{stop + 1}" },
        TourEnd.Later => new[] { "tour_done" },
        _ => new[] { "tour_done", "tour_setup" },
    };

    void CloseTour(TourEnd end)
    {
        if (_tourAt < 0) return;
        if (!_demo) foreach (var n in TourCounts(end, _tourAt)) Telemetry.Count(n);
        Log.Info(end == TourEnd.Skip ? $"Tour skipped at {Array.IndexOf(_tourStops, _tourAt) + 1} of {_tourStops.Length} ({Texts.Tour[_tourAt].Title})." : "Tour done.");
        _tourAt = -1;
        TourPane.Visibility = Visibility.Collapsed;
        // Back where the tour started (Regions after the doors, Settings after Show the tour again); Open Phone setup stays on
        // Connection, where the phone is. The keyboard goes to that page's button in the sidebar, not back to the window's start
        var back = TourEndPage(end, _tourFrom, NavShown(_s.Parts, _tourFrom ?? ""));
        if (_page != back) ShowPage(back);
        else if (back == "Regions") ShowRegionsPitch();   // it waited for the tour
        if (end != TourEnd.Setup && _navs.TryGetValue(back, out var navs) && navs.FirstOrDefault(b => b.IsVisible) is { } nav) nav.Focus();
    }

    string _tourFrom;

    /// <summary>
    /// The page on screen when the tour closes: Connection after Open Phone setup (the panel opens over it), else the page it
    /// started on, or Regions (always on) when that page was turned off since or is unknown.
    /// </summary>
    public static string TourEndPage(TourEnd end, string from, bool fromShown) =>
        end == TourEnd.Setup ? "Connection" : !string.IsNullOrEmpty(from) && fromShown ? from : "Regions";

    void TourAgain_Click(object sender, RoutedEventArgs e) => OpenTour(auto: false);

    // ------------------------------------------------------------ Regions: what the phone adds, said once

    /// <summary>
    /// Regions says once what the phone adds: only to someone who never had a phone checked and isn't in No phone mode (they chose
    /// to play at home). Seen is saved the first time it shows; it stays until Hide or the app closes.
    /// </summary>
    public static bool RegionsPitchDue(bool seen, bool phoneKnown, bool noPhone, bool demo) => !seen && !phoneKnown && !noPhone && !demo;

    void ShowRegionsPitch()
    {
        if (_regionGame != null && _regionGame != _cs2Regions) return;
        // Not behind the first start's doors, nor before they open (they show it when they close). _doorsDue is set with
        // the start page, before the window shows; the wait's timer only starts after the first sync
        if (PitchWaitsForDoors(StartPane.Visibility == Visibility.Visible, _doorsDue)) return;
        // Nor behind the tour, which opens Regions at its first stop: it shows when the tour brings you back to Regions
        if (TourPane.Visibility == Visibility.Visible) return;
        var due = RegionsPitchDue(_s.RegionsPitchSeen, PhoneKnown, _s.NoPhone, _demo);
        DemoRegionsPitch(ref due);
        if (RegionsPitch.Visibility == Visibility.Visible || !due) return;
        RegionsPitch.Visibility = Visibility.Visible;
        if (_demo) return;
        _s.RegionsPitchSeen = true;
        try { SaveSettings(); } catch (Exception ex) { Log.Warn("Couldn't save that the Regions note was seen: " + ex.Message); }
        Telemetry.Count("pitch_shown");
    }

    /// <summary>Demo only: the Regions note shows in the demo too (to capture it).</summary>
    partial void DemoRegionsPitch(ref bool due);

    async void RegionsPitchSetup_Click(object sender, RoutedEventArgs e)
    {
        RegionsPitch.Visibility = Visibility.Collapsed;
        NavNet.IsChecked = true;
        await RunPhoneSetup();
    }

    void RegionsPitchHide_Click(object sender, RoutedEventArgs e) => RegionsPitch.Visibility = Visibility.Collapsed;

    /// <summary>Esc skips the tour, the arrows move through it; the window moving or resizing moves the hole with it.</summary>
    bool TourKey(Key key)
    {
        if (_tourAt < 0) return false;
        if (key == Key.Escape) TourSkip_Click(this, null);
        else if (key == Key.Right && TourStep(1) is var next and >= 0) ShowTourStop(next);
        else if (key == Key.Left) TourBack_Click(this, null);
        else return false;
        return true;
    }
}
