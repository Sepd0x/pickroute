using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SRT.Core;

namespace SRT;

// Configs: CS2's config copied between your accounts (sync modes, copy, snapshots, compare, backups). The files: Core/Steam/Cs2Configs.cs
public partial class MainWindow
{
    Cs2ConfigStore _cfg;
    /// <summary>Demo (development build): made-up userdata and store folders instead of the real ones.</summary>
    string _cfgDemoUserData = null, _cfgDemoStore = null;
    readonly ObservableCollection<CfgAccountRow> _cfgRows = new();
    /// <summary>The Copy "To" list: every account except the one picked under From.</summary>
    System.ComponentModel.ICollectionView _cfgToView;
    bool _cfgLoading;
    /// <summary>All or None is ticking many rows: To's count is said once at the end, not once per row.</summary>
    bool _cfgBulk;

    /// <summary>The store was made without Steam's userdata and Steam is installed now.</summary>
    public static bool CfgStale(string userData, bool demo, Func<string> steamDir) => !demo && userData == null && steamDir() != null;

    Cs2ConfigStore Cfg
    {
        get
        {
            // Made before Steam was installed, the store had no userdata, so an account found later showed with no
            // config until the app restarted; it is made again once Steam is there
            if (_cfg != null && !CfgStale(_cfg.UserData, _demo, () => Steam.InstallDir())) return _cfg;
            var userData = _demo ? _cfgDemoUserData : Steam.InstallDir() is string d ? Path.Combine(d, "userdata") : null;
            var root = _demo ? _cfgDemoStore ?? Path.Combine(Path.GetTempPath(), AppIds.Name + "-demo", "configs") : Paths.File("configs");
            _cfg = new Cs2ConfigStore(userData, root)
            {
                ProOf = id => _s.ConfigOwnLook != null && _s.ConfigOwnLook.TryGetValue(id, out var nick) ? nick : null,
                MainId = () => _s.ConfigMode == CfgMode.Main ? _s.ConfigMainId : null,
                Mode = () => _s.ConfigMode,
                Ticked = () => _s.ConfigCategories,
            };
            if (_demo) _cfg.Cs2Running = () => false;
            return _cfg;
        }
    }

    // ------------------------------------------------------------ Triggers (one-line calls from Accounts, Servers and SteamWatch)

    /// <summary>After the account list loads: a new account gets the config once. The first time, every account is just remembered.</summary>
    void ConfigsAccountsLoaded()
    {
        if (_demo) return;
        try
        {
            // With Configs off nothing is copied. The copies already queued wait (they go in when Configs is on again,
            // StartPart), and accounts added meanwhile are only remembered, so turning Configs on later doesn't copy to them as new
            var off = !_s.PartConfigs;
            if (!off) FlushCfgQueue();   // copies left from an earlier run (nothing happens while CS2 is open)
            else FlushLooks();
            var st = Cfg.State;
            var known = st.Known;
            var ids = NewAccounts(ref known, _steamIds);
            if (st.Known == null || off) { if (st.Known == null || ids.Count > 0) { st.Known = known; Cfg.SaveState(); } return; }
            if (ids.Count == 0) return;
            Cfg.SaveState();
            var fresh = _accounts.Where(a => ids.Contains(a.SteamId)).ToList();   // a hidden account is remembered, never copied to
            // First the pro look (also with Sync off): the account is marked, so the copy below brings the rest and keeps the look.
            // Both under one sync id: Undo last sync takes the new accounts back as they were, pro looks included
            var syncId = NewSyncId();
            var withPro = _s.ConfigProOnNew ? GiveProLooks(fresh.Select(a => a.SteamId).ToList(), syncId) : new List<string>();
            CfgWait wait = _s.ConfigMode == CfgMode.Latest && withPro.Count > 0 ? CfgLatestWait() : null;
            var jobs = _s.ConfigOnNewAccount && _s.ConfigMode != CfgMode.Off
                ? fresh.SelectMany(a => { var l = CfgPlan(CfgTrigger.New, a.SteamId, PreviousAccount(a.SteamId), out var w); wait ??= w; return l; }).ToList() : new List<CfgJob>();
            // The sync waits (an account whose copy was cut short): nothing goes to the new accounts by itself, also not the rest below
            if (wait != null) { Log.Warn(CfgWaitLine(CfgTrigger.New, wait)); return; }
            // An account given a pro gets everything else always (from the sync's source, else the main or the account used last): without
            // it, it kept only the pro's crosshair and viewmodel and CS2's defaults for the rest. The other new accounts are never the
            // source (they have nothing yet), and a main picked once counts only in its own mode or with Sync off
            var newIds = fresh.Select(a => a.SteamId).ToHashSet();
            var main = _s.ConfigMode is CfgMode.Main or CfgMode.Off && _s.ConfigMainId is string m && _accounts.Any(a => a.SteamId == m) && Cfg.CutOf(m) == null ? m : null;
            // Nor from one whose copy was cut short: it has only part of it
            jobs = WithProRest(jobs, withPro, main, PreviousAccounts().Where(id => !newIds.Contains(id) && Cfg.CutOf(id) == null), _s.ConfigOptOut);
            if (jobs.Count == 0) return;
            RunCfgJobs(jobs, CfgTrigger.New, false, syncId);
        }
        catch (Exception ex) { Log.Warn("Config sync for a new account: " + Cs2ConfigStore.Why(ex)); }
    }

    /// <summary>Before the app logs in to an account (Log in, Switch): CS2 is closed by then, so the copy goes in now.</summary>
    void ConfigsBeforeLogin(AccountItem a)
    {
        if (_demo || !_s.PartConfigs) return;   // Configs off copies nothing (the queue waits)
        try
        {
            FlushCfgQueue();
            if (!_s.ConfigOnLogin || _s.ConfigMode == CfgMode.Off) return;
            // The account in use, else the last one logged in, this one included: logging in to that same account again copies nothing.
            var prev = PreviousAccount(null);
            RunCfgJobs(CfgPlan(CfgTrigger.Login, a.SteamId, prev), CfgTrigger.Login, false);
        }
        catch (Exception ex) { Log.Warn("Config sync before login: " + Cs2ConfigStore.Why(ex)); }
    }

    /// <summary>Right before the app opens CS2 on the account already logged in (Join with CS2 closed, Steam restart).</summary>
    void ConfigsBeforeCs2()
    {
        if (_demo || !_s.PartConfigs) return;   // Configs off copies nothing
        try
        {
            FlushCfgQueue();
            if (!_s.ConfigOnLogin || _s.ConfigMode is CfgMode.Off or CfgMode.Previous || Steam.InUseSteamId() is not string active) return;
            RunCfgJobs(CfgPlan(CfgTrigger.Login, active, null), CfgTrigger.Cs2, false);
        }
        catch (Exception ex) { Log.Warn("Config sync before CS2: " + Cs2ConfigStore.Why(ex)); }
    }

    /// <summary>CS2 closed: the queued copies go in, and with Latest change wins the account changed last passes its config on.</summary>
    void ConfigsCs2Closed()
    {
        if (!_demo && !_s.PartConfigs) FlushLooks();   // a crosshair or pro look applied on Crosshairs while CS2 was open still goes in
        if (_demo || !_s.PartConfigs) return;   // Configs off copies nothing
        try
        {
            FlushCfgQueue();
            // Closed by the app (the account switch already copied): CS2 killed that way saved nothing new.
            if (_s.ConfigMode != CfgMode.Latest || _cs2.ClosedByAppRecently) return;
            RunCfgJobs(CfgPlan(CfgTrigger.Closed, null, null), CfgTrigger.Closed, false);
        }
        catch (Exception ex) { Log.Warn("Config sync after CS2 closed: " + Cs2ConfigStore.Why(ex)); }
    }

    void FlushCfgQueue()
    {
        if (Cfg.State.Pending.Count == 0) return;
        // Latest change wins waits for a Copy (an account changed in game after a copy to it was cut short): the sync's own copies stay in the queue
        var wait = _s.ConfigMode == CfgMode.Latest && CfgLatestWait() != null;
        // The Regions page's max ping goes in on its own, with Configs on or off (FlushMaxPingQueue)
        var results = Cfg.FlushPending(NewSyncId(), j => CfgSourceLabel(j), j => j.MaxPing == null && !(wait && CfgTrigger.Automatic(j.Reason)));
        if (results.Count > 0) ReportCfg(results, CfgTrigger.Queued, false);
    }

    /// <summary>
    /// With Configs off: only what Crosshairs put in the queue (a crosshair or a pro look the player applied while CS2 was open)
    /// goes in. Sync copies wait for Configs to be on again.
    /// </summary>
    void FlushLooks()
    {
        try
        {
            if (!Cfg.State.Pending.Any(IsLookJob)) return;   // sync copies only: they wait, nothing to ask
            var results = Cfg.FlushPending(NewSyncId(), j => CfgSourceLabel(j), IsLookJob);
            if (results.Count > 0) ReportCfg(results, CfgTrigger.Queued, false);
        }
        catch (Exception ex) { Log.Warn("Crosshairs after CS2 closed: " + Cs2ConfigStore.Why(ex)); }
    }

    /// <summary>A queued crosshair or pro look from Crosshairs (not a sync copy, not the Regions page's max ping).</summary>
    public static bool IsLookJob(CfgJob j) => j.MaxPing == null && (j.Crosshair != null || j.Pro != null);

    /// <summary>The copies for a trigger, from the settings (Sync on/off per account, mode, categories). <paramref name="wait"/>: why the
    /// sync copies nothing by itself now, for the Log.</summary>
    List<CfgJob> CfgPlan(string trigger, string target, string previous, out CfgWait wait) =>
        Cfg.Plan(_s.ConfigMode, _s.ConfigMainId, previous, trigger, target, _accounts.Select(a => a.SteamId).ToList(), _s.ConfigOptOut.ToHashSet(), _s.ConfigCategories, out wait);

    /// <summary>The same, and the Log says why when nothing is copied, and the page too when it is open (no copy, so nothing fills it again).</summary>
    List<CfgJob> CfgPlan(string trigger, string target, string previous)
    {
        var jobs = CfgPlan(trigger, target, previous, out var wait);
        if (wait != null && jobs.Count == 0)
        {
            Log.Warn(CfgWaitLine(trigger, wait));
            if (PageConfigs.IsVisible) ShowCfgWait();
        }
        return jobs;
    }

    /// <summary>The accounts Latest change wins waits for (null: none).</summary>
    CfgWait CfgLatestWait() => Cfg.LatestWait(_accounts.Select(a => a.SteamId).Where(i => !_s.ConfigOptOut.Contains(i)), _s.ConfigCategories);

    /// <summary>The Log line of a sync that copied nothing because a copy to an account was cut short: which one, and that a Copy settles it.</summary>
    string CfgWaitLine(string trigger, CfgWait w) => CfgWaitLogLine(Loc.En(CfgReasonText(trigger)), _s.ConfigMode, w, CfgName);

    /// <summary>The line of <see cref="CfgWaitLine"/>. The report hides the names in it by its words (<see cref="Report.HideNames"/>): they change together.</summary>
    public static string CfgWaitLogLine(string why, string mode, CfgWait w, Func<string, string> name)
    {
        var names = string.Join(", ", w.Ids.Take(5).Select(name)) + (w.Ids.Count > 5 ? $" and {w.Ids.Count - 5} more" : "");
        return $"Config ({why}): nothing was copied. " + (w.Source
            ? $"A copy to {names}, {(mode == CfgMode.Main ? "your main account" : "the account used before")}, was cut short, so it has only part of it."
            : $"{names} changed in CS2 after a copy to {(w.Ids.Count == 1 ? "it" : "them")} was cut short.") + " Use Copy to pick the config to keep.";
    }

