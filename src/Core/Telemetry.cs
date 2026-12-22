using System.Diagnostics;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace SRT.Core;

/// <summary>
/// Usage stats (pseudonymous: a kept random install ID), asked at the first start since 1.0.0 (Send stats or Don't send since 1.1.0, Accept or Turn off before; nothing sent before the answer), with a switch to turn them off (Settings > Send usage stats,
/// or Don't send in the notice at the first start, before the app opens: App.StatsGate; README > Telemetry). Until the notice is answered
/// nothing is sent and no ID is made; off, nothing is counted or sent and the ID stays for when they are turned on again. 20 s after the start, every 30 minutes while the app is open
/// and something is new, when the PC goes to sleep, when Windows signs out or shuts down, and at close (Exit) it sends:
/// a random ID for the install (since beta.9 kept, before new every day; never made from the PC or the user),
/// the app and Windows versions, the mode, how the phone is connected, minutes open, how many times each button and hotkey
/// was used (by the name of its code, never its text), a few counters, list sizes in rough bands, and errors as type + place in the code.
/// Never: IPs, servers, accounts, Steam names or IDs, the carrier, anything you typed.
/// Off in the recording build and in the demo. The server (worker/stats) keeps no IP and has its logs off.
/// </summary>
public static class Telemetry
{
    const string DefaultUrl = "https://stats.cs2ipchanger.workers.dev/v1";   // the project's own Cloudflare account
#if PRIVADO
    const bool Dev = true;   // the development build is marked, so it stays out of the numbers
    static readonly string Url = Environment.GetEnvironmentVariable("SRT_TELEMETRY_URL") ?? DefaultUrl;   // dev only: a local Worker for tests
#else
    const bool Dev = false;
    const string Url = DefaultUrl;
#endif

    sealed class State
    {
        /// <summary>The install's random ID (InstallId). Install is true once it is a beta.9 one; Day is what beta.8 kept and is cleared.</summary>
        public string Id { get; set; }
        public bool Install { get; set; }
        public string Day { get; set; }
        /// <summary>Set by hand in SRT_Dados/telemetry.json on the developer's own PCs, so their reports count as dev and stay out of the numbers.</summary>
        public bool Mine { get; set; }
        public DateTime LastSent { get; set; }
        public double Minutes { get; set; }
        public Dictionary<string, int> Clicks { get; set; } = new();
        public Dictionary<string, int> Counts { get; set; } = new();
        public Dictionary<string, ErrorItem> Errors { get; set; } = new();
        /// <summary>beta.9. Clicks on the screens: "screen|kind|col,row" (kind c, d dead, r rage) to how many. Goes out without the ID's day link: the server adds them up.</summary>
        public Dictionary<string, int> Heat { get; set; } = new();
        /// <summary>beta.9. Minutes with each screen open and the window on screen (not in the tray).</summary>
        public Dictionary<string, double> Screens { get; set; } = new();
        /// <summary>beta.9. Moves between screens, "from>to".</summary>
        public Dictionary<string, int> Paths { get; set; } = new();
        /// <summary>beta.9. The day (UTC) the stats were first on here. Only its band goes out (AgeBand), never the date.</summary>
        public string FirstDay { get; set; }
        /// <summary>beta.9. The UTC days the app was open, only the last 7: just how many goes out (ActiveDays).</summary>
        public List<string> Active { get; set; } = new();
        /// <summary>beta.9. The UTC day the environment report went out (once a day, SendEnv).</summary>
        public string EnvDay { get; set; }
        /// <summary>beta.9. Mobile data through the phone on DataDay (UTC); only its band goes out.</summary>
        public string DataDay { get; set; }
        public long DataBytes { get; set; }
        /// <summary>beta.9. The version that last ran here: after an update, the one it came from is counted once (upd_from).</summary>
        public string LastApp { get; set; }
        /// <summary>The best phone link seen since the last report (usb, then hotspot, other, none), so a report made before the phone was up doesn't say "none".</summary>
        public string BestLink { get; set; }
        /// <summary>The UTC day and the content of the list sizes, regions and settings last sent: they only go again on a new day or when they change.</summary>
        public string ExtrasDay { get; set; }
        public string ExtrasSig { get; set; }
        /// <summary>
        /// When this install first started, UTC, only when the stats were on from that first start (FirstStart):
        /// the time to the first region rule (tr_) is counted from it. Null for an install from before 1.1.0 or one that said
        /// Don't send at first, so those never send tr_. Never sent itself.
        /// </summary>
        public DateTime? FirstRun { get; set; }
        /// <summary>1.1.0. tr_ was counted, or can't be any more (the stats were turned off before the first region rule): never again.</summary>
        public bool RegionTimed { get; set; }
        /// <summary>
        /// 1.2.0. The first steps (<see cref="FirstSteps"/>) and the returns (<see cref="BackSteps"/>) counted, or that can't be any more
        /// (the stats were off when it happened, or the day went by): never again.
        /// </summary>
        public List<string> Firsts { get; set; } = new();
        /// <summary>
        /// 1.2.0. The phones "Did it work with your phone?" was answered for (or put away with Not now), by PhoneFacts.Key: asked
        /// once per phone and way of connecting. Kept on this PC only, never sent.
        /// </summary>
        public List<string> PhoneAsked { get; set; } = new();
    }
    public sealed class ErrorItem { public string Type { get; set; } public string At { get; set; } public int N { get; set; } }

    static readonly object Gate = new();
    static readonly Regex Name = new(@"^[A-Za-z0-9_]{1,48}$", RegexOptions.Compiled);
    static State _st;
    static DateTime _since;
    static bool _on;
    static Func<(string Mode, string Link, Dictionary<string, int> Sizes)> _now;

    static string File_ => _file ?? Paths.File("telemetry.json");

    static string _file;
    static bool _hooked;
    static DispatcherTimer _tick, _first;
    static int _ticks;

    // Not "anonymous": the report carries a kept install ID, so under the GDPR it is pseudonymous. Only the heat map and the
    // environment report (no ID) are anonymous.
    public const string NoticeTitle = "Usage stats";

    /// <summary>
    /// The notice at the first start (Send stats or Don't send, two buttons of the same weight since 1.1.0), since beta.11 (NoticeVersion 4): short, with every kind of stat named, and the
    /// full list (<see cref="NoticeList"/>) under See the full list. The "Kept by" line says who, what for, where, how long and how
    /// to delete, ask or complain, and the notice says twice that the stats can be turned off. The legal basis is not in the notice
    /// since 1.0.0 (it said "because you accept this notice" while Accept was the only way in): it is in README > Telemetry and
    /// docs/PRIVACY-AND-SECURITY.md.
    /// </summary>
    public static string NoticeShort =>
        // 1.2: "If you choose to..." in place of "Pickroute sends usage stats...", which read as if they were sent already. The words
        // only: what is sent is the same, so NoticeVersion stays 5 and nobody who answered is asked again. 1.2.0: the live signal
        // (SendLive) is named here too, not only in the full list. 1.2.0: every 15 minutes, not 5; less goes out, so no new version
        NoticeIntro + "\n\n" + NoticeSent + "\n" + NoticeNever + "\n" + NoticeKept + "\n\n" + Loc.T(NoticeDontSend);

    /// <summary>The short notice's first paragraph (the install's step 3 shows the notice in blocks, word for word).</summary>
    public static string NoticeIntro =>
        Loc.T("If you choose to send usage stats, Pickroute sends them when it opens and closes and every 30 minutes while it's open, with a short signal of what is on every 15 minutes, so bugs get found and fixed. You can turn them off here or any time in Settings.");

    /// <summary>The short notice's "Never sent:" line.</summary>
    public static string NoticeNever => Loc.T("Never sent: IPs, servers, accounts, Steam names or IDs, your carrier, anything you type.");

    /// <summary>The short notice's "Kept by" line: who, what for, where, how long, and how to delete, ask or complain.</summary>
    public static string NoticeKept =>
        Loc.T("Kept by the author (Sepd0x on GitHub) on Cloudflare, only to fix bugs and improve the app, for 90 days. "
        + "Delete them any time: Settings > Privacy > Delete my stats. Questions: GitHub issues. You can also complain to your data protection authority.");

    /// <summary>
    /// The notice's last line, in the short notice and the full list: Don't send turns the usage stats off, and the
    /// update check's anonymous signal is apart (Settings.CountUpdateCheck: on for a new install, whatever the answer here).
    /// </summary>
    public const string NoticeDontSend = "Don't send turns off the usage stats. Apart from them, the app sends an anonymous signal with no ID to check for updates and now and then: Settings > Updates > Count my daily update check.";

    /// <summary>The "Sent:" line of the notice, also the tooltip of the stats line in Settings > Privacy (one text, never a shorter copy).</summary>
    public static string NoticeSent =>
        Loc.T("Sent: a random ID made for this install, app and Windows versions, country, which screens, buttons and settings you use, ping and lag in rough bands, errors, and your phone's brand and Android version.");

    /// <summary>The full list (the notice until beta.10), shown under See the full list. README > Telemetry has the same list.</summary>
    public static string NoticeText =>
        Loc.T("If you choose to send usage stats, Pickroute sends them when it opens and closes (and every 30 minutes while it's open), so bugs get found and fixed. You can turn them off in Settings:") + "\n\n"
        + NoticeList + "\n\n"
        + Loc.T("Never IPs, servers, accounts, Steam names or IDs, your carrier or anything you type.") + "\n\n"
        + Loc.T(NoticeDontSend);

    /// <summary>The 7 items of the full list, unchanged since beta.10.</summary>
    public static string NoticeList =>
        Loc.T("•  a random ID made for this install, with no name, never from your PC or from you (Settings > Privacy > Delete my stats deletes everything kept under it), and how long ago the app was set up, only in rough bands (this week, 2 to 4 weeks…)") + "\n"
        + Loc.T("•  the app and Windows versions, and your country as two letters") + "\n"
        + Loc.T("•  the mode, how the phone is connected, minutes the app was open and on each screen, and every 15 minutes while it's open what is on (screen, CS2 open, protection on)") + "\n"
        + Loc.T("•  how often each button and hotkey is used, where on each screen you click (a coarse grid, added up with everyone's, anonymous), a few counters (IP changes, kicks seen, leak tests passed or failed, which Checks rows are red) and how long your lists are, in rough bands") + "\n"
        + Loc.T("•  in rough bands: each CS2 match's ping, jitter and lag (Valve or community, never the server), how long sessions last and the start takes, how long until your first region rule (once), how far you scroll, and which on/off settings you changed") + "\n"
        + Loc.T("•  errors and crashes, as their type and place in the app's code") + "\n"
        + Loc.T("•  in a separate anonymous daily report with no ID or country: Windows language and build, window size and scale, the phone's brand (never the model), Android version and 4G or 5G");

    /// <summary>
    /// The notice's version (Settings.StatsNotice). 2 since beta.9: the ID is kept for the install. 3 since beta.10: the stats also go
    /// out every 30 minutes while the app is open. 4 since beta.11: the short notice, which says who keeps the stats, for how long and
    /// how to ask. 5 since 1.0.0: the stats are no longer required (Turn off in the notice, Don't send since 1.1.0, a switch in Settings), which nobody who
    /// accepted in a beta was told. An older accept is asked again once, unless the stats are already off (App.StatsGate).
    /// </summary>
    public const int NoticeVersion = 5;

    /// <summary>Added to the notice for someone who accepted an older one, from any version before (<see cref="NoticeChangedFor"/>).</summary>
    public static string NoticeChanged => NoticeChangedFor(1);

    /// <summary>
    /// What changed since the notice <paramref name="had"/> accepted (Settings.StatsNotice, 1 = before beta.9), only what is new to
    /// them: beta.8 said the ID was new every day, beta.9 said open and close only, beta.10 had the long notice, and beta.11 to
    /// beta.14 (notice 4) said the stats were required. Empty for 0 (never accepted).
    /// </summary>
    public static string NoticeChangedFor(int had)
    {
        if (had <= 0 || had >= NoticeVersion) return "";
        // notice 4 (beta.11 to beta.14) only differs in this: the stats can be turned off now
        if (had >= 4) return Loc.T("Changed since you last accepted: the stats are no longer required. Turn them off here (Don't send) or any time in Settings > Privacy > Send usage stats.");
        var s = Loc.T("Changed since you last accepted: this notice is shorter, with every item still under See the full list, and it now says "
            + "who keeps the stats, for how long and how to ask about them or complain.");
        if (had < 3) s += " " + Loc.T("The stats now also go out every 30 minutes while the app is open (and before the PC sleeps), not only when it opens and closes.");
        if (had < 2) s += " " + Loc.T("The ID is now kept for this install instead of new every day, so the stats can tell people who come back from new installs. "
            + "It is still random and has no name.");
        return s + " " + Loc.T("The stats are also no longer required: turn them off here (Don't send) or any time in Settings > Privacy > Send usage stats.");
    }

    /// <summary>Stats are on (the notice was answered, they aren't turned off, and this isn't the demo or the recording build).</summary>
    public static bool Running => _on;

    /// <summary>
    /// At start. <paramref name="now"/> gives the mode, the phone link and list sizes at send time. <paramref name="accepted"/> is
    /// Settings.StatsAccepted: until it's true nothing is sent and no ID is made.
    /// </summary>
    public static void Start(bool demo, Func<(string, string, Dictionary<string, int>)> now, bool accepted, string file = null, bool off = false)
    {
        if (demo || Rec.On) return;
        _now = now;
        _file = file;
        _canRun = accepted;
        _idUnsaved = false;
        if (!_on) _st = null;
        if (accepted && !off) TurnOn();
    }

    static bool _canRun;

    /// <summary>
    /// Tests only: takes the place of the network. Gets the URL and the body of every report that would go out and says whether
    /// the server took it. Null (always, in the app) sends for real.
    /// </summary>
    public static Func<string, string, Task<bool>> TestSend;

