using System.Windows;
using SRT.Core;

namespace SRT;

// Regions: which CS2 matchmaking regions cs2.exe can reach (Firewall rule on Valve's relays, see Core/Network/Regions.cs)
public partial class MainWindow
{
    System.Collections.ObjectModel.ObservableCollection<RegionItem> _regions => _regionGame.Rows;
    List<RegionInfo> _regionInfos => _regionGame?.Infos;
    SdrConfig _sdr => _regionGame?.Config;
    readonly SemaphoreSlim _regionGate = new(1);
    bool _regionsReady;

    /// <summary>Once, when the window loads (the page is in the tree even while hidden): reads the list and puts the rule back.</summary>
    async void PageRegions_Loaded(object sender, RoutedEventArgs e)
    {
        if (_regionsReady) return;
        _regionsReady = true;
        InitRegionGames();
        if (_demo) return;   // the demo fills the page itself
        // After Restore network the rule is gone; it comes back with protection (Run leak test or the next start).
        _queryTimer.Tick += async (_, _) => await Task.WhenAll(_regionGames.Select(KeepRegionRule));
        // Nothing blocked here, but the rule is machine-wide: another copy of the app (or a reset settings.json) may have left one.
        if (!_restored)
        {
            var remaining = await Task.Run(Firewall.Remaining);
            foreach (var state in _regionGames.Where(g => g.Settings.BlockedRegions.Count == 0 && Regions.RuleLeft(remaining, game: g.Game)))
            {
                if (_restored) return;
                var game = state.Game;
                var (removed, line) = await Task.Run(() => RemoveLeftoverRule(NetworkBroker.Current, game, Adb.Elevated, Firewall.Remaining));
                if (removed) Log.Warn(line); else Log.WarnOnce("regions-leftover|" + game.RuleName, line);
            }
        }
        if (_restored) return;
        _regionRulesReady = true;
        RegionGamePicker.IsEnabled = true;
        await Task.WhenAll(_regionGames.Where(g => g == _cs2Regions || g.Settings.BlockedRegions.Count > 0 || g.PendingPreset != null)
            .Select(g => LoadRegions(atStart: true, state: g)));
        PingRegionsAtStart();
    }

    /// <summary>
    /// A rule of <paramref name="game"/> left in the Firewall by another copy of the app, with nothing blocked here. Without admin rights
    /// Windows refuses, so nothing is tried. With them it is removed and read back: the Log says it went only when it went, else one line
    /// that it is still there. <paramref name="read"/>: the app's rules now (Firewall.Remaining).
    /// </summary>
    public static (bool Removed, string Line) RemoveLeftoverRule(INetworkBroker net, RegionGame game, bool admin, Func<IEnumerable<string>> read)
    {
        var still = $"Regions: a {game.Name} rule from another copy of the app is still in the Firewall";
        if (!admin) return (false, still + ". Only the app run as administrator can remove it.");
        net.RemoveRule(game.RuleName);
        return Regions.RuleLeft(read(), unreadableCounts: true, game: game)
            ? (false, still + ": Windows didn't let the app remove it.")
            : (true, $"Regions: removed a leftover {game.Name} rule from another copy of the app.");
    }

    /// <summary>
    /// The window can open on Regions (StartOnRegions), before the list is read and before the first sync says which
    /// connection to measure through, so the page being shown (PageRegions_VisibleChanged) comes too early for the pings. Called
    /// when each of the two is done: the pings come by themselves whichever ends last, once.
    /// </summary>
    void PingRegionsAtStart()
    {
        if (_demo || !RegionsPingDue(PageRegions.IsVisible, _regionRulesReady, _regionGame?.PingedAt ?? DateTime.MinValue, DateTime.Now)) return;
        _ = PingRegions(quiet: true);
    }

    /// <summary>
    /// A region rule Windows Firewall didn't take: what it said, that the app tries again by itself (RetryAt, 2 minutes later), and
    /// what to look at meanwhile.
    /// </summary>
    public static string RegionsRuleErrorText(string error) =>
        Loc.F("Couldn't change the Firewall ({0}). The app tries again in 2 minutes. Check that Windows Firewall is on and not managed by another security app.", (error ?? "").Trim().TrimEnd('.'));

    /// <summary>The page is on screen, its list was read, and the pings are older than 2 minutes (or were never measured).</summary>
    public static bool RegionsPingDue(bool pageVisible, bool listReady, DateTime pingedAt, DateTime now) =>
        pageVisible && listReady && (now - pingedAt).TotalMinutes >= 2;

