using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SRT.Core;

namespace SRT;

// Regions > Play in: one click limits CS2 to a city, a country or an area. Only that place stays on (the Firewall rule, as Only this
// region does) and CS2's max ping goes between it and the closest place outside it (PlayIn.Plan: worked out from Valve's typical
// pings, so it can be set before CS2 measures again), written the way the tip's button writes it (Cs2ConfigStore.ApplyMaxPing: a
// backup, only that line, queued while CS2 is open). The card on top says what it did and where the server is expected, then where
// the last match went; Back to how it was puts back the regions and the max ping from before the first Play in, whatever came
// after. Only CS2's state: Dota 2 picks its region in its own menu; Deadlock has no max ping, so there Play in only turns the other
// places off and says so, without a card or anything to go back to.
public partial class MainWindow
{
    /// <summary>A phone link not tested yet counts as this much jitter (ms): the margin each side goes from 5 to 8.</summary>
    const int PhoneJitterGuess = 4;

    /// <summary>The last Valve match while playing in a place: its cities, its ping, and whether it is in the place.</summary>
    (List<string> Cities, int Ping, bool? InPlace)? _playInMatch;

    /// <summary>The demo's max ping waiting for CS2 to close (the card as it is with CS2 open).</summary>
    // set only by the demo (outside the public source): given here, so a build without it has no "never assigned" warning
    int? _demoPlayInQueued = null;

    /// <summary>A Play in is being put in place now (its state is saved but not Done yet).</summary>
    bool _playInBusy;

    /// <summary>The app opened on a Play in that didn't finish: offered once.</summary>
    bool _playInUnfinishedTold;

    // ------------------------------------------------------------ The state (CS2's only; tests call these)

    /// <summary>
    /// The state of a Play in about to go in place, saved before anything changes (Done false). What was there before comes from
    /// the first Play in: going from Frankfurt to São Paulo to Tokyo, Back still puts back what there was before Frankfurt.
    /// Only <see cref="Settings.PlayIn"/> changes here, CS2's: Dota 2's and Deadlock's regions are never touched.
    /// </summary>
    public static PlayInState PlayInPrepare(Settings s, PlayPlan plan, Dictionary<string, int> maxPingsNow, DateTime now)
    {
        var was = s.PlayIn;
        s.PlayIn = new PlayInState
        {
            Key = plan.Place.Key, Name = plan.Place.Name, Keep = plan.Keep.ToList(), Along = plan.Along.ToList(), MaxPing = plan.MaxPing ?? 0, Best = plan.Best,
            Worst = plan.Worst, NearestOff = plan.NearestOff, NearestOffMs = plan.NearestOffMs, NearestVia = plan.NearestVia, Estimated = plan.Estimated,
            Tight = plan.Tight, At = now, Done = false,
            PrevBlocked = was != null ? was.PrevBlocked.ToList() : s.BlockedRegions.ToList(),
            PrevKeep = was != null ? was.PrevKeep?.ToList() : s.RegionsKeep?.ToList(),
            PrevMaxPing = was != null ? new Dictionary<string, int>(was.PrevMaxPing) : new Dictionary<string, int>(maxPingsNow ?? new()),
        };
        return s.PlayIn;
    }

    /// <summary>What Back to how it was puts back (CS2's regions and shortcut, each account's max ping), and the end of the Play in.</summary>
    public static (HashSet<string> Blocked, List<string> Keep, Dictionary<string, int> MaxPings) PlayInBackTo(Settings s)
    {
        var p = s.PlayIn;
        s.PlayIn = null;
        return p == null ? (null, null, null) : (p.PrevBlocked.ToHashSet(StringComparer.Ordinal), p.PrevKeep?.ToList(), new Dictionary<string, int>(p.PrevMaxPing));
    }

    /// <summary>The regions blocked now are the ones Play in set (a change by hand, a preset or an automation makes this false).</summary>
    public static bool PlayInHolds(PlayInState p, IReadOnlyList<RegionInfo> infos, IEnumerable<string> blocked) =>
        p != null && (infos == null || Regions.AllExcept(infos, p.Keep).SetEquals(blocked ?? Enumerable.Empty<string>()));

    // ------------------------------------------------------------ The list

    async void RegionsPlayIn_Click(object sender, RoutedEventArgs e)
    {
        var state = _regionGame;
        if (state?.Infos == null && !_demo) { NoRegionList(state); return; }
        // Pings measured on another connection than the one the game uses now are no ground for a max ping (as the tip's button):
        // measured again first
        if (!_demo && state != null && state.Game != RegionGames.Dota2 && (RoundStale(state) || !state.Rows.Any(r => r.PingMs >= 0)))
        {
            Toast(Loc.T("Measuring the ping first, on the connection the game uses now…"), Tone.Info);
            await PingRegions(quiet: true, state);
        }
        RegionsPlayInSearch.Text = "";
        FillPlayInList(state, null);
        RegionsPlayInPop.IsOpen = true;
        RegionsPlayInSearch.Focus();
    }

