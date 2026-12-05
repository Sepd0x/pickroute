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

    /// <summary>Something else is open on top: the first start's pages, the tour, a question, Phone setup or a running command.</summary>
    bool WhatsNewBusy() =>
        Dialog.Visibility == Visibility.Visible || SetupPane.Visibility == Visibility.Visible || StartPane.Visibility == Visibility.Visible
        || SafePane.Visibility == Visibility.Visible || TourPane.Visibility == Visibility.Visible || _command != null;

    void ShowWhatsNew(bool auto)
    {
        var version = _demo ? "1.2.0" : AppInfo.Version;
        var items = WhatsNew.For(version);
        if (items.Length == 0) { Toast(Loc.T("This version has no list of what's new."), false); return; }
        var w = new WhatsNewWindow(version, items) { Owner = this };
        w.ShowDialog();
        if (w.Picked is not string target) return;
        if (!_demo) Telemetry.Count("tour_whatsnew_open");
        Log.Info($"What's new: opened {target}{(auto ? "" : " (from Settings > About)")}.");
        GoToWhatsNew(target);
    }

    /// <summary>A line's place: a group of Settings ("Settings:Backup") or a page by its id. A page that is turned off asks first
    /// whether to turn it on, instead of turning it on by itself.</summary>
    async void GoToWhatsNew(string target)
    {
        if (target.StartsWith("Settings:", StringComparison.Ordinal)) { OpenSettingsAt(target["Settings:".Length..]); return; }
        if (WhatsNewAsks(_s.Parts, target) && PageRegistry.Find(target) is PageEntry page)
        {
            var name = PageText(page, page.Name);
            if (!await Ask(Loc.F("Turn on {0}?", name), Loc.T("This page is turned off. Turn it on now? Settings > Modules turns it off again."), Loc.T("Turn on"))) return;
        }
        ShowPage(target);
    }

    /// <summary>The page belongs to a part that is off: What's new asks before opening it (opening a page turns its part on).</summary>
    public static bool WhatsNewAsks(Parts parts, string page) => PartOfPage(page) is AppPart part && !parts.Has(part);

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
