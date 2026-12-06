namespace SRT.Core;

/// <summary>One change of achievements, as it really happened (what Steam had before and after), so it can be undone.</summary>
public sealed class HistoryEntry
{
    public string Id { get; set; }
    public DateTime Utc { get; set; }
    public uint AppId { get; set; }
    public string Game { get; set; }
    public string SteamId { get; set; }
    /// <summary>"set", "unlock-all", "lock-all" or "undo".</summary>
    public string Action { get; set; }
    /// <summary>What the change did that isn't back yet: Undo turns these back.</summary>
    public List<AchievementChange> Changes { get; set; } = new();
    /// <summary>What the change did that an undo already turned back (History still says what the change was).</summary>
    public List<AchievementChange> Back { get; set; } = new();
    public bool Undone { get; set; }
}

/// <summary>
/// The history of achievement changes, newest first, kept in SRT_Dados (on by default: it costs a few KB and saves a mistake).
/// Only what Steam reported as changed goes in, not what was asked. At most <see cref="Max"/> entries.
/// </summary>
public sealed class AchievementHistory
{
    public const int Max = 500;
    public const string FileName = "achievements-history.json";

    public List<HistoryEntry> Entries { get; set; } = new();

    /// <summary>
    /// The achievements whose state differs between the two lists, as the state after. With <paramref name="asked"/>, only those
    /// ids count (what else the other side says changed is not the app's change). Empty items are skipped, each id counts once, and
    /// at most <see cref="HelperProtocol.MaxApply"/> go in (one Apply, sent in parts).
    /// </summary>
    public static List<AchievementChange> Diff(IEnumerable<AchievementState> before, IEnumerable<AchievementState> after, IEnumerable<string> asked = null)
    {
        var only = asked == null ? null : new HashSet<string>(asked.Where(id => id != null), StringComparer.Ordinal);
        var was = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var a in before ?? []) if (a?.Id != null) was.TryAdd(a.Id, a.Achieved);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return (after ?? []).Where(a => a?.Id != null && (only == null || only.Contains(a.Id)) && was.TryGetValue(a.Id, out var w) && w != a.Achieved && seen.Add(a.Id))
            .Take(HelperProtocol.MaxApply).Select(a => new AchievementChange { Id = a.Id, On = a.Achieved }).ToList();
    }

    /// <summary>Records a change; null when nothing changed (nothing to undo). <paramref name="asked"/>: the ids the app asked to change.</summary>
    public HistoryEntry Add(uint appId, string steamId, string game, string action, IEnumerable<AchievementState> before, IEnumerable<AchievementState> after, DateTime utc,
        IEnumerable<string> asked = null)
    {
        var changes = Diff(before, after, asked);
        if (changes.Count == 0) return null;
        var e = new HistoryEntry { Id = Guid.NewGuid().ToString("N"), Utc = utc, AppId = appId, Game = game, SteamId = steamId, Action = action, Changes = changes };
        lock (Entries)
        {
            Entries.Insert(0, e);
            if (Entries.Count > Max) Entries.RemoveRange(Max, Entries.Count - Max);
        }
        return e;
    }

    /// <summary>What undoes the entry: each change the other way round. Empty when it was already undone.</summary>
    public static List<AchievementChange> Inverse(HistoryEntry e) =>
        e == null || e.Undone ? new() : e.Changes.Select(c => new AchievementChange { Id = c.Id, On = !c.On }).ToList();

    public void MarkUndone(HistoryEntry e) { lock (Entries) e.Undone = true; }

    /// <summary>
    /// After an undo, from <paramref name="after"/> (the list as Steam has it now): the changes that are back to how they were leave the
    /// entry, and the entry is undone only once none is left. What Steam refused (or didn't report) stays in it, so Undo tries only
    /// that again. Returns how many are back.
    /// </summary>
    public int MarkUndone(HistoryEntry e, IEnumerable<AchievementState> after)
    {
        if (e == null) return 0;
        var now = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var a in after ?? []) if (a?.Id != null) now.TryAdd(a.Id, a.Achieved);
        lock (Entries)
        {
            var left = e.Changes.Where(c => c?.Id == null || !now.TryGetValue(c.Id, out var on) || on == c.On).ToList();
            var back = e.Changes.Where(c => !left.Contains(c)).ToList();
            e.Changes = left;
            (e.Back ??= new()).AddRange(back);
            e.Undone = left.Count == 0;
            return back.Count;
        }
    }

    public IReadOnlyList<HistoryEntry> For(uint appId) { lock (Entries) return Entries.Where(e => e.AppId == appId).ToList(); }

    /// <summary>The history from the file. A file written by hand or by another version can say "Entries": null or "Changes": null: those are empty lists here.</summary>
    public static AchievementHistory Load(string path)
    {
        var h = Store.FillLists(Store.Load(path, () => new AchievementHistory()) ?? new AchievementHistory());
        // A file from another version or written by hand can hold more than Max: the newest Max are kept (Add keeps it there after)
        if (h.Entries.Count > Max) h.Entries = h.Entries.OrderByDescending(e => e.Utc).Take(Max).ToList();
        foreach (var e in h.Entries) Store.FillLists(e);
        return h;
    }

    public void Save(string path) { lock (Entries) Store.Save(path, this); }
}