    async void PageRegions_VisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        // Leaving the page (or hiding the window) stops Test the connection, as its Stop does; what was measured stays
        if (!PageRegions.IsVisible) { StopRegionTests(_regionGames); return; }
        if (_demo || !_regionRulesReady) return;
        await OpenRegionGame(_regionGame);
    }

    /// <summary>Stops every Test the connection that runs (each game's own Stop). Returns how many it stopped.</summary>
    static int StopRegionTests(IEnumerable<RegionGameState> games)
    {
        var n = 0;
        foreach (var g in games ?? Enumerable.Empty<RegionGameState>())
            if (g.Testing && g.TestStop is { IsCancellationRequested: false } stop) { stop.Cancel(); n++; }
        return n;
    }

    /// <summary>
    /// The line saying where the list and the pings come from gets only the room the header has left, so Refresh stays in the window
    /// (in Spanish at 1080p and 200 % Refresh ended 126 px past the window's edge).
    /// </summary>
    void RegionDialRoom_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (PageRegions.ColumnDefinitions.Count < 3 || PageRegions.RowDefinitions.Count < 3) return;
        // The list grows with the page (RegionListWidth); the dial's column is what is left, worked out here because the
        // grid hasn't measured it again yet inside this same event
        var page = PageRegions.ActualWidth;
        var list = RegionListWidth(page);
        var col = PageRegions.ColumnDefinitions[0];
        if (Math.Abs(col.Width.Value - list) > 0.5) col.Width = new GridLength(list);
        var left = DialLeft(Math.Max(0, page - list - 28), PageRegions.RowDefinitions[2].ActualHeight - 16);
        if (Math.Abs(RegionDialView.Margin.Left - left) > 0.5) RegionDialView.Margin = new Thickness(left, 16, 0, 0);
        // The header spans the three columns, which the dial's least width can make wider than the page (1080p at 200 %): it
        // takes the page's width instead, so Refresh at its right end stays in the window
        if (page > 0 && !(Math.Abs(RegionsHead.Width - page) <= 0.5)) RegionsHead.Width = page;
        RegionsHead_SizeChanged(sender, e);
    }

    /// <summary>
    /// The list's width for the page's (maximised at 2560 x 1440 the list stayed a narrow column with the dial alone
    /// growing). 420 up to a 1100 px page (the 1240 x 800 window's is about 1086), then 0.3 of every pixel more, 600 at most.
    /// </summary>
    public static double RegionListWidth(double page) => Math.Clamp(420 + (page - 1100) * 0.3, 420, 600);

    /// <summary>The room next to the dial that is still the 1240 x 800 window's (about 63 px): up to it the dial stays by the list.</summary>
    public const double DialSlack = 70;

    /// <summary>
    /// The dial's left margin in its column. The dial is square and as tall as the room, so a wide window (maximised,
    /// ~450 px over) left it by the list with the room empty on its right. Up to <see cref="DialSlack"/> over it stays where it was
    /// (the 1240 window doesn't move); from twice that it sits in the middle of the room; in between it slides, never jumps.
    /// </summary>
    public static double DialLeft(double room, double tall)
    {
        if (room <= 0 || tall <= 0) return 0;
        var over = room - Math.Min(room, tall);
        return over / 2 * Math.Clamp((over - DialSlack) / DialSlack, 0, 1);
    }

    /// <summary>
    /// Regions' Page settings: Regions has no settings of its own, so its gear opens a strip under the header with what else
    /// touches the regions (blocks that stay until Allow all, Windows Firewall, the connection the ping goes through), as every
    /// page's gear opens that page's settings. The gear and the strip's X toggle it; Esc closes it.
    /// </summary>
    void RegionsInfo_Click(object sender, RoutedEventArgs e) =>
        RegionsInfo.Visibility = RegionsInfo.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>Esc closes the strip while it is open and Regions is the page in view.</summary>
    public static bool RegionsInfoEsc(bool open, bool regionsInView, System.Windows.Input.Key key) =>
        open && regionsInView && key == System.Windows.Input.Key.Escape;

    /// <summary>The strip's What goes through the phone link: the Connection page (its modes are there), or Settings when Connection is turned off.</summary>
    void RegionsInfoMode_Click(object sender, RoutedEventArgs e)
    {
        RegionsInfo.Visibility = Visibility.Collapsed;
        ShowPage(PageRegistry.Find("Connection") is PageEntry p && PageOn(p) ? "Connection" : "Settings");
    }

    // Also on the two buttons' SizeChanged and from the page's (RegionDialRoom_SizeChanged). The header spans the list, the gap and the dial's column, and at
    // 1080p and 200 % the dial's least width makes those columns wider than the page: measured on the header alone, the source
    // line took that extra room and pushed Refresh out of the window. So the room is the narrower of the header and the page.
    void RegionsHead_SizeChanged(object sender, SizeChangedEventArgs e) =>
        RegionsSource.MaxWidth = RegionsSourceRoom(HeaderRoom(RegionsHead.ActualWidth, PageRegions.ActualWidth), RegionsRefreshBtn.ActualWidth + RegionsTestBtn.ActualWidth + 10);

    /// <summary>The header's room: its own width, never more than the page it sits on (0 while the page isn't laid out).</summary>
    public static double HeaderRoom(double header, double page) => page > 0 ? Math.Min(header, page) : header;

    /// <summary>The header's width less the title's 240, the 16 between them, Refresh and its 10 px gap; 560 at most.</summary>
    public static double RegionsSourceRoom(double header, double refresh) => Math.Clamp(header - 240 - 16 - 10 - refresh + 8, 0, 560);

    async void RegionsRefresh_Click(object sender, RoutedEventArgs e)
    {
        if (!_regionRulesReady) return;
        var state = _regionGame;
        // Valve's list can take up to 10 s: the button says so (then "Measuring…" while the pings run, as before)
        using (Busy(sender, "Loading…")) await LoadRegions(atStart: false, asked: true, state: state);
        // Keep the Valve warning visible even when the ping finishes before it expires.
        if (state == _regionGame) await PingRegions(quiet: state.Config?.FromCache == true);
    }

    /// <summary>Valve's list (or the saved copy), the rows, and the rule rebuilt when the list's revision changed.</summary>
    async Task LoadRegions(bool atStart, bool quiet = false, bool asked = false, RegionGameState state = null)
    {
        state ??= _regionGame;
        if (state.Loading || _restored) return;
        state.Loading = true;
        state.TriedAt = DateTime.Now;
        if (state == _regionGame && state.Config == null) ShowRegionsStatus();
        try
        {
            var (cfg, infos) = await Task.Run(async () =>
            {
                var config = await Regions.Load(game: state.Game);
                return (config, config == null ? null : Regions.Group(config));
            });
            if (_restored) return;
            if (cfg == null)
            {
                if (state != _regionGame) return;
                if (state.Config == null)
                {
                    state.Loading = false;
                    RegionHeader.Visibility = Visibility.Hidden;
                    ShowRegionsStatus();
                    if (!atStart && !quiet) Toast(Loc.T("Couldn't reach Valve. Check the internet connection and press Refresh again."), false);
                }
                else if (!atStart && !quiet) Toast(Loc.F("Couldn't reach Valve: still using the list from {0}.", Fmt.When(state.Config.FetchedAt)), false);
                return;
            }
            // Refresh offline said nothing about Valve; opening the page offline stays quiet (it tries every time)
            if (cfg.FromCache && asked && state == _regionGame) Toast(Loc.F("Couldn't reach Valve: still using the list saved on {0}.", Fmt.When(cfg.FetchedAt)), false);
            var changed = state.Config != null && state.Config.Revision != cfg.Revision;
            state.Config = cfg;
            // Same list as before (the hourly read, mostly): the rows stay as they are, so the list doesn't jump to the top.
            if (!Regions.SameRows(state.Infos, infos)) ShowRegionRows(state, infos);
            if (await ApplyPendingRegionPreset(state)) return;
            var kept = KeepShortcut(state, atStart, quiet);
            // Valve adds and moves relays: a new revision means new IPs to block for the same regions.
            var settings = state.Settings;
            if (settings.BlockedRegions.Count > 0 && (atStart || changed || kept || cfg.Revision != settings.RegionsRevision))
            {
                if (cfg.Revision != settings.RegionsRevision && settings.RegionsRevision != 0)
                    Log.Info($"Regions: {state.Game.Name}'s relay list changed (revision {cfg.Revision}), rebuilding the rule.");
                await ApplyRegions(state, quiet: true);
            }
            else ShowRegionsStatus();
        }
        finally { state.Loading = false; ShowRegionsStatus(); }
    }

    /// <summary>After a shortcut (Only this region, Closest 3, your continent only, Ping under): cities Valve added since then stay off too. True when the set grew.</summary>
    bool KeepShortcut(RegionGameState state, bool atStart, bool quiet)
    {
        var settings = state.Settings;
        if (settings.RegionsKeep is not { Count: > 0 } keep) return false;
        var now = ShortcutSet(state.Infos, keep);
        if (Regions.KeepOnly(state.Infos, keep) == null)
        {
            if (!quiet) Log.Warn("Regions: none of the regions your shortcut kept on is in Valve's list any more. The regions Valve added stay off and the previous rule stays until you pick again.");
            if (!atStart && !quiet && state == _regionGame) Toast(Loc.T("The regions your shortcut kept on aren't in Valve's list any more. Pick again."), false);
        }
        var added = now.Except(settings.BlockedRegions).ToList();
        if (added.Count == 0) return false;
        settings.BlockedRegions = settings.BlockedRegions.Union(added).OrderBy(x => x, StringComparer.Ordinal).ToList();
        SaveSettings();
        foreach (var r in state.Rows) r.Allowed = !settings.BlockedRegions.Contains(r.Id);
        Log.Info($"Regions: Valve added {Fmt.CountEn(added.Count, "region")}, kept off by your shortcut: {string.Join(", ", added)}.");
        return true;
    }

    /// <summary>
    /// What a shortcut leaves off in today's list: every region but the ones it kept on. With none of them left
    /// (on the live shortcut too), every region: the cities Valve added since stay off instead of being the only ones on, and
    /// ApplyRegions keeps the previous list's rule and says so until you pick again.
    /// </summary>
    public static HashSet<string> ShortcutSet(IEnumerable<RegionInfo> infos, IEnumerable<string> keep)
    {
        var list = infos.ToList();
        return Regions.KeepOnly(list, keep) ?? list.Select(r => r.Id).ToHashSet();
    }

    /// <summary>Fills the list, keeping the pings already measured.</summary>
    void ShowRegionRows(RegionGameState state, List<RegionInfo> infos)
    {
        state.Infos = infos;
        var old = state.Rows.ToDictionary(r => r.Id, r => (r.PingMs, r.Quality));
        var blocked = state.Settings.BlockedRegions.ToHashSet();
        state.Rows.Clear();
        foreach (var info in infos)
        {
            var (ping, quality) = old.TryGetValue(info.Id, out var o) ? o : (-2, null);
            // CS2 only: Paris and Guam are relays with no CS2 servers (Dota 2 and Deadlock have their own lists of servers)
            var relayOnly = state.Game == RegionGames.Cs2 && Cs2Sites.IsRelayOnly(info);
            state.Rows.Add(new RegionItem { Info = info, Allowed = !blocked.Contains(info.Id), PingMs = ping, Quality = quality,
                RelayOnly = relayOnly, RelayTo = relayOnly ? Cs2Sites.Through(info, state.Config, null, infos) : null });
        }
        ShowRegionsStatus();
    }

    // ------------------------------------------------------------ Ping

    /// <summary>The ping of every region of <paramref name="state"/> (null = the game on the page; the tray asks for CS2's).</summary>
    async Task PingRegions(bool quiet, RegionGameState state = null)
    {
        state ??= _regionGame;
        if (_demo || state == null || state.Pinging || state.Testing || state.Infos == null) return;
        var local = PingVia?.LocalIp;
        if (local == null)
        {
            // Through the phone while protection is on (the number has to be what the game feels, never from the home IP), else at home
            if (!quiet) Toast(NoPingPathText, false);
            ShowRegionsStatus();
            return;
        }
        state.Pinging = true;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        state.PingDone = done.Task;
        var pingedHome = PingedOnHome;
        var homeIsPhone = pingedHome && _last != null && HomeIsPhone(_last);
        var via = Guard.KeyOf(PingVia);
        ShowRegionsStatus();
        try
        {
            var pings = await Regions.PingAll(state.Infos, local);
            foreach (var r in state.Rows) r.PingMs = pings.GetValueOrDefault(r.Id, -1);
            state.PingedAt = DateTime.Now;
            state.PingedHome = pingedHome;
            state.HomeIsPhone = homeIsPhone;
            state.PingedVia = via;
            state.View?.Refresh();
            if (!quiet && Speaks(state)) Toast(Loc.F("{0} of {1} regions answered.", pings.Count(p => p.Value >= 0), pings.Count), pings.Any(p => p.Value >= 0));
        }
        finally
        {
            state.Pinging = false;
            done.TrySetResult();
            ShowRegionsStatus();
        }
    }

    /// <summary>
    /// The path CS2 uses: the home connection with protection off or in No phone mode (beta.10: Regions doesn't wait for the cable),
    /// the phone while protection is on. With protection on and the phone not there, nothing is measured: the ping would leave from
    /// the home IP while you asked for the phone. The page says where the ping was measured.
    /// </summary>
    Adapter PingVia => PingOnHome(_s.NoPhone, _protOn) ? HomeAdapter : _last?.Egress;

    /// <summary>Why nothing can be measured now (the ping and Test the connection say the same).</summary>
    string NoPingPathText => PingedOnHome ? Loc.T("No connection to measure the ping through.")
        : NoLinkWhy(_last) + Loc.T(" With protection on, the ping is only measured through the phone. Turning regions on and off still works.");

    public static bool PingOnHome(bool noPhone, bool protOn) => noPhone || !protOn;

    /// <summary>
    /// The game uses the home connection on purpose: No phone mode, or protection off with Settings > Use the app with protection off.
    /// Then Servers, Join and Log in with CS2 go ahead on the home connection instead of waiting for protection.
    /// </summary>
    public static bool HomeOnPurpose(bool noPhone, bool protOn, bool useWithOff) => noPhone || (!protOn && useWithOff);

    bool OnHome => HomeOnPurpose(_s.NoPhone, _protOn, _s.UseWithProtectionOff);

    bool PingedOnHome => PingOnHome(_s.NoPhone, _protOn);

    string MeasureFirst => PingVia == null && !PingedOnHome ? Loc.T("Measure the ping first. ") + NoLinkWhy(_last) + Loc.T(" With protection on, the ping is only measured through the phone.") : Loc.T("Measure the ping first: press Refresh.");

    /// <summary>The page's grey line while protection is on and nothing can be measured: connect the phone, or wait for its check.</summary>
    public static string NoPingSuffix(GuardReport rep) => rep?.Candidate != null
        ? Loc.T(" · the ping waits until the phone's connection is checked (protection is on)")
        : Loc.T(" · connect the phone to measure ping (protection is on)");

    Dictionary<string, int> MeasuredPings(RegionGameState state = null) => (state ?? _regionGame).Rows.Where(r => r.PingMs >= 0).ToDictionary(r => r.Id, r => r.PingMs);

    /// <summary>
    /// A toast about <paramref name="state"/> is said when it is the game on the page, or the game a command from the
    /// notification area is changing (CS2's, while the page may show Dota 2). Background work on another game stays quiet.
    /// </summary>
    bool Speaks(RegionGameState state) => state != null && (state == _regionGame || state == _trayRegionsAsked);

    RegionGameState _trayRegionsAsked;

    // ------------------------------------------------------------ Turning regions on and off

    async void RegionToggle_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not RegionItem r) return;
        var set = _regionGame.Settings.BlockedRegions.ToHashSet();
        if (r.Allowed) set.Remove(r.Id); else set.Add(r.Id);
        var blocking = !r.Allowed;
        var applied = await SetBlocked(set, keepUnknown: true);
        // After Pick my regions, the first region turned off is said by name (the click should show it did something)
        if (RegionsFirstBlockText(_regionsFirstPick, blocking, applied, r.City) is string said)
        {
            _regionsFirstPick = false;
            Toast(said, Tone.Ok);
        }
    }

    /// <summary>A click on a spoke of the dial does what that region's switch does.</summary>
    void RegionDial_SpokeClicked(RegionItem r)
    {
        var set = _regionGame.Settings.BlockedRegions.ToHashSet();
        if (r.Allowed) set.Add(r.Id); else set.Remove(r.Id);
        r.Allowed = !r.Allowed;
        _ = SetBlocked(set, keepUnknown: true);
    }

    /// <summary>
    /// A click on a continent's name on the dial (it toggled the city beside the name): all its regions on, or all off when
    /// they are all on. Turning off the last regions left is refused by SetBlocked, as with a spoke.
    /// </summary>
    void RegionDial_ContinentClicked(string continent)
    {
        if (_regionGame == null) return;
        _ = SetBlocked(ContinentToggled(_regionGame.Settings.BlockedRegions, _regionGame.Rows, continent), keepUnknown: true);
    }

    /// <summary>The blocked set after a click on a continent's name: its regions all allowed, or all blocked when they all were allowed.</summary>
    public static HashSet<string> ContinentToggled(IEnumerable<string> blocked, IEnumerable<RegionItem> rows, string continent)
    {
        var set = (blocked ?? Enumerable.Empty<string>()).ToHashSet();
        var ids = (rows ?? Enumerable.Empty<RegionItem>()).Where(r => r.Continent == continent).Select(r => r.Id).ToList();
        if (ids.Count == 0) return set;
        if (ids.All(id => !set.Contains(id))) set.UnionWith(ids);
        else set.ExceptWith(ids);
        return set;
    }

    /// <summary>The dial's limit knob dragged: the "Ping under" slider follows (nothing is blocked until Block slower).</summary>
    void RegionDial_LimitDragged(int ms) => RegionsMaxPing.Value = Math.Clamp(ms, RegionsMaxPing.Minimum, RegionsMaxPing.Maximum);

    // The row under the mouse lights its spoke in the dial, and the dial's spoke under the mouse does the same here.
    void RegionRow_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e) =>
        RegionDialView.HoverId = ((sender as FrameworkElement)?.DataContext as RegionItem)?.Id;

    void RegionRow_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e) => RegionDialView.HoverId = null;

    // A continent's line under the mouse lights all its spokes.
    void RegionGroup_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e) =>
        RegionDialView.HoverId = ((sender as FrameworkElement)?.DataContext as System.Windows.Data.CollectionViewGroup)?.Items.OfType<RegionItem>().FirstOrDefault()?.Continent;

    void RegionOnly_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not RegionItem r || _regionInfos == null) return;
        _ = SetBlocked(Regions.AllExcept(_regionInfos, new[] { r.Id }), keep: new[] { r.Id });
    }

    void RegionsClosest_Click(object sender, RoutedEventArgs e) => _ = Closest3(_regionGame);

    /// <summary>
    /// Closest 3 for <paramref name="state"/>: the page's pill and the notification area's line. <paramref name="measureFirst"/> (the
    /// tray): with nothing measured yet, the ping is measured first on the same path as Refresh; when it can't be (protection
    /// on, no phone) the message is the page's.
    /// </summary>
    /// <param name="stillWanted">The notification area's Closest 3: asked after measuring, false when a later
    /// pick in the menu came first, and then nothing changes.</param>
    async Task<bool> Closest3(RegionGameState state, bool measureFirst = false, Func<bool> stillWanted = null)
    {
        if (NoRegionList(state)) return false;
        bool Stale() => RoundStale(state);
        if (measureFirst && (state.Pinging || Stale() || !state.Rows.Any(r => r.PingMs >= 0)))
        {
            var picks = state.Picks;
            // A second Closest 3 while the first one measures waits for that round (the first then sees a
            // later pick and changes nothing), instead of finding no numbers and asking to measure
            if (state.Pinging) await state.PingDone;
            else await PingRegions(quiet: true, state);
            if (stillWanted?.Invoke() == false)
            {
                Log.Info("Regions: Closest 3 from the notification area menu changed nothing: a later pick in the menu came while it measured.");
                return false;
            }
            // A pick on the page (Only this region, Allow all, a switch, a preset) also came later
            if (LaterPick(picks, state.Picks))
            {
                Log.Info("Regions: Closest 3 from the notification area menu changed nothing: regions were picked on the page while it measured.");
                return false;
            }
        }
        // Numbers measured on the other connection are kept on the page, marked old, but never picked from
        if (Stale()) { Toast(Loc.T("The ping on the page was measured on another connection. Press Refresh to measure it on the one the game uses now."), false); return false; }
        var pick = Regions.ClosestOfRound(ClosestRows(state), TestIsNewest(state), 3);
        if (pick.Ids.Count < 3) { Toast(pick.FromTest ? ClosestTestText(pick.Measured, pick.Valid) : ClosestText(pick.Measured, pick.Valid, MeasureFirst), false); return false; }
        return await SetBlocked(Regions.AllExcept(state.Infos, pick.Ids), keep: pick.Ids, state: state);
    }

    /// <summary>The set the 30 s check read the rule against is still the saved one: no pick since, the same list.</summary>
    public static bool SameRegionSet(List<string> checkedSet, List<string> savedNow, int picksBefore, int picksNow) =>
        ReferenceEquals(checkedSet, savedNow) && !LaterPick(picksBefore, picksNow);

    /// <summary>Regions were picked since <paramref name="before"/> was read (RegionGameState.Picks).</summary>
    public static bool LaterPick(int before, int now) => now != before;

    /// <summary>Test the connection is the newest round on the page (its regions, not the older pings, are what Closest 3 reads).</summary>
    public static bool TestIsNewest(DateTime testedAt, DateTime pingedAt, int tested) => testedAt != default && testedAt >= pingedAt && tested > 0;

    static bool TestIsNewest(RegionGameState s) => TestIsNewest(s.TestedAt, s.PingedAt, s.TestedIds.Count);

    /// <summary>Each row for Closest 3: its ping, and the test's result only for a region the last test measured.</summary>
    static IEnumerable<(string, int, RegionQuality)> ClosestRows(RegionGameState s) => s.Rows.Select(r => (r.Id, r.PingMs, s.TestedIds.Contains(r.Id) ? r.Quality : null));

    /// <summary>Closest 3 after a test with fewer than 3 usable results (an answer, under the weak loss).</summary>
    public static string ClosestTestText(int tested, int usable) =>
        Loc.F("The last test measured {0} and only {1} gave a usable result (answers, under 20% loss). Press Refresh to measure every region, then Closest 3 again.",
            Fmt.Count(tested, "region"), usable);

    /// <summary>
    /// Closest 3 with fewer than 3 pings: measure first only when nothing was measured (with 2 answers it asked to measure,
    /// and Refresh gave the same). <paramref name="measured"/> counts the regions pinged, answered or not.
    /// </summary>
    public static string ClosestText(int measured, int answered, string measureFirst) =>
        measured == 0 ? measureFirst
        : answered == 0 ? Loc.T("No region answered the ping. Press Refresh to measure again.")
        : Loc.F("Only {0} answered the ping, so there aren't 3 to keep. Use Only this region, or Refresh to measure again.", Fmt.Count(answered, "region"));

    /// <summary>Your continent: from the lowest ping, else from your home country (null = the shortcut hides).</summary>
    string MyContinent => ContinentOf(_regionGame);

    /// <summary>The continent of <paramref name="state"/>'s "… only" shortcut (null: unknown, the shortcut hides).</summary>
    string ContinentOf(RegionGameState state) =>
        state == null ? null : Regions.HomeContinent(state.Rows.Select(r => r.Info).ToList(), MeasuredPings(state), _homeInfo?.Country ?? _egressInfo?.Country);

    void RegionsContinent_Click(object sender, RoutedEventArgs e)
    {
        if (RegionsContinentBtn.Tag is string c) _ = ContinentOnly(_regionGame, c);
    }

    /// <summary>"Europe only" for <paramref name="state"/>: every region of <paramref name="continent"/> on, the rest off.</summary>
    async Task<bool> ContinentOnly(RegionGameState state, string continent)
    {
        if (NoRegionList(state) || continent == null) return false;
        return await SetBlocked(Regions.AllExcept(state.Infos, state.Infos.Where(r => r.Continent == continent).Select(r => r.Id)),
            keep: new[] { Regions.ContinentKey(continent) }, state: state);
    }

    // "✓ All allowed" on the button, also when nothing was blocked and nothing on the page changed
    async void RegionsAllowAll_Click(object sender, RoutedEventArgs e) { if (await AllowAll(_regionGame)) Mark(sender as FrameworkElement, "All allowed"); }

    /// <summary>Allow all for <paramref name="state"/>, with or without Valve's list.</summary>
    async Task<bool> AllowAll(RegionGameState state)
    {
        if (state == null) return false;
        if (state.Infos == null && !_demo) return await AllowAllWithoutList(state);
        return await SetBlocked(new HashSet<string>(), state: state);
    }

    /// <summary>
    /// Allow all needs no list: with Valve out of reach and no saved copy, the regions turned off before still had
    /// their Firewall rule and the page had no way to lift it (only --restore, which also takes protection off). The rule goes by its
    /// name and is read back before the page says so.
    /// </summary>
    async Task<bool> AllowAllWithoutList(RegionGameState state, bool quiet = false)
    {
        state.Picks++;   // a later pick, as in SetBlocked
        state.Settings.BlockedRegions = new();
        state.Settings.RegionsKeep = null;
        SaveSettings();
        await _regionGate.WaitAsync();
        bool left;
        try
        {
            var game = state.Game;
            left = await Task.Run(() =>
            {
                NetworkBroker.Current.RemoveRule(game.RuleName);
                return Firewall.Remaining() is var rules && (rules.Error != null || rules.Any(n => Firewall.IsRegionRule(n, game)));
            });
        }
        finally { _regionGate.Release(); }
        state.RuleOn = left;
        // Left in place: the 30 s check tries again every 2 min (AllowAllRetryDue). Before, with no list and nothing saved as blocked,
        // it returned at once and the rule stayed until you clicked Allow all again
        state.RetryAt = left ? DateTime.Now.AddMinutes(2) : default;
        if (quiet && left) return false;   // said once, when you clicked
        Log.Info(left ? $"Regions: Allow all couldn't remove the {state.Game.Name} block (no region list to rebuild it)." : $"Regions: Allow all, the {state.Game.Name} block is off.");
        if (!quiet) Toast(left ? Loc.T("Couldn't remove the regions block. Run the app with --restore, or restart it and try again.") : Loc.T("Every region is allowed again."), !left);
        ShowRegionsStatus();
        return !left;
    }

    /// <summary>A failed Allow all without Valve's list, tried again by the 30 s check (quietly: it was said when you clicked).</summary>
    async Task RetryAllowAll(RegionGameState state)
    {
        state.Checking = true;
        try { await AllowAllWithoutList(state, quiet: true); }
        finally { state.Checking = false; }
    }

    /// <summary>The 30 s check tries a failed Allow all without Valve's list again: nothing saved as blocked, the rule still there, the wait over.</summary>
    public static bool AllowAllRetryDue(bool hasList, int blockedSaved, bool ruleOn, DateTime now, DateTime retryAt) =>
        !hasList && blockedSaved == 0 && ruleOn && now >= retryAt;

    /// <summary>Allow all works with or without Valve's list when something is still blocked; the other shortcuts need the list.</summary>
    public static bool AllowAllEnabled(bool hasList, bool demoReady, int blockedSaved, bool ruleOn) => hasList || demoReady || blockedSaved > 0 || ruleOn;

    void RegionsMaxPing_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (RegionsMaxPingText == null || _regionGame == null) return;
        RegionsMaxPingText.Text = Loc.F("{0} ms", (int)e.NewValue);
        _regionGame.Settings.RegionsMaxPing = (int)e.NewValue;
    }

    void RegionsUnder_Click(object sender, RoutedEventArgs e)
    {
        if (NoRegionList()) return;
        SaveSettings();
        _ = PingUnder(_regionGame, (int)RegionsMaxPing.Value);
    }

    /// <summary>
    /// Ping under <paramref name="max"/> ms: the same rules as Closest 3, never numbers measured on another
    /// connection, and one round only (after Test the connection its average for the regions it measured, else the last Refresh).
    /// </summary>
    async Task<bool> PingUnder(RegionGameState state, int max)
    {
        var pick = Regions.UnderOfRound(ClosestRows(state), TestIsNewest(state), max);
        if (PingUnderRefusal(RoundStale(state), pick, max, MeasureFirst) is string no) { Toast(no, false); return false; }
        return await SetBlocked(Regions.AllExcept(state.Infos, pick.Ids), keep: pick.Ids, state: state);
    }

    /// <summary>Why Ping under changes nothing (null: it goes ahead): old numbers, nothing usable in the round, or none under the limit.</summary>
    public static string PingUnderRefusal(bool stale, Regions.ClosestPick pick, int max, string measureFirst) =>
        stale ? Loc.T("The ping on the page was measured on another connection. Press Refresh to measure it on the one the game uses now.")
        : pick.Valid == 0 ? ClosestText(pick.Measured, 0, measureFirst)
        : pick.Ids.Count == 0 ? Loc.F("No region answered under {0} ms. Move the slider up.", max)
        : null;

    /// <summary>
    /// Something was measured on the page, also a round where no region answered (such a round wasn't
    /// marked old when the connection changed): a Refresh's ping (-1 no answer, -2 not measured) or a test.
    /// </summary>
    public static bool AnyMeasured(IEnumerable<int> pings, int tested) => tested > 0 || pings.Any(p => p > -2);

    static bool AnyMeasured(RegionGameState s) => AnyMeasured(s.Rows.Select(r => r.PingMs), s.TestedIds.Count);

    /// <summary>The numbers on the page were measured on another connection than the game uses now (Closest 3, Ping under, the line).</summary>
    bool RoundStale(RegionGameState s) => PingsStale(AnyMeasured(s), s.PingedHome, PingedOnHome) || OtherLink(AnyMeasured(s), s.PingedVia, Guard.KeyOf(PingVia));

    /// <summary>
    /// The round was measured on another connection than the one the ping leaves from now (another adapter
    /// or local IP: the phone as the only network, then the home Wi-Fi, both "without the phone"). Unknown on either side is not.
    /// </summary>
    public static bool OtherLink(bool anyPing, string pingedVia, string nowVia) => anyPing && pingedVia != null && nowVia != null && pingedVia != nowVia;

    bool NoRegionList(RegionGameState state = null)
    {
        if ((state ?? _regionGame)?.Infos != null) return false;
        Toast(Loc.T("No regions yet: press Refresh when you're online."), false);
        return true;
    }

    /// <summary>
    /// Saves the new set and puts the rule in place. <paramref name="keepUnknown"/>: a single toggle keeps cities that are
    /// blocked but not in today's list (Valve may bring them back); the shortcuts start over. <paramref name="keep"/>: what a
    /// shortcut keeps on, saved so cities Valve adds later stay off too; a single toggle or Allow all clears it. True when the set was
    /// saved and the Firewall rule is in line with it (the notification area says so).
    /// </summary>
    /// <param name="quiet">Play in: its own toast says what happened, so not the one about CS2 being open.</param>
    async Task<bool> SetBlocked(HashSet<string> blocked, bool keepUnknown = false, IEnumerable<string> keep = null, bool onStart = false, RegionGameState state = null, bool quiet = false)
    {
        state ??= _regionGame;
        if (state.Infos == null) return false;
        state.Picks++;   // a Closest 3 still measuring from the menu sees a later pick
        var settings = state.Settings;
        blocked = BlockedToSave(blocked, state.Infos, keepUnknown);
        if (Regions.BlocksAll(state.Infos, blocked))
        {
            Toast(state == _cs2Regions ? Loc.T("Keep at least one region on, or CS2 can't find any match.")
                : Loc.F("Keep at least one region on, or {0} can't find any match.", state.Game.Name), false);
            foreach (var r in state.Rows) r.Allowed = !settings.BlockedRegions.Contains(r.Id);
            return false;
        }
        settings.BlockedRegions = blocked.OrderBy(x => x, StringComparer.Ordinal).ToList();
        settings.RegionsKeep = keep?.OrderBy(x => x, StringComparer.Ordinal).ToList();
        // By hand in No phone mode, after Undo system changes: the app's rules are yours again (Turn on protection refuses there).
        // The startup preset and an automation's Preset step never get here with the mark (StartPresetHeld).
        var undoneByHand = !onStart && _s.SystemUndone && !UndoneAfterRegionsByHand(_s.SystemUndone, _s.NoPhone);
        if (undoneByHand) _s.SystemUndone = false;
        SaveSettings();
        if (undoneByHand) ApplyBannedIpBlock();   // held by the mark too (and only by it): back now, not at the next IP change
        foreach (var r in state.Rows) r.Allowed = !blocked.Contains(r.Id);
        ShowRegionsStatus();
        if (_demo) return true;
        await ApplyRegions(state, quiet: onStart);
        if (!onStart && !quiet && Speaks(state) && state.Error == null && state.Game.IsRunning)
            Toast(state == _cs2Regions ? Cs2OpenRegionsText(blocked.Count)
                : Loc.F("{0} is open. Restart it between matches if it still uses the previous regions.", state.Game.Name), Tone.Info);
        return state.Error == null;
    }

    /// <summary>After a change with CS2 open (Allow all also said "the block is already on").</summary>
    /// <summary>
    /// The set <see cref="SetBlocked"/> saves: without <paramref name="keepUnknown"/>, cities not in today's list leave it (the set is
    /// changed in place, as before).
    /// </summary>
    public static HashSet<string> BlockedToSave(HashSet<string> blocked, IEnumerable<RegionInfo> infos, bool keepUnknown)
    {
        if (!keepUnknown) blocked.IntersectWith(infos.Select(r => r.Id));
        return blocked;
    }

    /// <summary>
    /// Back to how it was keeps the cities blocked before Play in that aren't in today's list (Valve may bring them back, as a
    /// single toggle keeps them).
    /// </summary>
    public const bool PlayInBackKeepsUnknown = true;

    public static string Cs2OpenRegionsText(int blockedCount) => blockedCount == 0
        ? Loc.T("CS2 is open: every region is allowed again, but CS2 only measures the regions when it starts. Restart it between matches.")
        : Loc.T("CS2 is open: the block is already on, but CS2 only measures the regions when it starts. Restart it between matches.");

    /// <summary>Puts the Firewall rule in line with the saved set (or removes it). One at a time, always the latest set.</summary>
    async Task ApplyRegions(RegionGameState state, bool quiet)
    {
        // Not tied to protection: Turn off protection and the no phone mode leave the rule; only Allow all (or --restore) lifts it.
        if (_demo || state.Infos == null) { ShowRegionsStatus(); return; }
        await _regionGate.WaitAsync();
        try
        {
            if (_restored) return;
            var game = state.Game;
            var settings = state.Settings;
            var infos = state.Infos;
            var blocked = settings.BlockedRegions.ToList();
            var rev = state.Config.Revision;
            // Valve took the last region left on out of its list (with or without a shortcut). A rule with
            // every region would leave the game with no match, so the rule stays as it was, as SetBlocked refuses that set, and the Log
            // says why once per list (the hourly read is quiet otherwise).
            if (Regions.BlocksAll(infos, blocked))
            {
                Log.WarnOnce($"regions-all-off|{game.AppId}|{rev}", $"Regions: none of the regions left on for {game.Name} is in Valve's list any more (revision {rev}). "
                    + "The rule wasn't rewritten, because it would block every region and leave no match. Turn a region on, or press Allow all.");
                // The page and the menu say the rule in place is the previous list's, not "0 of 1"
                state.OldRule = state.RuleOn;
                return;
            }
            var blockedIds = blocked.ToHashSet(StringComparer.Ordinal);
            var hasBlockedRelays = infos.Any(info => info.RelayIps.Count > 0 && blockedIds.Contains(info.Id));
            var exe = hasBlockedRelays ? RegionGameExe(state) : null;
            var missingKey = $"regions-missing-game|{game.AppId}";
            if (exe == null && hasBlockedRelays)
            {
                state.Error = state == _cs2Regions
                    ? Loc.T("CS2 wasn't found on this PC, so there's nothing to block yet. Open CS2 once with the app running.")
                    : Loc.F("{0} wasn't found in the Steam libraries. Install it in Steam and press Refresh.", game.Name);
                state.RuleOn = false;
                state.NoGame = true;
                // A click on a shortcut said nothing before; the Log says it once until CS2 is found
                Log.WarnOnce(missingKey, $"Regions: {game.Exe} wasn't found.");
                if (!quiet && Speaks(state)) Toast(state.Error, false);
                return;
            }
            state.NoGame = false;
            Log.Again(missingKey);
            var rule = Regions.Rule(infos, blocked, exe, game);
            var err = await Task.Run(() =>
            {
                if (rule != null) return Regions.WriteRule(rule, game, () => NetworkBroker.Current.SetRegionRule(rule, game), Firewall.Verify, Firewall.Remaining);
                try
                {
                    NetworkBroker.Current.SetRegionRule(null, game);
                    // Removing never throws (RemoveRule only logs), so read it back like a written rule.
                    return Regions.RuleLeft(Firewall.Remaining(), unreadableCounts: true, game: game) ? Loc.T("the old rule is still there after removing it") : null;
                }
                catch (Exception ex) { return (ex.InnerException ?? ex).Message; }
            });
            var was = state.Error;
            state.Error = err == null ? null : RegionsRuleErrorText(err);
            state.RuleOn = err == null && rule != null;
            if (err != null) state.RetryAt = DateTime.Now.AddMinutes(2);
            if (err == null)
            {
                state.OldRule = false;
                settings.RegionsRevision = rev;
                SaveSettings();
                if (rule != null && !_demo) Telemetry.RegionRule();   // the first rule since the first start, once (tr_)
                if (rule != null && !quiet) WentWell();   // 1.2.0: a region you turned off; the star request may follow
                Log.Ok(rule == null ? $"Regions: {game.Name}, all allowed, rule removed."
                    : $"Regions: {game.Exe} blocked from {rule.RemoteIps.Count} Valve relays ({Fmt.CountEn(state.Rows.Count(r => !r.Allowed), "region")} off).");
            }
            else if (!quiet || was == null)
            {
                Log.Error($"Regions: {game.Name}: " + Loc.En(state.Error));
                if (!quiet && Speaks(state)) Toast(state.Error, Tone.Error);
            }
        }
        finally
        {
            _regionGate.Release();
            ShowRegionsStatus();
        }
    }

    /// <summary>
    /// Every 30 s, with or without protection: puts the rule back when anything else removed it, tries a failed write or removal
    /// again every 2 min, and reads Valve's list again every hour (new relays to block).
    /// </summary>
    async Task KeepRegionRule(RegionGameState state)
    {
        if (_restored || state.Checking) return;
        var blocked = state.Settings.BlockedRegions;
        var count = state.Infos == null ? blocked.Count : state.Rows.Count(row => !row.Allowed);
        var retry = Regions.ApplyDue(count, state.RuleOn, state.Error, state.NoGame, DateTime.Now, state.RetryAt);
        var refresh = RefreshDue(blocked.Count, state.Settings.RegionsKeep?.Count ?? 0, state.PendingPreset != null, state.Loading, state.Pinging,
            DateTime.Now, state.TriedAt);
        if (!refresh && !_demo && _regionGate.CurrentCount > 0 && AllowAllRetryDue(state.Infos != null, blocked.Count, state.RuleOn, DateTime.Now, state.RetryAt))
        {
            await RetryAllowAll(state);
            return;
        }
        // With nothing blocked the check only runs to try a failed Allow all again (the old rule is still there).
        if (!refresh && (state.Infos == null || (count == 0 && !retry))) return;
        state.Checking = true;
        try
        {
            if (refresh) await LoadRegions(atStart: false, quiet: true, state: state);
            else if (retry) await ApplyRegions(state, quiet: true);
            // ApplyRegions running: it reads back its own write. Every region off: the old rule is kept on purpose, not checked
            else if (state.RuleOn && _regionGate.CurrentCount > 0 && !Regions.BlocksAll(state.Infos, blocked))
            {
                // The rule carries the relays of the regions left on (Regions.Rule, KeepOpen): one of them added to it from outside
                // fails the check like a removed IP does, and the rule is written again with the exact list.
                var rule = Regions.Rule(state.Infos, blocked, RegionGameExe(state), state.Game);
                var picks = state.Picks;
                var gone = rule != null && await Task.Run(() => !Firewall.Verify(rule));
                // Regions picked while the rule was read: it was checked against the old set, and the new rule "failed" it
                if (gone && !SameRegionSet(blocked, state.Settings.BlockedRegions, picks, state.Picks)) gone = false;
                if (gone && state.RuleOn && _regionGate.CurrentCount > 0 && !_restored)
                {
                    Log.Info("Regions: the Firewall rule was removed or changed from outside, putting it back.");
                    state.RuleOn = false;
                    await ApplyRegions(state, quiet: true);
                }
                else ShowRegionsStatus();   // the guard's Firewall state may have changed
            }
        }
        finally { state.Checking = false; }
    }

    /// <summary>
    /// The 30 s check reads Valve's list again: every hour while regions are blocked or a shortcut keeps some on
    /// (Ping under with every region under the limit blocks none, and the cities Valve added later were never turned off), and
    /// 2 min after a startup preset that waits for the list.
    /// </summary>
    public static bool RefreshDue(int blocked, int kept, bool pendingPreset, bool loading, bool pinging, DateTime now, DateTime triedAt) =>
        !loading && !pinging && (((blocked > 0 || kept > 0) && (now - triedAt).TotalHours >= 1) || (pendingPreset && (now - triedAt).TotalMinutes >= 2));

    // ------------------------------------------------------------ Status

    /// <summary>The Regions block in Checks: it outlives protection and closing the app, so Connection says it is on.</summary>
    void UpdateRegionsCheck()
    {
        if (_cRegions == null) return;
        var total = _cs2Regions?.Rows.Count ?? 0;
        var off = total > 0 ? _cs2Regions.Rows.Count(r => !r.Allowed) : _s.BlockedRegions.Count;
        _cRegions.Detail = RegionsCheckText(total, off, _cs2Regions?.Error != null, _cs2Regions?.NoGame == true);
        _cRegions.Ok = null;
        _cRegions.Waiting = off > 0;   // grey when every region is allowed, amber while some are blocked
    }

    /// <summary>"8 of 30 allowed", "All 30 allowed"; before Valve's list is read, the count turned off.</summary>
    /// <remarks>With cs2.exe not found there is no rule at all, and after a failed write the rule didn't change, so
    /// "allowed" would read as a block that isn't there.</remarks>
    public static string RegionsCheckText(int total, int off, bool failed = false, bool noCs2 = false) =>
        off == 0 ? (total > 0 ? Loc.F("All {0} allowed", total) : Loc.T("All allowed"))
        : noCs2 ? Loc.T("Not blocked yet: see Regions")
        : failed ? Loc.T("Firewall rule didn't change: see Regions")
        : total > 0 ? Loc.F("{0} of {1} allowed (Regions page)", total - off, total)
        : Loc.F("{0} turned off (Regions page)", off);

    /// <summary>The page's title line: what CS2 can play in, or what you picked while the rule isn't there.</summary>
    public static string RegionsTitle(int on, int total, bool failed, bool noCs2, bool oldRule = false) =>
        on >= total ? Loc.F("All {0} regions allowed: CS2 picks as usual", total)
        : oldRule ? Loc.T("Valve's list has none of the regions left on: the rule is still the previous list's")
        : noCs2 ? Loc.F("{0} of {1} regions picked, not blocked yet", on, total)
        : failed ? Loc.F("{0} of {1} regions picked: the Firewall rule didn't change", on, total)
        : Loc.F("CS2 can play in {0} of {1} regions", on, total);

    /// <summary>The pings on the page were measured on the other path (through the phone, or without it) than the game uses now.</summary>
    public static bool PingsStale(bool anyPing, bool pingedHome, bool nowHome) => anyPing && pingedHome != nowHome;

    /// <summary>
    /// Protection or No phone changed since the ping (the line said "through the phone" while the game went home, and
    /// Closest 3 picked from those numbers). The old numbers stay on the page, and the source line says when and on
    /// which connection they were measured, marked old (StaleText); Closest 3 never picks from them. With the page open they are
    /// measured again on the new path, as before.
    /// </summary>
    void RemeasureIfPathChanged()
    {
        var state = _regionGame;
        if (_demo || state.Pinging || state.Testing || !RoundStale(state)) return;
        if (PageRegions.IsVisible && PingVia?.LocalIp != null) _ = PingRegions(quiet: true);
    }

    /// <summary>The connection the numbers on the page were measured on, in the page's own words.</summary>
    public static string PathText(bool pingedHome, bool homeIsPhone) =>
        homeIsPhone ? Loc.T(" on the phone's connection (the PC has no other network)") : pingedHome ? Loc.T(" without the phone") : Loc.T(" through the phone");

    /// <summary>Said after the numbers when the connection changed since they were measured (they stay, marked old).</summary>
    public static string StaleText(bool stale) => stale ? Loc.T(" · old: the connection changed since") : "";

    /// <summary>
    /// The rule's line while it is on (<paramref name="game"/> null = CS2). It says the rule stays when the app is closed and
    /// how to lift it (21 of 46 one-day users closed the app with regions blocked, and nothing told them it stays).
    /// </summary>
    /// <summary>
    /// The summary's "region blocking on": regions turned off, the rule written and read back, and a Windows Firewall that enforces it
    /// (<paramref name="firewallProblem"/> null). It said "on" over a Firewall that was off.
    /// </summary>
    public static bool RegionBlockingOn(int off, bool ruleOn, string error, string firewallProblem) => off > 0 && ruleOn && error == null && firewallProblem == null;

    public static string RuleOnText(string game, bool fewLeft) =>
        (game == null ? Loc.T("Block is on. Only CS2 is affected.") : Loc.F("Block is on. Only {0} is affected.", game))
        + (fewLeft ? Loc.T(" Few regions left: expect longer queues.") : "")
        + " " + Loc.T(Texts.RegionsStaysOn);

    /// <summary>The tip of Closest 3, the continent's pill and Block slower while they wait for Valve's list (null once it is here).</summary>
    public static string RegionsWaitTip(bool listHere) => listHere ? null : Loc.T("No regions yet: press Refresh when you're online.");

    void ShowRegionsStatus()
    {
        UpdateRegionsCheck();
        var state = _regionGame;
        if (RegionsStatus == null || state == null) return;
        RemeasureIfPathChanged();
        // Nothing to act on until Valve's list is here (the buttons would only answer "No regions yet"). The demo fills the page itself.
        var listHere = _regionInfos != null || (_demo && _sdr != null);
        RegionsClosestBtn.IsEnabled = RegionsContinentBtn.IsEnabled = RegionsUnderBtn.IsEnabled = listHere;
        // Off, they say why (they were clicked off with no word): the same line as the toast of a pick with no list
        RegionsUnderBtn.ToolTip = RegionsWaitTip(listHere) ?? Loc.T("Turns off every region above that ping (and the ones that didn't answer)");
        RegionsClosestBtn.ToolTip = RegionsWaitTip(listHere) ?? Loc.T("Keeps the 3 regions with the lowest ping and turns the rest off");
        RegionsAllowAllBtn.IsEnabled = AllowAllEnabled(_regionInfos != null, _demo && _sdr != null, state.Settings.BlockedRegions.Count, state.RuleOn);
        UpdateRegionPresetButtons();
        // "<continent> only" for where you play from; hidden until the app knows it (a ping, or your home country).
        var mine = MyContinent;
        RegionsContinentBtn.Tag = mine;
        RegionsContinentBtn.Content = Loc.F("{0} only", mine == null ? null : Loc.T(mine));
        RegionsContinentBtn.ToolTip = RegionsWaitTip(listHere) ?? Loc.F("Keeps every region in {0} and turns the rest off", mine == null ? null : Loc.T(mine));
        RegionsContinentBtn.Visibility = mine == null ? Visibility.Collapsed : Visibility.Visible;
        var total = _regions.Count;
        var off = _regions.Count(r => !r.Allowed);
        var on = total - off;
        RegionHeader.Visibility = total == 0 ? Visibility.Hidden : Visibility.Visible;
        RegionsRefreshBtn.IsEnabled = !state.Pinging && !state.Testing;
        RegionsRefreshBtn.Content = Loc.T(state.Pinging ? "Measuring…" : "Refresh");
        // Test the connection, which turns into Stop the test while this game's test runs (one test at a time)
        RegionsTestBtn.Content = TestButtonText(state.Testing);
        RegionsTestBtn.IsEnabled = (_regionInfos != null || _demo && _sdr != null) && !state.Pinging && (state.Testing || !_regionGames.Any(g => g.Testing));
        // No list yet: one line on top, and the reason in the empty list (no blank lines under the status).
        RegionsEmpty.Visibility = _sdr == null || total == 0 ? Visibility.Visible : Visibility.Collapsed;
        RegionsRule.Visibility = RegionsSource.Visibility = _sdr == null ? Visibility.Collapsed : Visibility.Visible;
        RegionsEmptyTitle.Text = Loc.T("No regions yet");
        // The list's continents read their line again (RegionGroupNote), and its header counts the regions
        RegionList.Tag = ++_regionListVersion;
        RegionsCount.Text = Loc.F("{0} regions by continent", total);
        // Until the list is here the title's line says why (RegionsStatus); after, the one-line summary takes its place
        RegionsStatus.Visibility = _sdr == null ? Visibility.Visible : Visibility.Collapsed;
        RegionsSummary.Visibility = _sdr == null ? Visibility.Collapsed : Visibility.Visible;
        if (_sdr == null)
        {
            var loading = state.Loading || !_regionRulesReady && !_demo;
            RegionsStatus.Text = RegionsEmptyTitle.Text = loading ? Loc.T("Loading regions…") : Loc.T("Couldn't load the regions");
            RegionsStatus.Foreground = Ui.Faint;
            RegionsEmptyText.Text = loading ? Loc.T("Getting the region list from Valve. A few seconds.")
                : Loc.T("The app couldn't reach Valve and has no saved copy. Check the internet connection and press Refresh.");
            RegionsMaxPingHint.Visibility = Visibility.Collapsed;
            return;
        }
        RegionsStatus.Text = state == _cs2Regions || (off > 0 && state.Error != null) || state.OldRule
            ? RegionsTitle(on, total, state.Error != null, state.NoGame, state.OldRule)
            : off == 0 ? Loc.F("All {0} regions allowed for {1}", total, state.Game.Name)
            : Loc.F("{0} of {1} regions allowed for {2}", on, total, state.Game.Name);
        RegionsStatus.Foreground = off > 0 && on < 3 ? Ui.Warn : Ui.Text;

        // The rule is written and read back even while Windows Firewall is off, but then nothing enforces it.
        var fwOff = off > 0 ? _last?.FirewallProblem?.TrimEnd('.') : null;
        RegionsRule.Foreground = state.Error != null || fwOff != null ? Ui.Bad : Ui.Muted;
        RegionsRule.Text = state.Error
            ?? (off == 0 ? Loc.T("No Firewall rule. Turn regions off below or use a shortcut.")
            : fwOff != null ? RegionsNotEnforced(fwOff, _last?.FirewallIssue ?? FirewallIssue.Off)
            : state.RuleOn ? RuleOnText(state == _cs2Regions ? null : state.Game.Name, on < 3)
            : Loc.T("Putting the Firewall rule in place…"));
        // The rule's line lives under the warning; when the rule failed or Windows doesn't enforce it, the warning opens by itself
        if (state.Error != null || fwOff != null) RegionsWarningFold.IsExpanded = true;

        // The summary under the title: "8 allowed · best 24 ms · block on"
        var best = _regions.Where(r => r.Allowed && r.PingMs >= 0).Select(r => r.PingMs).DefaultIfEmpty(-1).Min();
        RegionsSummaryCount.Text = Loc.F("{0} allowed", on);
        RegionsSummaryCount.Foreground = RegionsStatus.Foreground;
        RegionsSummaryRest.Text = (best >= 0 ? Loc.F(" · best {0} ms", best) : "")
            + (RegionBlockingOn(off, state.RuleOn, state.Error, fwOff) ? Loc.T(" · region blocking on") : Loc.T(" · region blocking off"));
        RegionsSummary.ToolTip = RegionsStatus.Text + "\n" + RegionsRule.Text;

        var src = Loc.F("Region list updated {0}", Fmt.Ago(_sdr.FetchedAt));
        if (_sdr.FromCache) src = Loc.F("Offline: using the list saved on {0}", Fmt.When(_sdr.FetchedAt));
        var pinged = AnyMeasured(state);   // a round where no region answered is said too, and marked old like the others
        var path = PathText(state.PingedHome, state.HomeIsPhone);
        var old = StaleText(RoundStale(state));
        src += state.Pinging ? Loc.T(" · measuring ping…")
            : TestSourceText(state.Testing, state.TestDone, state.TestTotal, state.TestedAt, state.PingedAt, path) is { } tested ? tested + old
            : pinged ? Loc.F(" · ping measured {0}", Fmt.Ago(state.PingedAt)) + path + old
            : PingVia == null && !PingedOnHome ? NoPingSuffix(_last)
            : "";
        RegionsSource.Text = src;
        // The path of the pings shown (the same as the line), else the one the next measure takes
        var pingPath = (pinged ? state.PingedHome : PingedOnHome) ? Loc.T("without the phone (protection off or No phone)") : Loc.T("through the phone");
        // The whole line first, since a longer language can cut it (the connection of the last measurement made it longer)
        RegionsSource.ToolTip = src + "\n" + (state == _cs2Regions
            ? Loc.F("Valve list revision {0}. Ping is measured {1}, the same path the game uses now.", _sdr.Revision, pingPath)
            : Loc.F("Valve list revision {0}. Ping is measured {1}. The Regions page does not route {2} through the phone.", _sdr.Revision, pingPath, state.Game.Name));

        // CS2's own limit, from both sides: under the slowest region you allow, that region never comes up; over the
        // closest region turned off, CS2 can put you there through an allowed relay (Stockholm came up with Madrid only).
        // While playing in a place its card says all of it (the tip would give a second number for the same thing)
        var advice = state == _cs2Regions && off > 0 && _s.PlayIn == null ? MaxPingAdviceNow(_regions) : null;
        RegionsMaxPingHint.Visibility = advice != null ? Visibility.Visible : Visibility.Collapsed;
        if (advice != null)
        {
            RegionsMaxPingHead.Text = advice.Head;
            RegionsMaxPingHint.Text = advice.Detail;
            // A max ping CS2 has now that lets a blocked region in (or keeps an allowed one out) is a warning: Warn, and it opens once
            RegionsMaxPingHead.Foreground = advice.Alert ? Ui.Warn : Ui.Muted;
            foreach (var shape in RegionsTipMark.Children.OfType<System.Windows.Shapes.Shape>())
                if (shape is System.Windows.Shapes.Ellipse) shape.Stroke = advice.Alert ? Ui.Warn : Ui.Accent;
                else if (shape.Fill != null) shape.Fill = advice.Alert ? Ui.Warn : Ui.Accent;
                else shape.Stroke = advice.Alert ? Ui.Warn : Ui.Accent;
            if (advice.Alert && !_maxPingAlert) RegionsTipFold.IsExpanded = true;
        }
        ShowMaxPingFix(advice != null);
        _maxPingAlert = advice?.Alert == true;
        ShowLastMatch();
        ShowPlayIn();
    }

    bool _maxPingAlert;

    /// <summary>The max ping advice for these rows: the app's pings, CS2's last ping table and the max ping CS2 has now.</summary>
    MaxPingAdvice MaxPingAdviceNow(IEnumerable<RegionItem> rows)
    {
        var (table, current) = Cs2PingNow();
        var regions = rows.Select(r => new RegionPing(r.City, r.Info.Codes, r.Allowed, r.PingMs)).ToList();
        var range = MaxPing.Range(regions, table);
        _maxPingNow = (range, current);   // the button under the tip sets this range's pick (MainWindow.RegionMaxPing.cs)
        return MaxPingAdviceFor(rows.ToList(), regions, range, table, current, _cs2Regions?.Config);
    }

    /// <summary>
    /// The tip for these rows: <see cref="MaxPing.Advice"/> with what CS2's max ping now lets in and leaves out, or, with only
    /// relay-only regions on (Paris), where matches go through them. Pure, for the tests.
    /// </summary>
    public static MaxPingAdvice MaxPingAdviceFor(IReadOnlyList<RegionItem> rows, IReadOnlyList<RegionPing> regions, MaxPingRange range, Cs2PingTable table, int? current, SdrConfig cfg)
    {
        var infos = rows.Select(r => r.Info).ToList();
        var reached = MaxPing.Reached(regions, table, code => Cs2Sites.CityOf(code, cfg, infos));
        if (range == null)
        {
            var relays = rows.Where(r => r.Allowed && Cs2Sites.IsRelayOnly(r.Info)).ToList();
            if (relays.Count == 0 || rows.Any(r => r.Allowed && !Cs2Sites.IsRelayOnly(r.Info))) return null;
            var to = relays.SelectMany(r => Cs2Sites.Through(r.Info, cfg, table, infos)).Distinct(StringComparer.OrdinalIgnoreCase).Take(3).ToList();
            return MaxPing.RelayOnlyAdvice(relays.Select(r => r.City).ToList(), to, reached, current);
        }
        var advice = MaxPing.Advice(range, current);
        return advice != null && current is int now && MaxPing.LetsInText(reached, now) is string lets ? advice with { Detail = advice.Detail + "\n\n" + lets } : advice;
    }

    // CS2's numbers, read again at most every 10 s (the page shows its status often): its last ping table in console.log, and its
    // max ping in the account's convars file (CS2 saves it when the setting changes). Read here; the only write is the tip's button,
    // through the config store (MainWindow.RegionMaxPing.cs).
    (DateTime At, Cs2PingTable Table, int? Current) _cs2Ping;

    /// <summary>The demo's CS2 table and max ping (empty unless the demo sets them): the tip and its button as a real CS2 gives them.</summary>
    (Cs2PingTable Table, int? Current) _demoCs2Ping = (null, null);

    (Cs2PingTable Table, int? Current) Cs2PingNow()
    {
        if (_demo) return _demoCs2Ping;
        var now = DateTime.Now;
        if (_cs2Ping.At != default && now - _cs2Ping.At < TimeSpan.FromSeconds(10)) return (_cs2Ping.Table, _cs2Ping.Current);
        Cs2PingTable table = null;
        DateTime? logAt = null, fileAt = null;
        int? fileMax = null;
        try
        {
            if (Cs2ConsoleLog() is string log && File.Exists(log))
            {
                table = MaxPing.ReadTableFile(log, now, TimeSpan.FromHours(12));
                logAt = table?.At ?? File.GetLastWriteTime(log);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        try
        {
            // CS2 keeps the max ping in cs2_machine_convars; cs2_user_convars leaves it out (it read 150 there with 65 set)
            if (Steam.InUseSteamId() is string id && Cfg.Dir(id) is string dir)
            {
                var set = Cfg.Read(id);
                fileMax = MaxPing.ReadSaved(set.Get(CfgPart.Machine), set.Get(CfgPart.Convars));
                // The time of the file the value came from (the machine file when it has the line)
                var from = set.Get(CfgPart.Machine)?.Contains("mm_dedicated_search_maxping", StringComparison.OrdinalIgnoreCase) == true || set.Get(CfgPart.Convars) == null
                    ? CfgPart.Machine : CfgPart.Convars;
                if (fileMax != null) fileAt = File.GetLastWriteTime(Path.Combine(dir, Cs2Config.PathsOf(from).Local));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        var current = MaxPing.Current(fileMax, fileAt, table?.MaxPing, table == null ? null : logAt);
        _cs2Ping = (now, table, current);
        return (table, current);
    }

    int _regionListVersion;

    // ------------------------------------------------------------ Where the match went

    readonly HashSet<string> _matchPlaced = new();

    /// <summary>
    /// CS2 picked the relay for a Valve match (MatchRegion.Primary): once per connection, the Log says where the server is, and with
    /// regions turned off, a match in one of them or through a blocked relay is said on screen too.
    /// </summary>
    void CheckMatchRegion(SdrPrimary route)
    {
        if (_demo || route == null || !_matchPlaced.Add(route.Connection)) return;
        var state = _cs2Regions;
        if (state?.Infos == null) return;
        Cs2PingTable table = null;
        try { if (Cs2ConsoleLog() is string log) table = MaxPing.ReadTableFile(log, DateTime.Now, TimeSpan.FromHours(12)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        var anyOff = state.Settings.BlockedRegions.Count > 0;
        var place = MatchRegion.Place(route, table, state.Infos, state.Settings.BlockedRegions);
        var line = MatchRegion.LogLine(route, place, anyOff);
        if (anyOff && (place.RelayOff || place.InOff == true)) Log.Warn(line);
        else if (anyOff && place.InOff == false) Log.Ok(line);
        else Log.Info(line);
        // Playing in a place: its card says where the match went (and CS2's fresh numbers correct the max ping), not the toast
        if (_s.PlayIn != null && !place.RelayOff)
        {
            PlayInMatched(route, place);
            ShowRegionsStatus();
            return;
        }
        // The max ping that keeps CS2 out, the same safe pick as the page's tip (none when no max ping can)
        var ping = MatchRegion.NoticePing(MaxPing.Range(state.Rows.Select(r => new RegionPing(r.City, r.Info.Codes, r.Allowed, r.PingMs)).ToList(), table));
        // Regions keeps it in a line until the regions change or a next match is outside them
        _lastMatch = MatchRegion.PageLine(place, anyOff, ping) is string line2 ? (line2, state.Settings.BlockedRegions.ToList()) : null;
        ShowLastMatch();
        if (MatchRegion.Notice(place, anyOff, ping) is string say)
            Toast(say, Tone.Warn, Loc.T("Open Regions"), () => { ShowPage("Regions"); return Task.CompletedTask; });
    }

    /// <summary>The last Valve match's line on Regions: the region blocked it landed in, and the blocked regions it was said for.</summary>
    (string Line, List<string> Blocked)? _lastMatch;

    /// <summary>Regions' "Last match" line (CS2's tab only); gone for good once the regions blocked changed.</summary>
    void ShowLastMatch()
    {
        if (RegionsLastMatch == null) return;
        if (_lastMatch is { } m && !MatchRegion.PageLineStays(m.Blocked, _cs2Regions?.Settings.BlockedRegions)) _lastMatch = null;
        RegionsLastMatchText.Text = _lastMatch?.Line ?? "";
        RegionsLastMatch.Visibility = _lastMatch != null && _regionGame == _cs2Regions ? Visibility.Visible : Visibility.Collapsed;
    }
}

/// <summary>The name of a group in the language of the app (the continents of the Regions list: the header binds to the name, which Loc does not reach).</summary>
public sealed class LocName : System.Windows.Data.IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => value is string s ? Loc.T(s) : value;
    public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => value;
}
