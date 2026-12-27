using System.Windows;
using SRT.Core;

namespace SRT;

// What the stats need from the window (README > Telemetry): the mode, how the phone is connected, list sizes, the screen open,
// and for the live signal whether CS2 is open, protection is on and the window is in the tray. Nothing else.
public partial class MainWindow
{
    (string, string, Dictionary<string, int>) TelemetryNow()
    {
        var mode = _s == null ? null : _s.Mode == "all" ? "always" : _s.NoPhone ? "nophone" : _s.GameMode ? "cs2open" : "game";
        var link = TelemetryLink(_last?.Egress);
        var sizes = new Dictionary<string, int>
        {
            ["servers"] = _servers.Count,
            ["accounts"] = _accounts.Count,
            ["flags"] = _flags?.Count ?? 0,
            ["open_with"] = _openWith?.Count ?? 0,
            ["open_with_admin"] = _openWith?.Count(x => x.AsAdmin) ?? 0,
            ["regions_blocked"] = _s?.BlockedRegions?.Count ?? 0,
        };
        return (mode, link, sizes);
    }

    /// <summary>How the phone is connected, in the stats' words.</summary>
    static string TelemetryLink(Adapter eg) => eg == null ? "none" : eg.IsPhone ? "usb" : eg.IsWifi ? "hotspot" : "other";

    /// <summary>The screen's id in the stats, the same as the dashboard's ui-map.js.</summary>
    string TelemetryScreen() => TelemetryScreenOf(_page);

    /// <summary>The app's pages by their id in lower case ("connection"); a module's page isn't one of the dashboard's screens yet.</summary>
    public static string TelemetryScreenOf(string page) =>
        PageRegistry.Find(page) is { Translated: true } ? page.ToLowerInvariant() : null;

    (string, bool, bool, bool) TelemetryLive() =>
        (TelemetryScreen(), Steam.Cs2Running, _heroWanted.Item1 == "good", !IsVisible || WindowState == System.Windows.WindowState.Minimized);

    // The phone's connection going away while it was up (not during Change IP, which turns the data off on purpose). Counted for
    // the stats; on the USB cable, 3 drops within 10 minutes are most likely the cable or the port, and the app says so once.
    bool _egressUp, _egressUsb, _cableHinted;
    readonly List<DateTime> _drops = new();

    void TrackPhoneDrop(GuardReport rep)
    {
        // Each guard report: the stats keep the best link seen since their last report (the report 20 s after the start
        // came before the phone was seen and always said "none")
        Telemetry.SeenLink(TelemetryLink(rep.Egress));
        var up = rep.Egress != null;
        if (IsDrop(_egressUp, up, PhoneLink.Exit(rep) != null, _changingIp || _ipChangeQuiet) && !_s.NoPhone)
        {
            Telemetry.PhoneDrop();
            var now = DateTime.Now;
            _drops.RemoveAll(t => now - t > TimeSpan.FromMinutes(10));
            _drops.Add(now);
            if (_egressUsb && CableHint(_drops, now) && !_cableHinted)
            {
                _cableHinted = true;
                Telemetry.Count("cable_hint");
                Log.Warn("The phone's USB connection dropped 3 times in 10 minutes. That is usually the cable or the USB port.");
                Toast(Loc.T("The phone's USB connection keeps dropping (3 times in 10 minutes). Try another cable (one made for data, not only charging) or a USB port at the back of the PC."), Tone.Warn);
            }
        }
        if (up) _egressUsb = rep.Egress.IsPhone && !rep.Egress.IsWifi;
        _egressUp = up;
    }

    /// <summary>
    /// The phone's connection dropped: it was protected and its adapter is gone now. Not a drop: a connection that is still there but
    /// no longer trusted (the phone's Wi-Fi came on, same IP as home), nor an IP change (Airplane Mode on the iPhone, data off on Android).
    /// </summary>
    public static bool IsDrop(bool wasUp, bool upNow, bool exitNow, bool changingIp) => wasUp && !upNow && !exitNow && !changingIp;

    /// <summary>3 drops of the phone's connection within 10 minutes.</summary>
    public static bool CableHint(IEnumerable<DateTime> drops, DateTime now) => drops.Count(t => now - t <= TimeSpan.FromMinutes(10)) >= 3;

