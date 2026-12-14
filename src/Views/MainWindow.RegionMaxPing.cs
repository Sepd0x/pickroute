using System.Windows;
using SRT.Core;

namespace SRT;

// Regions: the brake that really keeps CS2 out of a blocked region. The Firewall rule blocks a region's relays, but CS2 still rates a
// nearby region through a relay left on and can put the match there (Stockholm through Frankfurt). Only CS2's own max ping stops that,
// so the tip's button writes it: the range's safe pick (MaxPing.FixValue), into every account's machine settings, the way Configs
// writes (Cs2ConfigStore.ApplyMaxPing: a backup first, only that line, queued while CS2 is open, Undo).
public partial class MainWindow
{
    /// <summary>The range and CS2's max ping the tip was last worked out from (MaxPingAdviceNow).</summary>
    (MaxPingRange Range, int? Current) _maxPingNow;
    /// <summary>The value the button sets now (null: no button).</summary>
    int? _maxPingFix;
    /// <summary>The sync id of the last max ping this run set, and what it set it to on how many accounts: the note and its Undo.</summary>
    string _maxPingSync;
    (int Ms, int Accounts)? _maxPingDone;
    bool _maxPingFlushQueued;

    /// <summary>The note under the button: the max ping waiting for CS2 to close, else the one just set. Null: none.</summary>
    public static string MaxPingFixNote(int? queued, (int Ms, int Accounts)? done) =>
        queued is int q ? Loc.F("CS2 is open: {0} goes in when it closes.", q)
        : done is var (ms, n) ? Loc.F("Set to {0} in CS2 for {1}. A backup was saved.", ms, Fmt.Count(n, "account"))
        : null;