    void RegionsPlayInSearch_Changed(object sender, TextChangedEventArgs e)
    {
        if (RegionsPlayInPop.IsOpen) FillPlayInList(_regionGame, RegionsPlayInSearch.Text);
    }

    /// <summary>The ms each place's ping may move by: twice the jitter of a test of its regions, else 4 on the phone, else nothing.</summary>
    static int PlayInMargin(IEnumerable<RegionItem> rows, IEnumerable<string> ids, bool phone)
    {
        var set = ids.ToHashSet(StringComparer.Ordinal);
        var tested = rows.Where(r => set.Contains(r.Id) && r.Quality is { Sent: > 0, NoAnswer: false }).Select(r => r.Quality.JitterMs).DefaultIfEmpty(-1).Max();
        return PlayIn.MarginFor(tested >= 0 ? tested : phone ? PhoneJitterGuess : null);
    }

    /// <summary>The plan for a place with the page's numbers now: the rows' pings, Valve's list and CS2's own table (or the pops it rated last time).</summary>
    PlayPlan PlanNow(RegionGameState state, PlayPlace place)
    {
        var (table, _) = state == _cs2Regions ? Cs2PingNow() : (null, null);
        RememberRated(table);
        var pings = state.Rows.ToDictionary(r => r.Id, r => r.PingMs);
        return PlayIn.Plan(place, state.Infos, pings, state.Config, table, PlayInMargin(state.Rows, place.Regions, state.HomeIsPhone),
            state == _cs2Regions ? _s.Cs2RatedPops : null, RelayOnlyOf(state));
    }

    /// <summary>The pops with no servers of this game: CS2's relay-only ones (Paris, Guam); none known for Dota 2 and Deadlock.</summary>
    static IReadOnlySet<string> RelayOnlyOf(RegionGameState state) => state?.Game == RegionGames.Cs2 ? Cs2Sites.RelayOnly : null;

    /// <summary>Keeps the pops CS2's table listed, for when console.log has none (saved only when they change).</summary>
    void RememberRated(Cs2PingTable table)
    {
        if (table == null || _demo) return;
        var pops = table.Pops.Keys.Select(k => k.ToLowerInvariant()).OrderBy(k => k, StringComparer.Ordinal).ToList();
        if (_s.Cs2RatedPops != null && _s.Cs2RatedPops.SequenceEqual(pops)) return;
        _s.Cs2RatedPops = pops;
        SaveSettings();
    }

    /// <summary>The places of the list in their order: countries and areas by continent, then by name; the US areas after the US.</summary>
    public static List<PlayPlace> PlayInAreas(IEnumerable<PlayPlace> places) => places.Where(p => p.Kind != PlayKind.City)
        .OrderBy(p => Regions.ContinentRank(AreaContinent(p)))
        .ThenBy(p => p.Kind == PlayKind.Area && !p.Key.StartsWith("area:", StringComparison.Ordinal) ? 1 : 0)
        .ThenBy(p => p.Name.Replace(",", ""), StringComparer.OrdinalIgnoreCase).ToList();

    static string AreaContinent(PlayPlace p) => p.Key.StartsWith("continent:", StringComparison.Ordinal) ? p.Key["continent:".Length..]
        : p.Key.StartsWith("area:us", StringComparison.Ordinal) ? "North America"
        : Regions.Continent(p.Name, 0, 0);

    /// <summary>
    /// A place matches the search when its name, its country or one of its cities starts a word with it, in the app's language or
    /// in English, accents and case left aside ("sao" finds São Paulo and Brazil, "bra" Brazil).
    /// </summary>
    public static bool PlayInMatches(PlayPlace place, IReadOnlyList<RegionInfo> infos, string search)
    {
        if (string.IsNullOrWhiteSpace(search)) return true;
        var q = Plain(search.Trim());
        var words = new List<string> { place.Name, PlayIn.NameOf(place) };
        foreach (var id in place.Regions)
            if (infos?.FirstOrDefault(r => r.Id == id) is { } r) words.AddRange(new[] { r.City, r.Country, Regions.CountryName(r.Country), r.Area });
        return words.Where(w => !string.IsNullOrEmpty(w)).Select(Plain)
            .Any(w => w.StartsWith(q, StringComparison.Ordinal) || w.Contains(" " + q, StringComparison.Ordinal));

        static string Plain(string s)
        {
            var d = s.Normalize(System.Text.NormalizationForm.FormD);
            return new string(d.Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray())
                .ToLowerInvariant().Replace(",", "");
        }
    }

