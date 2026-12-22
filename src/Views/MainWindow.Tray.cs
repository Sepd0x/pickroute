using System.Windows;
using System.Windows.Controls;
using SRT.Core;

namespace SRT;

// Living in the background: the notification area icon, Start with Windows, the mobile data counter, Remove everything and quit
public partial class MainWindow
{
    Tray _tray;
    bool _quitting, _startHidden;

    // ------------------------------------------------------------ Notification area

    void StartTray()
    {
        try
        {
            _tray = new Tray(TrayMenu, ShowFromTray) { Tip = TrayTip(SideState?.Text) };
        }
        catch (Exception ex) { Log.Warn("The icon in the notification area couldn't be made: " + ex.Message); }
    }

    /// <summary>"Pickroute: Protected" (what the top bar says).</summary>
    public static string TrayTip(string state) => Tray.TrimTip(string.IsNullOrWhiteSpace(state) ? "Pickroute" : "Pickroute: " + state);

    /// <summary>
    /// The menu, top to bottom: the state (not clickable), Open, the commands, Quit. Key null = separator. <paramref name="on"/>: protection
    /// is on, so the line turns it off; off, it turns it on (greyed in No phone mode, where there is nothing to turn on). <paramref name="quick"/>:
    /// the account Next account logs in to now, shown after its one name ("Next account (atlas)"), or null. <paramref name="phoneKnown"/>
    /// false while no phone was ever checked on this PC; the line then says what it does, "Phone setup", as
    /// Connection's top button (TurnOnLook), with its own key (and usage count, Tray_setup).
    /// </summary>
    public static List<(string Text, string Key, bool Enabled)> TrayLayout(string state, bool on, bool phone, string quick = null, bool phoneKnown = true,
        TrayRegions regions = null)
    {
        var menu = new List<(string Text, string Key, bool Enabled)>
        {
            (string.IsNullOrWhiteSpace(state) ? "Pickroute" : state, "state", false),
            (null, null, false),
            (Loc.T("Open"), "open", true),
            on ? (Loc.T("Turn off protection"), "off", true)
                : phone && !phoneKnown ? (Loc.T(Texts.SetUpPhone), "setup", true)
                : (Loc.T("Turn on protection"), "on", phone),
            (string.IsNullOrWhiteSpace(quick) ? Loc.T("Next account") : Loc.F("Next account ({0})", quick), "switch", true),
            (Loc.T("Change IP & rejoin"), "rejoin", phone),
            (Loc.T("Change IP"), "changeip", phone),
        };
        if (regions != null)
        {
            // CS2's regions from the menu, as the page's bar has them: its state, the quick picks, the saved presets,
            // Allow all. Greyed while Valve's list isn't here, as the page's pills are (Allow all works without it).
            menu.Add((null, null, false));
            menu.Add((string.IsNullOrWhiteSpace(regions.Line) ? Loc.T("Regions") : regions.Line, "regionsstate", false));
            menu.Add((Loc.T("Closest 3"), "closest", regions.ListReady));
            // The key carries the continent the line shows, as the page's button keeps it in its Tag
            if (regions.Continent != null) menu.Add((Loc.F("{0} only", Loc.T(regions.Continent)), ContinentKey + regions.Continent, regions.ListReady));
            foreach (var p in regions.Presets ?? []) if (p != null) menu.Add((p.Name, PresetKey + p.Id.ToString("N"), regions.ListReady));
            menu.Add((Loc.T("Allow all"), "allowall", regions.AllowAll));
        }
        menu.Add((Loc.T("Regions"), "regions", true));
        menu.Add((null, null, false));
        menu.Add((Loc.T("Quit"), "quit", true));
        return menu;
    }

    /// <summary>
    /// What the menu shows of CS2's regions. <paramref name="Line"/>: the page's title line ("CS2 can play in 8 of 30
    /// regions"); <paramref name="ListReady"/>: Valve's list is here, so the quick picks and presets work; <paramref name="Continent"/>:
    /// the "Europe only" pick, null while the app doesn't know where you play from (the page hides it too); <paramref name="Presets"/>:
    /// CS2's saved presets; <paramref name="AllowAll"/>: as the page's Allow all.
    /// </summary>
    public sealed record TrayRegions(string Line, bool ListReady, string Continent, IReadOnlyList<RegionPreset> Presets, bool AllowAll);

    /// <summary>A saved preset's line: "preset:" and its id. Counted as Tray_preset, never with the id or the name.</summary>
    public const string PresetKey = "preset:";