    /// <summary>The tip's button, its note and Undo, for the range the tip shows (<paramref name="tip"/>: the tip is on screen).</summary>
    void ShowMaxPingFix(bool tip)
    {
        // A max ping waiting for CS2 to close leaves the queue once the regions blocked (or, on CS2's tab, their pings) no longer give it
        if (!_demo) DropStaleMaxPing(tip ? _maxPingNow.Range : null);
        var queued = _demo ? null : QueuedMaxPing();
        // Left in the queue when the app closed before CS2 did: it goes in now, once, outside this drawing
        if (queued != null && !_maxPingFlushQueued && !Steam.Cs2Running)
        {
            _maxPingFlushQueued = true;
            Dispatcher.BeginInvoke(() => { _maxPingFlushQueued = false; FlushMaxPingQueue(); }, System.Windows.Threading.DispatcherPriority.Background);
        }
        _maxPingFix = tip ? MaxPing.FixValue(_maxPingNow.Range, _maxPingNow.Current) : null;
        var showFix = _maxPingFix != null && _maxPingFix != queued;
        var undo = queued != null || _maxPingSync != null && !_demo && Cfg.State.LastSyncId == _maxPingSync;
        // Too narrow to set safely: no button, and the page says which region to turn off instead
        // The queue's note and Undo show whenever there is one; the note of a max ping set, and the narrow range's, with the tip
        var note = queued != null ? MaxPingFixNote(queued, null)
            : tip ? MaxPingFixNote(null, undo ? _maxPingDone : null) ?? MaxPing.TightText(_maxPingNow.Range) ?? MaxPing.LowText(_maxPingNow.Range) : null;
        RegionsMaxPingFix.Visibility = showFix ? Visibility.Visible : Visibility.Collapsed;
        if (showFix) RegionsMaxPingFix.Content = Loc.F("Set it to {0} in CS2", _maxPingFix);
        RegionsMaxPingFixNote.Text = note ?? "";
        RegionsMaxPingFixNote.Visibility = note != null ? Visibility.Visible : Visibility.Collapsed;
        RegionsMaxPingUndo.Visibility = queued != null || tip && undo ? Visibility.Visible : Visibility.Collapsed;
        RegionsMaxPingFixRow.Visibility = showFix || note != null ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The key of a set of blocked CS2 regions, as a queued max ping keeps it (<see cref="CfgJob.MaxPingFor"/>).</summary>
    public static string MaxPingFor(IEnumerable<string> blocked) =>
        string.Join(",", (blocked ?? Enumerable.Empty<string>()).Where(x => x != null).Distinct().OrderBy(x => x, StringComparer.Ordinal));

    /// <summary>
    /// A queued max ping still holds: it was worked out for the regions blocked now, and (when CS2's range is known) it is still in
    /// that range's safe part. One from another set of regions, a range that moved, or none recorded, is stale.
    /// </summary>
    public static bool QueuedStillHolds(CfgJob j, string blockedNow, MaxPingRange range) =>
        j?.MaxPing is int ms && j.MaxPingFor != null && j.MaxPingFor == blockedNow && (range == null || MaxPing.StillSafe(range, ms));

    /// <summary>Takes a stale max ping out of the queue (<see cref="QueuedStillHolds"/>), with a Log line.</summary>
    void DropStaleMaxPing(MaxPingRange range)
    {
        try
        {
            if (_cs2Regions == null || Cfg.QueuedMaxPing == null) return;
            var now = MaxPingFor(_cs2Regions.Settings.BlockedRegions);
            if (Cfg.DropQueuedMaxPing(j => !QueuedStillHolds(j, now, range)) > 0)
                Log.Info("Regions: the max ping waiting for CS2 to close was taken out of the queue: the regions blocked or their pings changed since.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>CS2's range for the regions blocked now (null without the list or a ping), from the same numbers as the tip.</summary>
    MaxPingRange Cs2RangeNow()
    {
        if (_cs2Regions?.Rows is not { Count: > 0 } rows) return null;
        var (table, _) = Cs2PingNow();
        return MaxPing.Range(rows.Select(r => new RegionPing(r.City, r.Info.Codes, r.Allowed, r.PingMs)).ToList(), table);
    }

    int? QueuedMaxPing()
    {
        try { return Cfg.QueuedMaxPing; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Every account on this PC with CS2's machine settings (the one in use first): blocked regions are for the whole PC.</summary>
    List<string> MaxPingTargets()
    {
        var ids = new List<string>();
        try { ids.AddRange(Steam.ReadAccounts().Select(a => a.SteamId)); }
        catch (Exception ex) { Log.Warn("Regions: the Steam accounts couldn't be read for the max ping: " + ex.Message); }
        if (Steam.InUseSteamId() is string id) { ids.Remove(id); ids.Insert(0, id); }
        return ids.Where(i => i != null && Cfg.Read(i).Get(CfgPart.Machine) != null).Distinct().ToList();
    }

    void RegionsMaxPingFix_Click(object sender, RoutedEventArgs e)
    {
        if (_maxPingFix is not int ms) return;
        if (_demo) { Toast(Loc.F("Demo: CS2's max ping set to {0}.", ms), true); return; }
        List<string> targets;
        try { targets = MaxPingTargets(); }
        catch (Exception ex) { Log.Warn("Regions: CS2's max ping: " + Cs2ConfigStore.Why(ex)); Toast(Loc.T("Couldn't set CS2's max ping. The Log says why."), Tone.Error); return; }
        if (targets.Count == 0) { Toast(Loc.T("CS2 has no settings file yet: open CS2 once, then try again."), false); return; }
        var sync = NewSyncId();
        List<CfgResult> results;
        try { results = Cfg.ApplyMaxPing(ms, targets, sync, MaxPingFor(_cs2Regions?.Settings.BlockedRegions)); }
        catch (Exception ex) { Log.Error("Regions: CS2's max ping: " + Cs2ConfigStore.Why(ex)); Toast(Loc.T("Couldn't set CS2's max ping. The Log says why."), Tone.Error); return; }
        ReportMaxPing(ms, results, sync, false);
    }

    /// <summary>CS2 closed (or the app found the queue at start with CS2 closed): the max ping waiting for it goes in, with Configs on or off.</summary>
    void FlushMaxPingQueue()
    {
        if (_demo) return;
        try
        {
            if (Cfg.QueuedMaxPing == null) return;
            // Only a value that still holds for the regions blocked now and their range goes in (one from an earlier run too)
            DropStaleMaxPing(Cs2RangeNow());
            if (Cfg.QueuedMaxPing is not int ms) return;
            var sync = NewSyncId();
            var results = Cfg.FlushPending(sync, null, j => j.MaxPing != null);
            if (results.Count > 0) ReportMaxPing(ms, results, sync, true);
        }
        catch (Exception ex) { Log.Warn("Regions: CS2's max ping after CS2 closed: " + Cs2ConfigStore.Why(ex)); }
    }

    /// <summary>The Log lines and the toast of a max ping set (never an account's name: the Log goes in reports).</summary>
    void ReportMaxPing(int ms, List<CfgResult> results, string sync, bool afterClose)
    {
        int copied = results.Count(r => r.Outcome == CfgOutcome.Copied), queued = results.Count(r => r.Outcome == CfgOutcome.Queued),
            same = results.Count(r => r.Outcome == CfgOutcome.Same), failed = results.Count(r => r.Outcome is CfgOutcome.Failed or CfgOutcome.Skipped);
        foreach (var r in results.Where(r => r.Outcome is CfgOutcome.Failed or CfgOutcome.Skipped))
            Log.Warn($"Regions: CS2's max ping wasn't set on an account: {r.Detail}.");
        if (copied > 0)
        {
            _maxPingSync = sync;
            _maxPingDone = (ms, copied + same);
            Log.Ok($"Regions: CS2's max ping set to {ms} on {Fmt.CountEn(copied, "account")}{(afterClose ? " now that CS2 closed" : "")}, so matchmaking keeps out the regions you blocked. {(copied == 1 ? "A backup was" : "Backups were")} saved.");
        }
        if (queued > 0) Log.Info($"Regions: CS2 is open, so its max ping of {ms} goes in when it closes ({Fmt.CountEn(queued, "account")}).");
        if (same > 0 && copied + queued + failed == 0) Log.Info($"Regions: CS2's max ping is already {ms}.");
        _cs2Ping = default;   // read CS2's max ping again
        Func<Task> undo = () => { UndoMaxPing(); return Task.CompletedTask; };
        if (failed > 0 && copied + queued == 0) Toast(Loc.T("Couldn't set CS2's max ping. The Log says why."), Tone.Error);
        else if (queued > 0) Toast(Loc.F("CS2 is open: its max ping goes to {0} when it closes.", ms), Tone.Ok, Loc.T("Undo"), undo);
        else if (copied > 0) Toast(Loc.F("Set to {0} in CS2 for {1}. A backup was saved.", ms, Fmt.Count(copied + same, "account")) + (failed > 0 ? " " + Loc.T("Some accounts weren't changed. Details are in the Log.") : ""),
            failed > 0 ? Tone.Warn : Tone.Ok, Loc.T("Undo"), undo);
        else if (!afterClose) Toast(Loc.F("CS2's max ping is already {0}.", ms), true);
        ShowRegionsStatus();
    }

    void RegionsMaxPingUndo_Click(object sender, RoutedEventArgs e) => UndoMaxPing();

    /// <summary>Undo: the max ping still waiting leaves the queue; one already set goes back from its backups (only while it is the last sync).</summary>
    void UndoMaxPing()
    {
        if (_demo) { Toast(Loc.T("Demo: CS2's max ping is back as it was."), true); return; }
        try
        {
            if (Cfg.DropQueuedMaxPing() > 0)
            {
                Log.Info("Regions: the max ping waiting for CS2 to close was taken back.");
                Toast(Loc.T("CS2's max ping stays as it was."), true);
            }
            else if (_maxPingSync == null || Cfg.State.LastSyncId != _maxPingSync) { Toast(Loc.T("Nothing to undo yet."), false); return; }
            else
            {
                var failed = new List<string>();
                var n = Cfg.UndoLast(NewSyncId(), failed);
                if (n < 0) { Toast(Loc.T("Close CS2 first: it would save over the undo."), false); return; }
                if (failed.Count > 0)
                {
                    Log.Warn($"Regions: CS2's max ping undo left {Fmt.CountEn(failed.Count, "account")} as {(failed.Count == 1 ? "it was" : "they were")}. Configs > Backups has the copy.");
                    Toast(Loc.T("Some accounts weren't changed. Details are in the Log."), Tone.Warn);
                }
                else Toast(Loc.T("CS2's max ping is back as it was."), true);
                if (n > 0) Log.Ok($"Regions: CS2's max ping is back as it was on {Fmt.CountEn(n, "account")}.");
                _maxPingSync = null;
                _maxPingDone = null;
            }
            _cs2Ping = default;
            ShowRegionsStatus();
        }
        catch (Exception ex) { Log.Error("Regions: undo CS2's max ping: " + Cs2ConfigStore.Why(ex)); Toast(Loc.T("Couldn't undo: ") + Cs2ConfigStore.WhyText(ex), Tone.Error); }
    }
}