    /// <summary>The Log line of a Copy you made from an account whose own copy was cut short (its name is hidden in the report too).</summary>
    public static string CfgHalfLogLine(string name) =>
        $"Config (copy): a copy to {name} had been cut short, so its config can be part of that copy and part its own. It is copied as it is now, as you asked.";

    /// <summary>The account used before this one: the one in use, else the last one logged in.</summary>
    string PreviousAccount(string except) => PreviousAccounts().FirstOrDefault(id => id != except);

    /// <summary>The accounts from the one in use to the one used longest ago.</summary>
    IEnumerable<string> PreviousAccounts() =>
        _accounts.OrderByDescending(a => a.Active)
            .ThenByDescending(a => a.Meta.LastUsed ?? DateTimeOffset.FromUnixTimeSeconds(a.Local.Timestamp).LocalDateTime)
            .Select(a => a.SteamId);

    static string NewSyncId() => DateTime.Now.ToString("yyyyMMddHHmmssfff");

    string CfgName(string steamId) => _accounts.FirstOrDefault(a => a.SteamId == steamId)?.Name ?? Loc.T("an account");

    string CfgSourceLabel(CfgJob j) => j.MaxPing is int ms ? Loc.F("CS2 max ping {0}", ms)
        : j.Pro != null ? Loc.F("pro player {0}", j.Pro)
        : j.Crosshair != null ? Loc.F("crosshair {0}", j.CrosshairName ?? j.Crosshair)
        : j.Snapshot != null ? Loc.F("snapshot {0}", j.Snapshot) : CfgName(j.SourceId);

    internal static string CfgReasonText(string r) => r switch
    {
        CfgTrigger.New => Loc.T("new account"), CfgTrigger.Login => Loc.T("before login"), CfgTrigger.Cs2 => Loc.T("before CS2 opened"), CfgTrigger.Closed => Loc.T("CS2 closed"),
        CfgTrigger.Manual => Loc.T("Sync now"), CfgTrigger.Copy => Loc.T("copy"), CfgTrigger.Restore => Loc.T("before a restore"), CfgTrigger.Queued => Loc.T("after CS2 closed"),
        CfgTrigger.Crosshair => Loc.T("crosshair"), CfgTrigger.MaxPing => Loc.T("CS2 max ping"), CfgTrigger.Pro => Loc.T("pro player"), _ => r,
    };

    // ------------------------------------------------------------ Pro players' looks (Core/Steam/ProLook.cs)

    /// <summary>
    /// The copies for new accounts (<paramref name="planned"/>, the sync's) with everything else for the ones given a pro
    /// (<paramref name="withPro"/>): the sync's own copy takes every category, and an account the sync doesn't copy to gets one from
    /// <paramref name="mainId"/>, else from the first of <paramref name="previous"/> with Sync on. Always one copy per account: two of
    /// them in the queue (CS2 open) and the second took the first out. An account with Sync off (<paramref name="optOut"/>) gets none.
    /// The pro's crosshair and viewmodel stay: the account is marked, and a sync copy keeps an account's pro look.
    /// Everything, not only what is ticked in What to copy: with game settings unticked, the new account kept CS2's sensitivity.
    /// </summary>
    public static List<CfgJob> WithProRest(IEnumerable<CfgJob> planned, IEnumerable<string> withPro, string mainId, IEnumerable<string> previous, IEnumerable<string> optOut)
    {
        var list = (planned ?? []).ToList();
        var opt = (optOut ?? []).ToHashSet();
        var before = (previous ?? []).Where(id => id != null && !opt.Contains(id)).ToList();
        var pros = (withPro ?? []).Where(i => i != null).ToHashSet();
        foreach (var id in pros.Where(i => !opt.Contains(i)))
        {
            var from = mainId != null && mainId != id ? mainId : before.FirstOrDefault(p => p != id);
            if (list.FirstOrDefault(j => j.Target == id) is { } had)
            {
                had.Categories = Cs2Config.Categories.ToList();
                // Two new accounts at once: the sync can plan to copy one from the other, which only has its pro look so far
                if (from != null && pros.Contains(had.SourceId)) had.SourceId = from;
                continue;
            }
            if (from != null) list.Add(new CfgJob { SourceId = from, Target = id, Categories = Cs2Config.Categories.ToList(), Reason = CfgTrigger.New, At = AppClock.Now });
        }
        return list;
    }

    /// <summary>
    /// New accounts, with Configs' switch on: each one with no crosshair of its own gets a pro player picked at random (the same one for
    /// the same account), its crosshair and viewmodel, as a Copy would (backup, the queue while CS2 is open, Undo). An account that
    /// brought its own crosshair keeps it, and the Log says why. Returns the ones that got a pro (copied, already the same, or waiting
    /// for CS2 to close).
    /// </summary>
    List<string> GiveProLooks(List<string> ids, string syncId)
    {
        var given = new List<string>();
        // Crosshairs turned off by the project: nothing written on its own (only the Log says it, no toast for an automatic step)
        if (XhOff(quiet: true)) return given;
        var results = new List<CfgResult>();
        var jobs = new List<CfgJob>();
        foreach (var id in ids)
        {
            try
            {
                if (Cfg.HasOwnCrosshair(id)) { Log.Info($"Config (new account): {CfgName(id)} already has a crosshair of its own, so it keeps it (no pro player's look)."); continue; }
                if (ProLook.Choose(_s.ConfigProPick, id, _s.ConfigOwnLook?.Values, _s.XhProFavourites) is not ProPlayer p) continue;
                var r = Cfg.ApplyPro(p, new[] { id }, syncId);
                KeepProLooks(r, p, save: false);
                results.AddRange(r);
                jobs.Add(new CfgJob { Target = id, Pro = p.Nick });
                if (r.Any(x => x.Outcome is CfgOutcome.Copied or CfgOutcome.Same or CfgOutcome.Queued)) given.Add(id);
            }
            catch (Exception ex) { Log.Warn("Pro player's look for a new account: " + Cs2ConfigStore.Why(ex)); }
        }
        if (results.Count == 0) return given;
        SaveSettings();
        ReportCfg(results, CfgTrigger.New, false, jobs);
        return given;
    }

