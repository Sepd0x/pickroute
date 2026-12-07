using System.Windows;
using System.Windows.Threading;
using SRT.Core;

namespace SRT;

// What's new, once after each update (Core/WhatsNew.cs): it waits for the window to be on screen with nothing open on top and CS2
// closed, then shows the version's lines. Settings > About opens it again.
public partial class MainWindow
{
    DispatcherTimer _whatsNewWait;

    /// <summary>At the start, with the settings read: a new install marks its version seen; an update that has lines waits to show them.</summary>
    void WhatsNewAtStart(bool newInstall)
    {
        if (_demo || Rec.On) return;
        var version = Updater.Clean(AppInfo.Version.Split('+')[0]);
        if (WhatsNew.SeenAtNewInstall(newInstall, _s.WhatsNewSeen))
        {
            _s.WhatsNewSeen = version;
            try { SaveSettings(); } catch (Exception ex) { Log.Warn("Couldn't save the version What's new counts from: " + ex.Message); }
            return;
        }
        if (!WhatsNew.Due(_s.WhatsNewSeen, version, newInstall)) return;
        Loaded += (_, _) =>
        {
            _whatsNewWait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _whatsNewWait.Tick += (_, _) =>
            {
                if (!WhatsNew.MayShow(IsVisible && WindowState != WindowState.Minimized, WhatsNewBusy(), Steam.Cs2Running)) return;
                _whatsNewWait.Stop();
                _s.WhatsNewSeen = version;   // seen when it opens, as the first start's pages
                try { SaveSettings(); } catch (Exception ex) { Log.Warn("Couldn't save that What's new was seen: " + ex.Message); }
                Telemetry.Count("tour_whatsnew_shown");
                ShowWhatsNew(auto: true);
            };
            _whatsNewWait.Start();
        };
    }

    /// <summary>
    /// Something else is open on top: a layer of the window (a question, Phone setup, Ideas, Feedback, the first start's pages, the
    /// tour), a page's settings, a window of its own (Steam sign-in, Edit pinned pages, the crash report) or a running command.
    /// </summary>
    bool WhatsNewBusy() =>
        LayerOpen() || PagePanel.Visibility == Visibility.Visible || OwnedWindows.Count > 0 || _command != null;

    /// <summary>
    /// The screen with the version's new pages and every page's switch, set to what is on now. Save turns on and off only the
    /// switches that moved (as Settings > Modules would, one by one, each in the Log); Not now changes nothing.
    /// </summary>
    void ShowWhatsNew(bool auto)
    {
        var version = _demo ? "1.2.0" : AppInfo.Version;
        if (WhatsNew.For(version).Length == 0) { Toast(Loc.T("This version has no list of what's new."), false); return; }
        var w = new WhatsNewWindow(version, _s.Parts, _protOn, PageSettings.Resources) { Owner = this };
        w.ShowDialog();
        var changes = WhatsNewChanges(_s.Parts, w.Saved);
        Log.Info(changes.Count == 0
            ? $"What's new: closed with no page changed{(auto ? "" : " (opened from Settings)")}."
            : $"What's new: {string.Join(", ", changes.Select(c => c.Part + (c.On ? " on" : " off")))}{(auto ? "" : " (opened from Settings)")}.");
        if (changes.Count == 0) return;
        if (!_demo) Telemetry.Count("tour_whatsnew_open");
        foreach (var (part, on) in changes) SetPart(part, on, "What's new");
        Toast(Loc.T("Saved. Change this anytime in Settings > Modules."), true);
    }

    /// <summary>What Save turns on and off: nothing after Not now (<paramref name="saved"/> null) or when no switch moved.</summary>
    public static List<(AppPart Part, bool On)> WhatsNewChanges(Parts now, Parts? saved) => saved is Parts p ? WhatsNew.Changes(now, p) : [];

    /// <summary>The counter for the install's mix: tour_setup_network, _player, _everything, or _own for ticks changed by hand.</summary>
    public static string SetupCount(Parts parts) => Setup.ProfileOf(parts) switch
    {
        SetupProfile.Network => "tour_setup_network",
        SetupProfile.Player => "tour_setup_player",
        SetupProfile.Everything => "tour_setup_everything",
        _ => "tour_setup_own",
    };

    void AboutWhatsNew_Click(object sender, RoutedEventArgs e) => ShowWhatsNew(auto: false);
}