    /// <summary>The preset a line's key picks, or null.</summary>
    public static Guid? TrayPresetId(string key) =>
        key != null && key.StartsWith(PresetKey, StringComparison.Ordinal) && Guid.TryParseExact(key[PresetKey.Length..], "N", out var id) ? id : null;

    /// <summary>The "Europe only" line: "continent:" and the continent its text names (counted as Tray_continent).</summary>
    public const string ContinentKey = "continent:";

    /// <summary>The continent a line's key picks, or null (the click applied the continent of that moment).</summary>
    public static string TrayContinent(string key) =>
        key != null && key.StartsWith(ContinentKey, StringComparison.Ordinal) && key.Length > ContinentKey.Length ? key[ContinentKey.Length..] : null;

    /// <summary>The lines that change CS2's regions (the tray runs them on CS2, whatever game the page shows).</summary>
    public static bool TrayChangesRegions(string key) => key is "closest" or "allowall" || TrayContinent(key) != null || TrayPresetId(key) != null;

    /// <summary>
    /// The menu's region commands in the order they were clicked: a Closest 3 that is still measuring
    /// goes on only while it is the last one, so a later Allow all or preset isn't undone when the measurement ends.
    /// </summary>
    public sealed class TrayAsks
    {
        int _last;
        public int Begin() => Interlocked.Increment(ref _last);
        public bool Latest(int ask) => Volatile.Read(ref _last) == ask;
    }

    readonly TrayAsks _trayAsks = new();

    /// <summary>
    /// The region line of the menu: the page's title line once Valve's list is here, before it "Loading regions…" or "Couldn't
    /// load the regions", as the page says.
    /// </summary>
    public static string TrayRegionLine(int total, int off, bool failed, bool noGame, bool loading, bool oldRule = false) =>
        total > 0 ? RegionsTitle(total - off, total, failed, noGame, oldRule) : loading ? Loc.T("Loading regions…") : Loc.T("Couldn't load the regions");

    /// <summary>Built each time the menu opens, from the state of that moment. The state lines have no command, so they are greyed.</summary>
    public static List<Tray.Item> TrayItems(string state, bool on, bool phone, Action<string> command, string quick = null, bool phoneKnown = true,
        TrayRegions regions = null) =>
        TrayLayout(state, on, phone, quick, phoneKnown, regions).Select(l => l.Text == null ? new Tray.Item(null)
            : new Tray.Item(l.Text, l.Key is "state" or "regionsstate" ? null : () => command(l.Key), l.Enabled, l.Key == "open")).ToList();

    IReadOnlyList<Tray.Item> TrayMenu()
    {
        UpdateQuickInfo();   // the account Next account logs in to, as of now
        return TrayItems(SideState.Text, _protOn && !_s.NoPhone, !_s.NoPhone, TrayCommand, _quickWho, PhoneKnown, TrayRegionsNow());
    }

    /// <summary>CS2's regions as of now, for the menu (null before the Regions page started: no region lines).</summary>
    TrayRegions TrayRegionsNow()
    {
        var st = _cs2Regions;
        if (st == null) return null;
        var off = st.Rows.Count(r => !r.Allowed);
        var hasList = st.Infos != null;
        return new TrayRegions(TrayRegionLine(st.Rows.Count, off, st.Error != null, st.NoGame, st.Loading || !_regionRulesReady && !_demo, st.OldRule),
            hasList, hasList ? ContinentOf(st) : null, (st.Settings.RegionPresets ?? new()).Where(p => p != null).ToList(),
            AllowAllEnabled(hasList, false, st.Settings.BlockedRegions.Count, st.RuleOn));
    }

    /// <summary>
    /// A region line of the menu, on CS2: the same functions as the page's pills and Apply (same Log, same Firewall check, same
    /// messages: not found, no list yet, protection on). Closest 3 measures the ping first when nothing was measured (the window may
    /// never have shown the page). What changed is said as a notification while the window is in the notification area.
    /// </summary>
    async Task TrayRegionCommand(string key)
    {
        var state = _cs2Regions;
        if (state == null) return;
        var ask = _trayAsks.Begin();
        _trayRegionsAsked = state;
        bool ok;
        try
        {
            ok = key switch
            {
                "closest" => await Closest3(state, measureFirst: true, stillWanted: () => _trayAsks.Latest(ask)),
                "allowall" => await AllowAll(state),
                _ when TrayContinent(key) is string continent => await ContinentOnly(state, continent),
                _ => TrayPresetId(key) is Guid id && (state.Settings.RegionPresets ?? new()).FirstOrDefault(p => p?.Id == id) is { } preset
                    ? await ApplyRegionPresetNow(state, preset) && state.Error == null
                    : false,
            };
        }
        finally { if (_trayAsks.Latest(ask)) _trayRegionsAsked = null; }   // the first to end no longer silences a later one
        if (!ok || state.Rows.Count == 0) return;   // what went wrong was said on the way; Allow all without the list says its own line
        var (text, warn) = TrayRegionToast(state.Rows.Count, state.Rows.Count(r => !r.Allowed), state.Error != null, state.NoGame, _last?.FirewallProblem, state.Game.IsRunning, _last?.FirewallIssue ?? FirewallIssue.Off);
        Toast(text, warn ? Tone.Warn : Tone.Ok);
    }