    /// <summary>An account's ⋯ > Another pro player's look: one it doesn't have, put on as a Copy (backup, the queue, Undo last sync).</summary>
    void CfgRowAnotherPro_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not CfgAccountRow r || XhOff()) return;
        try
        {
            if (ProLook.Another(r.SteamId, r.Pro) is not ProPlayer p) return;
            var results = Cfg.ApplyPro(p, new[] { r.SteamId }, NewSyncId());
            KeepProLooks(results, p);
            ReportCfg(results, CfgTrigger.Pro, false, new() { new CfgJob { Target = r.SteamId, Pro = p.Nick } });
            var res = results.FirstOrDefault();
            Toast(res?.Outcome switch
            {
                CfgOutcome.Copied or CfgOutcome.Same => Loc.F("{0} has {1}'s crosshair and viewmodel now. Configs > Undo last sync takes it back.", r.Name, p.Nick),
                CfgOutcome.Queued => Loc.F("CS2 is open: {0} goes on when it closes.", p.Nick),
                _ => Loc.T("Some accounts weren't changed. Details are in the Log."),
            }, res?.Outcome is CfgOutcome.Copied or CfgOutcome.Same or CfgOutcome.Queued);
            if (PageConfigs.IsVisible) ShowConfigs();
        }
        catch (Exception ex) { Log.Error("Pro player's look: " + Cs2ConfigStore.Why(ex)); Toast(Loc.T("Couldn't apply: ") + Cs2ConfigStore.WhyText(ex), Tone.Error); }
    }

    /// <summary>Configs > Sync > New accounts: which pro, in the box after the tick (the ways to pick, then each player for "always").</summary>
    public static List<(string Tag, string Text)> CfgProPicks() =>
        new List<(string, string)> { (ProLook.PickRandom, Loc.T("a random pro player")), (ProLook.PickDifferent, Loc.T("a pro no other account has")),
            (ProLook.PickFavourites, Loc.T("one of my starred pros")) }
        .Concat(ProLook.All.Select(p => (ProLook.PickAlways + p.Nick, p.Nick))).ToList();

    void ShowCfgProPick()
    {
        if (CfgProPickBox.Items.Count == 0)
            foreach (var (tag, text) in CfgProPicks()) CfgProPickBox.Items.Add(new ComboBoxItem { Content = text, Tag = tag });
        CfgProPickBox.SelectedItem = CfgProPickBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == _s.ConfigProPick)
            ?? CfgProPickBox.Items[0];
        CfgProPickBox.IsEnabled = _s.ConfigProOnNew;
    }

    void CfgProPick_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_cfgLoading || CfgProPickBox.SelectedItem is not ComboBoxItem { Tag: string tag } || tag == _s.ConfigProPick) return;
        _s.ConfigProPick = tag;
        SaveSettings();
    }

    /// <summary>"Pro crosshair · donk": after an account's name on Configs, and in Apply to accounts.</summary>
    public static string ProTag(string nick) => Loc.F("Pro crosshair · {0}", nick);

    /// <summary>
    /// How many settings the sync would change on an account (its Sync status): an account with a pro's look keeps its crosshair and
    /// viewmodel through the sync, so those don't count ("Differs · syncs at next login" for a look that never syncs was wrong).
    /// </summary>

    public static int CfgSyncDiffs(IEnumerable<CfgDiff> diffs, bool ownLook) => diffs.Count(d => !ownLook || !ProLook.IsLookKey(d.Key));

    /// <summary>The accounts a pro look went on (or waits for CS2 to close) remember it: the sync keeps it, the Configs page names it.</summary>
    void KeepProLooks(IEnumerable<CfgResult> results, ProPlayer p, bool save = true)
    {
        var changed = false;
        foreach (var r in results.Where(r => r.Outcome is CfgOutcome.Copied or CfgOutcome.Same or CfgOutcome.Queued))
        {
            _s.ConfigOwnLook ??= new();
            _s.ConfigOwnLook[r.Target] = p.Nick;
            changed = true;
        }
        if (changed && save) SaveSettings();
    }

    /// <summary>After an Undo or a restore: each account's pro is the one its file has now (<see cref="ProLook.Match"/>), or none.</summary>
    void RelabelProLooks(IEnumerable<string> ids)
    {
        _s.ConfigOwnLook ??= new();
        var read = new List<(string, string)>();
        foreach (var id in ids)
            try { read.Add((id, Cfg.Read(id).Get(CfgPart.Convars))); } catch { }
        if (ProMarksAfter(_s.ConfigOwnLook, read)) SaveSettings();
    }

    /// <summary>
    /// The marks after an Undo or a restore, for the accounts it touched that have one (<paramref name="files"/>: each one's user
    /// convars now): the pro the file has now (donk, ropz, Undo is donk). A file with no pro's crosshair keeps the mark, which then
    /// doesn't count (<see cref="Cs2ConfigStore.HasProLook"/>) until the pro's crosshair is back (an Undo of that restore). True: one changed.
    /// </summary>
    public static bool ProMarksAfter(Dictionary<string, string> marks, IEnumerable<(string Id, string Convars)> files)
    {
        var changed = false;
        foreach (var (id, text) in files)
        {
            marks.TryGetValue(id, out var was);
            if (ProLook.Match(text, was)?.Nick is not string now || now == was) continue;
            marks[id] = now;
            changed = true;
        }
        return changed;
    }

    void RunCfgJobs(List<CfgJob> jobs, string why, bool manual, string sharedSyncId = null)
    {
        if (jobs.Count == 0) return;
        var syncId = sharedSyncId ?? NewSyncId();
        var results = new List<CfgResult>();
        // A Copy from an account whose own copy was cut short goes ahead (you picked it), and settles it: the Log says what that account had
        var half = why == CfgTrigger.Copy ? jobs.Select(j => j.SourceId).FirstOrDefault(id => Cfg.CutOf(id, _s.ConfigCategories) != null) : null;
        if (half != null) Log.Warn(CfgHalfLogLine(CfgName(half)));
        foreach (var j in jobs)
        {
            j.Reason = why;
            try { results.Add(Cfg.Push(j, syncId, CfgSourceLabel(j))); }
            catch (Exception ex) { results.Add(new CfgResult(CfgOutcome.Failed, j.Target, j.Categories, Cs2ConfigStore.Why(ex))); }
        }
        ReportCfg(results, why, manual, jobs);
        // the copies the app makes by itself (not Sync now, Copy or a crosshair you asked for) show on the Automations page
        if (!manual && !CfgTrigger.Asked(why))
        {
            var failed = results.Count(r => r.Outcome == CfgOutcome.Failed);
            AutoBuiltin("configs", Loc.F("Config copy: {0}", CfgReasonText(why)), failed > 0 ? Loc.F("{0} of {1} copies failed (the Log says why)", failed, results.Count)
                : Loc.F("Copies: {0} done, {1} waiting for CS2 to close", results.Count(r => r.Outcome is CfgOutcome.Copied or CfgOutcome.Same), results.Count(r => r.Outcome == CfgOutcome.Queued)), failed == 0);
        }
    }

    /// <summary>
    /// The copies that wait for CS2 to close, in one Log line: Sync now with CS2 open wrote one line per account, 31 the same
    /// in one second. Null when none waits.
    /// </summary>
    public static string QueuedLine(string reason, List<string> names) => names.Count switch
    {
        0 => null,
        1 => $"Config ({reason}): CS2 is open, so the copy to {names[0]} waits until it closes.",
        _ => $"Config ({reason}): CS2 is open, so the copies to {names.Count} accounts wait until it closes.",
    };

    /// <summary>
    /// The copies done, one Log line for each kind (the same settings from the same source), with the accounts named up to 5 and the
    /// rest counted. The 31 "copied" lines of one Sync now go in one line. Never the file contents.
    /// </summary>
    public static List<string> CopiedLines(string reason, List<(string Cats, string From, string Who)> copies) =>
        copies.GroupBy(c => (c.Cats, c.From)).Select(g =>
        {
            var who = g.Select(c => c.Who).ToList();
            var names = who.Count == 1 ? who[0]
                : $"{who.Count} accounts ({string.Join(", ", who.Take(5))}{(who.Count > 5 ? $" and {who.Count - 5} more" : "")})";
            return $"Config ({reason}): copied {g.Key.Cats}{g.Key.From} to {names}. {(who.Count == 1 ? "Backup" : "Backups")} saved.";
        }).ToList();

    /// <summary>The Log lines of a copy (never the file contents), and the line under Sync now.</summary>
    void ReportCfg(List<CfgResult> results, string why, bool manual, List<CfgJob> jobs = null)
    {
        string From(CfgResult r) => jobs?.FirstOrDefault(j => j.Target == r.Target) is CfgJob j ? " from " + CfgSourceLabel(j) : "";   // Log only
        var reason = CfgReasonText(why);
        var logReason = Loc.En(reason);   // the Log stays in English
        foreach (var r in results)
        {
            var who = CfgName(r.Target);
            switch (r.Outcome)
            {
                case CfgOutcome.Copied: break;   // one line per kind of copy, below (not 31 "copied" lines for one Sync now)
                case CfgOutcome.Queued: break;   // one line for all of them, below
                case CfgOutcome.Same: if (manual) Log.Info($"Config ({logReason}): {who} already has the same config."); break;
                case CfgOutcome.Skipped: Log.Info($"Config ({logReason}): {who} not changed: {r.Detail}."); break;
                default: Log.Warn($"Config ({logReason}): {who} not changed: {r.Detail}."); break;
            }
        }
        foreach (var line in CopiedLines(logReason, results.Where(r => r.Outcome == CfgOutcome.Copied)
                     .Select(r => (Cs2Config.CategoryList(r.Categories, en: true), From(r), CfgName(r.Target))).ToList()))
            Log.Ok(line);
        if (QueuedLine(logReason, results.Where(r => r.Outcome == CfgOutcome.Queued).Select(r => CfgName(r.Target)).ToList()) is string waits) Log.Info(waits);
        int copied = results.Count(r => r.Outcome == CfgOutcome.Copied), same = results.Count(r => r.Outcome == CfgOutcome.Same),
            queued = results.Count(r => r.Outcome == CfgOutcome.Queued), failed = results.Count(r => r.Outcome is CfgOutcome.Failed or CfgOutcome.Skipped);
        if (copied + queued + failed == 0 && !manual) return;   // an automatic check that found nothing to do stays quiet
        Cfg.State.LastAt = AppClock.Now; Cfg.State.LastWhy = why; Cfg.State.LastCounts = new[] { copied, same, queued, failed };
        Cfg.State.LastResult = CfgLastResultText(Cfg.State.LastAt.Value, why, Cfg.State.LastCounts);
        Cfg.SaveState();
        if (manual) Toast(failed > 0 ? Loc.T("Some accounts weren't changed. Details are in the Log.") : queued > 0 ? Loc.T("CS2 is open: the copy goes in when it closes.") : copied > 0 ? Loc.F("Config copied to {0}.", Fmt.Count(copied, "account")) + " " + (copied == 1 ? Loc.T("Backup saved.") : Loc.T("Backups saved.")) : Loc.T("Every account already has the same config."), failed == 0);
        if (PageConfigs.IsVisible) ShowConfigs();
    }

    // ------------------------------------------------------------ The page

    static readonly System.Text.RegularExpressions.Regex CfgResultTime = new(@"^(\d{1,2} \S+ \d{2}:\d{2}) · (.+)$", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// The last sync line, with its time in mono like every other absolute time on the page: under Sync now in the Sync menu, and
    /// after the mode on the Sync line under the title ("· last run 6 Nov 16:00 Sync now: 2 copied, 3 already the same.").
    /// </summary>
    void ShowCfgResult(string text)
    {
        CfgResult.Inlines.Clear();
        CfgSyncLast.Inlines.Clear();
        var m = CfgResultTime.Match(text ?? "");
        if (!m.Success) { CfgResult.Text = text; CfgSyncLast.Text = text; return; }
        var mono = (FontFamily)FindResource("Mono");
        CfgResult.Inlines.Add(new System.Windows.Documents.Run(m.Groups[1].Value) { FontFamily = mono });
        CfgResult.Inlines.Add(new System.Windows.Documents.Run(" · " + m.Groups[2].Value));
        // On the title's Sync line the time stays in the line's own font, with a separator before what it did
        CfgSyncLast.Text = CfgSyncLastText(m.Groups[1].Value, m.Groups[2].Value);
    }

    /// <summary>"6 Nov 16:40 · Sync now: 2 copied, 3 already the same." in the app's language at the time it shows (it kept the
    /// language of the moment it ran).</summary>
    public static string CfgLastResultText(DateTime at, string why, int[] c)
    {
        var parts = new List<string>();
        if (c[0] > 0) parts.Add(CfgCounted(c[0], "{0} copied", "copied"));
        if (c[1] > 0) parts.Add(CfgCounted(c[1], "{0} already the same", "already the same"));
        if (c[2] > 0) parts.Add(Loc.F("{0} waiting for CS2 to close", c[2]));
        if (c[3] > 0) parts.Add(CfgCounted(c[3], "{0} not changed (see Log)", "not changed (see Log)"));
        var reason = CfgReasonText(why);
        return $"{Fmt.When(at)} · {char.ToUpper(reason[0]) + reason[1..]}: {string.Join(", ", parts)}.";
    }

    /// <summary>
    /// "2 copiadas, 3 já estão iguais" (pt-BR and es said "2 copiada, 3 já está igual"): the forms by the number where the
    /// language has them ("one|other" under <paramref name="key"/>), else the sentence with the number (ru and tr write "2: ...").
    /// </summary>
    public static string CfgCounted(int n, string sentence, string key) => Loc.Lang != "en" && Loc.Plural(n, key) is string p ? p : Loc.F(sentence, n);

    /// <summary>The last result's line: from its data when the state has it, else the text an older version saved.</summary>
    static string CfgLastResult(CfgState st) =>
        st.LastAt is DateTime at && st.LastWhy != null && st.LastCounts?.Length == 4 ? CfgLastResultText(at, st.LastWhy, st.LastCounts) : st.LastResult;

    /// <summary>"last run 6 Nov 16:40 · Sync now: 2 copied, 3 already the same."</summary>
    public static string CfgSyncLastText(string when, string what) => Loc.T("last run") + " " + when + " · " + what;

    /// <summary>The mode on the Sync line: "from main account nightfall", "off".</summary>
    public static string CfgSyncModeText(string mode, string mainName) => mode switch
    {
        CfgMode.Main => mainName != null ? Loc.F("from main account {0}", CfgAccountRow.ShownName(mainName)) : Loc.T("from a main account"),
        CfgMode.Previous => Loc.T("from the previous account"),
        CfgMode.Latest => Loc.T("from the account changed last"),
        _ => Loc.T("off"),
    };

    /// <summary>
    /// An account's Sync status column, from what the page already knows: the main account, a link, a copy waiting for CS2 to
    /// close, Sync off for it, the mode, and (from a main account) how many settings differ from the main one. Level: "good", "warn",
    /// "off", or "none" (no mark). <paramref name="diffs"/> is null when there is nothing to compare with.
    /// </summary>
    public static (string Text, string Level) CfgStatus(string mode, bool isMain, bool linked, bool empty, bool pending, bool sync, int? diffs, bool onLogin)
    {
        string Differ(int n) => (n == 1 ? Loc.T("1 setting differs.") : Loc.F("{0} settings differ.", n)).TrimEnd('.');
        if (isMain) return (Loc.T("Main: the others copy it"), "none");
        if (linked) return (Loc.T("Sync off: CS2 folder is a link"), "off");
        if (pending) return (Loc.T("Waiting for CS2 to close"), "warn");
        if (!sync) return (mode == CfgMode.Main && diffs > 0 ? Loc.T("Sync off") + " · " + Differ(diffs.Value) : Loc.T("Sync off"), "off");
        if (mode == CfgMode.Off) return (Loc.T("Sync is off"), "off");
        if (empty) return (Loc.T("No CS2 config yet"), "off");
        if (mode == CfgMode.Previous) return (Loc.T("Gets the previous account's config"), "off");
        if (mode == CfgMode.Latest) return (Loc.T("Gets the config changed last"), "off");
        if (diffs == null) return (Loc.T("Gets the main account's config"), "off");
        if (diffs == 0) return (Loc.T("Synced"), "good");
        return (onLogin ? Loc.T("Differs · syncs at next login") : Loc.T("Differs") + " · " + Differ(diffs.Value), "warn");
    }

    // ------------------------------------------------------------ The side panels and the Sync menu

    /// <summary>Opens Copy config… or Compare over the page (null closes both); the page behind is dimmed.</summary>
    void ShowCfgPanel(FrameworkElement panel)
    {
        CfgSyncBtn.IsChecked = false;
        CfgCopyPanel.Visibility = panel == CfgCopyPanel ? Visibility.Visible : Visibility.Collapsed;
        CfgComparePanel.Visibility = panel == CfgComparePanel ? Visibility.Visible : Visibility.Collapsed;
        CfgDim.Visibility = panel != null ? Visibility.Visible : Visibility.Collapsed;
    }

    void CfgCopyOpen_Click(object sender, RoutedEventArgs e) => ShowCfgPanel(CfgCopyPanel);
    void CfgCompareOpen_Click(object sender, RoutedEventArgs e) => ShowCfgPanel(CfgComparePanel);
    void CfgPanelClose_Click(object sender, RoutedEventArgs e) => ShowCfgPanel(null);
    void CfgDim_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e) => ShowCfgPanel(null);

    /// <summary>A row's More (…): its menu under the button.</summary>
    void CfgMore_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.ContextMenu is not ContextMenu m) return;
        m.DataContext = b.DataContext;
        m.PlacementTarget = b;
        m.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        m.IsOpen = true;
    }

    /// <summary>More > Copy config from this account…: Copy config… opens with it under From, nothing ticked.</summary>
    void CfgRowCopy_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not CfgAccountRow r) return;
        foreach (var x in _cfgRows) x.Selected = false;
        CfgFromBox.SelectedItem = (CfgFromBox.ItemsSource as List<CfgSourceItem>)?.FirstOrDefault(i => i.SteamId == r.SteamId);
        ShowCfgPanel(CfgCopyPanel);
    }

    /// <summary>More > Compare with another account: Compare opens with this account on the left.</summary>
    void CfgRowCompare_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not CfgAccountRow r) return;
        var items = CfgCmpA.ItemsSource as List<CfgSourceItem>;
        CfgCmpA.SelectedItem = items?.FirstOrDefault(i => i.SteamId == r.SteamId);
        if ((CfgCmpB.SelectedItem as CfgSourceItem)?.SteamId == r.SteamId) CfgCmpB.SelectedItem = items?.FirstOrDefault(i => i.SteamId != r.SteamId);
        ShowCfgPanel(CfgComparePanel);
    }

    /// <summary>What the Configs page needs from each account's CS2 folder, read off the UI thread.</summary>
    public sealed record CfgDisk(CfgSet Set, DateTime? Changed, bool Linked, bool HasConfig);

    /// <summary>Every account's <see cref="CfgDisk"/>, the snapshots and the backups: one read of the disk for one fill of the page.</summary>
    public sealed record CfgDiskView(Dictionary<string, CfgDisk> Accounts, List<CfgSnapshot> Snaps, List<CfgBackup> Backups);

    /// <summary>
    /// Reads what the Configs page shows. The page read every account's files on the UI thread on each visit
    /// (0.3 s with 150 accounts even with the reads kept while the files don't change), so typing and clicks waited. This runs off it:
    /// it only reads the disk and the store's own locked caches; <paramref name="written"/> is a copy of what the app wrote, taken on the UI thread.
    /// </summary>
    public static CfgDiskView ReadCfgDisk(Cs2ConfigStore store, IEnumerable<string> ids, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> written)
    {
        var accounts = new Dictionary<string, CfgDisk>();
        foreach (var id in ids)
        {
            if (id == null || accounts.ContainsKey(id)) continue;
            var set = store.Read(id);
            accounts[id] = new CfgDisk(set, store.Changed(id, set, written.TryGetValue(id, out var mine) ? mine : null), store.IsLinked(id), store.HasConfig(id));
        }
        return new CfgDiskView(accounts, store.Snapshots(), store.Backups());
    }

    /// <summary>The last fill asked for: a read that ends after a newer one was asked for is dropped.</summary>
    int _cfgAsk;
    /// <summary>Account menu > Copy config to: the account to put under From once the page is filled (it may not be yet).</summary>
    string _cfgFromWanted;

    /// <summary>
    /// Fills the Configs page: the files are read off the UI thread (<see cref="ReadCfgDisk"/>), then the page is filled with them.
    /// Until then it keeps what it showed.
    /// </summary>
    void ShowConfigs()
    {
        Cs2ConfigStore store;
        Dictionary<string, IReadOnlyDictionary<string, string>> written;
        List<string> ids;
        try
        {
            store = Cfg;   // here: it can look for Steam again
            ids = _accounts.Select(a => a.SteamId).ToList();
            written = store.State.Written.ToDictionary(w => w.Key, w => (IReadOnlyDictionary<string, string>)new Dictionary<string, string>(w.Value ?? new()));
        }
        catch (Exception ex) { Log.Warn("Configs page: " + Cs2ConfigStore.Why(ex)); CfgBodyShown(); return; }
        CfgBodyWaits();
        var ask = ++_cfgAsk;
        _ = Task.Run(() => ReadCfgDisk(store, ids, written)).ContinueWith(t => Dispatcher.BeginInvoke(() =>
        {
            if (ask != _cfgAsk) return;   // a newer fill was asked for: that one shows
            if (t.IsFaulted) { Log.Warn("Configs page: " + Cs2ConfigStore.Why(t.Exception.GetBaseException())); CfgBodyShown(); return; }
            // An account added or a store made again meanwhile: read once more (that read has it)
            if (!ReferenceEquals(store, Cfg) || _accounts.Any(a => !t.Result.Accounts.ContainsKey(a.SteamId))) { ShowConfigs(); return; }
            ShowConfigs(t.Result);
        }), TaskScheduler.Default);
    }

    void ShowConfigs(CfgDiskView disk)
    {
        _cfgLoading = true;
        try
        {
            foreach (var rb in new[] { CfgModeOff, CfgModeMain, CfgModePrevious, CfgModeLatest }) rb.IsChecked = (string)rb.Tag == _s.ConfigMode;
            if (!CfgMode.All.Contains(_s.ConfigMode)) CfgModeOff.IsChecked = true;
            foreach (var cb in CfgCats.Children.OfType<CheckBox>()) cb.IsChecked = _s.ConfigCategories.Contains((string)cb.Tag);
            CfgOnNewBox.IsChecked = _s.ConfigOnNewAccount;
            CfgOnLoginBox.IsChecked = _s.ConfigOnLogin;
            CfgProBox.IsChecked = _s.ConfigProOnNew;
            ShowCfgProPick();
            CfgMainBox.IsEnabled = _s.ConfigMode == CfgMode.Main;
            CfgMainBox.Visibility = _s.ConfigMode == CfgMode.Main ? Visibility.Visible : Visibility.Collapsed;   // on its option's line, only when picked
            // Sync Off: the When boxes and Sync now do nothing, so they show as disabled. The ticks stay saved for the next mode.
            var syncOn = _s.ConfigMode != CfgMode.Off;
            CfgOnNewBox.IsEnabled = CfgOnLoginBox.IsEnabled = CfgSyncNowBtn.IsEnabled = syncOn;   // one primary on the page: Copy
            CfgWhenLabel.Opacity = syncOn ? 1 : 0.5;

            var accounts = _accounts.OrderByDescending(a => a.SteamId == _s.ConfigMainId).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            // Each account's config is read once per visit (Compare's pick and the main account read them all a second time)
            // Read off the UI thread, before this (ReadCfgDisk)
            CfgSet SetOf(string id) => id != null && disk.Accounts.TryGetValue(id, out var d) ? d.Set : new CfgSet();
            var snaps = disk.Snaps;
            var accItems = accounts.Select(a => new CfgSourceItem(a, null)).ToList();
            var all = accItems.Concat(snaps.Select(s => new CfgSourceItem(null, s.Name))).ToList();
            // From and Compare start on the main account, else the one in use, else the one used last: never empty with accounts.
            var mainOrActive = _s.ConfigMainId is string m && _accounts.Any(a => a.SteamId == m) ? m : PreviousAccount(null);
            // The main account is a setting (Accounts > Use as main config changes it too), not a pick to keep.
            CfgMainBox.ItemsSource = accItems;
            CfgMainBox.SelectedItem = accItems.FirstOrDefault(i => i.SteamId == _s.ConfigMainId);
            Fill(CfgFromBox, all, "a:" + mainOrActive);
            if (_cfgFromWanted != null && all.FirstOrDefault(i => i.SteamId == _cfgFromWanted) is CfgSourceItem wanted) CfgFromBox.SelectedItem = wanted;
            _cfgFromWanted = null;
            Fill(CfgSnapFrom, accItems, "a:" + mainOrActive);
            Fill(CfgCmpA, all, "a:" + mainOrActive);
            var mainConv = SetOf(mainOrActive).Get(CfgPart.Convars);   // read once, not once per account
            Fill(CfgCmpB, all, all.FirstOrDefault(i => i.SteamId != mainOrActive && i.IsAccount && !Cs2Config.SameSettings(CfgPart.Convars, SetOf(i.SteamId).Get(CfgPart.Convars), mainConv) && disk.Accounts[i.SteamId].HasConfig)?.Key
                ?? all.FirstOrDefault(i => i.SteamId != mainOrActive)?.Key);

            var selected = _cfgRows.Where(r => r.Selected).Select(r => r.SteamId).ToHashSet();
            _cfgRows.Clear();
            // The Sync status: from a main account, how many settings each account has that differ from it (read once)
            var mainSet = _s.ConfigMode == CfgMode.Main && _s.ConfigMainId is string mid && accounts.Any(a => a.SteamId == mid) && !disk.Accounts[mid].Linked ? SetOf(mid) : null;
            if (mainSet?.Empty == true) mainSet = null;
            foreach (var a in accounts)
            {
                var set = SetOf(a.SteamId);
                var changed = disk.Accounts[a.SteamId].Changed;
                var xh = Cs2Config.ReadCrosshair(set);
                var linked = disk.Accounts[a.SteamId].Linked;
                var (xhText, changedText) = CfgRowText(set, linked, changed);
                var isMain = _s.ConfigMode == CfgMode.Main && a.SteamId == _s.ConfigMainId;
                var sync = !_s.ConfigOptOut.Contains(a.SteamId);
                var pending = Cfg.State.Pending.Any(j => j.Target == a.SteamId);
                int? diffs = null;
                // the pro's look counts only while the account still has that pro's crosshair (changed in game: the sync takes it again)
                var proLook = !linked && Cfg.HasProLook(a.SteamId, set.Get(CfgPart.Convars));
                if (mainSet != null && !isMain && !linked && !set.Empty) try { diffs = CfgSyncDiffs(Cs2Config.Diff(mainSet, set), proLook); } catch { }
                var (status, level) = CfgStatus(_s.ConfigMode, isMain, linked, set.Empty, pending, sync, diffs, _s.ConfigOnLogin);
                _cfgRows.Add(new CfgAccountRow
                {
                    Acc = a,
                    Sync = sync,
                    Selected = selected.Contains(a.SteamId),
                    IsMain = isMain,
                    SyncPaused = _s.ConfigMode == CfgMode.Off,
                    Pending = pending,
                    Linked = linked,
                    CrosshairText = xhText,
                    ChangedText = changedText,
                    MakeCrosshair = size => CrosshairImage(xh, size),   // 36 px in the list's box, 20 px in Copy config… > To; drawn when shown
                    Pro = proLook ? Cfg.ProOf(a.SteamId) : null,
                    GroupKey = set.Empty ? CfgAccountRow.NoConfig : Cs2Config.CrosshairSummary(set) ?? "default",
                    StatusText = status,
                    StatusBrush = level switch { "good" => Ui.Good, "warn" => Ui.Warn, "off" => Ui.Faint, _ => null },
                });
            }
            foreach (var r in _cfgRows) r.PropertyChanged += (_, ev) => { if (ev.PropertyName == nameof(CfgAccountRow.Selected) && !_cfgBulk) ShowCfgToCount(); };
            ShowCfgAccounts();
            // a view of its own (a CollectionViewSource's view, once no list showed it, failed on Refresh)
            _cfgToView = new System.Windows.Data.ListCollectionView(_cfgRows);
            _cfgToView.Filter = o => o is CfgAccountRow r && r.SteamId != (CfgFromBox.SelectedItem as CfgSourceItem)?.SteamId && CfgAccountRow.Matches(r, CfgToSearch.Text);
            ShowCfgTo(refresh: false);
            ShowCfgToCount();
            ShowCfgFrom();
            CfgAccountsEmpty.Visibility = _cfgRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            // No accounts: nothing to copy to or save, so the buttons don't look like they'd do something.
            var any = _cfgRows.Count > 0;
            CfgCopyBtn.IsEnabled = CfgToAllBtn.IsEnabled = CfgToNoneBtn.IsEnabled = CfgSnapSaveBtn.IsEnabled = any;
            // "Never while CS2 is open." here; the text with Configs > Backups stays (a test reads it)
            CfgCopyHint.Text = any ? Loc.T("Each account gets a backup first (Configs > Backups).") : Loc.T("No accounts to copy to yet.");

            CfgSnapList.ItemsSource = snaps.Select(s => new CfgSnapshotRow(s)).ToList();
            CfgSnapEmpty.Visibility = snaps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            // The 60 newest, and each account's original (its config from before the app changed it) even when older
            var allBackups = disk.Backups;
            var backups = allBackups.Take(60).Concat(allBackups.Skip(60).Where(b => b.Original)).Select(b => new CfgBackupRow(b, CfgName(b.SteamId))).ToList();
            CfgBackupList.ItemsSource = backups;
            CfgBackupEmpty.Visibility = backups.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            CfgUndoBtn.IsEnabled = Cfg.CanUndoWith(allBackups);   // nothing to put back: greyed out like Sync now (the list above, not read twice)
            ShowCfgResult(CfgSyncLine(_s.ConfigMode, _s.ConfigCategories.Count > 0, CfgLastResult(Cfg.State)));
            var mainName = _accounts.FirstOrDefault(a => a.SteamId == _s.ConfigMainId)?.Name;
            CfgSummary.Text = CfgSummaryText(_cfgRows.Count, _s.ConfigMode, mainName);
            CfgSyncMode.Text = CfgSyncModeText(_s.ConfigMode, mainName);
            ShowCfgWait();
        }
        catch (Exception ex) { Log.Warn("Configs page: " + Cs2ConfigStore.Why(ex)); }
        // Compare is read again on every fill (after a copy or a sync too), not only the first: else it shows the configs from before
        finally { _cfgLoading = false; CfgBodyShown(); UpdateCompare(); }
    }

    /// <summary>The page was filled once: from then on a new fill keeps what it showed until the files are read.</summary>
    bool _cfgFilled;

    /// <summary>
    /// The page's first open: everything under the title waits for the files (read off the UI thread), so the list never shows
    /// empty for a frame or two before the accounts come in.
    /// </summary>
    void CfgBodyWaits()
    {
        if (_cfgFilled || CfgScroll.Content is not Panel body) return;
        foreach (UIElement el in CfgBody(body)) { el.BeginAnimation(OpacityProperty, null); el.Opacity = 0; }
        // A slow read (a slow disk, many accounts) says so under the title after 250 ms; a quick one never shows it
        if (_cfgSlow == null)
        {
            _cfgSlow = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(CfgSlowMs) };
            _cfgSlow.Tick += (_, _) =>
            {
                _cfgSlow.Stop();
                if (_cfgFilled) return;   // read in time: never shown
                CfgLoadingText.Visibility = Visibility.Visible;
                Motion.FadeIn(CfgLoadingText, Motion.Page);
            };
        }
        _cfgSlow.Stop();
        _cfgSlow.Start();
    }

    /// <summary>The files are read (or couldn't be): what is under the title fades in, the same 100 ms as a page.</summary>
    void CfgBodyShown()
    {
        if (_cfgFilled || CfgScroll.Content is not Panel body) return;
        _cfgFilled = true;
        _cfgSlow?.Stop();
        CfgLoadingText.BeginAnimation(OpacityProperty, null);
        CfgLoadingText.Visibility = Visibility.Collapsed;
        foreach (UIElement el in CfgBody(body)) Motion.FadeIn(el, Motion.Page, el.Opacity);
    }

    /// <summary>What is under the Configs title and waits for the first read (not the "Loading configs…" line).</summary>
    IEnumerable<UIElement> CfgBody(Panel body) => body.Children.Cast<UIElement>().Skip(1).Where(el => el != CfgLoadingText);

    /// <summary>How long the first read can take before "Loading configs…" shows under the title.</summary>
    public const int CfgSlowMs = 250;

    System.Windows.Threading.DispatcherTimer _cfgSlow;

    /// <summary>
    /// An account's two lines on the Configs page. A CS2 folder that is a link or junction is neither read nor written (the app runs as
    /// admin), so it isn't "no config yet" and the sync never reaches it.
    /// </summary>
    public static (string Crosshair, string Changed) CfgRowText(CfgSet set, bool linked, DateTime? changed) =>
        linked ? (Loc.T("CS2 folder is a link"), Loc.T("The app doesn't read or write it"))
        : set.Empty ? (Loc.T("No CS2 config yet"), Loc.T("Opens with CS2's defaults (or gets the sync)"))
        : (Cs2Config.CrosshairSummary(set) ?? Loc.T("Default crosshair"), changed != null ? Loc.F("Changed in game {0}", Fmt.Ago(changed)) : Loc.T("Not changed in game since the last copy"));

    /// <summary>The line under the page title: "8 accounts · sync from main account nightfall".</summary>
    public static string CfgSummaryText(int accounts, string mode, string mainName) => Fmt.Count(accounts, "account") + " · " + mode switch
    {
        CfgMode.Main => mainName != null ? Loc.F("sync from main account {0}", CfgAccountRow.ShownName(mainName)) : Loc.T("sync from a main account"),
        CfgMode.Previous => Loc.T("sync from the previous account"),
        CfgMode.Latest => Loc.T("sync from the account changed last"),
        _ => Loc.T("sync off"),
    };

    /// <summary>
    /// The line under the Sync line while the sync copies nothing by itself because a copy was cut short: with Latest change wins, an account that
    /// changed in game since; with a main account, that one having only part of a copy. Empty otherwise. No name with Hide usernames on.
    /// </summary>
    /// <param name="changed">Its settings were read and did change. Not so when a file of it couldn't be read, which makes the sync wait too.</param>
    public static string CfgWaitLineText(string mode, CfgWait wait, string name, bool hideNames, bool changed = true)
    {
        if (wait == null || (wait.Source && mode != CfgMode.Main)) return "";
        var who = CfgAccountRow.ShownName(name);
        if (wait.Source)
            return hideNames ? Loc.T("Sync is paused: a copy to your main account was cut short. Use Copy to pick the config to keep.")
                : Loc.F("Sync is paused: a copy to {0}, your main account, was cut short. Use Copy to pick the config to keep.", who);
        if (!changed)
            return hideNames ? Loc.T("Sync is paused: a copy to an account was cut short. Use Copy to pick the config to keep.")
                : Loc.F("Sync is paused: a copy to {0} was cut short. Use Copy to pick the config to keep.", who);
        return hideNames ? Loc.T("Sync is paused: a copy to an account was cut short, then its settings changed in CS2. Use Copy to pick the config to keep.")
            : Loc.F("Sync is paused: a copy to {0} was cut short, then {0}'s settings changed in CS2. Use Copy to pick the config to keep.", who);
    }

    void ShowCfgWait()
    {
        // Only the files of an account with a mark are looked at (almost always none), and the page has just read them
        var main = _s.ConfigMode == CfgMode.Main ? _s.ConfigMainId : null;
        // A main account hidden on Accounts still stops the sync: the line shows, without its name
        var noName = HideLogins || (main != null && _accounts.All(a => a.SteamId != main));
        var wait = _s.ConfigMode == CfgMode.Latest ? CfgLatestWait() : Cfg.CutOf(main, _s.ConfigCategories) != null ? new CfgWait(new[] { main }, true) : null;
        CfgWaitText.Text = CfgWaitLineText(_s.ConfigMode, wait, wait == null ? null : CfgName(wait.Ids[0]), noName,
            changed: wait != null && Cfg.ReadChangedAfterCut(wait.Ids[0], _s.ConfigCategories));
        CfgWaitText.Visibility = CfgWaitText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        // no login syncs an account while the line is there, so its row doesn't promise it
        foreach (var r in _cfgRows) r.SyncWaits = CfgWaitText.Text.Length > 0;
    }

    /// <summary>The line under Sync now: the last result, unless the sync is on with nothing ticked to copy.</summary>
    public static string CfgSyncLine(string mode, bool anyTicked, string last) =>
        mode != CfgMode.Off && !anyTicked ? Loc.T("Sync is on, but nothing is ticked in Copy > What to copy.")
        : last ?? (mode == CfgMode.Off ? Loc.T("Sync is off. To copy once, use Copy.") : Loc.T("No sync yet."));

    /// <summary>Undo last sync when some accounts stayed as they were.</summary>
    public static string UndoToast(int n, IReadOnlyList<string> names) => n == 0
        ? Loc.F("Nothing was undone: {0} stayed as they were. Restore them from Backups.", string.Join(", ", names))
        : Loc.F("Undone on {0}. {1} stayed as they were: restore them from Backups.", Fmt.Count(n, "account"), string.Join(", ", names));

    /// <summary>Accounts > Use as main config: what reaches the others, from the When boxes that are on.</summary>
    public static string MainConfigToast(string name, bool onNew, bool onLogin) => Loc.F("{0} is the main config now.", name) + " " + (onNew, onLogin) switch
    {
        (true, true) => Loc.T("New accounts and logins through the app get it (Configs page)."),
        (true, false) => Loc.T("New accounts get it (Configs page)."),
        (false, true) => Loc.T("Logins through the app get it (Configs page)."),
        _ => Loc.T("Turn on Configs > Sync > When so the sync uses it."),
    };

    static void Fill(ComboBox box, List<CfgSourceItem> items, string key)
    {
        var keep = (box.SelectedItem as CfgSourceItem)?.Key ?? key;
        box.ItemsSource = items;
        box.SelectedItem = items.FirstOrDefault(i => i.Key == keep) ?? items.FirstOrDefault(i => i.Key == key);
    }

    void CfgMode_Checked(object sender, RoutedEventArgs e)
    {
        if (_cfgLoading || sender is not RadioButton rb) return;
        _s.ConfigMode = (string)rb.Tag;
        if (_s.ConfigMode == CfgMode.Off) Cfg.DropSyncQueue();   // Sync off: the copies waiting for CS2 to close go too
        if (_s.ConfigMode == CfgMode.Main && _s.ConfigMainId == null) _s.ConfigMainId = (CfgMainBox.SelectedItem as CfgSourceItem)?.SteamId ?? _accounts.FirstOrDefault(a => a.Active)?.SteamId;
        SaveSettings();
        Log.Info("Config sync: " + _s.ConfigMode switch
        {
            CfgMode.Main => _s.ConfigMainId == null || _accounts.All(a => a.SteamId != _s.ConfigMainId) ? "from a main account (pick one below)." : $"from the main account ({CfgName(_s.ConfigMainId)}).",
            CfgMode.Previous => "from the previous account.",
            CfgMode.Latest => "from the account changed last.", _ => "off.",
        });
        ShowConfigs();
    }

    void CfgMain_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_cfgLoading || CfgMainBox.SelectedItem is not CfgSourceItem it || it.SteamId == _s.ConfigMainId) return;
        _s.ConfigMainId = it.SteamId;
        SaveSettings();
        Log.Info($"Config sync: the main account is now {it.Label}.");
        ShowConfigs();
    }

    void CfgCategory_Click(object sender, RoutedEventArgs e)
    {
        _s.ConfigCategories = CfgCats.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (string)c.Tag).ToList();
        SaveSettings();
        ShowCfgResult(CfgSyncLine(_s.ConfigMode, _s.ConfigCategories.Count > 0, CfgLastResult(Cfg.State)));
        ShowCfgWait();   // what is ticked decides whether the half copy counts
    }

    void CfgWhen_Click(object sender, RoutedEventArgs e)
    {
        _s.ConfigOnNewAccount = CfgOnNewBox.IsChecked == true;
        _s.ConfigOnLogin = CfgOnLoginBox.IsChecked == true;
        SaveSettings();
    }

    void CfgPro_Click(object sender, RoutedEventArgs e)
    {
        _s.ConfigProOnNew = CfgProBox.IsChecked == true;
        CfgProPickBox.IsEnabled = _s.ConfigProOnNew;
        SaveSettings();
        Log.Info(_s.ConfigProOnNew ? "Configs: new accounts get a random pro player's crosshair and viewmodel." : "Configs: new accounts no longer get a pro player's look.");
    }

    void CfgOptOut_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not CfgAccountRow r) return;
        _s.ConfigOptOut.Remove(r.SteamId);
        if (!r.Sync) _s.ConfigOptOut.Add(r.SteamId);
        SaveSettings();
        if (!r.Sync) Cfg.DropQueued(j => j.Target == r.SteamId);
        if (PageConfigs.IsVisible) ShowConfigs();   // the row's Sync status follows the switch
        Toast(r.Sync ? Loc.F("The sync copies to {0} again.", r.Name) : Loc.F("The sync won't touch {0}'s config.", r.Name), true);
    }

    /// <summary>
    /// The Sync status beside the Auto-sync switch is the switch's label: a click on it flips the switch, as a CheckBox's own text
    /// would (people clicked there and nothing happened). The main account has no switch, so its line does nothing.
    /// </summary>
    public static bool CfgStatusFlips(CfgAccountRow r) => r is { IsMain: false };

    void CfgStatus_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not CfgAccountRow r || !CfgStatusFlips(r)) return;
        r.Sync = !r.Sync;
        CfgOptOut_Click(sender, e);
    }

    void CfgSyncNow_Click(object sender, RoutedEventArgs e)
    {
        if (_s.ConfigMode == CfgMode.Off) { Toast(Loc.T("Pick a mode under Sync first, or use Copy."), false); return; }
        if (_s.ConfigMode == CfgMode.Main && _s.ConfigMainId == null) { Toast(Loc.T("Pick the main account first."), false); return; }
        if (_s.ConfigCategories.Count == 0) { Toast(Loc.T("Tick something in Copy > What to copy first: the sync copies what is ticked there."), false); return; }
        var jobs = CfgPlan(CfgTrigger.Manual, null, _accounts.FirstOrDefault(a => a.Active)?.SteamId ?? PreviousAccount(null), out var wait);
        if (jobs.Count == 0 && wait != null) { Log.Warn(CfgWaitLine(CfgTrigger.Manual, wait)); Toast(Loc.T("Some accounts weren't changed. Details are in the Log."), false); return; }
        if (jobs.Count == 0) { Toast(_s.ConfigMode == CfgMode.Latest ? Loc.T("No account has a config changed in game yet.") : Loc.T("No account to copy to: turn Sync on for some."), false); return; }
        RunCfgJobs(jobs, CfgTrigger.Manual, true);
    }

    void CfgUndo_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var failed = new List<string>();
            // a pro look the last sync put on: once it is undone, the account has the pro it had before, or none
            // every account the last sync touched that has had a pro (a mark, or a pro's backup): an Undo of a restore brings it back
            var all = Cfg.Backups();
            var hadPro = all.Where(b => b.Reason == CfgTrigger.Pro).Select(b => b.SteamId).ToHashSet();
            var pros = all.Where(b => b.SyncId == Cfg.State.LastSyncId && (hadPro.Contains(b.SteamId) || _s.ConfigOwnLook?.ContainsKey(b.SteamId) == true))
                .Select(b => b.SteamId).Distinct().ToList();
            var n = Cfg.UndoLast(NewSyncId(), failed);
            if (n < 0) { Toast(Loc.T("Close CS2 first: it would save over the undo."), false); return; }
            if (n > 0) RelabelProLooks(pros.Except(failed));
            if (n == 0 && failed.Count == 0) { Toast(Loc.T("Nothing to undo yet."), false); return; }
            if (n > 0) Log.Ok($"Config: undid the last sync ({Fmt.CountEn(n, "account")} back as {(n == 1 ? "it was" : "they were")}).");
            if (failed.Count > 0)
            {
                var names = string.Join(", ", failed.Select(CfgName));
                Log.Warn($"Config undo: {names} stayed as they were. Restore them from Backups.");
                Toast(UndoToast(n, failed.Select(CfgName).ToList()), n == 0 ? Tone.Error : Tone.Warn);
            }
            else Toast(n == 1 ? Loc.F("Undone: {0} back as it was before the last sync.", Fmt.Count(n, "account")) : Loc.F("Undone: {0} back as they were before the last sync.", Fmt.Count(n, "account")), true);
            ShowConfigs();
        }
        catch (Exception ex) { Log.Error("Config undo: " + Cs2ConfigStore.Why(ex)); Toast(Loc.T("Couldn't undo: ") + Cs2ConfigStore.WhyText(ex), Tone.Error); }
    }

    void CfgRestore_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not CfgBackupRow row) return;
        try
        {
            if (!Cfg.Restore(row.Backup, NewSyncId())) { Toast(Loc.T("Close CS2 first: it would save over the restored files."), false); return; }
            // the files from before a pro look went on: the pro the account had then, or none
            if (_s.ConfigOwnLook?.ContainsKey(row.Backup.SteamId) == true || Cfg.Backups().Any(b => b.SteamId == row.Backup.SteamId && b.Reason == CfgTrigger.Pro))
                RelabelProLooks(new[] { row.Backup.SteamId });
            Log.Ok($"Config: restored the backup of {row.Account} from {row.When}.");
            Toast(Loc.F("{0}: config back as it was on {1}. Undo last sync reverts it.", row.Account, row.When), true);
            ShowConfigs();
        }
        catch (Exception ex) { Log.Error("Config restore: " + Cs2ConfigStore.Why(ex)); Toast(Loc.T("Couldn't restore: ") + Cs2ConfigStore.WhyText(ex), Tone.Error); }
    }

    // ------------------------------------------------------------ The Accounts list with many accounts (beta.10)

    /// <summary>Groups opened with Show (by crosshair), kept while the page is rebuilt.</summary>
    readonly HashSet<string> _cfgOpen = new();

    void ShowCfgAccounts()
    {
        var mainName = _cfgRows.FirstOrDefault(r => r.IsMain)?.Name;
        var list = CfgDisplay(_cfgRows, CfgAccSearch.Text, _cfgOpen, mainName);
        foreach (var g in list.OfType<CfgGroupRow>()) g.Toggle = () => { if (!_cfgOpen.Remove(g.Key)) _cfgOpen.Add(g.Key); ShowCfgAccounts(); };
        CfgAccountsList.ItemsSource = list;
        CfgAccCount.Text = _cfgRows.Count < 2 ? "" : string.IsNullOrWhiteSpace(CfgAccSearch.Text) ? Fmt.Count(_cfgRows.Count, "account")
            : Loc.F("{0} of {1}", list.OfType<CfgAccountRow>().Count(), _cfgRows.Count);
        CfgAccSearchHost.Visibility = _cfgRows.Count >= 8 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// What the Accounts list shows: the main account and the one in use on their own at the top; then accounts that share a crosshair
    /// (3 or more) as one line each, "23 accounts with the same crosshair as nightfall", opened with Show; then the rest by name. An
    /// account waiting for CS2 to close or with Sync off is never folded into a group (it is the one that differs). A search shows the
    /// matching accounts, no groups.
    /// </summary>
    public static List<object> CfgDisplay(IReadOnlyList<CfgAccountRow> rows, string query, ISet<string> open, string mainName, int minGroup = 3)
    {
        var res = new List<object>();
        if (!string.IsNullOrWhiteSpace(query))
        {
            res.AddRange(rows.Where(r => CfgAccountRow.Matches(r, query)));
            return res;
        }
        bool Alone(CfgAccountRow r) => r.IsMain || r.Active || r.Pending || !r.Sync || r.Linked;
        res.AddRange(rows.Where(r => r.IsMain).Concat(rows.Where(r => r.Active && !r.IsMain)));
        var mainKey = rows.FirstOrDefault(r => r.IsMain)?.GroupKey;
        var rest = rows.Where(r => !r.IsMain && !r.Active).ToList();
        var groups = rest.Where(r => !Alone(r)).GroupBy(r => r.GroupKey).Where(g => g.Count() >= minGroup)
            .OrderBy(g => g.Key == CfgAccountRow.NoConfig).ThenByDescending(g => g.Key == mainKey).ThenByDescending(g => g.Count()).ToList();
        var folded = groups.SelectMany(g => g).ToHashSet();
        foreach (var g in groups)
        {
            var members = g.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            var first = members[0];
            var group = new CfgGroupRow
            {
                Key = g.Key, Rows = members, Open = open.Contains(g.Key), CrosshairImage = first.CrosshairImage,
                Title = g.Key == CfgAccountRow.NoConfig ? Loc.F("{0} accounts with no CS2 config yet", members.Count)
                    : g.Key == mainKey && mainName != null ? Loc.F("{0} accounts with the same crosshair as {1}", members.Count, mainName)
                    : Loc.F("{0} accounts with the same crosshair", members.Count),
                Detail = g.Key == CfgAccountRow.NoConfig ? Loc.T("They open with CS2's defaults, or get the sync.") : first.CrosshairText,
                Names = string.Join(", ", members.Take(6).Select(r => r.Name)) + (members.Count > 6 ? " " + Loc.F("and {0} more", members.Count - 6) : ""),
            };
            res.Add(group);
            if (group.Open) res.AddRange(members);
        }
        res.AddRange(rest.Where(r => !folded.Contains(r)).OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase));
        return res;
    }

    void CfgGroupToggle_Click(object sender, RoutedEventArgs e) => ((sender as FrameworkElement)?.DataContext as CfgGroupRow)?.Toggle?.Invoke();

    void CfgAccSearch_Changed(object sender, TextChangedEventArgs e) { if (!_cfgLoading) ShowCfgAccounts(); }

    void CfgToSearch_Changed(object sender, TextChangedEventArgs e) => ShowCfgTo();

    /// <summary>A row of Copy config… > To (its template's Height).</summary>
    public const double CfgToRowHeight = 32;
    RowWindow<CfgAccountRow> _cfgToRows;

    /// <summary>
    /// To: the accounts the filter and From leave (_cfgToView), with only the rows in sight made. With 1,000 accounts the panel took
    /// over 5 s to open and clearing the filter 2 s, every row made each time.
    /// </summary>
    void ShowCfgTo(bool refresh = true)
    {
        if (_cfgToView == null) return;
        if (refresh) _cfgToView.Refresh();
        _cfgToRows ??= new RowWindow<CfgAccountRow>(CfgCopyScroll, CfgToList, CfgToRowHeight);
        _cfgToRows.Show(_cfgToView.OfType<CfgAccountRow>());
    }

    void ShowCfgToCount()
    {
        var from = (CfgFromBox.SelectedItem as CfgSourceItem)?.SteamId;
        var n = _cfgRows.Count(r => r.Selected && r.SteamId != from);
        CfgToCount.Text = n == 0 ? Loc.T("None ticked") : Loc.F("{0} of {1} ticked", n, Fmt.Count(_cfgRows.Count(r => r.SteamId != from), "account"));
        CfgCopyBtn.Content = n == 0 ? Loc.T("Copy") : Loc.F("Copy to {0}", Fmt.Count(n, "account"));   // "Copy to 2 accounts"
    }

    // ------------------------------------------------------------ Copy

    /// <summary>All ticks the accounts shown under To (with a filter typed, only those).</summary>
    void CfgToAll_Click(object sender, RoutedEventArgs e)
    {
        if (_cfgToView == null) return;
        TickAll(_cfgToView.OfType<CfgAccountRow>(), true);
    }

    void CfgToNone_Click(object sender, RoutedEventArgs e) => TickAll(_cfgRows, false);

    void TickAll(IEnumerable<CfgAccountRow> rows, bool on)
    {
        _cfgBulk = true;
        try { foreach (var r in rows.ToList()) r.Selected = on; }
        finally { _cfgBulk = false; }
        ShowCfgToCount();
    }

    void CfgFrom_Changed(object sender, SelectionChangedEventArgs e)
    {
        var from = (CfgFromBox.SelectedItem as CfgSourceItem)?.SteamId;
        if (from != null) foreach (var r in _cfgRows) if (r.SteamId == from) r.Selected = false;   // a hidden tick must not stay on
        ShowCfgTo();
        if (CfgToCount != null) ShowCfgToCount();
        ShowCfgFrom();
    }

    /// <summary>The crosshair of the account under From, beside it and in mono under it (none for a snapshot).</summary>
    void ShowCfgFrom()
    {
        if (CfgFromXh == null) return;
        var row = _cfgRows.FirstOrDefault(r => r.SteamId != null && r.SteamId == (CfgFromBox.SelectedItem as CfgSourceItem)?.SteamId);
        CfgFromXh.Source = row?.CrosshairImage;
        CfgFromXhText.Text = row?.CrosshairText ?? "";
    }

    void CfgCopy_Click(object sender, RoutedEventArgs e)
    {
        if (CfgFromBox.SelectedItem is not CfgSourceItem from) { Toast(Loc.T("Pick where to copy from."), false); return; }
        var targets = _cfgRows.Where(r => r.Selected && r.SteamId != from.SteamId).ToList();
        if (targets.Count == 0)
        {
            Toast(_cfgRows.Any(r => r.Selected) ? Loc.T("That is the account you copy from. Tick a different one under To.") : Loc.T("Tick at least one account under To."), false);
            return;
        }
        if (_s.ConfigCategories.Count == 0) { Toast(Loc.T("Tick something in Copy > What to copy."), false); return; }
        var jobs = targets.Select(t => new CfgJob { SourceId = from.SteamId, Snapshot = from.Snapshot, Target = t.SteamId, Categories = _s.ConfigCategories.ToList(), At = AppClock.Now }).ToList();
        RunCfgJobs(jobs, CfgTrigger.Copy, true);
    }

    /// <summary>Account menu > Copy config to: opens Copy with this account as the source.</summary>
    void AccCfgCopy_Click(object sender, RoutedEventArgs e)
    {
        if (Acc(sender) is not AccountItem a) return;
        foreach (var r in _cfgRows) r.Selected = false;
        _cfgFromWanted = a.SteamId;   // the page fills once its files are read: From gets this account then too
        // Opening the page already fills it (Nav_Checked): only when Configs is on screen already is it filled here (it was filled twice per click)
        if (NavConfigs.IsChecked == true) ShowConfigs();
        else NavConfigs.IsChecked = true;
        CfgFromBox.SelectedItem = (CfgFromBox.ItemsSource as List<CfgSourceItem>)?.FirstOrDefault(i => i.SteamId == a.SteamId);
        ShowCfgPanel(CfgCopyPanel);   // Copy is a side panel (CfgCopyGroup is inside it)
        Toast(Loc.F("Copying from {0}: tick the accounts under To, then Copy.", a.Name), true);
    }

    /// <summary>Account menu > Use as main config: the sync copies from this account from now on.</summary>
    void AccCfgMain_Click(object sender, RoutedEventArgs e)
    {
        if (Acc(sender) is not AccountItem a) return;
        _s.ConfigMainId = a.SteamId;
        _s.ConfigMode = CfgMode.Main;
        _s.ConfigOptOut.Remove(a.SteamId);
        SaveSettings();
        Log.Info($"Config sync: from the main account ({a.Name}).");
        Toast(MainConfigToast(a.Name, _s.ConfigOnNewAccount, _s.ConfigOnLogin), _s.ConfigOnNewAccount || _s.ConfigOnLogin);
        if (PageConfigs.IsVisible) ShowConfigs();
    }

    // ------------------------------------------------------------ Snapshots

    async void CfgSnapSave_Click(object sender, RoutedEventArgs e)
    {
        if (CfgSnapFrom.SelectedItem is not CfgSourceItem from || from.SteamId == null) { Toast(Loc.T("Pick the account to save."), false); return; }
        if (Cfg.IsLinked(from.SteamId)) { Toast(Loc.T("That account's CS2 folder is a link or junction, so the app doesn't read it."), false); return; }
        DialogInput.Text = "";
        DialogInput.Tag = Loc.T("E.g. Main, Practice, Retakes");
        if (!await Ask(Loc.F("Snapshot of {0}", from.Label), Loc.T("Saves this account's CS2 config under a name. You can copy it to other accounts later, or export it to another PC."), Loc.T("Save"), Loc.T("Cancel"), inputs: 1, label1: Loc.T("Name"))) return;
        var name = DialogInput.Text;   // the next dialog uses the same box
        if (Cfg.FindSnapshot(name) is CfgSnapshot old
            && !await Ask(Loc.F("Replace snapshot \"{0}\"?", old.Name), Loc.F("It was saved on {0}. Saving replaces it.", Fmt.When(old.Created)), Loc.T("Replace"), Loc.T("Cancel"), danger: true)) return;
        try
        {
            var s = Cfg.SaveSnapshot(name, Cfg.Read(from.SteamId), from.Label);
            Log.Ok($"Config: saved snapshot \"{s.Name}\" from {from.Label}.");
            Toast(Loc.F("Snapshot \"{0}\" saved.", s.Name), true);
            ShowConfigs();
        }
        catch (Exception ex) { Toast(Cs2ConfigStore.WhyText(ex), false); }
    }

    void CfgSnapUse_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not CfgSnapshotRow s) return;
        CfgFromBox.SelectedItem = (CfgFromBox.ItemsSource as List<CfgSourceItem>)?.FirstOrDefault(i => i.Snapshot == s.Name);
        ShowCfgPanel(CfgCopyPanel);
        Toast(Loc.F("Copying snapshot \"{0}\": tick the accounts under To, then Copy.", s.Name), true);
    }

    void CfgSnapExport_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not CfgSnapshotRow s) return;
        if (Rec.On) { Toast(Loc.T("Off in the recording build: Windows' file window isn't filtered. Use the normal app to export."), false); return; }
        var dlg = new Microsoft.Win32.SaveFileDialog { Filter = Loc.T("Snapshot") + " (*.zip)|*.zip", FileName = $"CS2 config - {s.Name}.zip", Title = Loc.T("Export snapshot") };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            Cfg.ExportSnapshot(s.Name, dlg.FileName);
            Log.Ok($"Config: exported snapshot \"{s.Name}\".");
            Toast(Loc.F("Exported to {0}. It has the config files only, no account names.", dlg.FileName), true);
        }
        catch (Exception ex) { Log.Error("Config export: " + Cs2ConfigStore.Why(ex)); Toast(Loc.T("Couldn't export: ") + Cs2ConfigStore.WhyText(ex), Tone.Error); }
    }

    void CfgSnapImport_Click(object sender, RoutedEventArgs e)
    {
        if (Rec.On) { Toast(Loc.T("Off in the recording build: Windows' file window isn't filtered. Use the normal app to import."), false); return; }
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = Loc.T("Snapshot") + " (*.zip)|*.zip", Title = Loc.T("Import snapshot") };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            var name = Cfg.ImportSnapshot(dlg.FileName);
            Log.Ok($"Config: imported snapshot \"{name}\".");
            Toast(Loc.F("Snapshot \"{0}\" imported. Copy it to accounts from Copy.", name), true);
            ShowConfigs();
        }
        catch (Exception ex) { Log.Warn("Config import: " + Cs2ConfigStore.Why(ex)); Toast(Loc.T("Couldn't import: ") + Cs2ConfigStore.WhyText(ex), false); }
    }

    async void CfgSnapDelete_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not CfgSnapshotRow s) return;
        if (!await Ask(Loc.T("Delete snapshot"), Loc.F("Delete \"{0}\"? Your accounts keep their config; only the saved copy goes.", s.Name), Loc.T("Delete"), danger: true)) return;
        try { Cfg.DeleteSnapshot(s.Name); Log.Info($"Config: deleted snapshot \"{s.Name}\"."); ShowConfigs(); }
        catch (Exception ex) { Toast(Loc.T("Couldn't delete: ") + Cs2ConfigStore.WhyText(ex), false); }
    }

    // ------------------------------------------------------------ Compare

    void CfgCompare_Changed(object sender, SelectionChangedEventArgs e) { if (!_cfgLoading) UpdateCompare(); }

    CfgSet CfgRead(CfgSourceItem it) => it == null ? null : it.Snapshot != null ? Cfg.ReadSnapshot(it.Snapshot) : Cfg.Read(it.SteamId);

    void UpdateCompare()
    {
        var a = CfgCmpA.SelectedItem as CfgSourceItem;
        var b = CfgCmpB.SelectedItem as CfgSourceItem;
        var sa = CfgRead(a);
        var sb = CfgRead(b);
        CfgCmpImgA.Source = CrosshairImage(Cs2Config.ReadCrosshair(sa), 36);   // 36 px boxes, as in the list
        CfgCmpImgB.Source = CrosshairImage(Cs2Config.ReadCrosshair(sb), 36);
        string None(CfgSourceItem it) => it?.SteamId is string id && Cfg.IsLinked(id) ? Loc.T("CS2 folder is a link") : Loc.T("No CS2 config");
        CfgCmpXhA.Text = sa == null ? "" : sa.Empty ? None(a) : Cs2Config.CrosshairSummary(sa) ?? Loc.T("Default crosshair");
        CfgCmpXhB.Text = sb == null ? "" : sb.Empty ? None(b) : Cs2Config.CrosshairSummary(sb) ?? Loc.T("Default crosshair");
        // No empty preview boxes: a side without a crosshair shows only its text, and the row goes when nothing is picked.
        if (CfgCmpImgA.Parent is FrameworkElement boxA) boxA.Visibility = CfgCmpImgA.Source != null ? Visibility.Visible : Visibility.Collapsed;
        if (CfgCmpImgB.Parent is FrameworkElement boxB) boxB.Visibility = CfgCmpImgB.Source != null ? Visibility.Visible : Visibility.Collapsed;
        if ((CfgCmpImgA.Parent as FrameworkElement)?.Parent is FrameworkElement side && side.Parent is FrameworkElement row)
            row.Visibility = sa == null && sb == null ? Visibility.Collapsed : Visibility.Visible;
        if (a == null || b == null || a.Key == b.Key)
        {
            var count = (CfgCmpA.ItemsSource as List<CfgSourceItem>)?.Count ?? 0;
            CfgDiffCount.Text = count == 0 ? Loc.T("No accounts or snapshots to compare yet.")
                : count == 1 ? Loc.T("Only one account or snapshot so far: nothing to compare it with.")
                : Loc.T("Pick two different accounts or snapshots.");
            CfgDiffList.ItemsSource = null;
            return;
        }
        try
        {
            var diffs = Cs2Config.Diff(sa, sb);
            CfgDiffCount.Text = diffs.Count == 0 ? Loc.T("Same settings.") : diffs.Count == 1 ? Loc.T("1 setting differs.") : Loc.F("{0} settings differ.", diffs.Count);
            CfgDiffList.ItemsSource = diffs.Select(d => new CfgDiffRow(d)).ToList();
        }
        catch (Exception ex) { CfgDiffCount.Text = Loc.T("Couldn't compare: ") + Cs2ConfigStore.WhyText(ex); CfgDiffList.ItemsSource = null; }
    }

    /// <summary>The crosshair as CS2 draws it at 1080p, on a <paramref name="box"/> px square (26, in the lists and in Compare).</summary>
    static ImageSource CrosshairImage(Crosshair c, double box)
    {
        if (c == null) return null;
        var g = new DrawingGroup { ClipGeometry = new RectangleGeometry(new Rect(0, 0, box, box)) };
        using (var dc = g.Open())
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, box, box));
            var fill = new SolidColorBrush(Color.FromArgb(Math.Max(c.Alpha, (byte)70), c.R, c.G, c.B));
            var edge = new SolidColorBrush(Color.FromArgb(c.OutlineA, c.OutlineR, c.OutlineG, c.OutlineB));
            foreach (var s in CrosshairShapes(c, box)) dc.DrawRectangle(s.Outline ? edge : fill, null, s.R);
        }
        g.Freeze();
        var img = new DrawingImage(g);
        img.Freeze();
        return img;
    }

    /// <summary>
    /// The rectangles of the preview on a <paramref name="box"/> px square, outlines first: CS2's pixels at 1080p
    /// (<see cref="Cs2Config.CrosshairPixels"/>) at twice the size, or smaller when that doesn't fit, everything by the same amount so
    /// the bars keep their length against the gap (beta.12 cut big bars at the edge and kept the gap).
    /// </summary>
    public static List<CrosshairShape> CrosshairShapes(Crosshair c, double box)
    {
        var shapes = new List<CrosshairShape>();
        if (c == null) return shapes;
        var p = Cs2Config.CrosshairPixels(c, 1080);
        var lines = p.Lines && p.Length > 0;
        var o = p.Outline > 0 ? p.OutlineWidth : 0;
        var t = Math.Max(p.Thickness, 1);
        // How far from the center it reaches, outline included (a negative gap puts the bars across the center)
        var reach = Math.Max(lines ? Math.Max(p.Gap + p.Length, -p.Gap) : 0, t / 2.0) + o;
        double len, gap, th, ow, a, right, left;
        // Whole pixels, so the lines stay sharp; rounding up can leave a bar past the edge, so a little smaller until it fits
        for (var s = Math.Min(2, (box / 2 - 1) / Math.Max(reach, 0.5)); ; s *= 0.95)
        {
            len = Math.Max(1, Math.Round(p.Length * s)); gap = Math.Round(p.Gap * s); th = Math.Max(1, Math.Round(t * s)); ow = o > 0 ? Math.Max(1, Math.Round(o * s)) : 0;
            a = Math.Floor(box / 2 - th / 2);      // top and left of the bars across the center
            var cx = a + th / 2;                   // the center line
            right = Math.Round(cx + gap, MidpointRounding.AwayFromZero);
            left = 2 * cx - right;                 // the mirror of the right bar's start
            var far = Math.Max(a + th, lines ? Math.Max(right + len, left) : 0);   // the right edge (the left one is its mirror)
            if (far + ow <= Math.Min(box, 2 * cx) || s < 0.05) break;
        }
        var rects = new List<Rect>();
        if (lines)
        {
            rects.Add(new Rect(right, a, len, th));
            rects.Add(new Rect(left - len, a, len, th));
            rects.Add(new Rect(a, right, th, len));
            if (!p.T) rects.Add(new Rect(a, left - len, th, len));
        }
        if (p.Dot) rects.Add(new Rect(a, a, th, th));
        foreach (var r in rects)
            shapes.Add(new CrosshairShape(p.Outline == 2 ? new Rect(r.X - ow, r.Y - ow, r.Width + ow, r.Height + ow) : new Rect(r.X - ow, r.Y - ow, r.Width + 2 * ow, r.Height + 2 * ow), true));
        if (ow == 0) shapes.Clear();
        foreach (var r in rects) shapes.Add(new CrosshairShape(r, false));
        return shapes;
    }
}

