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
    /// cs2.exe still runs (<paramref name="othersListed"/>): a second cs2.exe started by hand with CS2 open closes right away, and
    /// that isn't CS2 closing. The one still running is watched, and its own exit is the one that counts.
    /// </summary>
    public (bool Report, int? Code) Exited(int pid, DateTime start, int? code, bool stillListed, bool othersListed = false)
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
        return othersListed ? (false, null) : (true, noCode ? null : code);
    }

    /// <summary>The waiting CS2s no longer listed: they closed now, each counted once (with no code). One that left while another
    /// cs2.exe still runs (<paramref name="othersListed"/>) is done with but not returned: that wasn't CS2 closing.</summary>
    public List<(int Pid, DateTime Start)> Gone(Func<int, DateTime, bool> listed, Func<int, DateTime, bool> othersListed = null)
    {
        var gone = _waiting.Where(w => !listed(w.Key, w.Value)).Select(w => (w.Key, w.Value)).ToList();
        foreach (var g in gone)
        {
            _waiting.Remove(g.Item1);
            _reported.Add(g);
        }
        return othersListed == null ? gone : gone.Where(g => !othersListed(g.Item1, g.Item2)).ToList();
    }
}