    /// <summary>
    /// The notification after a region command of the menu. With Windows Firewall not enforcing the rule (off, its service stopped,
    /// a group policy over it) it says what the page says, as a warning (it said "CS2 can play in 3 of 30 regions" while nothing was
    /// enforced).
    /// </summary>
    public static (string Text, bool Warn) TrayRegionToast(int total, int off, bool failed, bool noGame, string firewallProblem, bool gameOpen, FirewallIssue issue = FirewallIssue.Off)
    {
        var fwOff = off > 0 ? firewallProblem?.TrimEnd('.') : null;
        if (fwOff != null) return (RegionsNotEnforced(fwOff, issue), true);
        return (TrayRegionLine(total, off, failed, noGame, false) + (gameOpen ? " " + Cs2OpenRegionsText(off) : ""), false);
    }

    /// <summary>The Regions rule is written and read back, but Windows Firewall doesn't enforce it: why, on the page and in the tray's toast.</summary>
    public static string RegionsNotEnforced(string problem, FirewallIssue issue) => issue is FirewallIssue.Off or FirewallIssue.None
        ? Loc.F("{0}. The rule is in place, but Windows doesn't enforce it until the Firewall is back on.", problem)
        : Loc.F("{0}. The rule is in place, but Windows doesn't enforce it.", problem);

    /// <summary>
    /// What a line of the menu does, by its key. Before any phone was checked on this PC "on" is "setup" too (Phone setup,
    /// nothing blocked, as Connection's button), also when the menu was drawn before that changed.
    /// </summary>
    public static string TrayDoes(string key, bool phoneKnown) => key == "on" && !phoneKnown ? "setup" : key;

    void TrayCommand(string key)
    {
        // closing (turning protection off, Keep) or Remove everything under way: nothing new starts, only Open and Quit still answer
        if (!TakesCommands(_closingDone, _removing) && key is not ("open" or "quit"))
        {
            Log.Info($"Notification area: \"{key}\" ignored, the app is closing.");
            return;
        }
        key = TrayDoes(key, PhoneKnown);
        if (TrayChangesRegions(key))
        {
            var line = key;
            // the stats get "Tray_preset" and "Tray_continent", never the preset's id or name
            key = TrayPresetId(line) != null ? "preset" : TrayContinent(line) != null ? "continent" : line;
            Telemetry.Click("Tray_" + key);
            Log.Info($"Regions: \"{(TrayPresetId(line) != null ? "saved preset" : TrayContinent(line) is string c ? c + " only" : line)}\" picked in the notification area menu (CS2).");
            _ = TrayRegionCommand(line);
            return;
        }
        Telemetry.Click("Tray_" + key);
        switch (key)
        {
            case "open": ShowFromTray(); break;
            case "switch": _ = QuickSwitch("Tray"); break;
            case "rejoin": _ = RejoinFromHotkey("Tray"); break;
            case "changeip": _ = RunCommand(Loc.T("Change IP"), Loc.T("starting…"), () => ChangeIp(confirm: true)); break;
            case "regions": ShowFromTray(); NavRegions.IsChecked = true; break;
            case "off": ShowFromTray(); Restore_Click(this, new RoutedEventArgs()); break;
            case "setup": ShowFromTray(); NavNet.IsChecked = true; _ = RunPhoneSetup(); break;
            // a command, as Connection's button: its sounds and the top bar say it started and how it ended (the window may be hidden)
            case "on": _ = RunCommand(Loc.T("Turn on protection"), Loc.T("turning on…"), () => TurnProtectionOn(ask: true)); break;   // a question (CS2 open) opens the window
            case "quit": _quitting = true; Close(); break;   // a question on the way (Keep and close) opens the window
        }
    }