    void FillPlayInList(RegionGameState state, string search)
    {
        RegionsPlayInAreas.Children.Clear();
        RegionsPlayInCities.Children.Clear();
        var dota = state?.Game == RegionGames.Dota2;
        RegionsPlayInSub.Text = dota
            ? Loc.T("Dota 2 picks the region itself: in Dota 2, open Play Dota, then pick the regions under Find Match. Pickroute leaves that to the game.")
            : state?.Game == RegionGames.Deadlock
                ? Loc.T("Pick a place. Pickroute turns on only that place. Deadlock has no max ping setting, so it can still put you in a place right next to it.")
                : Loc.T("Pick a place. Pickroute turns on only that place and sets CS2's max ping to favour it. Valve still picks the server.");
        RegionsPlayInFoot.Visibility = RegionsPlayInSearch.Visibility = dota ? Visibility.Collapsed : Visibility.Visible;
        if (dota || state?.Infos == null) return;
        var places = PlayIn.Places(state.Infos, state.Config, RelayOnlyOf(state)).Where(p => PlayInMatches(p, state.Infos, search)).ToList();
        var row = (Style)RegionsPlayInBtn.FindResource("PlayRow");
        var chip = (Style)RegionsPlayInBtn.FindResource("PlayChip");
        var areas = PlayInAreas(places);
        if (areas.Count > 0) RegionsPlayInAreas.Children.Add(Head(Loc.T("Countries and areas")));
        foreach (var place in areas)
        {
            var plan = PlanNow(state, place);
            var name = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            name.Inlines.Add(new System.Windows.Documents.Run(PlayIn.NameOf(place)) { FontWeight = plan.Ok ? FontWeights.SemiBold : FontWeights.Normal });
            name.Inlines.Add(new System.Windows.Documents.Run("  " + PlaceHint(place, plan, state.Infos)) { Foreground = Ui.Faint, FontSize = 11.5 });
            var right = new TextBlock
            {
                Text = plan.Ok ? Loc.F("~{0} ms", plan.Best) : PlayIn.FailShort(plan),
                FontSize = plan.Ok ? 12 : 11.5,
                Foreground = plan.Ok ? Ui.Muted : Ui.Faint,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 0, 0),
            };
            if (plan.Ok) right.FontFamily = (FontFamily)FindResource("Mono");
            var grid = new DockPanel();
            DockPanel.SetDock(right, Dock.Right);
            grid.Children.Add(right);
            grid.Children.Add(name);
            RegionsPlayInAreas.Children.Add(PlaceButton(row, grid, place, plan, state));
        }
        var cities = places.Where(p => p.Kind == PlayKind.City).ToList();
        if (cities.Count > 0) RegionsPlayInCities.Children.Add(Head(Loc.T("Cities"), 0));
        foreach (var g in cities.GroupBy(p => state.Infos.First(r => r.Id == p.Regions[0]).Continent).OrderBy(g => Regions.ContinentRank(g.Key)))
        {
            RegionsPlayInCities.Children.Add(new TextBlock { Text = Loc.T(g.Key), Foreground = Ui.Muted, FontSize = 12, Margin = new Thickness(0, 4, 0, 4) });
            var wrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
            foreach (var place in g.OrderBy(p => state.Rows.FirstOrDefault(r => r.Id == p.Regions[0])?.SortPing ?? int.MaxValue))
            {
                var plan = PlanNow(state, place);
                var ping = state.Rows.FirstOrDefault(r => r.Id == place.Regions[0])?.PingMs ?? -1;
                var text = new TextBlock();
                text.Inlines.Add(new System.Windows.Documents.Run(place.Name));
                if (ping >= 0) text.Inlines.Add(new System.Windows.Documents.Run("  " + ping) { FontFamily = (FontFamily)FindResource("Mono"), FontSize = 11, Foreground = Ui.Faint });
                wrap.Children.Add(PlaceButton(chip, text, place, plan, state));
            }
            RegionsPlayInCities.Children.Add(wrap);
        }
        if (areas.Count + cities.Count == 0)
            RegionsPlayInAreas.Children.Add(new TextBlock { Text = Loc.T("No place by that name."), Foreground = Ui.Muted, Margin = new Thickness(8, 4, 0, 0) });