    /// <summary>
    /// 1.0.0: Settings > Send usage stats, and "Don't send" (before 1.1.0 "Turn off") in the first notice. Off: what is counted is saved, the timers stop and
    /// nothing is counted, kept or sent any more (no report, no live signal, no environment report, no errors), not even at close.
    /// The install ID stays in telemetry.json, so turning it on again carries on with the same one.
    /// </summary>
    public static void SetOff(bool off)
    {
        if (!_canRun) return;
        if (off)
        {
            if (!_on) return;
            // A first region rule written while off isn't seen, so the time to it can't be told any more
            lock (Gate) if (_st != null && _st.FirstRun != null)
                {
                    _st.RegionTimed = true;
                    // 1.2.0: the same for the first steps and the returns: what happens while off is never told later
                    _st.Firsts ??= new();
                    foreach (var s in FirstSteps.Concat(BackSteps)) if (!_st.Firsts.Contains(s)) _st.Firsts.Add(s);
                }
            Save();
            _on = false;
            _phoneEnv = null;   // a phone seen before or while off is never sent after turning stats on again
            _tick?.Stop(); _live?.Stop(); _first?.Stop();
        }
        else if (!_on && !_handedOver)
        {
            _closed = false;
            // Off counts nothing: the session and the phone drops that go out at close start again here, not at the app's start.
            // The screen's clock too, or the next save added the whole time off to the screen open before
            lock (Gate) { _drops = 0; _screenSince = DateTime.UtcNow; _phoneEnv = null; }
            _started = DateTime.UtcNow;
            TurnOn();
        }
    }

    static readonly Regex IdShape = new("^[0-9a-f]{32}$", RegexOptions.Compiled);

    /// <summary>
    /// The install's ID (beta.9): random, made once and kept, so the stats know a return from a new install (retention, people now).
    /// Never made from the PC, Windows, Steam or the user, so it says nothing about who you are. An ID from before beta.9 (beta.8's
    /// daily ones, beta.7's) is not carried on: <paramref name="install"/> false gets a new one. Delete my stats (Forget) makes another.
    /// </summary>
    public static string InstallId(string id, bool install) => install && IdShape.IsMatch(id ?? "") ? id : Guid.NewGuid().ToString("N");

    /// <summary>Gives <paramref name="st"/> its install ID. True when it changed (none yet, or one from before beta.9).</summary>
    static bool NewId(State st)
    {
        var id = InstallId(st.Id, st.Install);
        if (id == st.Id) return false;
        st.Id = id;
        st.Install = true;
        st.Day = null;
        return true;
    }

    /// <summary>telemetry.json gets the install ID: one from before beta.9 is saved over at once, so it doesn't stay on the disk (nor in the .prev).</summary>
    public static void EnsureId(string file)
    {
        var st = Store.Load(file, () => new State());
        if (NewId(st)) Write(file, st, true);
    }

