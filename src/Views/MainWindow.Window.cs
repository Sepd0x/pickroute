using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SRT.Core;

namespace SRT;

// Navigation and window
public partial class MainWindow
{
    void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (_marking || PageNet == null || sender is not RadioButton b || !_navId.TryGetValue(b, out var id)) return;
        ShowPage(id);
    }

    /// <summary>Opens a page of the sidebar by its id: its element shows, the others go, its buttons are checked (Pinned and its group).</summary>
    void ShowPage(string id)
    {
        if (PageRegistry.Find(id) is not PageEntry entry) return;
        _page = id;
        CloseNoticePop();
        if (!PanelStays(_panelPage, id)) ClosePagePanel();
        MarkNav();
        foreach (var p in PageRegistry.All)
            if (PageOf(p.Id) is FrameworkElement el)
            {
                // The page that opens fades up from 0.4 (Motion.Page, none with fewer animations): there and clickable at once
                if (p.Id == id && el.Visibility != Visibility.Visible && IsVisible) Motion.FadeIn(el, Motion.Page, Motion.PageFrom);
                el.Visibility = p.Id == id ? Visibility.Visible : Visibility.Collapsed;
            }
        PageTitle.Text = PageText(entry, entry.Name);
        if (IsVisible) NoticesSeen(id);   // the bell: what came from this page is read now
        // Opening a part's page turns that part on, without a restart
        if (PartOfPage(id) is AppPart part) PartWanted(part, id + " opened");
        if (IsVisible) Telemetry.Screen(TelemetryScreen());
        if (id == "Accounts" && !_demo)
        {
            var stale = _accounts.Where(a => a.Meta.Profile == null || Fmt.Stale(a.Meta.Profile.Checked, TimeSpan.FromHours(12))).ToList();
            if (stale.Count > 0) _ = RefreshAccounts(stale);
        }
        if (id == "Log")
        {
            UpdateDiagInfo();
            // 1.2.4 (MainWindow.Replies.cs): the developer's replies to what you sent, asked at most once a day
            ShowReplies();
            _ = AskRepliesNow();
        }
        if (id == "Accounts") ShowDrops(AppClock.UtcNow);
        if (id == "Configs") ShowConfigs();
        if (id == "Crosshairs") ShowCrosshairs();
        if (id == "Discord") ShowDiscordPage();
        if (id == "Idle") ShowIdlePage();
        if (id == "NetworkTest") ShowNetworkTest();
        if (id == "Achievements") ShowAchievementsPage();
        if (id == "Cleanup") ShowCleanupPage();
        if (id == "Automations") ShowAutomationsPage();
        if (id == "Settings") { ShowLaunchOptions(); ShowAbout(); ShowBackupLast(); }
        if (id == "Regions") ShowRegionsPitch();
        if (id == "Servers") ServerRowsFit();
    }

    void LogCopy_Click(object sender, RoutedEventArgs e)
    {
        // What the page shows: with Hide logins on, the home IP and the logins stay ••• in what you paste too
        var text = LogCopyText(_log.Reverse());
        if (Rec.On) text = Rec.Scrub(text, PersonalWords().ToList());   // recording build: what you paste is as clean as the screen
        Copy(sender, text, Loc.T("Log copied."));
    }

    /// <summary>Copy all's text: each line as the Log page shows it (<see cref="LogEntry.Shown"/>, the masked one with Hide logins).</summary>
    public static string LogCopyText(IEnumerable<LogEntry> lines) => string.Join(Environment.NewLine, lines.Select(l => $"{l.TimeText}  {l.Shown}"));

    void LogClear_Click(object sender, RoutedEventArgs e) => _log.Clear();

    // ------------------------------------------------------------ Log filter (beta.10): by kind and a search. Copy all still copies everything.

    System.ComponentModel.ICollectionView _logView;

    /// <summary>A line passes: kind "all", "warn" (warnings and errors) or "error", and the search in the text shown (masked with Hide logins).</summary>
    public static bool LogShows(LogEntry e, string kind, string q) =>
        (kind switch { "warn" => e.Level is LogLevel.Warn or LogLevel.Error, "error" => e.Level == LogLevel.Error, _ => true })
        && (string.IsNullOrWhiteSpace(q) || (e.Shown ?? "").Contains(q.Trim(), StringComparison.OrdinalIgnoreCase));

    void LogFilter_Changed(object sender, RoutedEventArgs e)
    {
        if (LogList == null || LogSearch == null) return;   // the radio buttons fire while the window is still being built
        _logView ??= System.Windows.Data.CollectionViewSource.GetDefaultView(_log);
        var kind = LogErr.IsChecked == true ? "error" : LogWarn.IsChecked == true ? "warn" : "all";
        var q = LogSearch.Text;
        _logView.Filter = kind == "all" && string.IsNullOrWhiteSpace(q) ? null : o => o is LogEntry l && LogShows(l, kind, q);
        ShowLogSummary();
    }

    /// <summary>"3 of 40 lines" while a filter is on, else nothing.</summary>
    public static string LogCountText(bool filtered, int shown, int total) => filtered ? Loc.F("{0} of {1} lines", shown, total) : "";

    // ------------------------------------------------------------ The line under the Log's title: "3 entries · no warnings or errors"

    bool _logSummaryHooked;

    void PageLog_Loaded(object sender, RoutedEventArgs e)
    {
        if (_logSummaryHooked) return;
        _logSummaryHooked = true;
        _log.CollectionChanged += (_, _) => ShowLogSummary();
        ShowLogSummary();
    }

    void ShowLogSummary()
    {
        if (LogSummary == null) return;
        // The filtered count follows every change of the Log (Clear, new lines), not only a change of the filter
        var filtered = _logView?.Filter != null;
        var shown = filtered ? _logView.Cast<object>().Count() : 0;
        LogCount.Text = LogCountText(filtered, shown, _log.Count);
        LogNoMatch.Visibility = NoMatch(filtered ? "x" : "", _log.Count, shown > 0) ? Visibility.Visible : Visibility.Collapsed;
        LogSummary.Text = LogSummaryText(_log.Count, _log.Count(l => l.Level == LogLevel.Warn), _log.Count(l => l.Level == LogLevel.Error));
        LogCountSep.Text = string.IsNullOrEmpty(LogCount.Text) ? "" : " · ";
    }

    /// <summary>"3 entries · no warnings or errors", or "40 entries · 1 error · 2 warnings".</summary>
    public static string LogSummaryText(int entries, int warns, int errors)
    {
        var s = entries == 1 ? Loc.T("1 entry") : Loc.F("{0} entries", entries);
        if (warns == 0 && errors == 0) return s + " · " + Loc.T("no warnings or errors");
        if (errors > 0) s += " · " + (errors == 1 ? Loc.T("1 error") : Loc.F("{0} errors", errors));
        if (warns > 0) s += " · " + (warns == 1 ? Loc.T("1 warning") : Loc.F("{0} warnings", warns));
        return s;
    }

    // ------------------------------------------------------------ Hide logins also covers the Log on screen (the file keeps everything)

    /// <summary>With Hide logins on, the home IP, every other IP and the account logins show as ••• in the Log page.</summary>
    void MaskLog(LogEntry e)
    {
        NoteHomeIps();
        if (_s == null || !HideLogins || Rec.On) { e.Shown = null; return; }   // recording build: blurred on screen instead
        var text = e.Text ?? "";
        foreach (var ip in _homeIpsSeen)
            text = Regex.Replace(text, @"(?<![\d.])" + Regex.Escape(ip) + @"(?![\d])", "•••");
        // and every other IP: the phone's ("IP changed: a → b", its range), servers', as the Checks and the IP box show them then
        text = Fmt.MaskIps(text);
        if (LoginMask() is Regex logins) text = logins.Replace(text, "•••");
        text = HideNetworkNames(text, NetworkNames());
        e.Shown = text == e.Text ? null : text;
    }

    /// <summary>
    /// The Wi-Fi names in a Log line, as •••: the ones the app knows now (hotspot, adapters, the phone's Wi-Fi) and any name in the app's
    /// own lines that say one ("(connected to X)", hotspot "X"), so a name from before a change stays hidden too. A home SSID finds the home
    /// on public maps, and an iPhone's hotspot is often named after its owner.
    /// </summary>
    public static string HideNetworkNames(string text, IEnumerable<string> names)
    {
        text = Report.HideSsids(text ?? "", "•••");
        foreach (var n in (names ?? []).Where(n => n is { Length: >= 3 }).Distinct(StringComparer.Ordinal).OrderByDescending(n => n.Length))
            text = text.Replace(n, "•••", StringComparison.Ordinal);
        return text;
    }

    Regex _loginMask;
    string _loginMaskKey;

    /// <summary>The accounts' logins as one pattern, made again only when the logins change (MaskLog runs on every Log line and on all
    /// 600 at each account list read: one pattern per login per line froze the window with hundreds of accounts).</summary>
    Regex LoginMask()
    {
        var logins = _accounts.Select(a => a.Login).Where(l => !string.IsNullOrWhiteSpace(l)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var key = string.Join("\n", logins);
        if (key != _loginMaskKey) { _loginMaskKey = key; _loginMask = LoginsPattern(logins); }
        return _loginMask;
    }

    /// <summary>
    /// Every login as a whole word, case ignored; null with none. The longest first, so one login never stops at the start of a longer one
    /// (a match is a whole run of letters, digits and _, the same one each login on its own would have found).
    /// </summary>
    public static Regex LoginsPattern(IEnumerable<string> logins)
    {
        var list = (logins ?? []).Where(l => !string.IsNullOrWhiteSpace(l)).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(l => l.Length).Select(Regex.Escape).ToList();
        return list.Count == 0 ? null : new Regex(@"(?<![\w])(?:" + string.Join("|", list) + @")(?![\w])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    /// <summary>After Hide logins changes, or a new home IP or account list is known.</summary>
    void RemaskLog() { foreach (var e in _log) MaskLog(e); }

    // Every home IP known while the app is open, so a line with the home IP from before a change stays •••
    // after it (only the two now were masked). Kept in memory only, never saved.
    HashSet<string> _homeIpsSeen;

    /// <summary>Adds the home IPs known now (the saved one and the one measured) to those the Log hides.</summary>
    void NoteHomeIps()
    {
        _homeIpsSeen ??= new(StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(_s?.LastHomeIp)) _homeIpsSeen.Add(_s.LastHomeIp);
        if (!string.IsNullOrEmpty(_homePublic)) _homeIpsSeen.Add(_homePublic);
    }

    /// <summary>The home IPs that Save bug report leaves out: the ones now and every one before them while the app is open.</summary>
    string[] HomeIpsToHide()
    {
        NoteHomeIps();
        return _homeIpsSeen.ToArray();
    }

    void SideStatus_Click(object sender, MouseButtonEventArgs e) => NavNet.IsChecked = true;
    void Min_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    /// <summary>The maximize button's tip: what a click does now.</summary>
    public static string MaxTip(bool maximized) => Loc.T(maximized ? "Restore down" : "Maximize");

    void Max_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void Close_Click(object sender, RoutedEventArgs e) => Close();

    // ------------------------------------------------------------ Global hotkeys (Settings > Switch; by default Ctrl+Shift+F9 = switch, Ctrl+Shift+F10 = change IP and rejoin)

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    const int HotkeyId = 0x5157, RejoinHotkeyId = 0x5152;
    const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_NOREPEAT = 0x4000;
    const int WM_HOTKEY = 0x0312;
    IntPtr _hwnd;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        PlaceWithHandle(new System.Windows.Interop.WindowInteropHelper(this).Handle);   // before it shows (MainWindow.Place.cs)
        if (_demo) return;
        if (Application.Current != null) Application.Current.SessionEnding += (_, _) => OnSessionEnding();
        _hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        System.Windows.Interop.HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
        RegisterHotkeys();
        StartTray();
        ListenForShow();
        ListenForUninstall();
        StartCommands();
        UpdateJumpList();
    }

    void RegisterHotkeys()
    {
        RegisterOne(HotkeyId, _s.HotkeySwitch, "the Next account button");
        RegisterOne(RejoinHotkeyId, _s.HotkeyRejoin, "the Change IP & rejoin button");
        RegisterDevHotkeys();
    }

    void RegisterOne(int id, string text, string instead)
    {
        if (_hwnd == IntPtr.Zero) return;
        if (!Hotkey.TryParse(text, out var mods, out var vk))
            Log.Warn($"The hotkey \"{text}\" can't be used (pick another one in Settings > Quick actions and keys); use {instead}.");
        else if (!RegisterHotKey(_hwnd, id, mods | MOD_NOREPEAT, vk))
            Log.Warn($"The {text} hotkey is already in use by another program; pick another one in Settings > Quick actions and keys, or use {instead}.");
    }

    void UnregisterHotkeys()
    {
        if (_hwnd == IntPtr.Zero) return;
        UnregisterHotKey(_hwnd, HotkeyId);
        UnregisterHotKey(_hwnd, RejoinHotkeyId);
        UnregisterDevHotkeys();
    }

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // closing or Remove everything under way: a hotkey starts nothing (a switch mid-close cut it off halfway)
        if (msg == WM_HOTKEY && !TakesCommands(_closingDone, _removing))
        {
            handled = true;
            Log.Info("Hotkey ignored: the app is closing.");
            return IntPtr.Zero;
        }
        if (msg == WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            Telemetry.Click("Hotkey_Switch");
            Log.Info($"Hotkey {_s.HotkeySwitch}: switch.");
            _ = SwitchFromHotkey($"Hotkey {_s.HotkeySwitch}");
        }
        else if (msg == WM_HOTKEY && wParam.ToInt32() == RejoinHotkeyId)
        {
            handled = true;
            Telemetry.Click("Hotkey_Rejoin");
            _ = RejoinFromHotkey($"Hotkey {_s.HotkeyRejoin}");
        }
        else if (msg == WM_HOTKEY) OnDevHotkey(wParam.ToInt32(), ref handled);
        return IntPtr.Zero;
    }

    /// <summary>The first close with protection on. How the next start goes follows Turn on protection when the app starts (Guard.OnAtStart).</summary>
    /// <param name="cs2Open">R2 (1.1.2): CS2 is open, so its way through the phone stays open after the app closes (<see cref="Cs2KeepWarning"/>).</param>
    /// <param name="others">Dota 2 or Deadlock open (their names): their way through the phone stays open too, and the warning names them.</param>
    public static string CloseKeepText(string blocked, bool protectOnStart, bool cs2Open = false, IReadOnlyList<string> others = null) =>
        Loc.F("{0} stay blocked after you close the app, through the phone too, because nothing watches the phone's connection while the app is closed. They can connect again when you open the app {1}", blocked,
            protectOnStart ? Loc.T("(it starts with protection on: Connection > Page settings > Protection).") : Loc.T("(it starts with protection off, unless CS2 is still open)."))
        + (OpenGameNames(cs2Open, others) is { Count: > 0 } open ? "\n\n" + KeepWarning(open) : "")
        + "\n\n" + Loc.T("The app remembers your answer. To change it: Connection > Page settings > Protection > Turn off protection when closing the app.");

    /// <summary>
    /// R2 (1.1.2): closing with protection kept while CS2 is open leaves CS2's way through the phone open (a match must not be cut), and
    /// once the app is closed nothing notices the phone joining a Wi-Fi network (Guard.ClosedRules).
    /// </summary>
    public static string Cs2KeepWarning => Loc.T("CS2 is still open, so its way through the phone stays open after the app closes, and nothing watches the phone's connection: if the phone joins a Wi-Fi network, CS2 goes out through that network until you open the app again. To avoid it, close the app after the match.");

    /// <summary>The games open now whose way through the phone stays open after a close with Keep: CS2 first, then Dota 2 and Deadlock.</summary>
    public static List<string> OpenGameNames(bool cs2Open, IEnumerable<string> others) =>
        (cs2Open ? new[] { RegionGames.Cs2.Name } : Array.Empty<string>()).Concat(others ?? Array.Empty<string>()).ToList();

    /// <summary>
    /// One of CS2's texts said for the games open (<paramref name="names"/>): every language keeps "CS2" as it is, so their names take
    /// its place. With CS2 alone (or no name) the text stays as it is.
    /// </summary>
    public static string ForGames(string cs2Text, IReadOnlyList<string> names) =>
        names == null || names.Count == 0 ? cs2Text : cs2Text.Replace(RegionGames.Cs2.Name, string.Join(", ", names), StringComparison.Ordinal);

    /// <summary><see cref="Cs2KeepWarning"/> for the games open (<see cref="OpenGameNames"/>).</summary>
    public static string KeepWarning(IReadOnlyList<string> open) => ForGames(Cs2KeepWarning, open);

    /// <summary>
    /// Dota 2 and Deadlock open now and going through the phone (Guard.GamesOnPhone), by name: a close with Keep leaves their way through
    /// the phone open like CS2's, and turning protection off would move them to the home connection.
    /// </summary>
    List<string> OtherGamesOnPhone() => Guard.GamesOnPhone(_last?.EffectiveMode ?? _s.Mode, _s.SteamOnEgress)
        ? Guard.OtherGamesOpen().Select(g => g.Name).ToList() : new List<string>();

    /// <summary>The CS2 warning was in the question already on screen for this close: not asked twice.</summary>
    bool _cs2KeepWarned;

    /// <summary>Windows is shutting down or signing out: closing goes through without questions.</summary>
    bool _sessionEnding, _closeAsking;

    protected override void OnClosed(EventArgs e)
    {
        UnregisterHotkeys();
        // The Jump List stays on the taskbar after the app closes: with Hide usernames while OBS is open, without the accounts
        _closing = true;
        if (_s?.AutoStreamer == true) UpdateJumpList();
        StopCommands();
        StopSteamGames();
        StopDiscord();
        StopGameState(removeCfg: false);   // the cfg stays for the next start; only the port closes
        Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerModeChanged;   // a static event: it would hold the window
        Cs2Console.Joined -= OnCs2Joined;
        _tray?.Dispose();
        _tray = null;
        // The data counted since the last save. Closing goes on if it can't be written, but the Log says why.
        // And the window's place, when it moved (not after Remove: the settings folder may be gone)
        if (!_demo && (_s.DataMonthBytes > 0 || (_placeMoved && !_removing))) { try { SaveSettings(); } catch (Exception ex) { Log.Warn("Couldn't save the settings while closing: " + ex.Message); } }
        // Player flags' "last seen" not written yet (it waits up to 10 min): not after Remove, the folder may be gone
        if (!_removing) { try { SaveSeenOnClose(); } catch (Exception ex) { Log.Warn("Couldn't save the player flags while closing: " + ex.Message); } }
        base.OnClosed(e);
    }

    /// <summary>
    /// The window never opens bigger than the screen's work area (1366x768 at 125% leaves about 590 of height, under MinHeight):
    /// the pages scroll instead. Before the window is shown, so CenterScreen centres the size that fits.
    /// </summary>
    void ClampToWorkArea()
    {
        var wa = SystemParameters.WorkArea;
        (MinWidth, MinHeight, Width, Height) = FitWorkArea(MinWidth, MinHeight, Width, Height, wa.Width, wa.Height);
    }

    /// <summary>
    /// The sidebar's rows for its height (on a 1366x768 laptop at 125 % the window is 576 tall, under the 660 the sidebar
    /// was drawn for, and Profiles went under Log). 66 px rows and 24 px under the logo while they fit; else the gap goes to 8 and
    /// the eight rows share what is left, down to 44 px (48 left Profiles 9 px under Log at 1080p and 200 % with
    /// Update showing; NavTileFit keeps the icon and the name inside a 44 px row). SideEnds = the tiles' logo with its margins and the
    /// space under the version, 25 = the space over the version and the version.
    /// <paramref name="update"/>: the height the Update button takes over the version while it shows (at 574 it
    /// pushed Profiles under Log again).
    /// </summary>
    /// <summary>The tiles' height with the groups (54, the short tile the sidebar already used in small windows).</summary>
    public const double NavTileRow = 54;

    /// <summary>The tiles' logo (32 px, 14 px down) and the 20 px under the version: 66 (74 with the 40 px logo before).</summary>
    public const double SideEnds = 14 + 32 + 20;

    public static (double Row, double Gap) NavFit(double side, double update = 0, int rows = 8)
    {
        var room = side - SideEnds - 25 - Math.Max(0, update);
        rows = Math.Max(1, rows);
        if (room >= rows * 66 + 24) return (66, 24);
        return (Math.Clamp(Math.Floor((room - 8) / rows), 44, 66), 8);
    }

    /// <summary>The Update button's height with its 8 px under it, 0 while it is hidden (its RowPrimary minimum before it is measured).</summary>
    double UpdateBtnRoom() => UpdateBtn.Visibility == Visibility.Visible
        ? Math.Max(UpdateBtn.ActualHeight, UpdateBtn.MinHeight) + UpdateBtn.Margin.Top + UpdateBtn.Margin.Bottom : 0;

    void SideBar_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.HeightChanged) return;
        FitSideNav();
    }

    /// <summary>The rows of the sidebar that take room: its children that aren't Collapsed.</summary>
    public static int ShownIn(System.Windows.Controls.Panel p) => p.Children.OfType<UIElement>().Count(c => c.Visibility != Visibility.Collapsed);

    /// <summary>
    /// Log and Settings side by side, their icons only, the name in the tooltip: only in the tiles, and only while the pages
    /// scroll with Log and Settings one under the other (at 1080p and 200 % a fifth group's tile was cut under Log).
    /// <paramref name="extent"/> and <paramref name="viewport"/>: the pages' scroll now; <paramref name="row"/>: the row Log takes
    /// back when they go one under the other again. Measured, not counted: the rows' sum said 1080p at 200 % didn't fit
    /// before Integrations, and it did. They go back one under the other only with <see cref="FootSlack"/> to spare, so
    /// dragging the window's edge near the limit doesn't make them flip.
    /// </summary>
    public static bool NavFootSide(bool list, double extent, double viewport, bool sideNow, double row) =>
        !list && (sideNow ? extent + row > viewport - FootSlack : extent > viewport + 0.5);

    /// <summary>The room Log's row needs to spare before Log and Settings go back one under the other.</summary>
    public const double FootSlack = 16;

    /// <summary>Log's and Settings' names and tooltips while they sit side by side without them.</summary>
    readonly Dictionary<RadioButton, (string Name, object Tip)> _footNames = new();

    /// <summary>Log and Settings side by side (52 px each, the icon only) or one under the other as always.</summary>
    void FootSideBySide(bool on)
    {
        SideNavBottom.Orientation = on ? Orientation.Horizontal : Orientation.Vertical;
        SideNavBottom.HorizontalAlignment = on ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        var foot = SideNavBottom.Children.OfType<RadioButton>().ToList();
        foreach (var gone in _footNames.Keys.Except(foot).ToList()) _footNames.Remove(gone);   // the sidebar was drawn again
        foreach (var b in foot)
        {
            if (on && b.Content is string name)
            {
                // the name goes to the tooltip and stays the button's name for a screen reader
                _footNames[b] = (name, b.ToolTip);
                b.ToolTip = name;
                AutomationProperties.SetName(b, name);
                b.Content = null;
            }
            else if (!on && _footNames.Remove(b, out var was))
            {
                b.Content = was.Name;
                b.ToolTip = was.Tip;
                b.ClearValue(AutomationProperties.NameProperty);
            }
            b.Width = on ? 52 : double.NaN;
            // the 3 px mark is on the sidebar's left edge: the one on the right would sit in the middle, the tile shows it
            b.ApplyTemplate();
            if (b != foot[0] && b.Template?.FindName("bar", b) is FrameworkElement bar)
                if (on) bar.Visibility = Visibility.Collapsed; else bar.ClearValue(VisibilityProperty);
        }
    }

    void FitSideNav()
    {
        if (SideBar.ActualHeight <= 0) return;
        // the list's rows are 30 px and scroll when they don't fit; the tiles are 54 px (NavTileRow), shorter when the window is
        var tiles = _navId.Keys.Where(n => n.Visibility == Visibility.Visible && n.Style == FindResource("Nav")).ToList();
        // only what shows: the pages inside a closed group are there (Collapsed) but take no room, and counting them made the
        // tiles 49 px at 1240 x 800 instead of 54
        var others = ShownIn(SideNavTop) + ShownIn(SideNavBottom) - tiles.Count;
        // the line under Pinned is 17 px, not a row: its room comes off the height like the Update button's
        var rule = SideNavTop.Children.OfType<Border>().Any(b => b.Tag as string == PinnedRuleTag) ? 1 + 2 * PinnedRuleGap : 0;
        if (rule > 0) others--;
        // Log and Settings side by side while the pages don't fit (NavFootSide): set, laid out, measured, set again if it changed
        var side = !_listNow && _footSide;
        var row = FitRows(tiles, others + (side ? -1 : 0), rule, side);
        if (_listNow) { _footSide = false; return; }
        SideBar.UpdateLayout();
        var want = NavFootSide(_listNow, SideNavScroll.ExtentHeight, SideNavScroll.ViewportHeight, side, row);
        if (want != side) FitRows(tiles, others + (want ? -1 : 0), rule, want);
        _footSide = want;
        PageIntoView();
    }

    bool _footSide;

    /// <summary>While the tiles scroll, the page on screen's tile scrolls into view (its first copy that shows, Pinned's if pinned).</summary>
    void PageIntoView()
    {
        if (_listNow || SideNavScroll.ExtentHeight <= SideNavScroll.ViewportHeight + 0.5) return;
        if (_navs.TryGetValue(_page, out var l) && l.FirstOrDefault(b => b.IsVisible && SideNavTop.IsAncestorOf(b)) is { } tile) tile.BringIntoView();
    }

    /// <summary>The rows' height for the room (NavFit), the foot as asked; returns the row.</summary>
    double FitRows(List<RadioButton> tiles, int others, double rule, bool side)
    {
        FootSideBySide(side);
        var (row, gap) = _listNow ? (30, 16) : NavFit(SideBar.ActualHeight, UpdateBtnRoom() + rule, tiles.Count + others);
        if (!_listNow) row = Math.Min(row, NavTileRow);
        foreach (var nav in tiles) nav.Height = row;
        foreach (var t in SideNavTop.Children.OfType<System.Windows.Controls.Primitives.ToggleButton>().Where(t => !_listNow)) t.Height = row;
        SideNavTop.Margin = new Thickness(0, gap, 0, 0);
        var (tile, nameGap) = NavTileFit(row);
        SideBar.Resources["NavTile"] = new Thickness(8, tile, 8, tile);
        SideBar.Resources["NavNameGap"] = new Thickness(0, nameGap, 0, 0);
        return row;
    }

    /// <summary>
    /// The tile's space over and under it in its row, and the gap between the icon and the name (at 1080p and 200 % the rows
    /// are 50 px, and the 22 px icon, the 6 px gap and the 16 px name in a 42 px tile touched its top): 4 and 6 while the row is 56 or
    /// more, else 2 and 2.
    /// </summary>
    public static (double Tile, double NameGap) NavTileFit(double row) => row >= 56 ? (4, 6) : (2, 2);

    /// <summary>The steps the content grows in, and the most it grows (1.5 already gives 19 px text, too big).</summary>
    public const double ZoomStep = 0.125, ZoomMax = 1.25;

    /// <summary>
    /// Maximised on a 2560 x 1440 screen the app was very small. How much the window's content grows for the
    /// window's size. Half the room over 1240 x 800 goes to size, half to space, rounded down to steps of 0.125 (dragging the edge
    /// doesn't make it breathe at every pixel: it jumps only at about 1550 x 1000 and 1860 x 1200), at most 1.25. 1 at 1240 x 800
    /// and on laptops, 1.125 maximised at 1920 x 1080, 1.25 at 2560 x 1440. The window's size, never the screen's.
    /// </summary>
    public static double ZoomFor(double w, double h)
    {
        if (w <= 0 || h <= 0) return 1;
        var r = Math.Min(w / 1240, h / 800);
        var z = Math.Floor((1 + (r - 1) / 2) / ZoomStep + 1e-9) * ZoomStep;
        return Math.Clamp(z, 1, ZoomMax);
    }

    double _zoom = 1;

    /// <summary>The zoom now (1 until the window is big enough).</summary>
    public double Zoom => _zoom;

    /// <summary>
    /// The window's SizeChanged: when the step changes, the Zoom resource is swapped (not changed: what the templates hold is
    /// frozen) and the title bar's drag height follows the 40 px top bar. At 1 the window keeps Theme's own, so nothing changes.
    /// </summary>
    void ApplyZoom(double z)
    {
        if (z == _zoom) return;
        _zoom = z;
        Resources["Zoom"] = ZoomTransform(z);
        if (System.Windows.Shell.WindowChrome.GetWindowChrome(this) is { } chrome) chrome.CaptionHeight = 40 * z;
    }

    /// <summary>The Zoom resource for a step: Transform.Identity at 1 (as Theme's), else a frozen ScaleTransform.</summary>
    public static Transform ZoomTransform(double z)
    {
        if (z == 1) return Transform.Identity;
        var t = new ScaleTransform(z, z);
        t.Freeze();
        return t;
    }

    public static (double MinW, double MinH, double W, double H) FitWorkArea(double minW, double minH, double w, double h, double areaW, double areaH) =>
        (Math.Min(minW, areaW), Math.Min(minH, areaH), Math.Min(w, areaW), Math.Min(h, areaH));

    /// <summary>
    /// Before a question in OnClosing (e.Cancel already set): with the window hidden in the notification area (Quit in the icon's
    /// menu), the question has to show it, and WPF refuses Show while the window is still closing. Letting the Closing event end first
    /// fixes that; with the window on screen nothing waits.
    /// </summary>
    async Task AfterCancelledClose()
    {
        if (!IsVisible) await System.Windows.Threading.Dispatcher.Yield();
    }

    /// <summary>
    /// The close is under way (undoing the routes and the kill switch, Keep giving the phone its route back, Remove): a second X,
    /// Alt+F4 or Quit waits for it instead of ending the app halfway. Not when Windows signs out (WPF closes the window anyway).
    /// </summary>
    public static bool CloseWaits(bool closeBusy, bool sessionEnding) => closeBusy && !sessionEnding;

    /// <summary>What Turn off and close couldn't remove, said before the app goes (null: nothing to say). Never while Windows is shutting down.</summary>
    public static string CloseLeftText(string left, bool sessionEnding) => sessionEnding ? null : left;

    /// <summary>
    /// Windows signing out or shutting down: with Turn off protection when closing, and CS2 closed, every protection rule goes. With CS2
    /// open the shutdown can still be cancelled, so the kill switch stays and blocks from every connection instead (Guard.SessionEnding).
    /// </summary>
    public static bool CleanAtSessionEnd(bool cleanupOnExit, bool protOn, bool cs2Running) => cleanupOnExit && protOn && !cs2Running;

    bool _closeBusy;

    /// <summary>
    /// A step that closes Steam and opens it again, under way: an account switch (Steam.SwitchTo), or one of the others marked with
    /// <see cref="SteamStepBegins"/>. Steam is closed or closing until it ends and opens Steam again.
    /// </summary>
    Task _steamSwitch;

    /// <summary>The step in <see cref="_steamSwitch"/> when it isn't an account switch (English, for the Log): Restart Steam, Add account...</summary>
    string _steamStepWhat;

    /// <summary>
    /// Restart Steam, Add account, a Steam cleanup and the launch options change close Steam and open it again: from here until
    /// <see cref="SteamStepEnds"/> closing waits for them as for an account switch (FinishSwitchThenClose). Null when the app is
    /// closing or Windows is signing out: Steam isn't closed then, as nobody would be there to open it again.
    /// </summary>
    TaskCompletionSource SteamStepBegins(string what)
    {
        if (AppClosing) { Log.Info($"{what} stopped: the app is closing."); return null; }
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _steamSwitch = held.Task;
        _steamStepWhat = what;
        return held;
    }

    /// <summary>The step opened Steam again (or gave up): closing no longer waits for it.</summary>
    void SteamStepEnds(TaskCompletionSource held)
    {
        if (held == null) return;
        held.TrySetResult();
        if (_steamSwitch == held.Task) { _steamSwitch = null; _steamStepWhat = null; }
    }

    /// <summary>
    /// The app is closing, or waiting for a Steam step before it closes (_closeBusy): Steam isn't closed for a new step, and a step that
    /// opens Steam again doesn't open CS2 with it.
    /// </summary>
    bool AppClosing => ClosingStopsSwitch(_closingDone || _closeBusy, _sessionEnding);

    /// <summary>How long closing waits for an account switch to open Steam again before it opens Steam itself.</summary>
    public static readonly TimeSpan SwitchCloseLimit = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The switch step closing has to wait for (null: none). Not when Windows signs out: WPF closes the window without waiting, and
    /// Windows closes Steam itself.
    /// </summary>
    public static Task WaitsForSwitch(Task steamStep, bool sessionEnding) => steamStep is { IsCompleted: false } && !sessionEnding ? steamStep : null;

    /// <summary>A switch doesn't close Steam once the app is closing or Windows is signing out: nobody would be there to open it again.</summary>
    public static bool ClosingStopsSwitch(bool closingDone, bool sessionEnding) => closingDone || sessionEnding;

    /// <summary>True when the switch step ended (well or not) within <paramref name="limit"/>; it never throws.</summary>
    public static async Task<bool> SwitchFinished(Task steamStep, TimeSpan limit) =>
        steamStep == null || await Task.WhenAny(steamStep, Task.Delay(limit)) == steamStep;

    /// <summary>The switch didn't end in time and Steam is still closed: the app opens it (on the account it has) before it goes.</summary>
    public static bool OpensSteamAfterCut(bool finished, bool steamClosed) => !finished && steamClosed;

    /// <summary>
    /// Closing (X, Quit in the icon's menu) while an account switch has Steam closed: the switch puts the account in and opens Steam
    /// first, for <see cref="SwitchCloseLimit"/> at most, then the close goes on. Past the limit with Steam still closed, Steam opens
    /// on the account it has, so the app never exits with Steam left closed. The same for Restart Steam, Add account, a Steam cleanup
    /// and the launch options change (<paramref name="what"/>: which one; null for a switch).
    /// </summary>
    async Task FinishSwitchThenClose(Task steamStep, string what)
    {
        _closeBusy = true;   // a second X waits for this (CloseWaits)
        var step = what ?? "the account switch";
        Log.Info($"Closing: {step} has Steam closed; letting it open Steam first.");
        var text = what == null ? Loc.T("Finishing the account switch before closing…") : Loc.T("Opening Steam again before closing…");
        ShowProgress(text);
        Toast(text, true);
        var finished = await SwitchFinished(steamStep, SwitchCloseLimit);
        if (OpensSteamAfterCut(finished, Steam.Closed))
        {
            Log.Warn($"Closing: {step} didn't finish within {SwitchCloseLimit.TotalSeconds:0} s; opening Steam again before the app closes.");
            try { Steam.Launch(""); } catch (Exception ex) { Log.Warn(ex.Message); }
        }
        // Waited once: a step still running past the limit doesn't hold the next Close() for another round
        if (_steamSwitch == steamStep) { _steamSwitch = null; _steamStepWhat = null; }
        HideProgress();
        _closeBusy = false;
        Close();
    }

    /// <summary>
    /// Windows is signing out or shutting down: WPF closes the window without waiting for anything after the first await, so the
    /// Firewall rules (they survive a restart) go here, first and with a short limit. Turn off protection when closing: all of them
    /// (the Regions rule stays); Keep, or CS2 still open: the Whole PC rules go and the kill switch and the CS2 lock block from every
    /// connection (Guard.SessionEnding). Routes and the phone's
    /// metric go with a restart. Not for an update (the new copy keeps the rules) or a close already under way.
    /// </summary>
    void OnSessionEnding()
    {
        _sessionEnding = true;
        LetSwapFillTheName();   // an update changing its files' names: a second at most (MainWindow.UpdateSwap.cs)
        // Nothing may hold Windows up (and Windows closes Steam too): a switch cut here is only said in the Log
        if (_steamSwitch is { IsCompleted: false })
            Log.Warn(_steamStepWhat == null ? "Windows is signing out during an account switch; it didn't finish. Log in again from Accounts."
                : $"Windows is signing out during {_steamStepWhat}; it didn't finish.");
        if (_demo || !_protOn || _restored || _closingDone) return;
        _tick.Stop();
        // Dota 2 or Deadlock open through the phone counts as CS2 open: the shutdown can still be cancelled, so their lock stays and
        // blocks everything. Played from home (no lock), they don't stop Turn off when closing.
        var cs2 = Guard.GameHeldOpen(Steam.Cs2Running, Guard.OtherGamesOpen().Count, _last?.EffectiveMode ?? _s.Mode, _s.SteamOnEgress);
        var all = CleanAtSessionEnd(_s.CleanupOnExit, _protOn, cs2);
        // With Keep, or CS2 open (Windows closes it too): the block stays and lets nothing through until the app opens again
        var done = _guard.SessionEnding(all, cs2, TimeSpan.FromSeconds(2));
        Log.Info("Windows is signing out: " + (all ? "protection turned off"
            : "the Whole PC rules removed, the block stays and blocks every connection until the app opens again") + (done ? "." : " (not confirmed in time)."));
    }

    async void OnClosing(object sender, CancelEventArgs e)
    {
        if (CloseWaits(_closeBusy, _sessionEnding)) { e.Cancel = true; return; }
        // Settings > General > Close to the notification area: the X only hides the window; Quit in the icon's menu closes the app.
        // Only with the icon really there: a tray Windows refused (no notification area) would leave the app hidden with no way back
        if (GoesToTray(_s?.CloseToTray == true, _tray?.Shown == true, _quitting, _sessionEnding, _closingDone, _demo))
        {
            e.Cancel = true;
            HideToTray();
            return;
        }
        // An update is putting its files in place: never out in the middle of it (MainWindow.UpdateSwap.cs)
        if (SwapToWaitFor() is Task swap)
        {
            e.Cancel = true;
            await FinishSwapThenClose(swap);
            return;
        }
        // An update you accepted is still downloading: asked before anything else is stopped for the close
        if (_download.Running && !_download.Leaving && !_closingDone && !_sessionEnding)
        {
            e.Cancel = true;
            await CloseDuringDownload();
            return;
        }
        // Quit while an automation joins a server: the join stops (its question, if one is open, is a no), then the close goes on
        if (CloseStopsJoin(_autoJoinsRunning > 0, _joinStoppedForClose, _sessionEnding))
        {
            e.Cancel = true;
            _joinStoppedForClose = true;
            Log.Info("Closing: the automation's join is stopped first.");
            _commandCts?.Cancel();
            if (Dialog.Visibility == Visibility.Visible && CommandClosesQuestion(_dialogKind)) { CloseDialog(); _dialogTcs?.TrySetResult(false); }
            for (var i = 0; i < 50 && _command != null; i++) await Task.Delay(100);
            Close();
            return;
        }
        // An account switch (or Restart Steam, Add account...) with Steam closed finishes first (Steam opens again), then the close
        // goes on from the start
        if (WaitsForSwitch(_steamSwitch, _sessionEnding) is Task steamStep)
        {
            e.Cancel = true;
            await FinishSwitchThenClose(steamStep, _steamStepWhat);
            return;
        }
        // Closing mid-run would cut an account off halfway through its changes.
        if (_profBusy && !_closingDone)
        {
            e.Cancel = true;
            // a second Quit while the question is on screen: the first stays (it took the first's place, which then set _quitting back
            // and the second's "Stop and close" hid the app in the tray instead of closing it)
            if (_closeAsking) return;
            _closeAsking = true;
            bool stop;
            try
            {
                await AfterCancelledClose();
                stop = await Ask(Loc.T("Profiles are still changing"), Loc.T("Stop after the current account and close?"), Loc.T("Stop and close"));
            }
            finally { _closeAsking = false; }
            if (!stop) { StayOpen(); return; }
            _profCts?.Cancel();
            if (_profBusy) ClosingShows(Loc.T("Closing after the current account…"));
            while (_profBusy) await Task.Delay(200);
            Close();
            return;
        }
        if (_closingDone || _demo) return;
        // The first close with protection on asks once what to do with it, and the answer is kept (Settings > Protection).
        // Never for a Windows shutdown or sign-out (nothing may hold that up); an update sets _closingDone before it closes.
        if (_closeAsking) { e.Cancel = true; return; }   // the question is already on screen
        if (!_s.CleanupOnExit && !_s.CloseAsked && !_sessionEnding && ProtectionArmed)
        {
            e.Cancel = true;
            _closeAsking = true;
            bool keep;
            try
            {
                await AfterCancelledClose();
                var cs2Open = Steam.Cs2Running;
                var others = OtherGamesOnPhone();
                keep = await Ask(Loc.T("Close the app"), CloseKeepText(Blocked(_last), _s.ProtectOnStart, cs2Open, others), Loc.T("Keep and close"), Loc.T("Turn off and close"));
                _cs2KeepWarned = cs2Open || others.Count > 0;
            }
            finally { _closeAsking = false; }
            if (!keep && !_dialogCancelClicked) { StayOpen(); return; }   // Escape, or another question came up: the app stays open
            _s.CloseAsked = true;
            _s.CleanupOnExit = !keep;
            _uiLock = true;
            try { CleanupBox.IsChecked = _s.CleanupOnExit; } finally { _uiLock = false; }
            SaveSettings();
            Log.Info(keep ? "Closing: protection stays on after the app closes (asked once)." : "Closing: protection is turned off when the app closes (asked once).");
            Close();
            return;
        }
        // Keep (CleanupOnExit off) keeps a block that is on; with protection off there is no block, so the app's own test route and
        // Save mobile data go like with Turn off and close
        if (!_s.CleanupOnExit && _protOn)
        {
            e.Cancel = true;
            // R2 (1.1.2): with CS2 open the phone's way stays open and nothing watches it once the app is closed: said before it closes.
            // The same for Dota 2 and Deadlock going through the phone, by name
            var open = OpenGameNames(Steam.Cs2Running, OtherGamesOnPhone());
            if (open.Count > 0 && !_cs2KeepWarned && !_sessionEnding && _last?.Unprotected != true)
            {
                _closeAsking = true;
                bool go;
                try
                {
                    await AfterCancelledClose();
                    go = await Ask(ForGames(Loc.T("CS2 is still open"), open), KeepWarning(open), Loc.T("Close anyway"));
                }
                finally { _closeAsking = false; }
                if (!go) { StayOpen(); return; }
            }
            await KeepAndClose();
            return;
        }
        e.Cancel = true;
        // Removing the block with CS2 still in a match would send its next packets out with the home IP. In No phone mode it already
        // goes through home, so there is nothing to ask (not ProtectionArmed: Whole PC with no servers and no CS2 lock still moves CS2).
        // The same for Dota 2 and Deadlock going through the phone (their lock would go too), by name
        var inMatch = OpenGameNames(Steam.Cs2Running, OtherGamesOnPhone());
        if (inMatch.Count > 0 && !_restored && _protOn && _last?.Unprotected != true)
        {
            // Windows signing out or shutting down: no question may hold that up, so the block stays as with Keep
            if (!_sessionEnding)
            {
                // on screen as the others: a second X keeps this question, and no join is sent behind it
                _closeAsking = true;
                bool go;
                try
                {
                    await AfterCancelledClose();
                    go = await Ask(ForGames(Loc.T("CS2 is still open"), inMatch), ForGames(Loc.T("Turning protection off now would send CS2's traffic through your home connection. Close CS2 first, or close the app and keep protection on this time."), inMatch)
                        + "\n\n" + KeepWarning(inMatch), Loc.T("Keep protection and close"));
                }
                finally { _closeAsking = false; }
                if (!go) { StayOpen(); return; }
            }
            await KeepAndClose();
            return;
        }
        _closingDone = true;
        StopDownloadToClose();
        _closeBusy = true;
        // Same as Restore network: no tick may put the rules back while RestoreAll runs or while the process exits.
        _restored = true;
        _tick.Stop();
        ShowProgress(Loc.T("Turning off protection…"));
        ClosingShows(Loc.T("Turning off protection…"));

        // A Regions write still running finishes first (10 s at most), so the app doesn't close halfway through it. The Regions rule
        // itself stays: regions don't depend on protection.
        var got = await _regionGate.WaitAsync(TimeSpan.FromSeconds(10));
        string left = null;
        try { left = await _guard.RestoreAll(_servers.Select(s => s.Ip).Distinct().ToList(), keepRegions: true); }
        catch (Exception ex) { left = ex.Message; Log.Error("Closing: turning off protection stopped: " + ex.Message); }
        finally { if (got) _regionGate.Release(); }
        // What stayed is said before the app goes, with where to remove it (the same window as --restore)
        if (CloseLeftText(left, _sessionEnding) is string what)
        {
            HideProgress();
            App.RestoredWindow(what, false).ShowAndWait();
        }
        _closeBusy = false;
        Close();
    }

    /// <summary>
    /// Keep: the kill switch and the CS2 lock stay, the Whole PC rules, the phone's default route and (CS2 closed) the Whole PC routes
    /// go (Guard.KeepOnClose), so the PC isn't left without internet once the phone is gone. No sync puts anything back meanwhile.
    /// </summary>
    async Task KeepAndClose()
    {
        // The swap can have started under the question that led here
        if (SwapToWaitFor() is Task swap) { await FinishSwapThenClose(swap); return; }
        _closingDone = true;
        StopDownloadToClose();
        _closeBusy = true;
        _restored = true;
        _tick.Stop();
        ClosingShows(Loc.T("Closing… protection stays on."));
        // Dota 2 and Deadlock open keep their lock as it is, like CS2's (a match isn't cut without a question)
        try { await _guard.KeepOnClose(Steam.Cs2Running, Guard.OtherGamesOpen()); }
        catch (Exception ex) { Log.Error("Closing: the Whole PC rules or the phone's default route weren't given back: " + ex.Message); }
        _closeBusy = false;
        Close();
    }
}