        static TextBlock Head(string text, double left = 8) => new()
        {
            Text = text.ToUpperInvariant(), FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = Ui.Faint, Margin = new Thickness(left, 0, 0, 4),
        };
    }

    /// <summary>A row's grey word: the city of a one-city country, how many cities, or how many of the area fit ("4 of 6 cities").</summary>
    static string PlaceHint(PlayPlace place, PlayPlan plan, IReadOnlyList<RegionInfo> infos) => place.Regions.Count == 1
        ? infos.FirstOrDefault(r => r.Id == place.Regions[0])?.City ?? ""
        : plan.Ok && plan.Keep.Count < place.Regions.Count ? Loc.F("{0} of {1}", plan.Keep.Count, Fmt.Count(place.Regions.Count, "city", "cities"))
        : Fmt.Count(place.Regions.Count, "city", "cities");

    Button PlaceButton(Style style, object content, PlayPlace place, PlayPlan plan, RegionGameState state)
    {
        var b = new Button { Style = style, Content = content, Tag = plan.Ok ? "ok" : "no" };
        var names = KeptNames(plan, state.Infos);
        b.ToolTip = !plan.Ok ? PlayIn.FailText(plan)
            : PlayIn.ExpectedText(plan.Best, plan.Worst, names) + (plan.Dropped.Count > 0 && place.Kind == PlayKind.Area
                ? "\n" + Loc.F("Too far to keep with them: {0}.", PlayIn.Cities(plan.Dropped.Select(id => state.Infos.FirstOrDefault(r => r.Id == id)?.City).Where(c => c != null).ToList()))
                : "")
            + (plan.Tight ? "\n" + PlayIn.TightText(plan.Worst, plan.MaxPing ?? 0, null) : "");
        System.Windows.Automation.AutomationProperties.SetName(b, PlayIn.NameOf(place));
        b.Click += async (_, _) =>
        {
            RegionsPlayInPop.IsOpen = false;
            await PlayInGo(state, place);
        };
        return b;
    }

    /// <summary>The cities a plan keeps, then the ones with no relays that come along (Helsinki with Stockholm).</summary>
    static List<string> KeptNames(PlayPlan plan, IReadOnlyList<RegionInfo> infos) =>
        plan.Keep.Select(id => infos.FirstOrDefault(r => r.Id == id)?.City).Where(c => c != null).Concat(plan.Along).ToList();

    // ------------------------------------------------------------ Doing it

    /// <summary>Plays in a place: the state saved first, then only that place on, then (CS2) the max ping with a backup.</summary>
    async Task PlayInGo(RegionGameState state, PlayPlace place)
    {
        if (state?.Infos == null) return;
        if (!_demo && RoundStale(state)) await PingRegions(quiet: true, state);
        var plan = PlanNow(state, place);
        Log.Info(PlayIn.LogLine(plan));
        if (state != _cs2Regions)
        {
            // Deadlock: the Firewall only, and the honest word that it can still use a place next door; no card, CS2's state untouched
            if (plan.Keep.Count == 0) { Toast(PlayIn.FailText(plan), false); return; }
            if (await SetBlocked(Regions.AllExcept(state.Infos, plan.Keep), keep: plan.Keep, state: state, quiet: true))
                Toast(Loc.F("Only {0} is on for {1}. {1} has no max ping setting, so a match next door can still happen.", PlayIn.Cities(KeptNames(plan, state.Infos)), state.Game.Name), Tone.Ok);
            return;
        }
        if (!plan.Ok) { Toast(PlayIn.FailText(plan), Tone.Warn); return; }
        _playInBusy = true;
        try
        {
            var p = PlayInPrepare(_s, plan, _s.PlayIn == null ? MaxPingsNow() : null, DateTime.Now);
            SaveSettings();
            if (!await SetBlocked(Regions.AllExcept(state.Infos, plan.Keep), keep: plan.Keep, state: state, quiet: true)) { ShowRegionsStatus(); return; }
            _playInMatch = null;
            if (_demo) { p.Accounts = 3; p.Done = true; SaveSettings(); ShowRegionsStatus(); return; }
            WritePlayInMaxPing(plan.MaxPing.Value, false);
        }
        finally { _playInBusy = false; }
    }

    /// <summary>Each account's max ping now (SteamID, ms; CS2's default for a file without the line), for Back to how it was.</summary>
    Dictionary<string, int> MaxPingsNow()
    {
        var map = new Dictionary<string, int>();
        if (_demo) return map;
        try
        {
            foreach (var id in MaxPingTargets())
            {
                var set = Cfg.Read(id);
                if (MaxPing.ReadSaved(set.Get(CfgPart.Machine), set.Get(CfgPart.Convars)) is int ms) map[id] = ms;
            }
        }
        catch (Exception ex) { Log.Warn("Regions: Play in couldn't read CS2's max ping before: " + Cs2ConfigStore.Why(ex)); }
        return map;
    }

    /// <summary>Writes Play in's max ping on every account (queued while CS2 is open), and says so. <paramref name="again"/>: a second try or a fix.</summary>
    void WritePlayInMaxPing(int ms, bool again)
    {
        var p = _s.PlayIn;
        if (p == null) return;
        List<CfgResult> results;
        var sync = NewSyncId();
        try
        {
            var targets = MaxPingTargets();
            if (targets.Count == 0)
            {
                p.Done = true;
                SaveSettings();
                ShowRegionsStatus();
                Toast(Loc.T("CS2 has no settings file yet: open CS2 once, then try again."), false);
                return;
            }
            results = Cfg.ApplyMaxPing(ms, targets, sync, MaxPingFor(_s.BlockedRegions));
        }
        catch (Exception ex)
        {
            Log.Error("Regions: Play in, CS2's max ping: " + Cs2ConfigStore.Why(ex));
            p.Done = true;
            SaveSettings();
            ShowRegionsStatus();
            Toast(Loc.T("Couldn't set CS2's max ping. The Log says why."), Tone.Error);
            return;
        }
        int copied = results.Count(r => r.Outcome == CfgOutcome.Copied), queued = results.Count(r => r.Outcome == CfgOutcome.Queued),
            same = results.Count(r => r.Outcome == CfgOutcome.Same), failed = results.Count(r => r.Outcome is CfgOutcome.Failed or CfgOutcome.Skipped);
        foreach (var r in results.Where(r => r.Outcome is CfgOutcome.Failed or CfgOutcome.Skipped))
            Log.Warn($"Regions: Play in, CS2's max ping wasn't set on an account: {r.Detail}.");
        if (copied > 0) { p.SyncId = sync; _maxPingSync = sync; _maxPingDone = (ms, copied + same); }
        p.MaxPing = ms;
        p.Accounts = copied + same + queued;
        p.Done = true;
        if (copied + same > 0) Log.Ok($"Regions: Play in {p.Name}: CS2's max ping set to {ms} on {Fmt.CountEn(copied + same, "account")}.");
        if (queued > 0) Log.Info($"Regions: Play in {p.Name}: CS2 is open, so its max ping of {ms} goes in when it closes ({Fmt.CountEn(queued, "account")}).");
        _cs2Ping = default;
        SaveSettings();
        ShowRegionsStatus();
        if (failed > 0 && copied + queued + same == 0) { Toast(Loc.T("Couldn't set CS2's max ping. The Log says why."), Tone.Error); return; }
        var where = PlayIn.Cities(p.Keep.Select(id => _cs2Regions.Infos?.FirstOrDefault(r => r.Id == id)?.City).Where(c => c != null).Concat(p.Along).ToList());
        Func<Task> back = () => PlayInBack();
        Toast(again ? Loc.F("CS2's ping limit is now {0} ms for {1}.", ms, where)
            : queued > 0 ? Loc.F("Playing in {0}. CS2 is open: the new ping limit applies after you restart the game, or apply it now in its console (Regions has the command).", where)
            : Loc.F("Playing in {0}: expected server ~{1} ms.", where, p.Best),
            failed > 0 ? Tone.Warn : Tone.Ok, Loc.T("Back"), back);
    }

    void RegionsPlayInBack_Click(object sender, RoutedEventArgs e) => _ = PlayInBack();

    /// <summary>Ends Play in and keeps what is there now (the regions changed since, by hand or by a preset).</summary>
    void RegionsPlayInKeep_Click(object sender, RoutedEventArgs e)
    {
        if (_s.PlayIn is not { } p) return;
        _s.PlayIn = null;
        _playInMatch = null;
        SaveSettings();
        Log.Info($"Regions: Play in {p.Name} ended; the regions and CS2's max ping stay as they are now.");
        ShowRegionsStatus();
    }

    /// <summary>
    /// Back to how it was: the regions from before the first Play in (and their shortcut), and the max ping: still waiting for CS2
    /// to close, it leaves the queue; set, Configs' Undo puts the backups back while it is the last sync, else each account gets
    /// its value from before.
    /// </summary>
    async Task PlayInBack()
    {
        var p = _s.PlayIn;
        if (p == null) { Toast(Loc.T("Nothing to undo yet."), false); return; }
        var (blocked, keep, maxPings) = PlayInBackTo(_s);
        if (_demo) { SaveSettings(); ShowRegionsStatus(); Toast(Loc.T("Back to how it was."), true); return; }
        (int Back, int Failed, int Queued) mp = (0, 0, 0);
        try { mp = PlayInMaxPingBack(Cfg, p.MaxPing, maxPings, NewSyncId); }
        catch (Exception ex) { Log.Warn("Regions: Play in, CS2's max ping back: " + Cs2ConfigStore.Why(ex)); mp = (mp.Back, Math.Max(1, maxPings.Count - mp.Back - mp.Queued), mp.Queued); }
        _maxPingSync = null;
        _maxPingDone = null;
        _cs2Ping = default;
        _playInMatch = null;
        var ok = _cs2Regions?.Infos == null || await SetBlocked(blocked, keepUnknown: PlayInBackKeepsUnknown, keep: keep, state: _cs2Regions, quiet: true);
        SaveSettings();
        ShowRegionsStatus();
        Log.Info($"Regions: Play in {p.Name} ended: regions {(ok ? "back" : "not back")}; CS2's max ping back on {mp.Back}, waiting for CS2 to close on {mp.Queued}, failed on {mp.Failed}.");
        var (text, good) = PlayInBackText(ok, mp);
        Toast(text, good ? Tone.Ok : Tone.Warn);
    }

    /// <summary>
    /// The max ping part of Back to how it was: each account gets its own value from before the first Play in (two Play in in a row
    /// go back to that, not to the one in between, which Undo of the last sync gave), and a Play in value still waiting for CS2 to
    /// close leaves the queue. With CS2 open the value from before waits in the queue as a restore, which no change of regions takes
    /// out (it was taken out at once before, by the Back's own change of regions, and the Play in value stayed). How many accounts
    /// are back (written or already so), failed, and wait for CS2 to close.
    /// </summary>
    public static (int Back, int Failed, int Queued) PlayInMaxPingBack(Cs2ConfigStore cfg, int playInMs, IReadOnlyDictionary<string, int> before, Func<string> newSync)
    {
        cfg.DropQueuedMaxPing(j => j.MaxPing == playInMs && !j.MaxPingRestore);
        int back = 0, failed = 0, queued = 0;
        foreach (var g in (before ?? new Dictionary<string, int>()).GroupBy(kv => kv.Value))
            foreach (var r in cfg.ApplyMaxPing(g.Key, g.Select(kv => kv.Key).ToList(), newSync(), restore: true))
            {
                if (r.Outcome is CfgOutcome.Copied or CfgOutcome.Same) back++;
                else if (r.Outcome == CfgOutcome.Queued) queued++;
                else { failed++; Log.Warn($"Regions: Play in, CS2's max ping didn't go back on an account: {r.Detail}."); }
            }
        return (back, failed, queued);
    }

    /// <summary>What Back says: "Back to how it was." only when it is (the regions and every account's max ping).</summary>
    public static (string Text, bool Ok) PlayInBackText(bool regionsOk, (int Back, int Failed, int Queued) mp) =>
        !regionsOk ? (Loc.T("The regions couldn't go back. The Log says why."), false)
        : mp.Failed > 0 ? (Loc.F("Regions are back, but CS2's max ping couldn't go back on {0}. The Log says why.", Fmt.Count(mp.Failed, "account", "accounts")), false)
        : mp.Queued > 0 ? (Loc.T("Regions are back. CS2's max ping goes back when CS2 closes."), true)
        : (Loc.T("Back to how it was."), true);

    void RegionsPlayInCopy_Click(object sender, RoutedEventArgs e)
    {
        if (_s.PlayIn is not { } p) return;
        try { Clipboard.SetText(PlayInCommand(p.MaxPing)); Toast(Loc.T("Copied. In CS2, press ~ for the console, paste it and press Enter."), true); }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException) { Toast(Loc.T("Couldn't copy. Try again."), false); }
    }

    void RegionsPlayInAgain_Click(object sender, RoutedEventArgs e)
    {
        if (_s.PlayIn is { } p) WritePlayInMaxPing(p.MaxPing, true);
    }

    /// <summary>The console command for a max ping.</summary>
    public static string PlayInCommand(int ms) => "mm_dedicated_search_maxping " + ms;

    // ------------------------------------------------------------ The card

    /// <summary>What the ping limit line says: set (CS2 has it), waiting for CS2 to close, or CS2 has another one now.</summary>
    public enum PlayInPing { Set, Waiting, Other }

    public static PlayInPing PlayInPingState(int want, int? queued, int? current) =>
        queued == want ? PlayInPing.Waiting : current == null || current == want ? PlayInPing.Set : PlayInPing.Other;

    public static string PlayInPingText(PlayInPing s, int want, int accounts, int? current) => s switch
    {
        PlayInPing.Waiting => Loc.T("CS2 is open. The new ping limit applies after you restart the game."),
        PlayInPing.Other => Loc.F("CS2's ping limit is {0} ms now, not {1}: matches can leave the place.", current, want),
        _ => accounts > 0 ? Loc.F("Matchmaking ping limit set to {0} ms · {1} updated", want, Fmt.Count(accounts, "account")) : Loc.F("Matchmaking ping limit set to {0} ms", want),
    };

    /// <summary>The "How it works" text: what Pickroute does, what Valve still decides, and why the limit is that number.</summary>
    public static string PlayInHowText(PlayInState p, string where) =>
        Loc.T("Pickroute limits the server regions CS2 can use. Valve still decides where your match is hosted. Some queues may take longer or find no match.")
        + " " + Loc.F("Only {0} is on, and CS2's ping limit is {1} ms: over {0} ({2} ms), under {3} ({4} ms through {5}), the closest place outside.",
            where, p.MaxPing, p.Worst, p.NearestOff ?? "?", p.NearestOffMs, p.NearestVia ?? where)
        + (p.Estimated ? " " + Loc.T("Part of that is an estimate: after your next queue Pickroute checks it with CS2's own numbers.") : "")
        + " " + Loc.T("Back to how it was puts back the regions and the ping limit you had before Play in.");

    /// <summary>The card (CS2's tab, while playing in a place), its pill, and the check against CS2's own numbers once it measured again.</summary>
    void ShowPlayIn()
    {
        if (RegionsPlayIn == null) return;
        var state = _regionGame;
        var listHere = _regionInfos != null || (_demo && _sdr != null);
        RegionsPlayInBtn.IsEnabled = listHere;
        var p = _s.PlayIn;
        var here = p != null && state == _cs2Regions;
        RegionsPlayInText.Text = here ? Loc.T("Change destination") : Loc.T("Play in…");
        RegionsPlayInDot.Visibility = here ? Visibility.Visible : Visibility.Collapsed;
        RegionsPlayIn.Visibility = here ? Visibility.Visible : Visibility.Collapsed;
        // One word about CS2 being open, the card's: the warning under the list comes back only for a rule that failed
        RegionsWarningNote.Visibility = here && state.Error == null && _last?.FirewallProblem == null ? Visibility.Collapsed : Visibility.Visible;
        if (!here) return;
        var infos = _cs2Regions.Infos ?? new List<RegionInfo>();
        // Closed (a crash, Windows shutting down) before the regions and the ping limit were both in: offered once
        if (!p.Done && !_playInBusy && !_demo && !_playInUnfinishedTold)
        {
            _playInUnfinishedTold = true;
            Toast(Loc.F("Play in {0} didn't finish when the app closed. Put back how it was?", PlayIn.NameOf(p.Key, p.Name)), Tone.Warn, Loc.T("Back"), () => PlayInBack());
        }
        var names = p.Keep.Select(id => infos.FirstOrDefault(r => r.Id == id)?.City).Where(c => c != null).ToList();
        var all = names.Concat(p.Along).ToList();
        var where = PlayIn.Cities(all);
        RegionsPlayInTitle.Text = Loc.F("Playing in {0}", where);
        RegionsPlayInWhere.Text = p.Name != where && names.Count > 0 ? "  " + PlayIn.NameOf(p.Key, p.Name) : "";
        var holds = _demo || _cs2Regions.Infos == null || PlayInHolds(p, infos, _s.BlockedRegions);
        RegionsPlayInStep1.Text = !holds ? Loc.T("You changed the regions since. Back to how it was still puts back what you had before Play in.")
            // what Pickroute did, not a promise ("blocked" read as "CS2 can't go there"): the place on, the others' relays restricted
            : Loc.F("{0} on", PlayIn.Cities(names)) + "  ·  " + Fmt.Count(_s.BlockedRegions.Count, "other restricted", "others restricted");
        RegionsPlayInStep1.Foreground = holds ? Ui.Text : Ui.Warn;
        RegionsPlayInMark1.Stroke = holds ? Ui.Accent : Ui.Warn;
        RegionsPlayInKeep.Visibility = holds ? Visibility.Collapsed : Visibility.Visible;
        // CS2's numbers: a fresh table (newer than Play in) checks the max ping once
        var (table, current) = _demo ? (null, null) : Cs2PingNow();
        if (!_demo && holds && !p.Checked && table?.At is DateTime at && at > p.At) RecheckPlayIn(p, table);
        int? queued = _demo ? _demoPlayInQueued : QueuedMaxPing();
        var ping = PlayInPingState(p.MaxPing, queued, current);
        RegionsPlayInStep2.Text = PlayInPingText(ping, p.MaxPing, p.Accounts, current);
        RegionsPlayInStep2.Foreground = ping == PlayInPing.Other ? Ui.Warn : Ui.Text;
        RegionsPlayInMark2.Visibility = ping == PlayInPing.Set ? Visibility.Visible : Visibility.Collapsed;
        RegionsPlayInWait.Visibility = ping == PlayInPing.Set ? Visibility.Collapsed : Visibility.Visible;
        RegionsPlayInConsole.Visibility = ping == PlayInPing.Set ? Visibility.Collapsed : Visibility.Visible;
        RegionsPlayInCommand.Text = PlayInCommand(p.MaxPing);
        RegionsPlayInAgain.Visibility = ping == PlayInPing.Other && !Steam.Cs2Running ? Visibility.Visible : Visibility.Collapsed;
        // Where the server is expected, or where the last match went
        var match = _playInMatch;
        RegionsPlayInDotIn.Visibility = match == null ? Visibility.Visible : Visibility.Collapsed;
        RegionsPlayInRing.Visibility = match?.InPlace == true ? Visibility.Collapsed : Visibility.Visible;
        RegionsPlayInMark3.Visibility = match?.InPlace == true ? Visibility.Visible : Visibility.Collapsed;
        if (match is { } m)
        {
            var cities = string.Join(" / ", m.Cities);
            var inPlace = m.InPlace == true;
            RegionsPlayInStep3.Text = inPlace ? Loc.F("Last match: {0} · {1} ms", cities, m.Ping)
                : m.InPlace == false ? Loc.F("Last match: {0}, outside {1}", cities, where)
                : Loc.F("Last match: {0} ms, the place can't be told", m.Ping);
            RegionsPlayInStep3.Foreground = inPlace ? Ui.Good : Ui.Warn;
            RegionsPlayInRing.Stroke = Ui.Warn;
            RegionsPlayInStep3Sub.Text = inPlace ? Loc.F("Next matches should stay in {0} while this is on. Premier may not follow it.", where)
                : Loc.T("Valve can still send a match elsewhere, for example after a long queue. Pickroute checks CS2's own numbers after each queue and corrects the ping limit; queue again, or go back.");
        }
        else
        {
            RegionsPlayInRing.Stroke = Ui.Accent;
            RegionsPlayInStep3.Text = PlayIn.ExpectedText(p.Best, p.Worst, all);
            RegionsPlayInStep3.Foreground = Ui.Text;
            RegionsPlayInStep3Sub.Text = PlayIn.AllowedText(all);
        }
        var now = _cs2Regions.Rows.Where(r => p.Keep.Contains(r.Id) && r.PingMs >= 0).Select(r => r.PingMs).DefaultIfEmpty(-1).Max();
        RegionsPlayInTight.Text = p.Tight ? PlayIn.TightText(p.Worst, p.MaxPing, _demo ? null : now) : "";
        RegionsPlayInTight.Visibility = p.Tight ? Visibility.Visible : Visibility.Collapsed;
        RegionsPlayInHowText.Text = PlayInHowText(p, where);
    }

    /// <summary>
    /// CS2 measured again after Play in (a table newer than it): the max ping still in the room CS2's own numbers give stays; else
    /// the new value goes in (queued while CS2 is open), or, when nothing fits any more, the card says to go back.
    /// </summary>
    void RecheckPlayIn(PlayInState p, Cs2PingTable table)
    {
        p.Checked = true;
        var infos = _cs2Regions.Infos;
        var place = PlayIn.Find(infos, p.Key, _cs2Regions.Config, Cs2Sites.RelayOnly) ?? new PlayPlace(p.Key, p.Name, PlayKind.Area, p.Keep);
        var was = new PlayPlan(place, p.Keep, Array.Empty<string>(), p.MaxPing, p.Best, p.Worst, p.NearestOff, p.NearestOffMs, p.NearestVia, p.Estimated, PlayFail.None);
        var pings = _cs2Regions.Rows.ToDictionary(r => r.Id, r => r.PingMs);
        var now = PlayIn.Recheck(was, p.MaxPing, infos, pings, _cs2Regions.Config, table, PlayInMargin(_cs2Regions.Rows, p.Keep, _cs2Regions.HomeIsPhone), Cs2Sites.RelayOnly);
        if (now == null)
        {
            Log.Ok($"Regions: Play in {p.Name}: CS2's own numbers agree, max ping {p.MaxPing} keeps the match in the place.");
            p.Estimated = false;
            SaveSettings();
            return;
        }
        Log.Warn($"Regions: Play in {p.Name}: CS2's own numbers differ. {PlayIn.LogLine(now)}");
        if (!now.Ok) { SaveSettings(); Toast(PlayIn.FailText(now) + " " + Loc.T("Go back on Regions, or pick another place."), Tone.Warn); return; }
        (p.NearestOff, p.NearestOffMs, p.NearestVia, p.Estimated, p.Best, p.Worst, p.Tight) = (now.NearestOff, now.NearestOffMs, now.NearestVia, false, now.Best, now.Worst, now.Tight);
        Dispatcher.BeginInvoke(() => WritePlayInMaxPing(now.MaxPing.Value, true), System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>A Valve match while playing in a place: kept for the card (cities, ping, and whether they are the place's).</summary>
    void PlayInMatched(SdrPrimary route, MatchPlace place)
    {
        if (_s.PlayIn is not { } p || route == null || place == null) return;
        var keep = p.Keep.Select(id => _cs2Regions?.Infos?.FirstOrDefault(r => r.Id == id)?.City).Where(c => c != null).Concat(p.Along).ToHashSet();
        bool? inPlace = place.Cities.Count == 0 ? null : place.Cities.All(keep.Contains) ? true : place.Cities.Any(keep.Contains) ? null : false;
        _playInMatch = (place.Cities.ToList(), route.Ping, inPlace);
        Log.Info($"Regions: Play in {p.Name}: the match is in {(place.Cities.Count == 0 ? "a place CS2's table doesn't show" : string.Join(" or ", place.Cities))} ({route.Ping} ms){(inPlace == true ? ", in the place." : inPlace == false ? ", outside the place." : ".")}");
    }
}
