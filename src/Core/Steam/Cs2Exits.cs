namespace SRT.Core;

/// <summary>
/// Which CS2 exits get a Log line: one per CS2 that really closed. Windows can raise a CS2's "exited" while it is still running, with
/// STILL_ACTIVE (0x103) as its code. That is no exit: the 5 s tick then watched the same CS2 again and the Log said "CS2 closed with
/// error 0x00000103" every 5 seconds. A CS2 still listed after its "exited" waits here, unwatched, until it's gone; then its exit counts
/// once, with no code (Windows never gave a real one).
/// </summary>
public sealed class Cs2Exits
{
    /// <summary>What Windows says as the exit code of a process that hasn't ended (STILL_ACTIVE).</summary>
    public const int StillActive = 0x103;

    readonly Dictionary<int, DateTime> _waiting = new();          // pid -> start: an "exited" that wasn't an exit yet
    readonly HashSet<(int Pid, DateTime Start)> _reported = new();

    /// <summary>An exit waits for its CS2 to leave the list (the tick asks <see cref="Gone"/>).</summary>
    public bool Waiting => _waiting.Count > 0;

    /// <summary>Watch this CS2's exit: not one already reported, nor one whose "exited" came while it still ran.</summary>
    public bool ShouldWatch(int pid, DateTime start) =>
        !_reported.Contains((pid, start)) && !(_waiting.TryGetValue(pid, out var s) && s == start);

    /// <summary>
    /// The "exited" event came for this CS2. Report: write its line, with Code (null: unknown, never STILL_ACTIVE). No report when its
    /// exit was already written, or when it is still listed with no real code (it waits for <see cref="Gone"/>), or when another
    /// cs2.exe still has the game's window (<paramref name="othersOpen"/>): a second cs2.exe started by hand with CS2 open closes
    /// right away, and that isn't CS2 closing. The one still open is watched, and its own exit is the one that counts. A cs2.exe left
    /// with no game window (stuck on a "Source2 - Warning" box, or with no window at all) isn't CS2 open: the game's exit still counts.
    /// </summary>
    public (bool Report, int? Code) Exited(int pid, DateTime start, int? code, bool stillListed, bool othersOpen = false)
    {
        if (_reported.Contains((pid, start))) return (false, null);
        var noCode = code is null or StillActive;
        if (noCode && stillListed)
        {
            _waiting[pid] = start;
            return (false, null);
        }
        if (_waiting.TryGetValue(pid, out var s) && s == start) _waiting.Remove(pid);
        _reported.Add((pid, start));
        return othersOpen ? (false, null) : (true, noCode ? null : code);
    }

    /// <summary>The waiting CS2s no longer listed: they closed now, each counted once (with no code). One that left while another
    /// cs2.exe still has the game's window (<paramref name="othersOpen"/>) is done with but not returned: that wasn't CS2 closing.</summary>
    public List<(int Pid, DateTime Start)> Gone(Func<int, DateTime, bool> listed, Func<int, DateTime, bool> othersOpen = null)
    {
        var gone = _waiting.Where(w => !listed(w.Key, w.Value)).Select(w => (w.Key, w.Value)).ToList();
        foreach (var g in gone)
        {
            _waiting.Remove(g.Item1);
            _reported.Add(g);
        }
        return othersOpen == null ? gone : gone.Where(g => !othersOpen(g.Item1, g.Item2)).ToList();
    }

    /// <summary>
    /// CS2 is still open apart from the cs2.exe <paramref name="pid"/> started at <paramref name="start"/>: another cs2.exe in
    /// <paramref name="running"/> (its start time null when Windows won't say; not yet exited) has the game's window. One with only
    /// a dialog box, or no window, isn't CS2 open, so the exit of the game it was left next to still counts.
    /// </summary>
    public static bool OthersOpen(int pid, DateTime start, IEnumerable<(int Pid, DateTime? Start, bool Exited)> running, Func<int, bool> hasGameWindow) =>
        running.Any(r => !(r.Pid == pid && (r.Start == null || r.Start == start)) && !r.Exited && hasGameWindow(r.Pid));

    /// <summary>Windows' class for dialog boxes: CS2's "Source2 - Warning" and other message boxes are one, the game's window isn't.</summary>
    public const string DialogClass = "#32770";

    /// <summary>A top-level window that makes its cs2.exe "CS2 open": shown, owned by no other window, and not a dialog box.</summary>
    public static bool IsGameWindow(string className, bool visible, bool owned) =>
        visible && !owned && !string.IsNullOrEmpty(className) && className != DialogClass;
}
