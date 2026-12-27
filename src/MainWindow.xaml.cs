using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SRT.Core;

namespace SRT;

/// <summary>Main window. Each area lives in its own MainWindow.*.cs file.</summary>
public partial class MainWindow : Window
{
    // ------------------------------------------------------------ State
    Settings _s;
    readonly ObservableCollection<ServerItem> _servers = new();
    ICollectionView _serverView;
    readonly List<AccountItem> _accounts = new();
    /// <summary>accounts.json, read once by the first LoadAccounts (null before): the AccountItems share these objects.</summary>
    Dictionary<string, AccountMeta> _accMeta;
    readonly ObservableCollection<AccountItem> _accShown = new();
    readonly ObservableCollection<LogEntry> _log = new();
    readonly ObservableCollection<IpHistoryEntry> _history = new();
    readonly ObservableCollection<CheckItem> _checks = new();

    readonly Guard _guard = new();
    GuardReport _last;
    string _egressPublic, _homePublic;
    Net.IpInfo _egressInfo, _homeInfo;
    string _lastEgressKey;
    string _verifiedKey, _measuredKey;
    int _ipSeq;
    /// <summary>
    /// Protection is on: only when you turned it on (Guard.OnAtStart has the rules). _restored: the app is closing or removing
    /// everything, so no sync puts the rules back.
    /// </summary>
    bool _protOn, _turningOff;
    string[] _startArgs;
    bool _distrust, _restored, _phoneBusy, _tetherHinted, _cs2WasRunning, _wasProtected, _everProtected, _homeCached, _switching, _reveal, _syncing, _syncAgain, _changingIp, _querying, _refreshingAcc, _uiLock, _closingDone;
    string _adb;
    PhoneInfo _phone;
    DateTime _lastIpCheck = DateTime.MinValue;

    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(5) };
    readonly DispatcherTimer _queryTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    readonly DispatcherTimer _secondTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(4.5) };

    bool _demo = false;   // only the development build turns it on (--demo)

    CheckItem _cFirewall, _cKill, _cEgress, _cRoutes, _cDiff, _cPhoneData, _cQuality, _cCs2, _cSteam, _cPc, _cRegions;
    string _steamPath;

    // After ":" any number is the port; after a space, comma or ";" only a 4 or 5 digit one that ends the word (else
    // "1.2.3.4 35ms" from a server browser became port 35)
    static readonly Regex ServerRegex = new(@"(?<![\d.])(\d{1,3}(?:\.\d{1,3}){3})(?!\d|\.\d)(?:[ \t]*:[ \t]*(?<port>\d+)(?!\d|\.\d)|[ \t]*[,; \t][ \t]*(?<port>\d{4,5})(?![\w.]))?", RegexOptions.Compiled);

    /// <param name="stats">What the usage stats notice gave before the window (App.StatsGate).</param>
    public MainWindow(string[] args, App.StatsConsent stats)
    {
        InitializeComponent();
        HookLayers();   // what may open over what (MainWindow.Layers.cs)
        PreviewKeyDown += PageFindKey;   // Ctrl+F: the open page's search (MainWindow.Keys.cs)
        MovePageGroups();
        BuildNav();   // the sidebar from PageRegistry (the parts are applied once the settings are read: ApplyPartsUi)
        PageRegistry.Changed += () => { BuildNav(); if (!_navs.ContainsKey(_page) || PageOf(_page)?.Visibility != Visibility.Visible) ShowPage(_page); };
        Loc.Apply(this);
        Rec.Install(this, PersonalWords);
        MarkPublicLists();
        ClampToWorkArea();   // before ParseDevArgs: a demo --size still wins
        ParseDevArgs(args);
        StartHiddenIfAsked(args);
        _justUpdated = args.Contains(AppIds.Args.Updated);
        _startArgs = args;   // on or off is decided in Startup (Guard.OnAtStart), with the Firewall and CS2 read
        ShowVersion();

        Log.Added += e => Dispatcher.BeginInvoke(() =>
        {
            MaskLog(e);
            _log.Insert(0, e);
            while (_log.Count > 600) _log.RemoveAt(_log.Count - 1);
        });

        _s = _demo ? new Settings() : Store.FillLists(Store.Load(Paths.File(AppIds.Files.Settings), Settings.NewInstall)).ChangeIpInRange().PinnedKnown();   // M4: no null lists; no file yet = a new install
        ApplyPartsAtStart();   // with the phone part off, nothing reaches the phone, the IP sites or ipwho.is
        PlaceAtStart();   // where the window was last time, while it still fits on a screen (MainWindow.Place.cs)
        _s.PlayInChecked();   // Regions > Play in as read from the file: no null lists, values CS2 takes (Models.Regions.cs)
        // settings.json couldn't be read (another program held it): nothing changed in this session is saved, and the window says so
        // until it is closed, not only the Log
        if (!_demo && Store.IsHeld(Paths.File(AppIds.Files.Settings))) Loaded += (_, _) => Toast(Store.HeldText(Paths.File(AppIds.Files.Settings)), Tone.Error);
        // A Whole PC mode dropped for a weak link in an earlier run never comes back by itself: the mode shown now is the one that stays
        if (ForgetOldWeakDrop(_s)) Log.Info("Earlier, the app switched Whole PC to Game only for a weak connection. Game only stays: pick Whole PC again in Connection if you want it back.");
        // Before beta.6 there was no PhoneSeen: an IP history means a phone was already checked on this PC
        if (!_s.PhoneSeen && _s.IpHistory.Count > 0) _s.PhoneSeen = true;
        // beta.7 and before kept the Steam Web API key in plain text: saved twice, so the .prev copy loses it too
        if (_s.ApiKeyMigrated)
        {
            try { SaveSettings(); SaveSettings(); Log.Info("Your Steam Web API key is now saved encrypted for your Windows user."); }
            catch (Exception ex) { Log.Warn("Couldn't save the Steam Web API key encrypted yet (" + ex.Message + "); the app tries again at the next save."); }
        }
        if (_s.ApiKeyLost) Log.Warn("The Steam Web API key in settings.json was saved by another Windows user or on another PC and can't be read here. Paste it again in Settings > Steam.");
        InitDev();
        if (stats.JustAccepted && !_demo)
        {
            _s.StatsAccepted = true;
            _s.StatsNotice = Telemetry.NoticeVersion;
            _s.StatsOff = stats.Off;
            Log.Info(stats.Off ? "Usage stats turned off in the notice. No usage stats are counted or sent." : "Usage stats accepted. README > Telemetry lists what is sent.");
            try { SaveSettings(); }
            catch (Exception ex) { Log.Warn("Couldn't save the answer to the usage stats notice (" + ex.Message + "); it shows again at the next start."); }
        }
        // The update check's count, decided once. A settings file from before has no value: on with the stats on
        // or for a new install (its notice says so), off for someone who already had the app and said Don't send
        if (_s.CountUpdateCheck == null)
        {
            _s.CountUpdateCheck = Settings.CountDefault(stats.FirstStart || _demo, _s.StatsAccepted && !_s.StatsOff);   // the demo shows it as a new install has it
            if (!_demo)
            {
                try { SaveSettings(); }
                catch (Exception ex) { Log.Warn("Couldn't save the update check's count setting (" + ex.Message + "); it is decided again at the next start."); }
            }
        }
        Telemetry.Start(_demo, TelemetryNow, _s.StatsAccepted, off: _s.StatsOff);
        // The page the window opens on, before it is on screen and before the stats read the screen that is open
        PickStartPage();
        TelemetryHook();
        StartProjectConfig();   // the kept project config, before anything it can turn off starts (the crash report's question)
        StartDataUpdates();     // the kept data update (Core/DataUpdates.cs), the same way
        CrashReportHook();  // 1.1.2: after the stats are set up, so the last session's summary is counted
        // The day the notice was accepted: the dashboard's "new users" (also once for someone coming from beta.7, who sees it once;
        // not for an older notice accepted again, that's no first start)
        if (stats.FirstStart && !_demo) { Telemetry.Count("first_start"); Telemetry.FirstRunNow(); }   // 1.1.0: the clock of tr_ starts here
        // 1.2.3: the first start counted once with no ID, whatever the answer above (MainWindow.Update.cs, FirstOpenSignal sends it)
        if (MarkFirstOpen(_s, stats.FirstStart, _demo, Telemetry.OnDevPc, Updater.WorkerInUse))
        {
            try { SaveSettings(); }
            catch (Exception ex) { Log.Warn("Couldn't save the settings (" + ex.Message + ")."); }
        }
        // The install's What goes in step (Core/Setup.cs): which mix was picked, counted once with the first start
        if (stats.FirstStart && !_demo && _s.PartsChosen) Telemetry.Count(SetupCount(_s.Parts));
        if (stats.FirstStart && !_demo && !Rec.On) Loaded += (_, _) => FirstStartCheck();   // Steam and CS2 found?
        WhatsNewAtStart(stats.FirstStart);   // once after each update, never with CS2 open (MainWindow.WhatsNew.cs)
        UpdateChoiceAtStart(stats.FirstStart);   // once: updates by themselves or with a click (MainWindow.UpdateChoice.cs)
        Loaded += (_, _) => ShowNoticeBell();   // the bell's number from the notices kept since last time
        LoadFlags();
        LoadOpenWith();
        LoadServers();
        _serverView = CollectionViewSourceFor(_servers);
        ServerList.ItemsSource = _serverView;
        LogList.ItemsSource = _log;
        // Hide usernames shows masked copies (ShowHistory), made again at each change of the list
        _history.CollectionChanged += (_, _) => { if (History.ItemsSource != _history) ShowHistory(); };
        History.ItemsSource = _history;
        ApplyAccountView();   // rows (_accShown) or lines of cards; LoadSettings sets it again with the saved view
        HookAccountsVisit();
        AccountsPanel.Loaded += (_, _) =>
        {
            // The scroll bar coming or going changes how many cards fit on a line
            if (!_accScrollHooked && AccountsPanel.Template?.FindName("Scroll", AccountsPanel) is ScrollViewer sv && (_accScrollHooked = true))
                sv.ScrollChanged += (_, e) => { if (e.ViewportWidthChange != 0) FitAccountColumns(); };
            FitAccountColumns();
        };
        Checks.ItemsSource = _checks;
        _s.IpHistory = IpHistoryEntry.Recent(_s.IpHistory);
        foreach (var h in _s.IpHistory) _history.Add(h);

        // The three rows that decide whether you are protected come first.
        _checks.Add(_cEgress = new CheckItem { Title = Loc.T("Phone connection"), Help = Loc.T("The phone over a USB cable, which is how the servers are reached.") });
        _checks.Add(_cRoutes = new CheckItem { Title = Loc.T("Servers through the phone"), Help = Loc.T("Windows confirms that every server in your list goes through the phone.") });
        _checks.Add(_cCs2 = new CheckItem { Title = Loc.T("CS2 only through the phone"), Help = Loc.T("CS2 game traffic only goes through your phone. Servers you haven't added never see your home IP in CS2. In Game only, web pages inside CS2 still use your normal internet.") });
        _checks.Add(_cKill = new CheckItem { Title = Loc.T("Block if the phone drops"), Help = Loc.T("A Firewall rule that blocks the listed servers on every adapter except the phone, so a dropped phone never falls back to your home IP.") });
        _checks.Add(_cFirewall = new CheckItem { Title = Loc.T("Windows Firewall"), Help = Loc.T("Must be on: it enforces the block.") });
        _checks.Add(_cDiff = new CheckItem { Title = Loc.T("Phone IP is not your home IP"), Help = Loc.T("If the phone is sharing your home Wi-Fi instead of mobile data, the IP would be the same.") });
        _checks.Add(_cPhoneData = new CheckItem { Title = Loc.T("Mobile data"), Help = Loc.T("With the phone's Wi-Fi on, tethering may carry your home network instead of mobile data. Read through ADB; without ADB, check it yourself.") });
        _checks.Add(_cQuality = new CheckItem { Title = Loc.T("Connection quality"), Help = Loc.T("Ping, jitter and loss through the phone, measured every 30 s. Weak means lag in game: the app warns, and can drop Whole PC to Game only while it lasts (Page settings > Mobile data).") });
        _checks.Add(_cSteam = new CheckItem { Title = Loc.T("Steam through the phone"), Help = Loc.T("steam.exe talks to Valve through the phone, like CS2. If Steam is on another network or reconnects mid-game, the server kicks you with \"No Steam logon\".") });
        _checks.Add(_cPc = new CheckItem { Title = Loc.T("Other apps"), Help = Loc.T("Where the rest of the PC's traffic goes out (browser, Discord, downloads).") });
        _checks.Add(_cRegions = new CheckItem { Title = Loc.T("Matchmaking regions"), Chosen = true, Help = Loc.T("Regions you turned off on the Regions page stay blocked for CS2 matchmaking until you allow them again (Regions > Allow all). Turning protection off, closing the app and No phone mode don't change them.") });
        UpdateRegionsCheck();
        HookChecksView();

        ApplySettingsToUi();
        UpdateHistoryEmpty();
        ShowHistory();

        _tick.Tick += async (_, _) => await OnTick();
        _queryTimer.Tick += async (_, _) =>
        {
            if (IsVisible) foreach (var srv in _servers.Where(x => x.IsLast)) srv.Raise(nameof(ServerItem.LastText));   // in the tray, WindowBack does it
            if (PageLog.IsVisible) UpdateDiagInfo();
            // Following a player keeps the list fresh on every page, also with the window minimized.
            if ((AutoQueryBox.IsChecked == true && PageServers.IsVisible) || _flags.Any(f => f.Follow)) await QueryServers(true);
            // the server you are on, for the server automations (it uses the answer above when it is fresh)
            await AutoWatchServer();
        };
        _secondTimer.Tick += (_, _) =>
        {
            OnSecond();
            // the server automations' watch keeps its own pace (15 s with "a player you flagged joins" on, else 30 s): on the 30 s tick
            // alone a staff had to stay up to a minute to be counted (two answers), longer with a slow profile read in between
            _ = AutoWatchServer();
            // and the full servers an automation watches, every 15 s
            _ = AutoWatchSlots();
            // In a match, the phone's Wi-Fi coming back on is checked every 2 s (Android moves tethering to Wi-Fi at once). Only with
            // a phone seen ready, and only its Wi-Fi (the 10 s tick reads the rest); RefreshPhone skips it while another read runs.
            if (PhoneInMatch(_s.Parts, _demo, _changingIp, _adb != null, DateTime.Now.Second, () => Steam.Cs2Running, _phone?.Ready == true)) _ = RefreshPhone(wifiOnly: true);
        };
        _toastTimer.Tick += (_, _) => ToastTick();
        // In the tray the window's texts wait (MainWindow.Tray.cs): they catch up when it comes back
        IsVisibleChanged += (_, _) => { if (IsVisible) WindowBack(); else WindowAway(); };

        StateChanged += (_, _) =>
        {
            RootBorder.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
            MaxBtn.Content = WindowState == WindowState.Maximized ? "" : "";
            // The tip, and the name screen readers read from it (IconNames), follow the button
            MaxBtn.ToolTip = MaxTip(WindowState == WindowState.Maximized);
        };
        // On a big window the content grows in steps (ZoomFor)
        SizeChanged += (_, e) => { ApplyZoom(ZoomFor(e.NewSize.Width, e.NewSize.Height)); FitSideMode(); };
        Closing += OnClosing;
        Cs2Console.Joined += OnCs2Joined;   // a server Game only blocked (MainWindow.Blocked.cs); let go in OnClosed
        if (!_startHidden) ContentRendered += async (_, _) => await Startup();   // hidden (--tray): Startup runs when it's loaded
    }

    static ICollectionView CollectionViewSourceFor(ObservableCollection<ServerItem> src)
    {
        var v = System.Windows.Data.CollectionViewSource.GetDefaultView(src);
        v.SortDescriptions.Add(new SortDescription(nameof(ServerItem.Favorite), ListSortDirection.Descending));
        v.SortDescriptions.Add(new SortDescription(nameof(ServerItem.IsLast), ListSortDirection.Descending));
        return v;
    }

    async Task Startup()
    {
        Log.Info($"Pickroute {AppInfo.Version} started{(_demo ? " (demo)" : "")}.");
        if (_demo) { _protOn = true; LoadDemo(); }
        else
        {
            var leftOn = false;
            // Dota 2 or Deadlock in a match through their lock (the app closed with Keep): held like CS2 (rule 3)
            var othersOpen = Guard.OtherGamesOpen();
            var openNames = string.Join(", ", OpenGameNames(Steam.Cs2Running, othersOpen.Select(g => g.Name)));
            try
            {
                if (Steam.Cs2Running || othersOpen.Count > 0)
                {
                    // A Firewall that couldn't be read counts as the block still there: the match isn't moved to the home IP on a guess
                    var rules = Firewall.Remaining();
                    leftOn = Firewall.BlockLeft(rules);
                    if (rules.Error != null) Log.Warn($"Couldn't read Windows Firewall ({rules.Error}) with {openNames} open: protection stays on in case the block from the last run is still there.");
                }
            }
            catch { }
            _protOn = Guard.OnAtStart(_justUpdated, _startArgs, _s.ProtectOnStart, leftOn, Steam.Cs2Running, _s.NoPhone, othersOpen.Count);
            if (_protOn) PartWanted(AppPart.Phone, "protection is on");   // protection uses the phone (the tick isn't running yet)
            if (_s.NoPhone) { }   // No phone mode says so itself (Guard.HomeMode)
            else if (!_protOn) Log.Info("Protection is off. Turn it on in Connection (or the tray icon) when you want to play through the phone.");
            else Log.Info(_justUpdated ? "Protection stays on after the update." : leftOn ? $"{openNames} is open with the block from the last run still on: protection stays on, so the match isn't moved to your home IP."
                : "Protection turns on by itself (Connection > Page settings > Protection > Turn on protection when the app starts).");
            // A step here that throws (the first sync, settings Windows won't let the app write) is said like any other error, and the
            // start goes on: without the 5 s check, the network changes and the wake from sleep below, the window never measured the IP again
            await App.StartPart(async () =>
            {
                StartupDev();
                ImportStartupFile();
                WatchStreaming();   // OBS already open: usernames hidden before the list shows them
                LoadAccounts();
                ShowLastServer();
                InitLaunchOptions();
                WatchSteamLog();
                await SyncNow(force: true);
                // Turned on by itself (not a block left from the last run, nor kept over an update): the same check as Turn on protection
                if (_protOn && !leftOn && !_justUpdated) await ProtectionRefused();
                // Windows Firewall off for the network in use: said at the start, before anyone counts on the block
                if (_last?.FirewallProblem is string fwOff) FirewallOffAtStart(fwOff);
            });
            // One step per turn of the window's queue (Core/StartSteps.cs): right after Windows started, these ran as one piece and
            // the window didn't respond for 18 s; now it answers between them, and the Log names a step that holds it
            var started = await StartSteps.Run(new (string, Action)[]
            {
                // First what keeps the connection checked, so a start stopped half way (a close that then didn't happen) still has it
                ("5 s check", () => _tick.Start()),
                // A network change (cable, Wi-Fi jumping to another network) syncs right away, without waiting for the 5 s.
                ("network changes", () => System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += (_, _) => Dispatcher.BeginInvoke(async () =>
                {
                    await SyncNow();
                    _ = RefreshPublicIps();
                })),
                ("sleep and wake", () => Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerModeChanged),
                ("phone", () => _ = RefreshPhone()),
                ("public IPs", () => _ = RefreshPublicIps()),
                ("servers", () => { _queryTimer.Start(); if (_servers.Count > 0) _ = QueryServers(true); }),
                ("after an update", AfterUpdateStart),
                ("update check", () => _ = CheckForUpdates(atStart: true)),
                // 1.2.4 (MainWindow.Replies.cs): the Log's dot for a reply not read yet, and the day's ask for replies (with the update
                // check off too; at most once a UTC day either way)
                ("replies", () => { ShowReplyState(); _ = AskRepliesNow(); }),
                ("start with Windows", () => _ = AutostartAtStart()),
                ("old folder", () => _ = AskOldFolderAtStart()),
                ("data", ShowData),
                ("tour", StartTourWhenFree),   // the first start's two doors, once, before any phone
                // No phone ever checked here, the window opens on Regions (what most people use the app for). The page is
                // picked in the constructor (PickStartPage), never here: by now the window is on screen and a page may have been clicked.
                // A window that opened on Regions gets its pings now that the first sync says which connection to measure through
                ("region pings", PingRegionsAtStart),
            }, async () =>
            {
                await Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                // A close or a Remove being asked can still be cancelled: the steps wait for the answer, so the 5 s check always starts then
                while ((_closeBusy || _removing) && !_closingDone) await Task.Delay(250);
            }, Log.Warn,
                (name, ex) => { Log.Error($"Start: \"{name}\" failed."); App.SayUiError(ex); },
                stop: () => _closingDone || _sessionEnding);
            if (!started) return;   // closed meanwhile: its timers stay stopped
        }
        SizeChanged += (_, _) => PlaceTour();
        _secondTimer.Start();
        AfterStartupDev();
    }

    /// <summary>
    /// Back from sleep: the phone may have joined the home Wi-Fi in the night and kept the same adapter and local IP, so its IP is
    /// measured again before anything goes through it (blocked for those few seconds, without a drop toast or sound).
    /// </summary>
    void OnPowerModeChanged(object sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        // Here, not on the window's thread: a wait that ends right as the PC wakes would come before it. Nobody is in front of the PC
        // any more, so nothing asked for before joins a server after it
        if (e.Mode != Microsoft.Win32.PowerModes.StatusChange) { Joins.End(JoinOver.Slept); SlotTells("the PC went to sleep after the wait started"); }
        if (e.Mode != Microsoft.Win32.PowerModes.Resume) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (_restored || _sessionEnding) return;
            _resumedAt = DateTime.Now;   // Steam logs in again: it isn't sent back to the phone meanwhile (TrackSteam)
            _verifiedKey = null;
            _ = SyncNow(force: true);
            _ = RefreshPublicIps();
        });
    }

    async Task OnTick()
    {
        // Each part that runs without waiting asks "does CS2 (Steam, OBS) run?" through one look at the processes
        // (SessionProcesses.Reuse): the tick asked it several times in a row, 10 to 15 ms each on a PC with 500 processes
        Task sync;
        using (SessionProcesses.Reuse())
        {
            WatchStreaming();   // first: OBS just opened hides the names before anything below shows or sends them (Discord included)
            WatchSteamLog();
            if (_s.Parts.SteamAccounts) WatchSteamAccounts();   // off with Accounts, Configs and Profiles off
            sync = SyncNow();   // up to its first wait
        }
        await sync;
        using var look = SessionProcesses.Reuse();
        DiagTick();
        WatchCs2Console();
        WatchGameState();
        if (!_demo) UpdateKicksCheck();
        WatchSteamForLaunchOptions();
        WatchSteamGames();
        WatchLibrary();
        WatchExtras();
        WatchStar();
        WatchProject();
        WatchData();
        CountData();
        // With every part on, the same conditions as before (MainWindow.Parts.cs); with the phone off, none of the three
        // A2 (1.1.2): with protection on and no phone watched on adb, every tick with CS2 open
        var jobs = JobsAt(_s.Parts, _changingIp, _ipRunning, (DateTime.Now - _lastIpCheck).TotalSeconds, Steam.Cs2Running, DateTime.Now.Second,
            unwatched: _protOn && !(_adb != null && _phone?.Ready == true));
        if (jobs.Quality) _ = WatchQuality();
        if (!_checkingUpdate && _s.CheckUpdates && _waits.Due(_s, false, false, DateTime.Now) != CheckKind.NotDue) _ = CheckForUpdates();   // the same rule as CheckForUpdates
        SayNewVersion();   // one found while the window was hidden or a game was on
        OpenSignalTick();   // 1.2.0: one open-app signal every 30 minutes, with the check and its count on
        if (jobs.Phone) _ = RefreshPhone();
        if (jobs.PublicIps) _ = RefreshPublicIps();
    }

    void OnSecond()
    {
        var ended = new List<string>();
        foreach (var a in _accounts.Where(a => a.Meta.CooldownUntil != null))
        {
            if (IsVisible) a.TickCooldown();   // the countdown's text; in the tray nobody reads it (WindowBack brings it up to date)
            if (a.Meta.CooldownUntil <= AppClock.Now)
            {
                a.Meta.CooldownUntil = null;
                a.RefreshAll();
                ended.Add(a.Name);
            }
        }
        if (ended.Count == 0) return;
        // Cooldowns that end in the same second (set together with Next account, or the PC back from sleep): one save and one
        // notification, not one of each per account
        SaveAccounts();
        Toast(CooldownsEndedText(ended), true);
        UpdateQuickInfo();   // they are back in the rotation: Next account may name one now
    }

    /// <summary>What the notification says when cooldowns end: the account, or how many with the first names.</summary>
    public static string CooldownsEndedText(IReadOnlyList<string> names) =>
        names.Count == 1 ? Loc.F("The cooldown for {0} has ended.", names[0])
        : Loc.F("{0} accounts are out of cooldown: {1}.", names.Count, string.Join(", ", names.Take(3)) + (names.Count > 3 ? ", …" : ""));
}