    /// <summary>Settings > Send usage stats: off sends and counts nothing (the ID is kept); on carries on with the same ID.</summary>
    void StatsSwitch_Click(object sender, RoutedEventArgs e)
    {
        if (_uiLock) return;
        _s.StatsOff = StatsBox.IsChecked != true;
        if (_demo) return;
        if (SwitchStats(_s.StatsOff, SaveSettings) is Exception ex)
        {
            Log.Warn("Couldn't save the usage stats choice (" + ex.Message + "). It holds while the app is open.");
            Toast(Loc.T("Couldn't save your usage stats choice. It holds while the app is open; check this switch after the next start."), Tone.Warn);
        }
        Log.Info(_s.StatsOff ? "Usage stats turned off. No usage stats are counted or sent." : "Usage stats turned on.");
        if (StatsPreview.Visibility == Visibility.Visible) ShowStatsPreview();   // what is shown follows the switch
        ShowContacts();   // What the app contacts says on or off with the switch
    }

    /// <summary>
    /// The switch itself: the stats go off (or on) first and only then is the choice saved, so a settings.json that can't be written
    /// (held by an antivirus, a full disk) never leaves them sending behind a switch that says off. Off is saved twice, like the API
    /// key: settings.json.prev says off too, and a settings.json damaged before the next save can't turn them back on by itself.
    /// Gives the save's error, or null. A settings.json that couldn't be read at start is never written over
    /// (Store.Save skips it), so that skip is an error here too: the switch's warning says the choice holds only while the app is open.
    /// </summary>
    public static Exception SwitchStats(bool off, Action save)
    {
        Telemetry.SetOff(off);
        try
        {
            var held = Store.HeldSaves;
            save();
            if (off) save();
            return Store.HeldSaves != held
                ? new System.IO.IOException("settings.json couldn't be read at the start, so it isn't written over until the app restarts")
                : null;
        }
        catch (Exception ex) { return ex; }
    }

    /// <summary>
    /// Settings > Privacy > See what is sent opens (or closes) the next sends as they would go out now, made by the
    /// same code that makes them (Telemetry.NextSends), and when the last report went. Off: it says nothing is sent and shows what
    /// would. Only shows: nothing is sent, saved or counted from here. Each opening reads them again.
    /// </summary>
    void StatsSee_Click(object sender, RoutedEventArgs e)
    {
        var open = StatsPreview.Visibility != Visibility.Visible;
        if (open) ShowStatsPreview();
        StatsPreview.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        ShowContacts();   // What the app contacts, under what is sent
        StatsSeeBtn.Content = Loc.T(open ? "Hide what is sent" : "See what is sent");
    }

    void ShowStatsPreview()
    {
        var p = _demo ? Telemetry.DemoSends(TelemetryNow) : Telemetry.NextSends();
        StatsPreviewHead.Text = StatsPreviewHeadText(p, DateTime.UtcNow);
        StatsPreviewText.Text = p == null ? "" : StatsPreviewBody(p);
        StatsPreviewText.ScrollToHome();
    }

    /// <summary>The line over the JSON: on or off, and when the last report went (local time).</summary>
    public static string StatsPreviewHeadText(Telemetry.Preview p, DateTime utcNow)
    {
        if (p == null) return Loc.T("Nothing to show: the usage stats question wasn't answered here.");
        var last = p.LastSent is DateTime t
            ? Loc.F("Last report sent: {0}.", Fmt.When(t.ToLocalTime()))
            : Loc.T("No report sent yet.");
        return (p.On
            ? Loc.T("Usage stats are on. This is the next report as it would go out now, with the 15-minute signal and the setup report.")
            : Loc.T("Usage stats are off: no usage stats are sent (or counted). This is what would go out if you turned them on.")) + " " + last;
    }