    static string DevPcFile => DevPcIn(AppIds.Name);
    /// <summary>Where the development build left the mark before the folder took the name Pickroute: still read.</summary>
    static string LegacyDevPcFile => DevPcIn(AppIds.LegacyDisplayName);
    static string DevPcIn(string folder) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), folder, "dev-pc");

    /// <summary>
    /// The development build leaves an empty file <paramref name="marker"/> in the Windows user's local app data;
    /// a release build there finds it. True when this PC is the developer's. Nothing about the PC or the user goes in the file.
    /// </summary>
    public static bool DevPc(string marker, bool devBuild)
    {
        try
        {
            if (!devBuild) return File.Exists(marker);
            if (!File.Exists(marker)) { Directory.CreateDirectory(Path.GetDirectoryName(marker)!); File.WriteAllText(marker, ""); }
            return true;
        }
        catch { return devBuild; }   // a folder that can't be written only loses the mark on the release
    }

    /// <summary>
    /// This PC is the developer's, as the usage stats mark it (dev in each report: Dev || Mine): the development build, the mark it left
    /// (<see cref="DevPc"/>, also under the older folder name), or an install already kept as Mine in <paramref name="telemetryFile"/>.
    /// Only read, nothing written. Counts with no ID (the first-start count) are never sent from it.
    /// </summary>
    public static bool DevPcMarked(string marker, string legacyMarker, string telemetryFile, bool devBuild)
    {
        try { return devBuild || File.Exists(marker) || File.Exists(legacyMarker) || Store.Peek<State>(telemetryFile) is { Mine: true }; }
        catch { return devBuild; }
    }

    /// <summary><see cref="DevPcMarked"/> for this build, this Windows user and this install.</summary>
    public static bool OnDevPc { get { lock (Gate) if (_st is { Mine: true }) return true; return DevPcMarked(DevPcFile, LegacyDevPcFile, File_, Dev); } }

    static void TurnOn()
    {
        if (_on) return;
        _st = Store.Load(File_, () => new State());
        _st.Clicks ??= new(); _st.Counts ??= new(); _st.Errors ??= new();
        _st.Heat ??= new(); _st.Screens ??= new(); _st.Paths ??= new();
        _st.FirstDay ??= DateTime.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        _since = DateTime.UtcNow;
        _on = true;
        MarkActive(_st, DateTime.UtcNow);
        var appNow = Updater.Clean(AppInfo.Version.Split('+')[0]);
        if (_st.LastApp != null && _st.LastApp != appNow && VersionName(_st.LastApp) is string from && ("updfrom_" + from).Length <= 48)
            _st.Counts["updfrom_" + from] = _st.Counts.GetValueOrDefault("updfrom_" + from) + 1;
        _st.LastApp = appNow;
        if (NewId(_st)) Save(newDay: true);
        // A release on a PC where the development build ran is the developer's, so it counts as Mine
        // (otherwise a developer's release install, with its own ID, counted as a user)
        if ((DevPc(DevPcFile, Dev) || (!Dev && File.Exists(LegacyDevPcFile))) && !_st.Mine) { _st.Mine = true; Save(); }
        if (!_hooked)
        {
            _hooked = true;
            EventManager.RegisterClassHandler(typeof(ButtonBase), ButtonBase.ClickEvent, new RoutedEventHandler(OnClick));
            EventManager.RegisterClassHandler(typeof(MenuItem), MenuItem.ClickEvent, new RoutedEventHandler(OnClick));
            EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(MouseDown), true);
            EventManager.RegisterClassHandler(typeof(Window), ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnScroll), true);
            // The live look: every 5 minutes while the app is open, and once half a minute after the start. It counts every
            // time; the live signal goes out on the first look and then every third (every 15 minutes, LiveSample)
            var every = TimeSpan.FromMinutes(LiveSampleMinutes);
            _live = new DispatcherTimer { Interval = every };
            _live.Tick += (_, _) => { if (_live.Interval != every) _live.Interval = every; _ = LiveSample(); };
            Log.Added += e => { if (e.Level == LogLevel.Error) Count("log_error"); };
            if (Application.Current != null) Application.Current.Exit += (_, _) => SendAtExit();
            // Before, a report went out only at the start, on a new UTC day and at close (and at close only
            // 10 minutes after the last), so an app left in the tray for hours was counted with 1 minute. Now: every 30 minutes when
            // something is new (Periodic), before the PC sleeps and when Windows signs out or shuts down. The dev build does the same.
            _tick = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
            _tick.Tick += (_, _) => OnTick();
            try
            {
                Microsoft.Win32.SystemEvents.PowerModeChanged += (_, e) =>
                {
                    if (e.Mode == Microsoft.Win32.PowerModes.Suspend) SendBeforeSleep();
                    else if (e.Mode == Microsoft.Win32.PowerModes.Resume) Resumed();
                };
                Microsoft.Win32.SystemEvents.SessionEnding += (_, _) => SendAtExit();
            }
            catch (Exception ex) { Log.Warn("Usage stats: no sleep and sign-out events (" + ex.GetType().Name + ")."); }
            // The first report waits until the window has loaded its lists (and never slows the start).
            _first = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
            _first.Tick += (_, _) => { _first.Stop(); _ = Send(); _ = SendEnv(late: false); };
        }
        _tick.Start();
        _live.Interval = TimeSpan.FromSeconds(30);
        _liveSample = 0;   // the look 30 s after a start (or after turning the stats on again) sends
        _live.Start();
        _first.Start();
    }

    // ------------------------------------------------------------------ beta.9: screens, heat map, live signal

    /// <summary>Width of the side bar (MainWindow.xaml): the heat map grid covers the rest of the window, as in the dashboard's ui-map.js.</summary>
    public const double SideBar = 80;
    public const int Cols = 24, Rows = 16;
    static readonly Regex ScreenId = new("^[a-z]{1,12}$", RegexOptions.Compiled);
    static string _screen;
    static DateTime _screenSince;
    static readonly List<(DateTime T, string Cell)> _recent = new();
    static Func<(string Screen, bool Cs2, bool Prot, bool Tray)> _liveNow;
    static DispatcherTimer _live;

    /// <summary>The grid cell ("col,row") of a click at x, y in a window of w by h, or null on the side bar or outside.</summary>
    public static string Cell(double x, double y, double w, double h)
    {
        if (w <= SideBar || h <= 0 || x < SideBar || x >= w || y < 0 || y >= h) return null;
        var c = Math.Clamp((int)((x - SideBar) / (w - SideBar) * Cols), 0, Cols - 1);
        var r = Math.Clamp((int)(y / h * Rows), 0, Rows - 1);
        return $"{c},{r}";
    }

    /// <summary>
    /// Beta.13 (the dots on Accounts were off): the heat map's row is now in the page's content, not in the window.
    /// Rows of <see cref="RowPx"/> from the top of the window with the scroll of the page added, the same 24 columns as before. The
    /// cell starts with "s", so the Worker and the dashboard never mix it with the old window grid that beta.12 and before still send.
    /// </summary>
    public const double RowPx = 40;

    /// <summary>
    /// The side bar of today's window (MainWindow.xaml, SideColumn: 104 layout units; the zoom is taken off before, in HeatClick).
    /// The page grid started at 80, so a click at x = 96 on the side bar counted on the page's first
    /// column. The dashboard's ui-map.js starts the grid at the same X0. <see cref="SideBar"/> stays the old window grid's.
    /// </summary>
    public const double PageSideBar = 104;
    public const int PageRows = 150;

    /// <summary>The cell ("s" col,row) of a click at x in a window w wide, <paramref name="docY"/> down the page (scroll included); null outside.</summary>
    public static string PageCell(double x, double docY, double w)
    {
        if (w <= PageSideBar || x < PageSideBar || x >= w || docY < 0) return null;
        var r = (int)(docY / RowPx);
        if (r >= PageRows) return null;
        var c = Math.Clamp((int)((x - PageSideBar) / (w - PageSideBar) * Cols), 0, Cols - 1);
        return $"s{c},{r}";
    }

    /// <summary>The click's height in the page: its height in the window plus how far each list or page around it is scrolled.</summary>
    public static double DocY(double y, IEnumerable<double> scrolled) => y + (scrolled ?? Enumerable.Empty<double>()).Sum();

    /// <summary>
    /// A scroll offset in pixels. Most pages scroll by pixels; a long list that scrolls by items (the Servers list) gives items, and
    /// each item is about the list's height over the items it shows.
    /// </summary>
    public static double ScrollPx(double offset, bool pixels, double viewportItems, double height) =>
        offset <= 0 ? 0 : pixels ? offset : viewportItems > 0 ? offset * height / viewportItems : 0;

    /// <summary>A list's own scroller (ListBox, ListView) with content scrolling moves by items unless the list says pixels.</summary>
    public static bool ScrollsByPixels(ScrollViewer sv) =>
        !sv.CanContentScroll || sv.TemplatedParent is not ItemsControl ic || VirtualizingPanel.GetScrollUnit(ic) == ScrollUnit.Pixel;

    /// <summary>How much a scroller has below what it shows, in pixels (the demo's whole-page capture for the dashboard).</summary>
    public static double ScrollablePx(ScrollViewer sv) => ScrollPx(sv.ScrollableHeight, ScrollsByPixels(sv), sv.ViewportHeight, sv.ActualHeight);

    /// <summary>
    /// A list in a box of its own height inside a page (Previous IPs, the three lists of Configs: a MaxHeight on it or on its list).
    /// The whole-page capture shows it as it is, with its start, so its scroll is not added: the click stays inside the box.
    /// </summary>
    public static bool InBox(ScrollViewer sv) =>
        !double.IsInfinity(sv.MaxHeight) || sv.TemplatedParent is FrameworkElement t && !double.IsInfinity(t.MaxHeight);

    /// <summary>
    /// How far the page and the lists that fill it (Servers, Regions, Log) around <paramref name="d"/> are scrolled down, in pixels
    /// (MouseDown). A list in a box (InBox) is left out.
    /// </summary>
    public static List<double> ScrolledAbove(DependencyObject d, DependencyObject stop)
    {
        var list = new List<double>();
        for (var i = 0; d != null && i < 80 && !ReferenceEquals(d, stop); i++)
        {
            if (d is ScrollViewer sv && sv.VerticalOffset > 0 && !InBox(sv)) list.Add(ScrollPx(sv.VerticalOffset, ScrollsByPixels(sv), sv.ViewportHeight, sv.ActualHeight));
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return list;
    }

    static Window _heatWindow;
    static Func<bool> _overlay;

    /// <summary>The main window, and whether a pane is over the page (Phone setup, a question): those clicks aren't on the page.</summary>
    public static void HeatFrom(Window main, Func<bool> overlayOpen) { _heatWindow = main; _overlay = overlayOpen; }

    /// <summary>
    /// Everything MouseDown decides about a click, without the input system (the tests drive it): null when it doesn't count (not
    /// the main window, the window not in front or just brought there, a pane over the page, a dropdown's open list, outside the
    /// grid), else its cell in the page with the scroll (PageCell).
    /// </summary>
    public static string HeatClick(Window w, DependencyObject source, Point p, bool active, DateTime now)
    {
        if (w == null || !ReferenceEquals(w, _heatWindow ?? Application.Current?.MainWindow) || w.Content is not FrameworkElement root) return null;
        bool overlay;
        try { overlay = _overlay?.Invoke() == true; } catch { overlay = false; }
        if (!Counts(active, _activatedAt, now, overlay)) return null;
        // a dropdown's open list is a popup of its own, not the page under it
        if (source is Visual v && !ReferenceEquals(v, root) && !root.IsAncestorOf(v)) return null;
        // On a big window the content is zoomed (MainWindow.ZoomFor); the rows, the sidebar and the scroll are in the
        // layout's units, so the click and the width go back to them and a click lands in the same cell at any zoom
        var z = ZoomOf(root);
        double x = p.X / z, width = root.ActualWidth / z;
        if (width <= PageSideBar || x < PageSideBar || x >= width) return null;
        // The top bar's empty part drags the window: a click there isn't a click on the page, nor one that did nothing
        if (InDragBar(p.Y / z) && !Interactive(source, w)) return null;
        return AnchorCell(root, source, p, z) ?? PageCell(x, DocY(p.Y / z, ScrolledAbove(source, w)), width);
    }

    /// <summary>The top bar (MainWindow.xaml, WindowChrome CaptionHeight 40, in layout units): outside its controls it moves the window.</summary>
    public const double DragBarPx = 40;

    /// <summary>A height in the window (layout units, the zoom taken off) inside the top bar.</summary>
    public static bool InDragBar(double y) => y >= 0 && y < DragBarPx;

    /// <summary>
    /// 1.1.1 (the heat map marked the wrong place because the page grows with accounts and in Settings): a
    /// page cell is the height in the page, and the dashboard's capture is the demo's page. With 30 accounts, or a longer list of
    /// flags in Settings, or a narrower window, what is above the click is taller than in the capture and the dot lands lower, on
    /// something else. So a click on a button counts on the button: "b" + its Click handler (as the buttons list, without _Click)
    /// + "." + which one of the buttons with that handler it is, in the order the demo's --mapa lists them (ui-map.js r, then more).
    /// A click beside the buttons inside a list's row (an account card, a server row) counts on the row's first button with how
    /// far from it, in steps of <see cref="AnchorStepPx"/>. Anything else stays a page cell. No new data: the handler names are
    /// the code's, already sent in the buttons list; the index is capped at <see cref="AnchorMaxIndex"/>.
    /// </summary>
    public const int AnchorMaxIndex = 47, AnchorStepPx = 8, AnchorMaxStep = 63;

    /// <summary>The cell of a click on the button with this handler: "bAccSwitch.3", or with the step from it "bAccSwitch.3@-20,-9".</summary>
    public static string ButtonCell(string handler, int index, (int Dx, int Dy)? step = null)
    {
        if (handler == null || !Name.IsMatch(handler)) return null;
        var n = handler.EndsWith("_Click", StringComparison.Ordinal) && handler.Length > 6 ? handler[..^6] : handler;
        var cell = $"b{n}.{Math.Clamp(index, 0, AnchorMaxIndex)}";
        if (step is not { } s) return cell;
        if (Math.Abs(s.Dx) > AnchorMaxStep || Math.Abs(s.Dy) > AnchorMaxStep) return null;
        return cell + $"@{s.Dx},{s.Dy}";
    }

    /// <summary>The button the click is on, or the first one of the list row it is in, as a ButtonCell; null when neither.</summary>
    public static string AnchorCell(FrameworkElement root, DependencyObject source, Point p, double zoom = 1)
    {
        var rows = new List<FrameworkElement>();
        for (var (d, i) = (source, 0); d != null && i < 80 && !ReferenceEquals(d, root); i++)
        {
            if (d is ButtonBase b && ClickHandler(b) is string h) return ButtonCell(h, ButtonIndex(root, b, h));
            if (d is FrameworkElement fe && ItemsControl.ItemsControlFromItemContainer(fe) != null) rows.Add(fe);
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        foreach (var row in rows)
        {
            if (FirstButton(row) is not (ButtonBase a, string h)) continue;
            if (!root.IsAncestorOf(a)) return null;
            var at = a.TransformToAncestor(root).Transform(new Point(0, 0));
            var z = zoom > 0 ? zoom : 1;
            var step = ((int)Math.Round((p.X - at.X) / z / AnchorStepPx), (int)Math.Round((p.Y - at.Y) / z / AnchorStepPx));
            return ButtonCell(h, ButtonIndex(root, a, h), step);
        }
        return null;
    }

    /// <summary>
    /// Which of the window's buttons with this handler it is, in the order of the visual tree (as the demo's --mapa walks it). In a
    /// list that makes its rows as they scroll into view (Servers), the row's place in the list: its rows aren't all in the tree.
    /// </summary>
    public static int ButtonIndex(FrameworkElement root, ButtonBase b, string handler)
    {
        for (DependencyObject d = b; d != null && !ReferenceEquals(d, root); d = VisualTreeHelper.GetParent(d))
            if (d is FrameworkElement row && ItemsControl.ItemsControlFromItemContainer(row) is ItemsControl ic
                && VisualTreeHelper.GetParent(row) is VirtualizingPanel && VirtualizingPanel.GetIsVirtualizing(ic))
                return Math.Max(0, ic.ItemContainerGenerator.IndexFromContainer(row));
        var k = 0;
        bool Walk(DependencyObject d)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            {
                var c = VisualTreeHelper.GetChild(d, i);
                if (c is UIElement { Visibility: not Visibility.Visible }) continue;
                if (c is ButtonBase bb && ClickHandler(bb) == handler) { if (ReferenceEquals(bb, b)) return true; k++; }
                if (Walk(c)) return true;
            }
            return false;
        }
        Walk(root);
        return k;
    }

    static (ButtonBase, string)? FirstButton(DependencyObject d)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            if (c is UIElement { Visibility: not Visibility.Visible }) continue;
            if (c is ButtonBase b && ClickHandler(b) is string h) return (b, h);
            if (FirstButton(c) is { } f) return f;
        }
        return null;
    }

    /// <summary>The zoom of the window's content: the scale of the LayoutTransform on the root's child (1 without one).</summary>
    public static double ZoomOf(FrameworkElement root)
    {
        var child = root is Decorator d ? d.Child as FrameworkElement : null;
        var m = child?.LayoutTransform?.Value ?? Matrix.Identity;
        return m.M11 > 0 ? m.M11 : 1;
    }

    /// <summary>A rage click: this one and 2 more in the same cell within the last second.</summary>
    public static bool IsRage(IEnumerable<(DateTime T, string Cell)> recent, DateTime now, string cell) =>
        recent.Count(x => x.Cell == cell && now - x.T <= TimeSpan.FromSeconds(1)) >= 2;

    /// <summary>The install's age in days, in bands: 0, 1, 2-3, 4-6, 7-13, 14-29, 30+. Never the day itself.</summary>
    public static string AgeBand(int days) =>
        days <= 0 ? "0" : days == 1 ? "1" : days <= 3 ? "2-3" : days <= 6 ? "4-6" : days <= 13 ? "7-13" : days <= 29 ? "14-29" : "30+";

    /// <summary>The screen now open (Nav_Checked), or null when the window is in the tray. Counts its minutes and the move.</summary>
    public static void Screen(string id)
    {
        if (!_on || (id != null && !ScreenId.IsMatch(id))) return;
        string was;
        lock (Gate) was = _visible ? _screen : null;
        if (was != id) ScrollDone(was);
        Save(throttled: true);
        lock (Gate)
        {
            if (_st == null) return;
            if (_screen != null && id != null && _screen != id)
            {
                var k = _screen + ">" + id; _st.Paths[k] = _st.Paths.GetValueOrDefault(k) + 1;
                // the first screen picked after the start (the one it opens on isn't a choice)
                if (!_firstMove) { _firstMove = true; _st.Counts["fs_" + id] = _st.Counts.GetValueOrDefault("fs_" + id) + 1; }
            }
            if (id != null || _screen != null) _screen = id ?? _screen;
            _visible = id != null;
            _screenSince = DateTime.UtcNow;
        }
    }
    static bool _visible;

    /// <summary>What the live signal says besides the mode and the link (MainWindow.TelemetryLive).</summary>
    public static void LiveFrom(Func<(string, bool, bool, bool)> now) => _liveNow = now;

    static DateTime _activatedAt;
    /// <summary>The main window came to the front (MainWindow.Activated): the click that does that isn't counted.</summary>
    public static void Activated() => _activatedAt = DateTime.UtcNow;

    /// <summary>
    /// A click that counts on the heat map: the window has the focus and wasn't brought to the front by this click. False
    /// rage clicks came from clicks back into the app from a game or another window (Alt+Tab, the app behind).
    /// </summary>
    public static bool Counts(bool active, DateTime activatedAt, DateTime now, bool overlay = false) =>
        active && !overlay && now - activatedAt >= TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// A click anywhere in the main window: its cell on the screen open (beta.13: in the page, scroll included), and whether it was
    /// dead or rage. Only the main window (HeatFrom; never the notice or the Steam sign-in window), only while it is the window in
    /// front, and not on a pane over the page.
    /// </summary>
    public static void MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!_on || sender is not Window w || w.Content is not FrameworkElement root) return;
        try
        {
            var cell = HeatClick(w, e.OriginalSource as DependencyObject, e.GetPosition(root), w.IsActive, DateTime.UtcNow);
            string screen;
            lock (Gate) screen = _screen;
            if (cell == null || screen == null) return;
            var now = DateTime.UtcNow;
            bool rage;
            lock (Gate)
            {
                _recent.RemoveAll(x => now - x.T > TimeSpan.FromSeconds(1));
                rage = IsRage(_recent, now, cell) && !_recent.Any(x => x.Cell == "!" + cell);
                _recent.Add((now, cell));
                if (rage) _recent.Add((now, "!" + cell));   // one rage per burst
            }
            AddHeat(screen, "c", cell);
            if (!Interactive(e.OriginalSource as DependencyObject, w)) AddHeat(screen, "d", cell);
            if (rage) AddHeat(screen, "r", cell);
        }
        catch { }
    }

    static void AddHeat(string screen, string kind, string cell)
    {
        lock (Gate)
        {
            if (_st == null) return;
            var k = $"{screen}|{kind}|{cell}";
            if (!_st.Heat.ContainsKey(k) && _st.Heat.Count >= 600) return;
            _st.Heat[k] = _st.Heat.GetValueOrDefault(k) + 1;
        }
    }

    /// <summary>
    /// An element that does something on a click without being a control: the shade behind a side panel, which closes it. Set in
    /// the XAML (core:Telemetry.Acts="True"), so a click there isn't counted as a click that did nothing.
    /// </summary>
    public static readonly DependencyProperty ActsProperty =
        DependencyProperty.RegisterAttached("Acts", typeof(bool), typeof(Telemetry), new PropertyMetadata(false));
    public static bool GetActs(DependencyObject d) => (bool)d.GetValue(ActsProperty);
    public static void SetActs(DependencyObject d, bool v) => d.SetValue(ActsProperty, v);

    /// <summary>
    /// Something under the click that does something (a button, a box to type in, a list row, a scroll bar). A disabled button doesn't count: that click is dead.
    /// 1.2.0: also what the app makes clickable by hand: the hand pointer on it (a spoke of the Regions dial, the search box and the
    /// state in the top bar, a crosshair's row) or Acts. Those clicks worked and were counted as doing nothing (69 on Regions in a week).
    /// </summary>
    public static bool Interactive(DependencyObject d, DependencyObject stop)
    {
        for (var i = 0; d != null && i < 60 && !ReferenceEquals(d, stop); i++)
        {
            if (d is UIElement { IsEnabled: false }) return false;
            if (d is ButtonBase or MenuItem or TextBoxBase or PasswordBox or ComboBox or ComboBoxItem or ListBoxItem or DataGridRow or DataGridCell
                or ScrollBar or Thumb or Slider or Hyperlink or Expander or TabItem) return true;
            if (d is FrameworkElement fe && (ReferenceEquals(fe.Cursor, Cursors.Hand) || GetActs(fe))) return true;
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }

    static bool _cs2Was, _protWas;

    /// <summary>
    /// How often the app looks at what is on while it's open (LiveSample): the minutes with CS2 open and with protection on, and
    /// CS2 starts, are counted from these looks, every 5 minutes.
    /// </summary>
    public const int LiveSampleMinutes = 5;

    /// <summary>
    /// 1.2.0: the live signal (POST /v1/live) goes out on the first look (30 s after the start) and then on every third, so every
    /// 15 minutes; before, every 5. What is counted stays every 5 minutes. The stats server still takes one every 4 minutes
    /// (contract.json liveGapMinutes) for the 1.1 apps, which send every 5.
    /// </summary>
    public const int LiveSendEvery = 3;

    /// <summary>Minutes between two live signals: <see cref="LiveSampleMinutes"/> times <see cref="LiveSendEvery"/>.</summary>
    public const int LiveSignalMinutes = LiveSampleMinutes * LiveSendEvery;

    /// <summary>Whether look number <paramref name="sample"/> (0 is the one 30 s after the start) sends the live signal.</summary>
    public static bool LiveSendsNow(int sample) => sample % LiveSendEvery == 0;

    static int _liveSample;

    /// <summary>The minutes one look adds to min_cs2 or min_prot: 5 when it was on at the look before too, else none.</summary>
    public static int LiveMinutes(bool before, bool now) => before && now ? LiveSampleMinutes : 0;

    /// <summary>
    /// Every 5 minutes while the app is open (and 30 s after the start): counts the minutes with CS2 open and with protection on
    /// and CS2 starts, and on every third look sends the live signal (<see cref="LiveSendsNow"/>). The Task is the send, or done.
    /// </summary>
    static Task LiveSample()
    {
        if (!_on || _liveNow == null) return Task.CompletedTask;
        try
        {
            (_, bool cs2, bool prot, _) = _liveNow();
            // the daily report's minutes with CS2 open and with protection on, and CS2 starts, from this 5-minute look
            if (cs2 && !_cs2Was) Count("cs2_start");
            // 5 minutes only when the look before (5 minutes ago) saw it too; the first one, 30 s after the start,
            // added 5 minutes to a session of 1
            if (LiveMinutes(_cs2Was, cs2) is int mc and > 0) Count("min_cs2", mc);
            if (LiveMinutes(_protWas, prot) is int mp and > 0) Count("min_prot", mp);
            _cs2Was = cs2;
            _protWas = prot;
            SeenLink(_now != null ? _now().Link : null);
        }
        catch (Exception ex) { NotSent(Url + "/live", Kind(ex)); return Task.CompletedTask; }
        return LiveSendsNow(_liveSample++) ? SendLive() : Task.CompletedTask;
    }

    /// <summary>The live signal: what is on now, sent by LiveSample every 15 minutes. Counts nothing.</summary>
    static async Task SendLive()
    {
        if (!_on || _liveNow == null) return;
        try
        {
            (string screen, bool cs2, bool prot, bool tray) = _liveNow();
            (string mode, string link, _) = _now != null ? _now() : (null, null, null);
            string id;
            lock (Gate) { if (_st == null) return; id = _st.Id; }
            await Post(LiveBody(id, mode, link, screen, cs2, prot, tray, Dev || _st.Mine), TimeSpan.FromSeconds(8), Url + "/live");
        }
        catch (Exception ex) { NotSent(Url + "/live", Kind(ex)); }
    }

    /// <summary>The 15-minute signal's body (SendLive, and See what is sent): the ID, the version, the mode, the link and what is on now.</summary>
    public static string LiveBody(string id, string mode, string link, string screen, bool cs2, bool prot, bool tray, bool dev) => JsonSerializer.Serialize(new
    {
        v = 1, id, app = Updater.Clean(AppInfo.Version.Split('+')[0]), mode, link,
        screen = screen != null && ScreenId.IsMatch(screen) ? screen : null, cs2, prot, tray, dev,
    });

    /// <summary>Delete my stats' body (Forget): only the ID and the version.</summary>
    public static string ForgetBody(string id) => JsonSerializer.Serialize(new { v = 1, id, app = Updater.Clean(AppInfo.Version.Split('+')[0]) });

    // ------------------------------------------------------------------ Matches, sessions, scroll, environment

    /// <summary>Bands for one CS2 match (NetReport), so no number can tie reports together. Same names as worker/stats BANDS.</summary>
    public static string PingBand(int v) => v < 30 ? "lt30" : v < 50 ? "30_50" : v < 80 ? "50_80" : v < 120 ? "80_120" : "gt120";
    public static string JitterBand(int v) => v < 5 ? "lt5" : v < 10 ? "5_10" : v < 20 ? "10_20" : v < 40 ? "20_40" : "gt40";
    public static string LateBand(double v) => v <= 0 ? "0" : v < 1 ? "lt1" : v < 3 ? "1_3" : v < 10 ? "3_10" : "gt10";
    public static string LossBand(int packets) => packets <= 0 ? "0" : packets <= 10 ? "1_10" : packets <= 100 ? "11_100" : "gt100";
    public static string SessionBand(TimeSpan t) => t.TotalMinutes < 5 ? "lt5" : t.TotalMinutes < 15 ? "5_15" : t.TotalMinutes < 30 ? "15_30" : t.TotalMinutes < 60 ? "30_60" : t.TotalMinutes < 120 ? "1_2h" : "gt2h";
    public static string StartupBand(TimeSpan t) => t.TotalSeconds < 1 ? "lt1" : t.TotalSeconds < 2 ? "1_2" : t.TotalSeconds < 4 ? "2_4" : t.TotalSeconds < 8 ? "4_8" : "gt8";
    public static string ProtectedBand(TimeSpan t) => t.TotalSeconds < 10 ? "lt10" : t.TotalSeconds < 30 ? "10_30" : t.TotalSeconds < 60 ? "30_60" : t.TotalSeconds < 180 ? "1_3m" : "gt3m";
    /// <summary>Minutes from the first start to the first region rule, in bands: under 2, 2 to 10, 10 to 30, 30 to 120, more.</summary>
    public static string RegionBand(TimeSpan t) => t.TotalMinutes < 2 ? "lt2" : t.TotalMinutes < 10 ? "2_10" : t.TotalMinutes < 30 ? "10_30" : t.TotalMinutes < 120 ? "30_120" : "gt120";
    /// <summary>1.2.0. Time from the first start to a first step, in bands: under 10 minutes, 10 to 60, 1 to 24 hours, 1 to 7 days, more.</summary>
    public static string FirstBand(TimeSpan t) => t.TotalMinutes < 10 ? "lt10" : t.TotalMinutes < 60 ? "10_60" : t.TotalHours < 24 ? "1_24h" : t.TotalDays < 7 ? "1_7d" : "gt7d";
    /// <summary>How far down a screen was scrolled (0 top, 1 bottom), in bands of 25%.</summary>
    public static string ScrollBand(double f) => f >= 0.99 ? "100" : f >= 0.75 ? "75" : f >= 0.5 ? "50" : f >= 0.25 ? "25" : "0";

    /// <summary>The counters for one match: Valve or community, lagged or not, and its numbers in bands. Never the server or the time.</summary>
    /// <remarks><paramref name="home"/> is a match on the home connection (No phone, or protection off). It still
    /// counts as a match, with m_home beside it, but without the lag and the bands: those are the phone's numbers on the dashboard.</remarks>
    public static List<string> MatchCounts(NetReport r, bool valve, bool home = false)
    {
        var k = valve ? "valve" : "comm";
        var list = new List<string> { "m_" + k };
        if (home) { list.Add("m_home"); return list; }
        if (r.Laggy) list.Add("m_" + k + "_lag");
        if (r.PingP50 is int p) list.Add("ping_" + PingBand(p));
        if (r.JitterUp is int ju) list.Add("jit_" + JitterBand(ju));
        if (r.JitterDown is int jd) list.Add("jitd_" + JitterBand(jd));
        if (r.UpLate is double l) list.Add("late_" + LateBand(l));
        list.Add("loss_" + LossBand(r.Dropped));
        return list;
    }

    // IP changes, phone drops, mobile data, Rejoin, the first screen, blocked regions and the version updated from
    public static string ChangeBand(TimeSpan t) => t.TotalSeconds < 5 ? "lt5" : t.TotalSeconds < 10 ? "5_10" : t.TotalSeconds < 20 ? "10_20" : t.TotalSeconds < 40 ? "20_40" : "gt40";
    public static string AttemptsBand(int n) => n <= 1 ? "1" : n == 2 ? "2" : n == 3 ? "3" : "4p";
    public static string DataBand(long bytes) => bytes < 250_000_000 ? "lt250m" : bytes < 500_000_000 ? "250_500m" : bytes < 1_000_000_000 ? "500m_1g" : bytes < 2_000_000_000 ? "1_2g" : "gt2g";
    public static string DropsBand(int n) => n <= 0 ? "0" : n == 1 ? "1" : n == 2 ? "2" : "3p";

    /// <summary>The counters for one Change IP that ended with a new IP: the method, how long, attempts, the quality measured, jitter retries.</summary>
    public static List<string> ChangeCounts(bool airplane, TimeSpan took, int attempts, QualityLevel? quality, int jitterRetries)
    {
        var list = new List<string> { airplane ? "chg_air" : "chg_data", "chgt_" + ChangeBand(took), "chga_" + AttemptsBand(attempts) };
        if (quality is QualityLevel.Good or QualityLevel.Fair or QualityLevel.Bad) list.Add("chgq_" + quality.ToString().ToLowerInvariant());
        if (jitterRetries > 0) list.Add("chg_retry");
        return list;
    }

    public static void IpChange(bool airplane, TimeSpan took, int attempts, QualityLevel? quality, int jitterRetries)
    {
        foreach (var n in ChangeCounts(airplane, took, attempts, quality, jitterRetries)) Count(n);
    }

    static int _drops;
    /// <summary>The phone's connection went away while it was up (not during Change IP). Counted per session, in bands, at close.</summary>
    public static void PhoneDrop() { if (!_on) return; lock (Gate) _drops++; }

    /// <summary>Mobile data through the phone (Tray's data meter): added up per UTC day; only the day's band goes out.</summary>
    public static void Data(long added)
    {
        if (!_on || added <= 0) return;
        var today = DateTime.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        lock (Gate)
        {
            if (_st == null) return;
            if (_st.DataDay != today) { _st.DataDay = today; _st.DataBytes = 0; }
            _st.DataBytes += added;
        }
    }

    /// <summary>Rejoin: tried, back on the server, or the server was full and the app waits for a slot.</summary>
    public static void Rejoin(string what) { if (what is "try" or "back" or "wait") Count("rej_" + what); }

    /// <summary>
    /// The rows of the Checks panel (their titles in MainWindow) to the short names sent (chk_, a closed family in worker/stats).
    /// Each report says which rows are red when it is built, never their detail text.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> CheckKeys = new Dictionary<string, string>
    {
        ["Phone connection"] = "egress", ["Servers through the phone"] = "routes", ["CS2 only through the phone"] = "cs2",
        ["Block if the phone drops"] = "kill", ["Windows Firewall"] = "firewall", ["Phone IP is not your home IP"] = "diff",
        ["Mobile data"] = "data", ["Connection quality"] = "quality", ["Steam through the phone"] = "steam", ["Other apps"] = "pc",
        ["Matchmaking regions"] = "regions",
    };
    static Func<IEnumerable<string>> _redChecks;
    public static void ChecksFrom(Func<IEnumerable<string>> redTitles) => _redChecks = redTitles;

    /// <summary>The chk_ counters for the red rows: one each, only the known ones.</summary>
    public static List<string> RedChecks(IEnumerable<string> titles) =>
        titles?.Select(t => t != null && CheckKeys.TryGetValue(t, out var k) ? "chk_" + k : null).Where(k => k != null).Distinct().ToList() ?? new();

    /// <summary>Run leak test: passed or failed (leak_ok, leak_bad). No phone mode has nothing to test and isn't counted.</summary>
    public static void LeakTest(bool ok) => Count(ok ? "leak_ok" : "leak_bad");

    /// <summary>Steam status asked: the answer only (ss_ok, ss_steam...), never the time it took or the key.</summary>
    public static string SteamVerdictKey(SteamVerdict v) => v switch
    {
        SteamVerdict.AllGood => "ok", SteamVerdict.YourInternet => "net", SteamVerdict.SteamDown => "steam", SteamVerdict.Cs2Down => "cs2down",
        SteamVerdict.Cs2Slow => "cs2slow", SteamVerdict.DropsHere => "drops", _ => "unknown",
    };
    public static void CountSteamStatus(SteamVerdict v) => Count("ss_" + SteamVerdictKey(v));

    /// <summary>A bufferbloat test: the grade only, by connection (bbph_ through the phone, bbhm_ at home); lim = the server asked to wait.</summary>
    public static string BloatKey(BloatResult r) => r?.Error == "limited" ? "lim" : (r?.Grade ?? BloatGrade.Unknown) switch
    {
        BloatGrade.APlus => "ap", BloatGrade.A => "a", BloatGrade.B => "b", BloatGrade.C => "c", BloatGrade.D => "d", BloatGrade.F => "f", _ => "none",
    };
    public static void CountBufferbloat(bool phone, BloatResult r) => Count((phone ? "bbph_" : "bbhm_") + BloatKey(r));

    /// <summary>The diagnosis lines' keys that can be counted (diagk_), a closed family in worker/stats.</summary>
    public static readonly string[] DiagKeys = { "phone", "egress", "routes", "cs2", "kill", "firewall", "diff", "data", "quality", "steam", "pc", "regions", "vpn", "dns", "relays", "steamstatus" };
    public static string FixesBand(int n) => n <= 0 ? "0" : n == 1 ? "1" : n <= 3 ? "2_3" : "4p";

    /// <summary>A diagnosis run: how many lines were to fix (diag_), and which (diagk_), never their text.</summary>
    public static List<string> DiagnosisCounts(IEnumerable<DiagItem> items)
    {
        var bad = items?.Where(i => i?.Level == DiagLevel.Bad).ToList() ?? new();
        var list = new List<string> { "diag_" + FixesBand(bad.Count) };
        list.AddRange(bad.Select(i => i.Key).Where(DiagKeys.Contains).Distinct().Select(k => "diagk_" + k));
        return list;
    }
    public static void CountDiagnosis(IEnumerable<DiagItem> items) { foreach (var c in DiagnosisCounts(items)) Count(c); }

    static bool _firstMove;
    static Func<IEnumerable<string>> _regions;
    /// <summary>The turned-off regions as Valve's public codes (RegionCodes), what the server keeps (reg_fra).</summary>
    public static void RegionsFrom(Func<IEnumerable<string>> blockedCodes) => _regions = blockedCodes;
    static readonly Regex RegionCodeShape = new("^[a-z]{3,4}[0-9]?$", RegexOptions.Compiled);

    /// <summary>
    /// A region's Valve code for the stats: its shortest pop code ("fra" for Frankfurt's "fra" and "dfra"), or null.
    /// Before, the app sent the Regions page's ids ("frankfurt-germany"), which the server refuses, so no region ever arrived.
    /// Only the pops with relays count: a pop with none joined to its city ("pvg" in Shanghai beside "pvgm") would change the code
    /// a region was counted under before.
    /// </summary>
    public static string RegionCode(RegionInfo r) =>
        r?.Codes?.Where(c => c != null && RegionCodeShape.IsMatch(c) && r.Unrelayed?.Contains(c) != true)
            .OrderBy(c => c.Length).ThenBy(c => c, StringComparer.Ordinal).FirstOrDefault();

    /// <summary>The Valve codes of the turned-off regions (<paramref name="blockedIds"/> are RegionInfo ids), once each. Unknown ids are left out.</summary>
    public static List<string> RegionCodes(IEnumerable<RegionInfo> regions, IEnumerable<string> blockedIds)
    {
        if (regions == null || blockedIds == null) return new();
        var blocked = blockedIds.Where(x => x != null).ToHashSet();
        return regions.Where(r => r != null && blocked.Contains(r.Id)).Select(RegionCode).Where(c => c != null).Distinct().ToList();
    }

    // ------------------------------------------------------------------ How the phone was connected

    static readonly string[] LinkRank = { "none", "other", "hotspot", "usb" };
    /// <summary>The better of two phone links (usb, then hotspot, other, none); an unknown one never wins.</summary>
    public static string BestLink(string a, string b) => Array.IndexOf(LinkRank, b) > Array.IndexOf(LinkRank, a) ? b : a;

    /// <summary>A phone link seen now (the window's guard report, the live signal): the report says the best one since the last report.</summary>
    public static void SeenLink(string link)
    {
        if (!_on || Array.IndexOf(LinkRank, link) < 0) return;
        lock (Gate) if (_st != null) _st.BestLink = BestLink(_st.BestLink, link);
    }

    /// <summary>A version as a counter name ("0.1.0-beta.8" is "0_1_0_beta_8"), or null.</summary>
    public static string VersionName(string v) =>
        v != null && Regex.IsMatch(v, @"^\d+\.\d+\.\d+(-[0-9A-Za-z.]{1,20})?$") ? v.Replace('.', '_').Replace('-', '_') : null;

    /// <summary>At the end of each CS2 match (MainWindow.LogNetReport).</summary>
    public static void Match(NetReport r, bool valve, bool home = false) { if (r != null) foreach (var n in MatchCounts(r, valve, home)) Count(n); }

    static DateTime _started = DateTime.UtcNow;
    static bool _readyCounted, _protCounted;
    static DateTime ProcessStart { get { try { return Process.GetCurrentProcess().StartTime.ToUniversalTime(); } catch { return _started; } } }

    /// <summary>The start: with Windows (--tray) or by hand, and whether the last session ended without closing (Crash.LastUnclean).</summary>
    public static void Started(bool withWindows)
    {
        _started = DateTime.UtcNow;
        Count("app_start");
        Count(withWindows ? "start_auto" : "start_hand");
        if (Crash.LastUnclean) Count("unclean_exit");
        Back(DateTime.Now);   // 1.2.0: back on the 2nd or the 7th day
    }

    /// <summary>The window is ready: the time since the exe started, in bands (once per start).</summary>
    public static void Ready()
    {
        if (!_on || _readyCounted) return;
        _readyCounted = true;
        Count("st_" + StartupBand(DateTime.UtcNow - ProcessStart));
    }

    /// <summary>The Status box first says Protected: the time since the start, in bands (once per start).</summary>
    public static void ProtectedNow()
    {
        if (!_on || _protCounted) return;
        _protCounted = true;
        Count("tp_" + ProtectedBand(DateTime.UtcNow - ProcessStart));
    }

    /// <summary>
    /// The first start of this install, with the stats on (MainWindow, where first_start is counted). Keeps the time the
    /// exe started, so the first region rule can say how long it took (<see cref="RegionRule"/>). Once: a later start changes nothing.
    /// </summary>
    public static void FirstRunNow()
    {
        if (!_on) return;
        lock (Gate) { if (_st == null || _st.FirstRun != null || _st.RegionTimed) return; _st.FirstRun = ProcessStart; }
        Save();
    }

    /// <summary>
    /// A region rule was written (Regions, any game). The first one after a first start with the stats on counts tr_ and
    /// its band of minutes since that start, once for the install (telemetry.json keeps that it was sent). An install from before
    /// 1.1.0, or one whose stats were off at its first start or before its first rule, sends nothing.
    /// </summary>
    public static void RegionRule() => RegionRule(DateTime.UtcNow);

    /// <summary>The same at <paramref name="utcNow"/> (the tests). The band counted, or null.</summary>
    public static string RegionRule(DateTime utcNow)
    {
        if (!_on) return null;
        string band;
        lock (Gate)
        {
            if (_st == null || _st.RegionTimed || _st.FirstRun is not DateTime first) return null;
            _st.RegionTimed = true;
            band = RegionBand(utcNow - first);
        }
        Count("tr_" + band);
        Save();
        return band;
    }

    /// <summary>
    /// 1.2.0. The first steps of the funnel, after the first region rule (tr_): protection first turned on and working (Status says
    /// Protected), the first Change IP that gave a new IP, the first account switch that logged in. Each is counted once per install,
    /// as its family and the band of time since the first start (<see cref="FirstBand"/>), so the server adds them up with no need
    /// to put an install's days together. The same rules as tr_: only with the stats on from the first start, and never after they
    /// were off.
    /// </summary>
    public static readonly string[] FirstSteps = { "firstprot", "firstip", "firstacc" };

    /// <summary>1.2.0. The returns: the app opened again on the 2nd day after the first start, and on the 7th day or a later one.</summary>
    public static readonly string[] BackSteps = { "back_d2", "back_d7" };

    /// <summary>A first step happened (one of <see cref="FirstSteps"/>): counted once, with its band.</summary>
    public static void First(string step) => First(step, DateTime.UtcNow);

    /// <summary>The same at <paramref name="utcNow"/> (the tests). The counter counted, or null.</summary>
    public static string First(string step, DateTime utcNow)
    {
        if (!_on || Array.IndexOf(FirstSteps, step) < 0) return null;
        string name;
        lock (Gate)
        {
            if (_st == null || _st.FirstRun is not DateTime first) return null;
            _st.Firsts ??= new();
            if (_st.Firsts.Contains(step)) return null;
            _st.Firsts.Add(step);
            name = step + "_" + FirstBand(utcNow - first);
        }
        Add(s => s.Counts, name);
        Save();
        return name;
    }

    /// <summary>
    /// The app is open on this day (at the start and every hour): the 2nd day after the first start counts back_d2, the 7th day or a
    /// later one back_d7, each once. Days are the PC's own days. A 2nd day without the app can't be told later: back_d2 is gone then.
    /// Returns what was counted.
    /// </summary>
    public static List<string> Back(DateTime localNow)
    {
        var got = new List<string>();
        if (!_on) return got;
        bool changed = false, d2 = false, d7 = false;
        lock (Gate)
        {
            if (_st == null || _st.FirstRun is not DateTime first) return got;
            _st.Firsts ??= new();
            var day = (localNow.Date - first.ToLocalTime().Date).Days;
            if (day >= 1 && !_st.Firsts.Contains(BackSteps[0])) { _st.Firsts.Add(BackSteps[0]); changed = true; d2 = day == 1; }
            if (day >= 6 && !_st.Firsts.Contains(BackSteps[1])) { _st.Firsts.Add(BackSteps[1]); changed = true; d7 = true; }
        }
        if (d2) { Count("back_d2"); got.Add(BackSteps[0]); }
        if (d7) { Count("back_d7"); got.Add(BackSteps[1]); }
        if (changed) Save();
        return got;
    }

    /// <summary>
    /// A crash that closes the app (AppDomain.UnhandledException): counted and saved at once, so the next start sends it. Its type and
    /// place go with the errors as "Fatal_" + type, never the message.
    /// </summary>
    public static void Fatal(Exception ex)
    {
        if (!_on || ex == null) return;
        Count("crash");
        Error(ex, "Fatal_");
        Save();
    }

    // Scroll: the furthest each visit to a screen got, counted when the screen closes
    static double _scrollMax = -1;

    static void OnScroll(object sender, ScrollChangedEventArgs e)
    {
        if (!_on || !ReferenceEquals(sender, Application.Current?.MainWindow) || e.OriginalSource is not ScrollViewer sv || sv.ScrollableHeight < 20) return;
        lock (Gate) _scrollMax = Math.Max(_scrollMax, Math.Clamp(sv.VerticalOffset / sv.ScrollableHeight, 0, 1));
    }

    static void ScrollDone(string screen)
    {
        double max;
        lock (Gate) { max = _scrollMax; _scrollMax = -1; }
        if (screen != null && max >= 0) Count($"scl_{screen}_{ScrollBand(max)}");
    }

    /// <summary>
    /// The settings changed from their factory value, by name (README > Telemetry lists them): only on/off settings and the mode,
    /// never a text, a path or a list. The tests check it against worker/stats/contract.json, which the Worker reads.
    /// </summary>
    public static readonly string[] SettingNames =
    {
        "GameMode", "SteamOnEgress", "KeepPcOffPhone", "RequireGoodLink", "CheckUpdates", "SteamSilent", "SteamOffline", "StreamerMode",
        "AutoStreamer", "AutoQuery", "CleanupOnExit", "CloseToTray", "AutoJoinFollowed", "SwitchIp", "SwitchAccount", "SwitchRejoin",
        "SwitchOpenWith", "CommandSounds", "AutoModeByQuality", "NoPhone", "Mode", "ProtectOnStart", "UseWithProtectionOff",
        "TestVersions",
    };

    /// <summary>The names in SettingNames whose value in <paramref name="now"/> differs from <paramref name="factory"/> (a new Settings).</summary>
    public static List<string> Changed(object now, object factory)
    {
        var list = new List<string>();
        if (now == null || factory == null) return list;
        foreach (var n in SettingNames)
        {
            var p = now.GetType().GetProperty(n);
            if (p == null || (p.PropertyType != typeof(bool) && p.PropertyType != typeof(string))) continue;
            if (!Equals(p.GetValue(now), p.GetValue(factory))) list.Add(n);
        }
        return list;
    }

    static Func<List<string>> _settings;
    public static void SettingsFrom(Func<List<string>> changed) => _settings = changed;

    /// <summary>Days the app was open in the last 7 (today too), from the days kept in telemetry.json (only the last 7, never sent).</summary>
    public static int ActiveDays(IEnumerable<string> days, DateTime utcNow)
    {
        var from = utcNow.Date.AddDays(-6);
        return days?.Select(d => DateTime.TryParse(d, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out var x) ? x.Date : DateTime.MinValue)
            .Where(x => x >= from && x <= utcNow.Date).Distinct().Count() ?? 0;
    }

    static void MarkActive(State st, DateTime utcNow) => st.Active = ActiveWith(st.Active, utcNow);

    /// <summary>
    /// The days active with today in them, the last 7, as a new list (<paramref name="days"/> isn't changed). Each send marks today
    /// first; See what is sent uses the same list without saving it (in the first minutes after midnight
    /// UTC the preview counted one day less than the report that went out).
    /// </summary>
    public static List<string> ActiveWith(IEnumerable<string> days, DateTime utcNow)
    {
        var list = (days ?? Array.Empty<string>()).ToList();
        var today = utcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        if (!list.Contains(today)) list.Add(today);
        return list.Where(d => ActiveDays(new[] { d }, utcNow) == 1).TakeLast(7).ToList();
    }

    // The environment: once a day, in its own report with no ID (worker/stats /v1/env keeps only counts per day)
    static PhoneInfo _phoneEnv;
    static Func<(double Width, double Scale)> _window;
    /// <summary>The phone for the day's environment report, only while stats are on.</summary>
    public static void Phone(PhoneInfo p) { if (_on && p?.Ready == true) _phoneEnv = p; }
    public static void WindowFrom(Func<(double, double)> w) => _window = w;

    static readonly Dictionary<string, string> Brands = new(StringComparer.OrdinalIgnoreCase)
    {
        ["samsung"] = "samsung", ["google"] = "google", ["xiaomi"] = "xiaomi", ["redmi"] = "xiaomi", ["poco"] = "xiaomi", ["oneplus"] = "oneplus",
        ["motorola"] = "motorola", ["oppo"] = "oppo", ["realme"] = "realme", ["vivo"] = "vivo", ["huawei"] = "huawei", ["honor"] = "honor",
        ["nothing"] = "nothing", ["sony"] = "sony", ["asus"] = "asus", ["nokia"] = "nokia", ["hmd"] = "nokia", ["zte"] = "zte", ["tcl"] = "tcl",
    };

    /// <summary>The phone's brand from a short list (never the model); anything else is "other".</summary>
    public static string BrandOf(string b) => string.IsNullOrWhiteSpace(b) ? null : Brands.GetValueOrDefault(b.Trim(), "other");
    /// <summary>Android's main version ("14", "8.1.0" is 8), or null.</summary>
    public static string AndroidOf(string v) => int.TryParse((v ?? "").Split('.')[0].Trim(), out var n) && n >= 4 && n <= 40 ? n.ToString() : null;
    public static string WindowBand(double w) => w <= 0 ? null : w < 1100 ? "s" : w < 1500 ? "m" : "l";
    public static string ScaleBand(double s) => s <= 0 ? null : s < 1.13 ? "100" : s < 1.38 ? "125" : s < 1.63 ? "150" : "175p";
    public static string NetOf(string n) => n is "5G" or "4G" or "3G" or "2G" ? n.ToLowerInvariant() : null;

    /// <summary>The environment report's body: no ID, no country, nothing that is in the daily report.</summary>
    public static string EnvBody(string lang, double width, double scale, int build, PhoneInfo phone, bool dev)
    {
        var l = (lang ?? "").ToLowerInvariant();
        return JsonSerializer.Serialize(new
        {
            v = 1, app = Updater.Clean(AppInfo.Version.Split('+')[0]), lang = Regex.IsMatch(l, "^[a-z]{2,3}$") ? l : null,
            win = WindowBand(width), scale = ScaleBand(scale), build = build is >= 10000 and <= 99999 ? build : (int?)null,
            brand = BrandOf(phone?.Brand), android = AndroidOf(phone?.Android), net = NetOf(phone?.NetType), dev,
        });
    }

    /// <summary>Once a UTC day. <paramref name="late"/> (the hourly tick): even before the phone is read, so a day without a phone still counts.</summary>
    static async Task SendEnv(bool late)
    {
        try
        {
            var today = DateTime.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            bool dev;
            lock (Gate) { if (!_on || _st == null || _st.EnvDay == today) return; dev = Dev || _st.Mine; }
            if (_phoneEnv == null && !late) return;
            var (w, s) = _window != null ? _window() : (0, 0);
            var body = EnvBody(System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, w, s, Environment.OSVersion.Version.Build, _phoneEnv, dev);
            if (await Post(body, TimeSpan.FromSeconds(8), Url + "/env")) lock (Gate) { _st.EnvDay = today; try { Store.Save(File_, _st); } catch { } }
        }
        catch (Exception ex) { NotSent(Url + "/env", Kind(ex)); }
    }

    // "Did it work with your phone?" (PhoneAsk): its own request with no ID and no country, only while the stats are on

    /// <summary>The phones already asked about here (PhoneFacts.Key). Empty with the stats off: the line never shows then.</summary>
    public static IReadOnlyList<string> PhonesAsked()
    {
        lock (Gate) return _on && _st != null ? _st.PhoneAsked.ToList() : new List<string>();
    }

    /// <summary>
    /// Not asked again for this phone and way of connecting: Yes or Not now (<paramref name="ok"/> true or null) for good, No until
    /// it works (PhoneAsk.Due). At most 20 kept, the oldest go first.
    /// </summary>
    public static void PhoneAskedFor(PhoneFacts f, bool? ok = null)
    {
        if (f == null) return;
        var key = PhoneAsk.AskedKey(f, ok);
        lock (Gate)
        {
            if (_st == null) return;
            if (!_st.PhoneAsked.Contains(key)) _st.PhoneAsked.Add(key);
            while (_st.PhoneAsked.Count > 20) _st.PhoneAsked.RemoveAt(0);
            try { Store.Save(File_, _st); } catch { }
        }
    }

    /// <summary>The answer, to POST /v1/phone. False with the stats off or when it didn't get there (then it can be asked again).</summary>
    public static async Task<bool> SendPhone(PhoneFacts f, bool ok, string step)
    {
        if (f == null) return false;
        bool dev;
        lock (Gate) { if (!_on || _st == null) return false; dev = Dev || _st.Mine; }
        try { return await Post(PhoneAsk.Body(f, ok, step, dev), TimeSpan.FromSeconds(8), Url + "/phone").ConfigureAwait(false); }
        catch (Exception ex) { NotSent(Url + "/phone", Kind(ex)); return false; }
    }

    /// <summary>
    /// This install has a stats ID (what <see cref="Forget"/> deletes by). None when the stats were never on here (Don't send at the
    /// first start): then Delete my stats has nothing to delete and makes no new ID. Only reads; with the stats off, from the file.
    /// </summary>
    public static bool HasId()
    {
        if (!_canRun) return false;
        lock (Gate) return IdShape.IsMatch((_st ?? Store.Load(File_, () => new State())).Id ?? "");
    }

    /// <summary>
    /// Settings > Delete my stats: the server deletes everything kept under this install's ID (POST /v1/forget), then the app
    /// starts over with a new ID and nothing waiting. False when the server couldn't be reached (nothing changes here then).
    /// </summary>
    public static async Task<bool> Forget()
    {
        if (!_canRun) return false;
        string id;
        // With the stats off the state is still on the disk (the ID is kept): deleting works the same, it is the user's own request
        lock (Gate) { _st ??= Store.Load(File_, () => new State()); id = _st.Id; }
        if (!IdShape.IsMatch(id ?? "")) return true;   // never turned on here: no ID, nothing kept on the server or here
        // A report or signal still on its way with this ID would land after the delete and stay on the server under the old ID.
        // No new one starts from here on, and the ones on their way are waited for (10 s at most; else nothing changes, try again).
        Interlocked.Exchange(ref _forgetting, 1);
        try
        {
            for (var i = 0; i < ForgetWaitSteps && Volatile.Read(ref _inFlight) > 0; i++) await Task.Delay(100).ConfigureAwait(false);
            if (Volatile.Read(ref _inFlight) > 0) { Log.Warn("Delete my stats: a report was still on its way after 10 s; nothing was deleted, try again."); return false; }
            if (!await Post(ForgetBody(id), TimeSpan.FromSeconds(8), Url + "/forget", always: true)) return false;
        }
        catch { return false; }
        finally { Interlocked.Exchange(ref _forgetting, 0); }
        lock (Gate)
        {
            _st.Clicks ??= new(); _st.Counts ??= new(); _st.Errors ??= new(); _st.Heat ??= new(); _st.Screens ??= new(); _st.Paths ??= new();
            _st.Id = null; _st.Install = false;
            NewId(_st);
            _st.Clicks.Clear(); _st.Counts.Clear(); _st.Errors.Clear(); _st.Heat.Clear(); _st.Screens.Clear(); _st.Paths.Clear(); _st.Active?.Clear();
            _st.Minutes = 0;
            // Nothing from the old ID's reports carries on (the best link seen, the extras already sent today)
            _st.BestLink = null; _st.ExtrasDay = null; _st.ExtrasSig = null;
            _st.FirstDay = DateTime.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            // Nor the old install's age: the first-time steps and the days back were counted from it, which tied the new ID to the old one
            _st.FirstRun = null; _st.RegionTimed = true;
            // The new ID only counts once telemetry.json says it; until then nothing is sent (IdUnsaved)
            _idUnsaved = true;
            SaveNewId();
        }
        return true;
    }

    // Delete my stats made a new ID that telemetry.json doesn't hold yet. A start now would read the old ID back
    // and send under it again, so nothing is sent until a save of the new one reads back.
    static bool _idUnsaved;

    /// <summary>After Delete my stats: the new stats ID couldn't be saved on this PC yet, so no report goes out until it is.</summary>
    public static bool IdUnsaved => _idUnsaved;

    /// <summary>Saves the new ID and reads it back. True once telemetry.json holds it (and clears <see cref="IdUnsaved"/>).</summary>
    static bool SaveNewId()
    {
        lock (Gate)
        {
            if (!_idUnsaved) return true;
            if (_st == null) return false;
            try { Write(File_, _st, true); } catch { }
            // One read, not Peek's 2 s of tries: a send can ask from the window's thread
            try { _idUnsaved = !(Store.TryParse(File.ReadAllText(File_, Encoding.UTF8), out State back) && back.Id == _st.Id); } catch { }
            return !_idUnsaved;
        }
    }

    public static void Click(string name) { if (name == null || !NotCounted.Contains(name)) Add(s => s.Clicks, name); }

    /// <summary>
    /// Buttons never counted under the stats ID: sending, voting on and deleting feature ideas. How many of each a stats ID made
    /// in a day, next to the ideas and votes of that day, would tie the ideas ID to the stats ID (README, Feature ideas).
    /// Opening the panel (Ideas_Click) is still counted. The same for the Report a problem form: its Review and Send, and the
    /// buttons of its second step (Show technical details, View diagnostic files, Back), which say a report was being checked, are
    /// never counted, so a report on the server can't be lined up with a stats ID's day (opening the form, ReportProblem_Click, is).
    /// </summary>
    public static readonly IReadOnlySet<string> NotCounted = new HashSet<string>(StringComparer.Ordinal)
        { "IdeaSend_Click", "IdeaVote_Click", "IdeasForget_Click", "FeedbackNext_Click", "FeedbackSend_Click",
          "FeedbackDetails_Click", "FeedbackOpenZip_Click", "FeedbackBack_Click" };
    public static void Count(string name, int by = 1) => Add(s => s.Counts, name, by);

    static void Add(Func<State, Dictionary<string, int>> pick, string name, int by = 1)
    {
        if (!_on || name == null || !Name.IsMatch(name)) return;
        lock (Gate) { if (_st == null) return; var d = pick(_st); d[name] = d.GetValueOrDefault(name) + by; }
    }

    /// <summary>The exception's type and the first place in the app's own code, never its message (it can hold an IP or a name).</summary>
    public static void Error(Exception ex) => Error(ex, "");

    static void Error(Exception ex, string prefix)
    {
        if (!_on || ex == null) return;
        var (type, where) = ErrorKey(ex, prefix);
        Summary(type, where);
    }

    /// <summary>
    /// An error's type and place as the stats keep them: the type of the innermost exception and the first method of the app's own code
    /// ("unknown" without one), never the message. 1.1.2: a DLL that couldn't load adds its file name, without a folder
    /// ("unknown|wpfgfx_cor3.dll"), so the dashboard says which one.
    /// </summary>
    public static (string Type, string At) ErrorKey(Exception ex, string prefix = "")
    {
        var dll = CrashReport.DllName(ex);
        ex = ex.GetBaseException();
        var at = new StackTrace(ex).GetFrames()?.Select(f => f.GetMethod())
            .FirstOrDefault(m => m?.DeclaringType?.Namespace?.StartsWith("SRT", StringComparison.Ordinal) == true);
        var where = at == null ? "unknown" : $"{at.DeclaringType!.Name}.{at.Name}";
        if (dll != null) where += "|" + dll;
        return (prefix + ex.GetType().Name, where);
    }

    /// <summary>
    /// 1.1.2: one more of an error, a crash or a stuck window, by type and place (made safe here: letters, digits and a few signs;
    /// 48 and 120 at most). Only the summary of a crash report goes this way, never its text.
    /// </summary>
    public static void Summary(string type, string where)
    {
        if (!_on || string.IsNullOrEmpty(type)) return;
        type = Regex.Replace(type, @"[^A-Za-z0-9_]", "");
        where = Regex.Replace(string.IsNullOrEmpty(where) ? "unknown" : where, @"[^A-Za-z0-9_.<>`|+-]", "");
        if (type.Length > 48) type = type[..48];
        if (where.Length > 120) where = where[..120];
        if (type.Length == 0 || where.Length == 0) return;
        lock (Gate)
        {
            if (_st == null) return;
            var key = type + "@" + where;
            if (!_st.Errors.TryGetValue(key, out var e)) { if (_st.Errors.Count >= 30) return; _st.Errors[key] = e = new ErrorItem { Type = type, At = where }; }
            e.N++;
        }
    }

    // A button's or menu item's Click handler is a method name in the code ("ChangeIp_Click"): that is what gets counted.
    static readonly PropertyInfo Handlers = typeof(UIElement).GetProperty("EventHandlersStore", BindingFlags.Instance | BindingFlags.NonPublic);

    static void OnClick(object sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(sender, e.Source) || sender is not UIElement el) return;
        try
        {
            var name = HandlerOf(el, e.RoutedEvent) ?? (el is FrameworkElement fe && Name.IsMatch(fe.Name ?? "") ? fe.Name : null);
            if (name != null) Click(name);
        }
        catch { }
    }

    /// <summary>The element's own handler for this event, by its method name (the one the buttons list counts), or null.</summary>
    static string HandlerOf(UIElement el, RoutedEvent ev)
    {
        var store = Handlers?.GetValue(el);
        var get = store?.GetType().GetMethod("GetRoutedEventHandlers", BindingFlags.Instance | BindingFlags.Public);
        var list = get?.Invoke(store, new object[] { ev }) as RoutedEventHandlerInfo[];
        return list?.Select(h => h.Handler.Method.Name).FirstOrDefault(n => Name.IsMatch(n));
    }

    /// <summary>A button's Click handler (what the demo's --mapa puts in ui-map.js), or null: a button with none isn't on the map.</summary>
    public static string ClickHandler(ButtonBase b)
    {
        try { return HandlerOf(b, ButtonBase.ClickEvent); } catch { return null; }
    }

    /// <summary>A file that can't be written (locked by an antivirus, a link) never stops the app: the stats wait for the next save.</summary>
    static void Save(bool newDay = false, bool throttled = false)
    {
        if (!_on) return;
        lock (Gate)
        {
            if (_st == null) return;
            var now = DateTime.UtcNow;
            _st.Minutes += Elapsed(_since, now);
            if (_visible && _screen != null && _screenSince != default) _st.Screens[_screen] = _st.Screens.GetValueOrDefault(_screen) + Elapsed(_screenSince, now);
            _screenSince = now;
            _since = now;
            // Moving between pages counts at once but writes at most once a minute: it wrote telemetry.json on every page opened
            if (!WriteNow(throttled, _wroteAt, now)) return;
            _wroteAt = now;
            try { Write(File_, _st, newDay); }
            catch (Exception ex) { Log.Warn("Could not save telemetry.json: " + ex.Message); }
        }
    }

    static DateTime _wroteAt;

    /// <summary>
    /// Minutes since the last save, as counted: never below 0 (the clock set back took minutes away) and never past 65 (saves come at
    /// least every hour while the app is open, so more is the clock set forward or the PC asleep, not use).
    /// </summary>
    public static double Elapsed(DateTime fromUtc, DateTime nowUtc) => Math.Clamp((nowUtc - fromUtc).TotalMinutes, 0, 65);

    /// <summary>The time since the last report; one "sent" in the future (the clock was ahead then) counts as long ago, not as just now.</summary>
    static TimeSpan SinceSent(DateTime lastSentUtc, DateTime nowUtc) => nowUtc >= lastSentUtc ? nowUtc - lastSentUtc : TimeSpan.MaxValue;

    /// <summary>A save writes the file: always, unless it is a page move (<paramref name="throttled"/>) less than a minute after the last write.</summary>
    public static bool WriteNow(bool throttled, DateTime wroteAtUtc, DateTime nowUtc) => !throttled || !AppClock.Within(wroteAtUtc, nowUtc, TimeSpan.FromMinutes(1));

    /// <summary>On a new day it's saved twice, so telemetry.json.prev doesn't keep the day before's ID either.</summary>
    static void Write(string file, State st, bool newDay)
    {
        Store.Save(file, st);
        if (newDay) Store.Save(file, st);
    }

    /// <summary>
    /// List sizes go out in rough bands (0, 1, 2 to 5, 6 to 20, 21 to 100, more), never the exact number, so a list's size
    /// can't tie one day's report to the next.
    /// </summary>
    public static int Band(int n) => n <= 1 ? Math.Max(0, n) : n <= 5 ? 2 : n <= 20 ? 6 : n <= 100 ? 21 : 101;

    /// <summary>
    /// The report when the app closes. Without it a session's minutes and clicks only went out at the next start, so someone who
    /// opened the app once was counted with 0 minutes (all 5 real install-days of late Oct. 2026 had 0). Not within 10 minutes of
    /// the last report (the server refuses those; that little waits for the next start), and not with nothing new.
    /// </summary>
    public static bool SendAtClose(DateTime lastSentUtc, DateTime nowUtc, double minutes, int clicks, int counts) =>
        SinceSent(lastSentUtc, nowUtc) >= Gap && (minutes >= 1 || clicks > 0 || counts > 0);

    /// <summary>The server's limit: one report per install every 10 minutes, and one more inside them marked exit.</summary>
    public static readonly TimeSpan Gap = TimeSpan.FromMinutes(10);
    /// <summary>How often a report goes out while the app is open (and something is new).</summary>
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(30);

    /// <summary>
    /// The report while the app is open (the 5-minute tick): every 30 minutes when something is new, and on a new UTC day or after
    /// 24 hours anyway. Never inside the server's 10 minutes.
    /// </summary>
    public static bool Periodic(DateTime lastSentUtc, DateTime nowUtc, double minutes, int clicks, int counts) =>
        SinceSent(lastSentUtc, nowUtc) is var since && since >= Gap && (nowUtc.Date != lastSentUtc.Date || since >= TimeSpan.FromHours(24)
            || (since >= Every && (minutes >= 1 || clicks > 0 || counts > 0)));

    /// <summary>
    /// At close, sleep or sign-out: a normal report 10 minutes or more after the last, or one marked exit inside them (the server takes
    /// one), so a 5-minute session isn't lost. Nothing when nothing is new.
    /// </summary>
    public static (bool Go, bool Exit) AtClose(DateTime lastSentUtc, DateTime nowUtc, double minutes, int clicks, int counts)
    {
        var news = minutes >= 1 || clicks > 0 || counts > 0;
        if (!news) return (false, false);
        return nowUtc - lastSentUtc >= Gap ? (true, false) : (true, true);
    }

    /// <summary>Same as worker/stats MAX_MINUTES.</summary>
    public const int MaxMinutes = 24 * 60;

    /// <summary>
    /// What one report takes, under the server's caps (150 buttons, 100 counters, 30 errors, 300 heat cells,
    /// 16 KB), so the server never cuts what the app then takes as sent. The rest waits for the next report.
    /// </summary>
    public const int MaxClicks = 140, MaxCounts = 90, MaxErrors = 30, MaxHeat = 250, MaxBody = 14_000;

    /// <summary>One report's fields (Body). The same names as worker/stats/src/index.js reads.</summary>
    public sealed class Report
    {
        public string Id, App, Os, Mode, Link, Age, Data;
        public int Minutes;
        public bool Dev, Exit, Install;
        public int? Active7;
        public Dictionary<string, int> Clicks = new(), Counts = new(), Heat = new(), Screens = new(), Paths = new();
        public List<ErrorItem> Errors = new();
        public List<string> Settings, Regions;
    }

    static readonly JsonSerializerOptions BodyJson = new() { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    /// <summary>The JSON the server gets (tests/TelemetryTests.cs checks it against worker/stats/test/app-report.json, which the Worker's tests send through).</summary>
    public static string Body(Report r) => JsonSerializer.Serialize(new
    {
        v = 1, id = r.Id, idk = r.Install ? "install" : null, app = r.App, os = r.Os,
        mode = r.Mode, link = r.Link, minutes = r.Minutes, dev = r.Dev, exit = r.Exit ? true : (bool?)null, clicks = r.Clicks, counts = r.Counts,
        errors = r.Errors.Select(x => new { type = x.Type, at = x.At, n = x.N }),
        heat = r.Heat.Select(x => { var k = x.Key.Split('|'); return new object[] { k[0], k[1], k[2], x.Value }; }),
        screens = r.Screens, paths = r.Paths, age = r.Age, active7 = r.Active7, settings = r.Settings, regions = r.Regions, data = r.Data,
    }, BodyJson);

    /// <summary>
    /// The body within MaxBody bytes: the heat map is halved first (its biggest part), then the buttons and the counters. What is
    /// left out of <paramref name="r"/> stays on the PC for the next report (Sent only takes away what went).
    /// </summary>
    public static string Fit(Report r, params string[] keepCounts)
    {
        var body = Body(r);
        var keep = new HashSet<string>(keepCounts ?? Array.Empty<string>());
        for (var i = 0; i < 40 && Encoding.UTF8.GetByteCount(body) > MaxBody; i++)
        {
            if (r.Heat.Count > 0) r.Heat = r.Heat.OrderByDescending(x => x.Value).Take(r.Heat.Count / 2).ToDictionary(x => x.Key, x => x.Value);
            else if (r.Clicks.Count > 10) r.Clicks = r.Clicks.Take(r.Clicks.Count / 2).ToDictionary(x => x.Key, x => x.Value);
            else if (r.Counts.Count > keep.Count + 10) r.Counts = r.Counts.Where(x => keep.Contains(x.Key)).Concat(r.Counts.Where(x => !keep.Contains(x.Key)).Take((r.Counts.Count - keep.Count) / 2)).ToDictionary(x => x.Key, x => x.Value);
            else if (r.Errors.Count > 5) r.Errors = r.Errors.Take(r.Errors.Count / 2).ToList();
            else break;
            body = Body(r);
        }
        return body;
    }

    /// <summary>The list sizes, regions, settings, age, days active and data band: sent on a new UTC day or when they changed.</summary>
    public static bool ExtrasDue(string lastDay, string lastSig, string today, string sig) => lastDay != today || lastSig != sig;

    /// <summary>
    /// What ExtrasDue compares, kept only in telemetry.json. The install ID is part of it, so after Delete my stats the new ID's
    /// first report carries the extras (and its install mark, idk) again the same day; without it the new ID had none until midnight.
    /// </summary>
    public static string ExtrasSig(string id, IDictionary<string, int> bands, IEnumerable<string> regions, IEnumerable<string> settings, string age, int? active7, string data) =>
        id + "|" + string.Join(";", (bands ?? new Dictionary<string, int>()).OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => $"{x.Key}={x.Value}"))
        + "|" + string.Join(",", (regions ?? Enumerable.Empty<string>()).OrderBy(x => x, StringComparer.Ordinal))
        + "|" + string.Join(",", (settings ?? Enumerable.Empty<string>()).OrderBy(x => x, StringComparer.Ordinal))
        + $"|{age}|{active7}|{data}";

    sealed record Snapshot(string Body, Dictionary<string, int> Clicks, Dictionary<string, int> Counts, List<ErrorItem> Errors, int Minutes,
        Dictionary<string, int> Heat, Dictionary<string, int> Screens, Dictionary<string, int> Paths, string ExtrasDay, string ExtrasSig);

    /// <summary>What the window says at send time: the mode, the phone link, list sizes, settings changed, regions and red Checks rows.</summary>
    sealed record Inputs(string Mode, string Link, Dictionary<string, int> Sizes, List<string> Changed, List<string> Regions, List<string> Red);

    /// <summary>Asks the window (each part on its own: one that throws only leaves its part out).</summary>
    static Inputs Gather()
    {
        (string mode, string link, Dictionary<string, int> sizes) = (null, null, null);
        try { if (_now != null) (mode, link, sizes) = _now(); } catch { }
        List<string> changed = null, regions = null, red = null;
        try { changed = _settings?.Invoke()?.Where(SettingNames.Contains).ToList(); } catch { }
        try { red = RedChecks(_redChecks?.Invoke()); } catch { }
        try { regions = _regions?.Invoke()?.Where(r => r != null && RegionCodeShape.IsMatch(r)).Distinct().Take(60).ToList(); } catch { }
        return new(mode, link, sizes, changed, regions, red);
    }

    /// <summary>The window's thread or not (the mode and list sizes are plain fields): the install ID, the minutes so far and the body.</summary>
    static Snapshot Build(bool exit = false)
    {
        lock (Gate) MarkActive(_st, DateTime.UtcNow);   // the app can stay open past midnight (UTC)
        Save();
        var input = Gather();
        lock (Gate)
        {
            // The server takes at most a day of minutes in one report (more is refused, not stored). More than that waiting
            // here is from days without a report: the rest is dropped instead of piling up.
            if (_st.Minutes > MaxMinutes) _st.Minutes = MaxMinutes;
            return Compose(_st, input, exit, _st.Minutes, _st.Screens, DateTime.UtcNow);
        }
    }

    /// <summary>
    /// The report from what is waiting in <paramref name="st"/> (read only: nothing in it changes), the window's
    /// <paramref name="input"/>, the minutes and the minutes per screen. Build sends it; See what is sent shows it, so what
    /// Settings shows is made by the same code that makes what goes out.
    /// </summary>
    /// <param name="active">The days active to count, when not st.Active (the preview's, with today marked as a send marks it).</param>
    static Snapshot Compose(State st, Inputs input, bool exit, double minutes, Dictionary<string, double> screens, DateTime utcNow, List<string> active = null)
    {
        var today = utcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var first = DateTime.TryParse(st.FirstDay, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out var fd) ? fd : utcNow;
        var r = new Report
        {
            Id = st.Id, App = Updater.Clean(AppInfo.Version.Split('+')[0]), Os = Environment.OSVersion.Version.ToString(), Mode = input.Mode,
            Link = BestLink(st.BestLink, input.Link), Minutes = (int)Math.Round(minutes), Dev = Dev || st.Mine, Exit = exit,
            Errors = (st.Errors ?? new()).Values.Take(MaxErrors).Select(x => new ErrorItem { Type = x.Type, At = x.At, N = x.N }).ToList(),
            // beta.9: the server takes 300 heat cells, 12 screens and 60 moves a report; the rest waits for the next one
            Heat = (st.Heat ?? new()).OrderByDescending(x => x.Value).Take(MaxHeat).ToDictionary(x => x.Key, x => x.Value),
            Screens = (screens ?? new()).Where(x => x.Value >= 1).Take(12).ToDictionary(x => x.Key, x => (int)Math.Min(MaxMinutes, Math.Floor(x.Value))),
            Paths = (st.Paths ?? new()).Take(60).ToDictionary(x => x.Key, x => x.Value),
            Clicks = (st.Clicks ?? new()).Take(MaxClicks).ToDictionary(x => x.Key, x => x.Value),
        };
        // A state at send time, first in the counters so they always fit: the red Checks rows (every report) and, once a day or
        // when they change, the list sizes in bands with the regions, settings, age, days active and data band
        var states = new Dictionary<string, int>();
        foreach (var k in input.Red ?? new()) states[k] = 1;
        var bands = (input.Sizes ?? new()).ToDictionary(x => x.Key, x => Band(x.Value));
        var age = AgeBand((int)(utcNow.Date - first.Date).TotalDays);
        var active7 = ActiveDays(active ?? st.Active, utcNow);
        var data = st.DataBytes > 0 && st.DataDay == today ? DataBand(st.DataBytes) : null;
        var sig = ExtrasSig(st.Id, bands, input.Regions, input.Changed, age, active7, data);
        var extras = ExtrasDue(st.ExtrasDay, st.ExtrasSig, today, sig);
        if (extras)
        {
            foreach (var (k, v) in bands) states[k] = v;
            r.Install = true; r.Age = age; r.Active7 = active7; r.Settings = input.Changed; r.Regions = input.Regions; r.Data = data;
        }
        var counts = (st.Counts ?? new()).Where(x => !states.ContainsKey(x.Key)).Take(Math.Max(0, MaxCounts - states.Count)).ToDictionary(x => x.Key, x => x.Value);
        r.Counts = states.Concat(counts).ToDictionary(x => x.Key, x => x.Value);
        var body = Fit(r, states.Keys.ToArray());
        // Sent takes away only what went: the counters without the states, and what Fit kept
        var sentCounts = r.Counts.Where(x => counts.ContainsKey(x.Key)).ToDictionary(x => x.Key, x => x.Value);
        return new Snapshot(body, r.Clicks, sentCounts, r.Errors, r.Minutes, r.Heat, r.Screens, r.Paths, extras ? today : null, extras ? sig : null);
    }

    /// <summary>What Settings > Privacy > See what is sent shows: each body as it would go now, and when the last report went.</summary>
    /// <param name="On">The stats are on (off: nothing goes, these are what would).</param>
    /// <param name="Report">The report (20 s after the start, every 30 minutes when something is new, before sleep and at close).</param>
    /// <param name="Live">The 15-minute signal.</param>
    /// <param name="Env">The setup report (once a UTC day, no ID and no country).</param>
    /// <param name="LastSent">When the server last took a report, UTC; null before the first.</param>
    public sealed record Preview(bool On, string Report, string Live, string Env, DateTime? LastSent);

    /// <summary>
    /// The next sends as they would go out now, made by the same code as the real ones (Compose, LiveBody, EnvBody), and
    /// nothing changes: nothing is saved, counted, marked sent or sent. With the stats off, from what telemetry.json keeps (off counts
    /// nothing new) and the window as it is now. Null before the notice was answered, in the demo and in the recording build.
    /// </summary>
    public static Preview NextSends()
    {
        if (!_canRun) return null;
        var input = Gather();
        (string screen, bool cs2, bool prot, bool tray) live = (null, false, false, false);
        try { if (_liveNow != null) live = _liveNow(); } catch { }
        (double w, double sc) = (0, 0);
        try { if (_window != null) (w, sc) = _window(); } catch { }
        var now = DateTime.UtcNow;
        lock (Gate)
        {
            var on = _on;
            var st = _st ?? Store.Load(File_, () => new State());
            // while on, the minutes since the last save are part of the next report (Build saves them first)
            var minutes = Math.Min(MaxMinutes, st.Minutes + (on && _since != default ? Elapsed(_since, now) : 0));
            var screens = new Dictionary<string, double>(st.Screens ?? new());
            if (on && _visible && _screen != null && _screenSince != default) screens[_screen] = screens.GetValueOrDefault(_screen) + Elapsed(_screenSince, now);
            // A send marks today active before it composes; the preview counts the same days, on a copy
            var report = Compose(st, input, false, minutes, screens, now, ActiveWith(st.Active, now)).Body;
            var dev = Dev || st.Mine;
            var liveBody = LiveBody(st.Id, input.Mode, input.Link, live.screen, live.cs2, live.prot, live.tray, dev);
            var env = EnvBody(System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, w, sc, Environment.OSVersion.Version.Build, _phoneEnv, dev);
            return new Preview(on, report, liveBody, env, st.LastSent == default ? null : st.LastSent);
        }
    }

    /// <summary>
    /// The demo's See what is sent (the demo sends nothing and keeps no stats): an example install, 3 days old, with a few clicks and
    /// counters, through the same Compose, LiveBody and EnvBody, and the demo window's mode and lists (<paramref name="now"/>).
    /// </summary>
    public static Preview DemoSends(Func<(string, string, Dictionary<string, int>)> now)
    {
        var utc = DateTime.UtcNow;
        (string mode, string link, Dictionary<string, int> sizes) = (null, null, null);
        try { if (now != null) (mode, link, sizes) = now(); } catch { }
        var st = new State
        {
            Id = "0123456789abcdef0123456789abcdef", Install = true, Minutes = 14, FirstDay = utc.AddDays(-3).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            Active = new() { utc.AddDays(-3).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), utc.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) },
            Clicks = new() { ["ChangeIp_Click"] = 2, ["RegionsClosest_Click"] = 1 },
            Counts = new() { ["app_start"] = 1, ["start_hand"] = 1, ["st_1_2"] = 1, ["tp_10_30"] = 1, ["ip_changed"] = 2, ["chgt_10_20"] = 2 },
            Screens = new() { ["connection"] = 9, ["regions"] = 5 }, Paths = new() { ["connection>regions"] = 1 },
            LastSent = utc.AddMinutes(-12),
        };
        var input = new Inputs(mode, link, sizes, new() { "CloseToTray" }, new() { "fra", "mad" }, new());
        var report = Compose(st, input, false, st.Minutes, st.Screens, utc).Body;
        return new Preview(true, report, LiveBody(st.Id, mode, link, "settings", false, true, false, false),
            EnvBody(System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, 1240, 1, Environment.OSVersion.Version.Build, null, false), st.LastSent);
    }

    /// <summary>
    /// 1.1.2: a crash report the person chose to send (Send on the question at the start), to POST /v1/crash. It goes whether the usage
    /// stats are on or off (the person just said yes to this one), with no install ID. False when it didn't get there.
    /// </summary>
    public static async Task<bool> SendCrash(string body)
    {
        try { return await Post(body, TimeSpan.FromSeconds(20), Url + "/crash", always: true).ConfigureAwait(false); }
        catch (Exception ex) { Log.Warn("The crash report couldn't be sent: " + ex.Message); return false; }
    }

    /// <summary>No await comes back to the window's thread, so the close can wait for it.</summary>
    static async Task<bool> Post(string body, TimeSpan timeout, string url = null, bool always = false)
    {
        url ??= Url;
        if (!_on && !always) return false;   // turned off (or handed over): nothing goes out, whichever path asked
        if (always) return await PostNow(body, timeout, url).ConfigureAwait(false);   // Delete my stats and the crash report carry no stats ID to wait for
        // Counted on its way before Delete my stats is looked at, so Forget either sees it and waits, or it sees Forget and doesn't go
        Interlocked.Increment(ref _inFlight);
        try
        {
            if (Volatile.Read(ref _forgetting) == 1) return false;   // Delete my stats is on: nothing under the old ID now
            if (_idUnsaved && !SaveNewId()) return false;   // the new ID isn't on the disk yet (tried again each time)
            return await PostNow(body, timeout, url).ConfigureAwait(false);
        }
        finally { Interlocked.Decrement(ref _inFlight); }
    }

    // B7: reports, live signals and environment reports on their way (they carry the stats ID), and Delete my stats running
    static int _inFlight, _forgetting;
    /// <summary>How long Delete my stats waits for those on their way, in steps of 100 ms (the tests shorten it).</summary>
    static int ForgetWaitSteps = 100;

    static async Task<bool> PostNow(string body, TimeSpan timeout, string url)
    {
        if (TestSend != null) return await TestSend(url, body).ConfigureAwait(false);
        // No redirects: a 307 or 308 would send the report, with the stats ID, again to wherever it points
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }, true) { Timeout = timeout, MaxResponseContentBufferSize = MaxAnswerBytes };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(AppIds.Name);
        // Only the status and the headers count: the answer's body is never read (a huge one can't fill the memory)
        using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
        if (resp.IsSuccessStatusCode) { SentOk(url); return true; }
        // B6 (1.1.2): how long the server asked to wait (Retry-After: seconds or a date), for the report's next try
        var ra = resp.Headers.RetryAfter;
        _serverWait = ra?.Delta ?? (ra?.Date is DateTimeOffset at ? at - DateTimeOffset.UtcNow : null);
        if (!NotYet((int)resp.StatusCode)) NotSent(url, "the server answered " + (int)resp.StatusCode);
        return false;   // kept for the next try
    }

    /// <summary>The most of a send's answer that may ever be held: the app reads only its status and headers.</summary>
    public const int MaxAnswerBytes = 64 * 1024;

    /// <summary>
    /// 429 is the stats server's own "not yet": a report within 10 minutes of the last one, or the live signal within 4 minutes
    /// of the last one, as when the app is opened twice in a row. Nothing is wrong and the data waits for the next send, so the Log stays quiet.
    /// </summary>
    public static bool NotYet(int status) => status == 429;

    const string NotSentKey = "stats-not-sent ";

    /// <summary>A send to <paramref name="url"/> went through: its failures are written again if they come back.</summary>
    public static void SentOk(string url) => Log.Again(NotSentKey + url + "|");

    /// <summary>What each address is, for the Log.</summary>
    static string What(string url) => url == Url ? "report" : url.EndsWith("/live", StringComparison.Ordinal) ? "15-minute signal" : url.EndsWith("/env", StringComparison.Ordinal) ? "environment report"
        : url.EndsWith("/phone", StringComparison.Ordinal) ? "answer to Did it work with your phone?" : "request";

    /// <summary>
    /// Why a send to <paramref name="url"/> didn't go, in the Log: once per kind of failure until one goes through again, so stats
    /// that stop leave a trace without a line every 5 minutes. Only the Log: nothing more is sent.
    /// </summary>
    public static void NotSent(string url, string why) =>
        Log.WarnOnce(NotSentKey + url + "|" + why, $"Usage stats: the {What(url)} wasn't sent ({why}). Tried again later; said once until one goes through.");

    /// <summary>A failure as a kind, never with a path or an address in it.</summary>
    public static string Kind(Exception ex) => ex switch
    {
        TaskCanceledException or TimeoutException => "no answer in time",
        HttpRequestException h => "no connection" + (h.HttpRequestError == HttpRequestError.Unknown ? "" : ": " + h.HttpRequestError),
        _ => ex.GetType().Name,
    };

    /// <summary>Only what went out is taken away: anything counted while sending stays for next time.</summary>
    static void Sent(Snapshot s)
    {
        // beta.13: after BeforeRestart the new copy owns telemetry.json; a late answer never writes over it.
        // 1.0.0: turned off while the report was on its way, the server has it, so it still comes off what waits here (once, and
        // nothing else is written while off); kept, it would go a second time when the stats are turned on again.
        if (!_on && (_handedOver || !_canRun)) return;
        lock (Gate)
        {
            if (_st == null) return;
            foreach (var (k, v) in s.Clicks) { _st.Clicks[k] -= v; if (_st.Clicks[k] <= 0) _st.Clicks.Remove(k); }
            foreach (var (k, v) in s.Counts) { _st.Counts[k] -= v; if (_st.Counts[k] <= 0) _st.Counts.Remove(k); }
            foreach (var x in s.Errors) { var key = x.Type + "@" + x.At; if (_st.Errors.TryGetValue(key, out var e) && (e.N -= x.N) <= 0) _st.Errors.Remove(key); }
            _st.Minutes = Math.Max(0, _st.Minutes - s.Minutes);
            foreach (var (k, v) in s.Heat ?? new()) if (_st.Heat.TryGetValue(k, out var h) && (_st.Heat[k] = h - v) <= 0) _st.Heat.Remove(k);
            foreach (var (k, v) in s.Screens ?? new()) if (_st.Screens.TryGetValue(k, out var m) && (_st.Screens[k] = m - v) < 1e-9) _st.Screens.Remove(k);
            foreach (var (k, v) in s.Paths ?? new()) if (_st.Paths.TryGetValue(k, out var p) && (_st.Paths[k] = p - v) <= 0) _st.Paths.Remove(k);
            _st.LastSent = DateTime.UtcNow;
            _st.BestLink = null;   // the next report says the best link from now on
            if (s.ExtrasDay != null) { _st.ExtrasDay = s.ExtrasDay; _st.ExtrasSig = s.ExtrasSig; }
            try { Store.Save(File_, _st); } catch { }
        }
    }

    // 1 while a report is on its way: the timer, the sleep and the close (other threads) never send two at once
    static int _busy;
    static bool Begin() => Interlocked.CompareExchange(ref _busy, 1, 0) == 0;
    static void End() => Interlocked.Exchange(ref _busy, 0);

    static async Task Send()
    {
        if (!_on || !Begin()) return;
        var ok = false;
        _serverWait = null;
        try
        {
            var s = Build();
            // beta.13: not back on the window's thread, so BeforeRestart can wait for it there
            if (ok = await Post(s.Body, TimeSpan.FromSeconds(8)).ConfigureAwait(false)) Sent(s);
        }
        catch (Exception ex) { NotSent(Url, Kind(ex)); }
        finally
        {
            // B6 (1.1.2): a report that didn't go (429, the server's budget full, the server or the network down) waits 30 minutes, or what
            // the server asked, before the periodic report tries again. It was every 5 minutes: LastSent only moves on a report that went
            _retryAt = ok ? DateTime.MinValue : DateTime.UtcNow + Backoff(_serverWait);
            End();
        }
    }

    static TimeSpan? _serverWait;
    static DateTime _retryAt = DateTime.MinValue;

    /// <summary>B6: the wait before the periodic report tries again after one that didn't go: 30 minutes, or longer when the server's
    /// Retry-After says so (at most a day).</summary>
    public static TimeSpan Backoff(TimeSpan? retryAfter) =>
        retryAfter is TimeSpan t && t > Every ? (t > TimeSpan.FromDays(1) ? TimeSpan.FromDays(1) : t) : Every;

    /// <summary>B6: the periodic report is due and not inside the wait after a failed one.</summary>
    public static bool PeriodicNow(bool due, DateTime nowUtc, DateTime retryAtUtc) => due && nowUtc >= retryAtUtc;

    /// <summary>The minutes waiting to go: those saved and the ones since the last save.</summary>
    static double PendingMinutes() => _st.Minutes + Elapsed(_since, DateTime.UtcNow);

    /// <summary>Every 5 minutes: the periodic report when due; every hour the save and the environment report as before.</summary>
    static void OnTick()
    {
        if (!_on) return;
        Back(DateTime.Now);   // 1.2.0: an app left open past midnight is back on the next day too
        bool due;
        lock (Gate)
        {
            if (_st == null) return;
            MarkActive(_st, DateTime.UtcNow);
            due = PeriodicNow(Periodic(_st.LastSent, DateTime.UtcNow, PendingMinutes(), _st.Clicks.Count, _st.Counts.Count), DateTime.UtcNow, _retryAt);
        }
        if (due) _ = Send();
        if (++_ticks % 12 == 0) { if (!due) Save(); _ = SendEnv(late: true); }
    }

    /// <summary>A report with at most <paramref name="wait"/> for the network, for when the PC or the app is about to stop.</summary>
    static void SendNow(TimeSpan wait)
    {
        if (!_on || !Begin()) return;
        try
        {
            (bool go, bool exit) when;
            lock (Gate) when = _st == null ? (false, false) : AtClose(_st.LastSent, DateTime.UtcNow, PendingMinutes(), _st.Clicks.Count, _st.Counts.Count);
            if (!when.go) return;
            var s = Build(when.exit);
            // The request gives up before the wait does, so a report the server got is (almost always) also seen as sent and
            // not sent again at the next start. A report still in flight from the timer when the app closes may still go twice:
            // the stats can count one session's clicks twice, never lose them.
            var post = Task.Run(() => Post(s.Body, wait - TimeSpan.FromSeconds(0.5)));
            if (post.Wait(wait) && post.Result) Sent(s);
        }
        catch { }
        finally { End(); }
    }

    static bool _closed;
    static Action _atExit;

    /// <summary>Counts that wait for a close (e.g. Phone setup still open when the app closes): run once at exit, before the last report.</summary>
    public static void AtExit(Action count) => _atExit += count;

    /// <summary>
    /// At close (Exit) and when Windows signs out or shuts down (SessionEnding): saved first, then at most 3 s for the report, so
    /// closing never hangs on the network. The session's length and drops are counted once, whichever comes first.
    /// </summary>
    static void SendAtExit()
    {
        CountClose();
        SendNow(TimeSpan.FromSeconds(3));
    }

    static void CountClose()
    {
        if (_on && !_closed)
        {
            _closed = true;
            try { _atExit?.Invoke(); } catch { }
            Count("sess_" + SessionBand(DateTime.UtcNow - _started));
            int drops; lock (Gate) drops = _drops;
            Count("drop_" + DropsBand(drops));
            ScrollDone(_visible ? _screen : null);
        }
        Save();
    }

    /// <summary>
    /// Beta.13: Update starts the new copy and only then closes, so the new copy read
    /// telemetry.json before the old one had sent and saved it, and upd_accepted (and fs_) arrived twice. Update calls this first:
    /// the close's report goes and is saved now, and then this copy stops counting and saving (HandOver), so it never writes over
    /// what the new copy saves. A report already on its way from the timer is waited for (3 s at most), so its save comes first too.
    /// If the install then fails, Update calls AfterFailedRestart first, so upd_failed and the Log error still count.
    /// </summary>
    public static void BeforeRestart()
    {
        for (var i = 0; i < 30 && Volatile.Read(ref _busy) == 1; i++) Thread.Sleep(100);
        SendAtExit();
        (_on, _handedOver) = HandOver(_on, _handedOver);
    }

    /// <summary>
    /// <see cref="BeforeRestart"/> for an update: the same, but the window's thread is never held (up to 6 s, on a slow network) while
    /// the reports get there. What reads the window still runs on the caller's thread; only the waits are given back to it.
    /// </summary>
    public static async Task BeforeRestartAsync()
    {
        for (var i = 0; i < 30 && Volatile.Read(ref _busy) == 1; i++) await Task.Delay(100);
        CountClose();
        if (_on && Begin())
        {
            try
            {
                (bool go, bool exit) when;
                lock (Gate) when = _st == null ? (false, false) : AtClose(_st.LastSent, DateTime.UtcNow, PendingMinutes(), _st.Clicks.Count, _st.Counts.Count);
                if (when.go)
                {
                    var s = Build(when.exit);
                    if (await Task.Run(() => Post(s.Body, TimeSpan.FromSeconds(2.5))).WaitAsync(TimeSpan.FromSeconds(3))) Sent(s);   // as SendNow
                }
            }
            catch { }
            finally { End(); }
        }
        (_on, _handedOver) = HandOver(_on, _handedOver);
    }

    static bool _handedOver;

    /// <summary>The stats after BeforeRestart: off in this copy (nothing counted or saved any more), and marked handed over when they were on.</summary>
    public static (bool On, bool HandedOver) HandOver(bool on, bool handedOver) => (false, on || handedOver);

    /// <summary>The stats after a failed install: on again in this copy when it had handed them over, else as they were.</summary>
    public static (bool On, bool HandedOver) TakeBack(bool on, bool handedOver) => handedOver ? (true, false) : (on, false);

    /// <summary>Beta.13: the install failed after BeforeRestart, so this copy goes on: its stats count again (upd_failed, the Log error).</summary>
    public static void AfterFailedRestart() => (_on, _handedOver) = TakeBack(_on, _handedOver);

    /// <summary>The PC is going to sleep: the minutes so far go out now (sleep isn't a close, so no session length).</summary>
    static void SendBeforeSleep()
    {
        Save();
        SendNow(TimeSpan.FromSeconds(2.5));
    }

    /// <summary>Back from sleep: the time asleep is not counted as minutes open (before, the next save added it all).</summary>
    static void Resumed()
    {
        lock (Gate) { _since = DateTime.UtcNow; _screenSince = DateTime.UtcNow; }
    }
}