/// <summary>One rectangle of the crosshair preview: the outline (drawn first) or the crosshair itself.</summary>
public sealed record CrosshairShape(Rect R, bool Outline);

/// <summary>An account on the Configs page (Accounts list and the To ticks in Copy).</summary>
public sealed class CfgAccountRow : Observable
{
    bool _sync = true, _selected;
    public AccountItem Acc { get; init; }
    public string SteamId => Acc.SteamId;
    /// <summary>The name in sentences: spaces and the blank characters Steam names use as padding (Hangul filler, braille blank) trimmed, so a toast never reads "copies to  atlas".</summary>
    public string Name => ShownName(Acc.Name);
    public static string ShownName(string n)
    {
        var t = (n ?? "").Trim().Trim('\u3164', '\u115F', '\u1160', '\uFFA0', '\u2800', '\u200B', '\u200C', '\u200D', '\u2060', '\uFEFF').Trim();
        return t.Length == 0 ? Loc.T("this account") : t;
    }
    public string Initial => Acc.Initial;
    public ImageSource Avatar => Acc.Avatar;
    public bool HasAvatar => Acc.HasAvatar;
    public bool Active => Acc.Active;
    public bool Sync { get => _sync; set => Set(ref _sync, value); }
    public bool Selected { get => _selected; set => Set(ref _selected, value); }
    public bool IsMain { get; init; }
    /// <summary>The page's Sync is off: the Auto-sync switch draws off (dimmed, RouteOff ring) whatever it holds, and keeps its value
    /// for when Sync is back (four switches lit in the accent next to "Sync is off").</summary>
    public bool SyncPaused { get; init; }
    /// <summary>Auto-sync's tip: what the switch does, or, with Sync off for the page, that it keeps the choice.</summary>
    public string SyncTip => SyncPaused ? Loc.T("Sync is off, so no account gets it now. This keeps your choice for when Sync is on again.")
        : Loc.T("Off: the sync never touches this account's config (Copy config… still can)");
    public bool Pending { get; init; }
    /// <summary>Its CS2 folder is a link or junction: never read or written, so never folded in with the accounts that have no config.</summary>
    public bool Linked { get; init; }
    public string CrosshairText { get; init; }
    public string ChangedText { get; init; }
    ImageSource _xhImage, _xhSmall;
    public ImageSource CrosshairImage { get => _xhImage ??= MakeCrosshair?.Invoke(36); init => _xhImage = value; }
    /// <summary>The same crosshair drawn for the 20 px boxes of Copy config… > To.</summary>
    public ImageSource CrosshairSmall { get => _xhSmall ??= MakeCrosshair?.Invoke(20); init => _xhSmall = value; }
    /// <summary>Draws the crosshair at a size when it is first shown (hundreds of accounts: 2 pictures each were made on opening the page).</summary>
    public Func<int, ImageSource> MakeCrosshair { get; init; }
    public bool HasCrosshair => CrosshairImage != null;
    /// <summary>The pro player whose crosshair and viewmodel the account has (null: none), and "Pro: ZywOo" after its name.</summary>
    public string Pro { get; init; }
    public bool HasPro => Pro != null;
    public string ProText => Pro == null ? null : MainWindow.ProTag(Pro);
    /// <summary>The Sync status column (<see cref="MainWindow.CfgStatus"/>): the line and its mark's colour (null: no mark).</summary>
    public string StatusText
    {
        get => _syncWaits && _status == Loc.T("Differs · syncs at next login") ? Loc.T("Differs · sync paused") : _status;
        init => _status = value;
    }
    readonly string _status;
    /// <summary>The sync waits because of a copy cut short (the page's yellow line): no login syncs this account until it is settled.</summary>
    public bool SyncWaits { get => _syncWaits; set { if (Set(ref _syncWaits, value)) Raise(nameof(StatusText)); } }
    bool _syncWaits;
    public Brush StatusBrush { get; init; }
    public bool HasStatusMark => StatusBrush != null;
    /// <summary>Accounts with the same key share a crosshair (or have no config): the list folds them into one line.</summary>
    public string GroupKey { get; init; }
    public const string NoConfig = "\u0000none";
    /// <summary>The search under Accounts and the filter under To: name or login.</summary>
    public static bool Matches(CfgAccountRow r, string q) => string.IsNullOrWhiteSpace(q)
        || (r.Name ?? "").Contains(q.Trim(), StringComparison.CurrentCultureIgnoreCase) || (r.Acc?.Login ?? "").Contains(q.Trim(), StringComparison.CurrentCultureIgnoreCase);
}

