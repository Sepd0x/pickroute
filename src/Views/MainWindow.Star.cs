using System.Windows;
using System.Windows.Controls;
using SRT.Core;

namespace SRT;

// 1.2.0. The first steps of the funnel (Telemetry.First, only with the stats on) and the star request (Core/StarAsk.cs): one line in
// the notice center, once in the life of the install, from the 3rd day of use, right after something worked and never with CS2 open.
public partial class MainWindow
{
    StarAskState _star;

    /// <summary>star.json, read the first time it's needed; null in the demo or a read-only copy (it could never be kept).</summary>
    StarAskState Star => _demo || Paths.ReadOnly ? null : _star ??= Store.Load(Paths.File(StarAsk.FileName), () => new StarAskState()) ?? new StarAskState();

    void SaveStar()
    {
        if (_star == null || Paths.ReadOnly) return;
        try { Store.Save(Paths.File(StarAsk.FileName), _star); }
        catch (Exception ex) { Log.WarnOnce("star-save", "Couldn't save star.json (" + ex.Message + ")."); }
    }

    /// <summary>Every tick: today is a day of use (only the first 3 days are kept, nothing once it was asked).</summary>
    void WatchStar()
    {
        if (Star is StarAskState st && StarAsk.NoteDay(st, DateTime.Now)) SaveStar();
    }

    /// <summary>
    /// The buttons of a notice that asks, under its text in the notice center (ShowNoticeList), or null for a kind this version
    /// doesn't know. The star request: Star on GitHub opens the project's page, Dismiss only takes the line away; both for good.
    /// Their handlers have no name the usage stats count.
    /// </summary>
    FrameworkElement NoticeAskButtons(Notice n)
    {
        if (n.Ask != NoticeAsk.Star) return null;
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 2) };
        var star = new Button { Content = Loc.T(StarAsk.StarButton), Style = (Style)FindResource("RowPrimary"), ToolTip = StarAsk.Url };
        star.Click += (_, _) =>
        {
            if (OpenUrl(StarAsk.Url) is string why) { Toast(why, Tone.Warn); return; }
            Notices.Remove(n.Id);
        };
        var later = new Button { Content = Loc.T(StarAsk.Dismiss), Style = (Style)FindResource("RowBtn"), Margin = new Thickness(8, 0, 0, 0) };
        later.Click += (_, _) => Notices.Remove(n.Id);
        bar.Children.Add(star);
        bar.Children.Add(later);
        return bar;
    }

    /// <summary>
    /// Something worked: a new IP, an account switch, a region turned off, protection turned on. <paramref name="first"/> is its first
    /// step for the stats (Telemetry.FirstSteps), counted once with the stats on. Then the star request, when it is due.
    /// </summary>
    void WentWell(string first = null)
    {
        if (_demo) return;
        if (first != null) Telemetry.First(first);
        if (Star is not StarAskState st) return;
        if (StarAsk.NoteDay(st, DateTime.Now)) SaveStar();
        try { if (StarAsk.Ask(Notices, st, Steam.Cs2Running) != null) { SaveStar(); Log.Info("Asked once, in the notices, for a star on GitHub."); } }
        catch (Exception ex) { Log.WarnOnce("star-ask", "The star request wasn't added (" + ex.Message + ")."); }
    }
}