    /// <summary>The three bodies, each under its name and indented to read; the fields and values are the ones sent.</summary>
    public static string StatsPreviewBody(Telemetry.Preview p)
    {
        static string Pretty(string json)
        {
            try { return System.Text.Json.Nodes.JsonNode.Parse(json)!.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }); }
            catch { return json; }
        }
        return Loc.T("Report (20 s after the start, every 30 minutes when something is new, before the PC sleeps and at close)") + "\n" + Pretty(p.Report) + "\n\n"
            + Loc.T("15-minute signal (while the app is open)") + "\n" + Pretty(p.Live) + "\n\n"
            + Loc.T("Setup report (once a day, with no ID and no country)") + "\n" + Pretty(p.Env);
    }

    /// <summary>Settings > Delete my stats: the server deletes what it keeps under this install's ID, and the app takes a new one.</summary>
    async void DeleteStats_Click(object sender, RoutedEventArgs e)
    {
        if (_demo) { Toast(Loc.T("Demo: delete my stats."), true); return; }
        // The stats were never on here (Don't send at the first start): no ID was made, so there is nothing to delete and no new ID
        if (!Telemetry.HasId()) { Toast(Loc.T("Nothing to delete: there is no stats ID on this PC. One is only made when the stats are on."), Tone.Info); return; }
        if (!await Ask(Loc.T("Delete my stats"), Loc.T("Delete everything the stats server keeps under this install's ID? The app then starts over with a new ID. The stats stay as they are, on or off."), Loc.T("Delete"))) return;
        using var busy = Busy(sender, "Deleting…");   // the server can take seconds
        if (await Telemetry.Forget())
        {
            // The server deleted them, but the new ID isn't saved here yet: said, and nothing is sent until it is
            if (Telemetry.IdUnsaved)
            {
                Log.Warn("Usage stats deleted on the server, but the new stats ID couldn't be saved in telemetry.json. Nothing is sent until it is.");
                Toast(Loc.T("Your stats were deleted on the server, but the new stats ID couldn't be saved on this PC. Nothing is sent until it is; check that the settings folder can be written."), Tone.Warn);
            }
            else { Log.Ok("Usage stats deleted on the server. New stats ID made."); Toast(Loc.T("Your stats were deleted. The app has a new stats ID."), true); }
        }
        else Toast(Loc.T("Couldn't reach the stats server. Nothing was deleted; try again later."), Tone.Error);
    }

    /// <summary>The shades beside a side panel (page settings, Configs, Crosshairs, Achievements' history): a click on one closes the panel.</summary>
    internal FrameworkElement[] ClickShades() => [PagePanelShade, CfgDim, XhDim, AchDim];

    /// <summary>After Telemetry.Start: the screen open now, and the tray (no screen) when the window hides.</summary>
    void TelemetryHook()
    {
        Telemetry.LiveFrom(TelemetryLive);
        // beta.9 part 2: the start (with Windows or by hand), the settings changed from their factory value, the window for the
        // environment report (its width and the screen's scale, both in bands there), and the time until the window is ready
        Telemetry.Started(_startHidden);
        Telemetry.SettingsFrom(() => Telemetry.Changed(_s, new Settings()));
        Telemetry.RegionsFrom(() => Telemetry.RegionCodes(_cs2Regions?.Infos, _s?.BlockedRegions));
        Telemetry.ChecksFrom(() => _checks.Where(c => c.Ok == false).Select(c => Loc.En(c.Title)).ToList());
        Telemetry.AtExit(CountDownloadClosed);   // an update still downloading (MainWindow.UpdateClose.cs)
        Telemetry.AtExit(CountSetupClosed);   // beta.11: the app closed with Phone setup open (its step there is where they stopped)
        Telemetry.WindowFrom(() => (ActualWidth, System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX));
        // beta.13: the heat map counts only this window, and not the clicks on Phone setup or a question over the page (nor
        // on the first start's doors or the tour, which landed on the map of the page under them)
        Telemetry.HeatFrom(this, () => SetupPane.Visibility == Visibility.Visible || Dialog.Visibility == Visibility.Visible
            || SafePane.Visibility == Visibility.Visible || StartPane.Visibility == Visibility.Visible || TourPane.Visibility == Visibility.Visible
            || IdeasPane.Visibility == Visibility.Visible || FeedbackPane.Visibility == Visibility.Visible);
        // 1.2.0: a click on the shade beside a side panel closes it: it did something
        foreach (var shade in ClickShades()) Telemetry.SetActs(shade, true);
        Loaded += (_, _) => Telemetry.Ready();
        Activated += (_, _) => Telemetry.Activated();
        Telemetry.Screen(TelemetryScreen());
        IsVisibleChanged += (_, _) => Telemetry.Screen(IsVisible ? TelemetryScreen() : null);
    }
}