/// <summary>One line for several accounts with the same crosshair (Configs > Accounts with many accounts).</summary>
public sealed class CfgGroupRow
{
    public string Key { get; init; }
    public string Title { get; init; }
    public string Detail { get; init; }
    public string Names { get; init; }
    public List<CfgAccountRow> Rows { get; init; }
    public ImageSource CrosshairImage { get; init; }
    public bool HasCrosshair => CrosshairImage != null;
    public bool IsEmptyGroup => Key == CfgAccountRow.NoConfig;
    public bool IsCrosshairGroup => !IsEmptyGroup;
    public bool Open { get; init; }
    public string ToggleText => Open ? Loc.T("Hide") : Loc.T("Show");
    public string ToggleTip => Open ? Loc.T("Back to one line for this group") : Loc.T("Show each account of this group (Sync on or off one by one)");
    public Action Toggle { get; set; }
}

/// <summary>An account or a snapshot in the pickers.</summary>
public sealed class CfgSourceItem
{
    public CfgSourceItem(AccountItem account, string snapshot) { Account = account; Snapshot = snapshot; }
    public AccountItem Account { get; }
    public string Snapshot { get; }
    public string SteamId => Account?.SteamId;
    public string Key => Account != null ? "a:" + Account.SteamId : "s:" + Snapshot;
    public string Label => Account?.Name ?? Snapshot;
    public bool IsAccount => Account != null;
    public bool IsSnapshot => Account == null;
    public string Initial => Account?.Initial;
    public ImageSource Avatar => Account?.Avatar;
    public bool HasAvatar => Account?.HasAvatar == true;
    public override string ToString() => Label;
}