    void ShowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = RestoreTo(_wasMaximized);   // maximized came back un-maximized
        if (_centerOnShow)
        {
            // Started with --tray the window was never on screen as Normal, so CenterScreen never placed it
            _centerOnShow = false;
            (Left, Top) = CenterIn(SystemParameters.WorkArea, ActualWidth, ActualHeight);
        }
        Activate();
    }

    bool _centerOnShow;

    void HideToTray()
    {
        Hide();
        if (_s.TrayHinted) return;
        _s.TrayHinted = true;
        SaveSettings();
        _tray?.Balloon(Loc.T("Pickroute is still running"), TrayHintText);
    }

    // ------------------------------------------------------------ In the tray: only what still works without the window

    /// <summary>Seconds in the tray before the window's memory is handed back to Windows (a quick look and back keeps it).</summary>
    public const int TrimAfterSeconds = 5;
    int _awayCount;

    /// <summary>
    /// The window went away (the tray, or Start with Windows). Protection, the counters and every check go on as before; the texts
    /// that only the window shows wait (the cooldowns' countdowns, the servers' "x min ago"). After a few seconds still away, the
    /// memory the window's drawing used goes back to Windows, for the game: what Task Manager shows for the app drops to a fraction,
    /// and the pages come back from memory, not disk, when the window does.
    /// </summary>
    async void WindowAway()
    {
        var away = ++_awayCount;
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(TrimAfterSeconds));
            if (IsVisible || away != _awayCount || _quitting || _restored || _closingDone) return;
            SetProcessWorkingSetSize(System.Diagnostics.Process.GetCurrentProcess().Handle, -1, -1);
        }
        catch { }
    }

    /// <summary>The window is back: the texts that waited in the tray are brought up to date at once.</summary>
    void WindowBack()
    {
        _awayCount++;
        foreach (var a in _accounts.Where(a => a.Meta.CooldownUntil != null)) a.TickCooldown();
        foreach (var srv in _servers.Where(x => x.IsLast)) srv.Raise(nameof(ServerItem.LastText));
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern bool SetProcessWorkingSetSize(IntPtr process, nint min, nint max);

    /// <summary>The first X to the notification area, shown once: it says nothing about protection, which may be off or in No phone mode.</summary>
    public static string TrayHintText => Loc.T("Click the icon to open the app; right-click it for Regions or Quit.");

    /// <summary>The X goes to the notification area: only with the option on and the icon there, never to quit, for an update or a Windows sign-out.</summary>
    public static bool GoesToTray(bool closeToTray, bool hasIcon, bool quitting, bool sessionEnding, bool closingDone, bool demo) =>
        closeToTray && hasIcon && !quitting && !sessionEnding && !closingDone && !demo;

    void CloseToTray_Click(object sender, RoutedEventArgs e)
    {
        if (_uiLock) return;
        _s.CloseToTray = CloseToTrayBox.IsChecked == true;
        SaveSettings();
    }

    /// <summary>Started with --tray (Start with Windows): no window until you click the icon.</summary>
    void StartHiddenIfAsked(string[] args)
    {
        (_startHidden, var minimized) = OutOfSight(args);
        _startHidden &= !_demo;
        if (!_startHidden) return;
        ShowActivated = false;
        ShowInTaskbar = minimized;
        WindowState = WindowState.Minimized;
        Loaded += async (_, _) =>
        {
            if (!minimized)
                if (_tray?.Shown == true) Hide();   // only with the icon really there (Explorer busy at sign-in can refuse it)
            var hidden = !IsVisible;
            WindowState = TrayStartState(hidden || minimized);
            ShowInTaskbar = true;
            // A place saved from last time stays (MainWindow.Place.cs); else the middle of the main screen
            if (_placeAtStart == null)
            {
                if (hidden) _centerOnShow = true;
                else (Left, Top) = CenterIn(SystemParameters.WorkArea, ActualWidth, ActualHeight);
            }
            await Startup();
        };
    }

    /// <summary>
    /// Whether the app starts without its window on screen: --tray in the notification area, --minimized (an update the app installed by
    /// itself with the window minimized) on the taskbar. --tray wins.
    /// </summary>
    public static (bool Hidden, bool OnTaskbar) OutOfSight(IReadOnlyCollection<string> args) =>
        args.Contains(AppIds.Args.Tray) ? (true, false) : args.Contains(AppIds.Args.Minimized) ? (true, true) : (false, false);

    /// <summary>
    /// The state after Loaded with --tray. Hidden, it stays Minimized: WPF only changes WindowState on a window you can't see, Windows
    /// keeps it minimized, and the next Show put it on screen like that (160x28 in the bottom left corner, beta.12). ShowFromTray restores it.
    /// </summary>
    public static WindowState TrayStartState(bool hidden) => hidden ? WindowState.Minimized : WindowState.Normal;

    /// <summary>Top left corner that centres a w x h window in <paramref name="area"/>; a window bigger than the area keeps its top left in view.</summary>
    public static (double Left, double Top) CenterIn(Rect area, double w, double h) =>
        (area.Left + Math.Max(0, (area.Width - w) / 2), area.Top + Math.Max(0, (area.Height - h) / 2));

    /// <summary>A second start of the app (double click while it runs) brings this window back instead of "already running".</summary>
    async void ListenForShow()
    {
        try
        {
            // Made by someone else before the app: whoever made it could pop the window up mid-game. Not used.
            if (!await ListenFor(App.ShowEventName, () => Dispatcher.BeginInvoke(ShowFromTray)))
                Log.Warn($"Another program already made {App.ShowEventName}: a second start of the app won't bring this window back.");
        }
        catch (Exception ex) { Log.Warn("A second start won't bring this window back: " + ex.Message); }
    }

    /// <summary>
    /// After an update the copy before still holds the app's events for a few seconds while it closes (its stats, the phone tool),
    /// so the new copy tries again once a second, up to 15 s, before it gives up on them. Without an update, once.
    /// </summary>
    public static bool EventRetry(bool justUpdated, int tries) => justUpdated && tries < 15;

    /// <summary>Makes the event <paramref name="name"/> and runs <paramref name="onSet"/> each time it is set. False when another process holds it.</summary>
    async Task<bool> ListenFor(string name, Action onSet)
    {
        for (var tries = 0; ; tries++)
        {
            var ev = new EventWaitHandle(false, EventResetMode.AutoReset, name, out var created);
            if (created)
            {
                ThreadPool.RegisterWaitForSingleObject(ev, (_, _) => onSet(), null, -1, false);
                return true;
            }
            ev.Dispose();
            if (!EventRetry(_justUpdated, tries)) return false;
            await Task.Delay(1000);
        }
    }

    // ------------------------------------------------------------ Start with Windows (scheduled task, only for the installed copy)

    /// <summary>
    /// At the start: a Start with Windows task made by an older copy ran the app with your own environment, where any program of
    /// yours can put variables that load code into .NET. It is made again as today's (Core/Autostart.cs), then the switch is shown.
    /// </summary>
    async Task AutostartAtStart()
    {
        if (!_demo)
        {
            try
            {
                var (done, problem) = await Autostart.Upgrade(Environment.ProcessPath);
                if (done) Log.Info($"Start with Windows: the scheduled task \"{Autostart.TaskName}\" was made again. It now starts the app without the variables of your Windows account that can load code into it.");
                else if (problem != null) Log.Warn($"Start with Windows: the scheduled task \"{Autostart.TaskName}\" is an older one and couldn't be made again ({problem}). Turn Start with Windows off and on in Settings.");
            }
            catch (Exception ex) { Log.Warn("Start with Windows: the scheduled task couldn't be checked (" + ex.Message + ")."); }
        }
        await ShowAutostart();
    }

    async Task ShowAutostart()
    {
        var allowed = Autostart.Allowed(Environment.ProcessPath);
        StartWithWindowsBox.IsEnabled = allowed;
        AutostartHint.Visibility = allowed ? Visibility.Collapsed : Visibility.Visible;
        var on = allowed && await Autostart.IsOn(Environment.ProcessPath) == true;
        _uiLock = true;
        try { StartWithWindowsBox.IsChecked = on; } finally { _uiLock = false; }
    }

    async void StartWithWindows_Click(object sender, RoutedEventArgs e)
    {
        if (_uiLock || _demo) return;
        var on = StartWithWindowsBox.IsChecked == true;
        StartWithWindowsBox.IsEnabled = false;
        var problem = on ? await Autostart.TurnOn(Environment.ProcessPath) : await Autostart.TurnOff();
        StartWithWindowsBox.IsEnabled = true;
        if (problem != null)
        {
            Toast(on ? Loc.F("Start with Windows didn't turn on: {0}", problem) : Loc.F("Start with Windows didn't turn off: {0}", problem), Tone.Error);
            await ShowAutostart();
            return;
        }
        Log.Info(on ? $"Start with Windows on: the scheduled task \"{Autostart.TaskName}\" opens the app in the notification area when you sign in."
            : $"Start with Windows off: the scheduled task \"{Autostart.TaskName}\" was deleted.");
        Toast(on ? Loc.T("The app now opens in the notification area when you sign in to Windows.") : Loc.T("The app no longer starts with Windows."), true);
    }

    // ------------------------------------------------------------ Mobile data counter

    readonly DataMeter _data = new();
    DateTime _dataSaved = AppClock.Now;

    /// <summary>Every tick: what went through the phone's adapter since the last one, for this session and this month.</summary>
    void CountData()
    {
        var a = DataAdapter(_s.NoPhone, _s.PartPhone, _last);
        var added = _data.Add(a?.Id, DataMeter.Read(a?.Id));
        var now = AppClock.Now;
        if (added > 0)
        {
            Telemetry.Data(added);
            (_s.DataMonth, _s.DataMonthBytes) = DataMeter.AddToMonth(_s.DataMonth, _s.DataMonthBytes, added, now, _s.DataResetDay);
            if ((now - _dataSaved).TotalMinutes >= 2) { _dataSaved = now; SaveSettings(); }
        }
        WarnData(now);
        ShowData();
    }

    /// <summary>
    /// The monthly plan warnings (Connection > Page settings > Mobile data): at 80 % and when the plan is used up, once each a month.
    /// Checked every tick, not only when data is added, so one held while CS2 was open comes when it closes.
    /// </summary>
    void WarnData(DateTime now)
    {
        var due = DataMeter.Due(_s.DataMonthBytes, _s.DataWarnGb, _s.DataMonth, _s.DataNearMonth, _s.DataWarnedMonth, now, Steam.Cs2Running, _s.DataResetDay);
        if (due == DataWarning.None || DataWarnHeld(_s.NoPhone, _s.PartPhone)) return;
        if (due == DataWarning.Over) _s.DataWarnedMonth = _s.DataMonth;
        _s.DataNearMonth = _s.DataMonth;
        SaveSettings();
        // The toast's button, and a click on the Windows notification when the window is in the notification area, open the box
        if (_tray != null) _tray.NextBalloonClick = () => { ShowFromTray(); OpenDataPlan(); };
        // The limit reached is red, as the other red warnings; 80 % stays amber
        Toast(DataWarnText(due, _s.DataMonthBytes, _s.DataWarnGb, _s.WholePc), due == DataWarning.Over ? Tone.Error : Tone.Warn, DataPlanAction, () => { OpenDataPlan(); return Task.CompletedTask; });
        if (_tray != null) _tray.NextBalloonClick = null;
    }

    /// <summary>The warnings' button: the setting's one name, as Page settings has it.</summary>
    public const string DataPlanAction = "Monthly data plan";

    /// <summary>Connection's page settings, on the Monthly data plan box (the warnings' button).</summary>
    void OpenDataPlan()
    {
        OpenPagePanel("net");
        Dispatcher.BeginInvoke(() => DataWarnBox.BringIntoView(), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>
    /// What the plan warning says: what was used on this PC against the plan you set (never what the carrier has left: the app only
    /// counts this PC's phone adapter), in GB both with one decimal and the share of the plan, and in Whole PC that Game only keeps
    /// Windows updates and downloads off the phone. The limit reached starts with its title.
    /// </summary>
    public static string DataWarnText(DataWarning due, long monthBytes, double planGb, bool wholePc)
    {
        var gb = monthBytes / 1_000_000_000.0;
        var used = gb.ToString("0.#", Loc.Culture);
        var plan = planGb.ToString("0.#", Loc.Culture);
        var share = planGb > 0 ? (int)Math.Floor(gb / planGb * 100 + 1e-9) : 0;
        var line = Loc.F("Mobile data: {0} of {1} GB of your monthly plan used on this PC ({2}%).", used, plan, share);
        var text = due == DataWarning.Over ? Loc.T("Configured mobile data limit reached.") + " " + line : line;
        return wholePc ? text + " " + Loc.T("Whole PC also uses mobile data for Windows updates and downloads. Switch to Game only to save data.") : text;
    }

    /// <summary>
    /// The adapter whose bytes count as mobile data: the phone's, none in No phone mode and none with the phone features off
    /// (a phone on the cable was counted, and its monthly warning shown, with Connection and Servers off).
    /// </summary>
    public static Adapter DataAdapter(bool noPhone, bool phonePart, GuardReport last) => noPhone || !phonePart ? null : last?.Egress ?? last?.Candidate;

    /// <summary>
    /// A plan warning that is due waits in No phone mode and with the phone features off: nothing is counted then, and one held while
    /// CS2 was open came up when CS2 closed even with the phone turned off in the meantime. It comes when the phone is back.
    /// </summary>
    public static bool DataWarnHeld(bool noPhone, bool phonePart) => noPhone || !phonePart;

    void ShowData()
    {
        var now = AppClock.Now;
        var month = _s.DataMonth == DataMeter.Month(now, _s.DataResetDay) ? _s.DataMonthBytes : 0;
        DataUsage.Text = DataText(_data.Session, month, now, _s.DataResetDay);
        DataUsage.Visibility = _s.NoPhone || (month == 0 && _data.Session == 0) ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>
    /// "Mobile data: 85 MB since the app opened, 1.24 GB in November.", or with a plan that renews on another day than the 1st,
    /// "… 1.24 GB since November 15." (the day the plan's month started, in the app's language).
    /// </summary>
    public static string DataText(long session, long month, DateTime now, int renewDay = 1) => renewDay <= 1
        ? Loc.F("Mobile data: {0} since the app opened, {1} in {2}.", DataMeter.Text(session), DataMeter.Text(month), MonthName(now))
        : Loc.F("Mobile data: {0} since the app opened, {1} since {2}.", DataMeter.Text(session), DataMeter.Text(month), DayName(DataMeter.Start(now, renewDay)));

    /// <summary>A day and its month in the app's language ("November 15", "15 de novembro", "15 ноября", "15 Kasım").</summary>
    public static string DayName(DateTime day)
    {
        // English by hand: the invariant culture's "M" is "MMMM dd" ("November 05")
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        if (Loc.Lang == "en") return day.ToString("MMMM d", culture);
        try { culture = System.Globalization.CultureInfo.GetCultureInfo(Loc.Lang); } catch (System.Globalization.CultureNotFoundException) { return day.ToString("MMMM d", culture); }
        return day.ToString("M", culture);
    }

    /// <summary>The month in the app's language ("November", "novembro", "ноябрь", "Kasım"); it stayed in English.</summary>
    public static string MonthName(DateTime now)
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        if (Loc.Lang != "en") try { culture = System.Globalization.CultureInfo.GetCultureInfo(Loc.Lang); } catch (System.Globalization.CultureNotFoundException) { }
        return culture.DateTimeFormat.GetMonthName(now.Month);
    }

    /// <summary>
    /// Connection > Page settings > Mobile data > Monthly data plan, in GB: 0 to 10000, "1,5" as "1.5", anything else 0 ("NaN" was kept
    /// as NaN, which settings.json can't hold, so every later save of the settings failed). Kept to the one
    /// decimal the box shows ("0,04" showed 0, "off", while a warning at 0.04 GB was still on), and above 0 at least 0.1.
    /// </summary>
    public static double DataWarnGbOf(string text) =>
        double.TryParse((text ?? "").Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var gb)
        && double.IsFinite(gb) && gb > 0 ? Math.Max(0.1, Math.Round(Math.Min(gb, 10000), 1, MidpointRounding.AwayFromZero)) : 0;

    void DataWarn_Changed(object sender, RoutedEventArgs e)
    {
        if (_uiLock) return;
        _s.DataWarnGb = DataWarnGbOf(DataWarnBox.Text);
        DataWarnBox.Text = _s.DataWarnGb > 0 ? _s.DataWarnGb.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) : "0";
        SaveSettings();
    }

    /// <summary>Connection > Page settings > Mobile data > Plan renews on day: 1 to 31, anything else 1 (the calendar month).</summary>
    public static int DataResetDayOf(string text) =>
        int.TryParse((text ?? "").Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var d) && d is >= 1 and <= 31 ? d : 1;

    /// <summary>
    /// The renew day moved. When the new plan's month started on or before the counted one, all that was counted falls in it: the
    /// count (and its warnings) moves to the new month's name, so it goes on instead of starting from zero and a warning already shown
    /// doesn't come again. When the new month started later (day 1 to day 18 on 20 December), part of the count is from before it and
    /// which part isn't known: the new month starts from zero, with its warnings still to come, instead of taking the old month's data.
    /// Other months stay as they are.
    /// </summary>
    public static (string Month, long Bytes, string Warned, string Near) DataRenewMoved(string month, long bytes, string warned, string near, int oldDay, int newDay, DateTime now)
    {
        var was = DataMeter.Month(now, oldDay);
        var next = DataMeter.Month(now, newDay);
        if (DataMeter.Start(now, newDay) > DataMeter.Start(now, oldDay))
        {
            string Clear(string m) => m == was || m == next ? null : m;
            return month == was ? (next, 0, Clear(warned), Clear(near)) : (month, bytes, Clear(warned), Clear(near));
        }
        string Move(string m) => m == was ? next : m;
        return (Move(month), bytes, Move(warned), Move(near));
    }

    void DataReset_Changed(object sender, RoutedEventArgs e)
    {
        if (_uiLock) return;
        var day = DataResetDayOf(DataResetBox.Text);
        DataResetBox.Text = day.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (day == _s.DataResetDay) return;
        (_s.DataMonth, _s.DataMonthBytes, _s.DataWarnedMonth, _s.DataNearMonth) =
            DataRenewMoved(_s.DataMonth, _s.DataMonthBytes, _s.DataWarnedMonth, _s.DataNearMonth, _s.DataResetDay, day, AppClock.Now);
        _s.DataResetDay = day;
        SaveSettings();
        ShowData();
    }


    // ------------------------------------------------------------ Remove everything and quit (also Uninstall in Windows Settings)

    bool _removing;

    async void RemoveAll_Click(object sender, RoutedEventArgs e)
    {
        if (_demo || _removing) return;
        if (!IsVisible) ShowFromTray();
        // An update downloading: it would install under the removal and put back what Remove took away
        if (_updating) { Toast(Loc.T("An update is installing: try Remove again once Pickroute has restarted."), Tone.Warn); return; }
        if (Steam.Cs2Running) { Toast(Loc.T("Close CS2 first: turning off protection now would send CS2's traffic through your home connection."), Tone.Warn); return; }
        if (!await Ask(Uninstall.Title, Uninstall.Text(), Loc.T("Remove"), danger: true, choices: Uninstall.Choices(Paths.Data, Installer.IsInstalled(Environment.ProcessPath)))) return;
        var everything = _dialogChoice == 1;
        _removing = _closingDone = _restored = _closeBusy = true;   // a second X waits for the removal (CloseWaits)
        _tick.Stop();
        ShowProgress(Loc.T("Removing the rules, routes, task and the app's files…"));
        Busy(sender, "Removing…");   // the progress line is on Connection, the button on Settings; the app closes at the end
        WaitCursor();
        // The start's tidying still running (App.StartTidy) finishes first, or it wrote the entry and the shortcut back after Remove
        try { await App.StartTidy.WaitAsync(TimeSpan.FromSeconds(30)); } catch (Exception ex) { Log.Warn("Remove: the start's tidying didn't finish first: " + ex.Message); }
        var got = await _regionGate.WaitAsync(TimeSpan.FromSeconds(10));
        Uninstall.Outcome o;
        StopCommands();
        ClearJumpList();
        StopGameState(removeCfg: false);   // the port closes now; Uninstall.Run deletes the cfg
        try { o = await Uninstall.Run(everything, () => _guard.RestoreAll(_servers.Select(s => s.Ip).Distinct().ToList(), keepRegions: false), _s.Cs2Path); }
        catch (Exception ex)
        {
            // Never left half-way with the window stuck: say it, and the app closes (opening it again puts its protection back)
            Log.Error("Remove stopped: " + ex.Message);
            HideProgress();
            new NoticeWindow(Loc.T("Not everything was removed"), Loc.F("Remove stopped: {0}", ex.Message) + "\n\n" + Loc.F("Open the app and try again, or run {0} {1}.", AppIds.ExeName, AppIds.Args.Restore), Loc.T("Close"), problem: true) { Owner = this }.ShowAndWait();
            _closeBusy = false;
            Close();
            return;
        }
        finally { if (got) _regionGate.Release(); }
        _ntHistory = null;   // its file is gone: a window that stays open must not write the old runs back
        Log.Info(Uninstall.LogLine(o));
        HideProgress();
        var (title, text, problem) = Uninstall.Result(o, Paths.Data);
        new NoticeWindow(title, text, Loc.T("Close"), problem: problem) { Owner = this }.ShowAndWait();
        _closeBusy = false;
        Close();
    }

    /// <summary>Uninstall in Windows Settings while the app runs: the copy started by Windows asks this one to open the same question.</summary>
    async void ListenForUninstall()
    {
        // Made by someone else first: not used (it could open the question at any moment)
        try { await ListenFor(App.UninstallEventName, () => Dispatcher.BeginInvoke(() => RemoveAll_Click(this, new RoutedEventArgs()))); }
        catch { }
    }
}