public sealed class CfgSnapshotRow
{
    public CfgSnapshotRow(CfgSnapshot s)
    {
        Name = s.Name;
        var parts = s.Parts.Select(p => p switch { "Keys" => Loc.T("binds"), "Convars" => Loc.T("game and crosshair"), "Video" => Loc.T("video"),
            "Machine" => s.Parts.Count > 1 ? Loc.T("HUD/radar/audio") : Cs2Config.CategoryName("hud"), _ => p });   // in a list, as Cs2Config.CategoryList says it
        When = Fmt.When(s.Created);
        What = string.Join(", ", parts) + (s.From == "imported" ? " · " + Loc.T("imported") : "");
        Detail = $"{When} · {What}";
    }
    public string Name { get; }
    public string Detail { get; }
    /// <summary>The time on its own, so the row shows it in mono like Backups and Previous IPs.</summary>
    public string When { get; }
    public string What { get; }
}

public sealed class CfgBackupRow
{
    public CfgBackupRow(CfgBackup b, string account)
    {
        Backup = b;
        Account = account;
        When = Fmt.When(b.At);
        Detail = (b.Original ? Loc.T("Original") + " · " : "") + MainWindow.CfgReasonText(b.Reason) + (b.From != null ? " · " + Loc.F("from {0}", b.From) : "") + (b.Files.Count > 0 ? " · " + N(b.Files.Count, "file") : " · " + N(b.Created.Count, "new file"));
    }
    static string N(int n, string what) => Fmt.Count(n, what);
    public CfgBackup Backup { get; }
    public string Account { get; }
    public string When { get; }
    public string Detail { get; }
}

public sealed class CfgDiffRow
{
    public CfgDiffRow(CfgDiff d)
    {
        Key = d.Key; A = Loc.T(d.A); B = Loc.T(d.B);   // on, off, unbound, the colors: words, translated like the labels
        Label = d.Label.StartsWith("Key ", StringComparison.Ordinal) && d.Category == "binds" ? Loc.F("Key {0}", d.Label[4..])
            : Loc.T(d.Label.StartsWith("Crosshair: ", StringComparison.Ordinal) ? char.ToUpperInvariant(d.Label[11]) + d.Label[12..] : d.Label);   // the category column already says crosshair
        CategoryText = d.Category switch { "game" => Loc.T("game"), "hud" => Loc.T("HUD, audio"), _ => Loc.T(d.Category) };
    }
    public string Key { get; }
    public string Label { get; }
    public string A { get; }
    public string B { get; }
    public string CategoryText { get; }
}
