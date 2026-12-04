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
    public List<AchievementChange> Changes { get; set; } = new();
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

    /// <summary>The achievements whose state differs between the two lists, as the state after.</summary>
    public static List<AchievementChange> Diff(IEnumerable<AchievementState> before, IEnumerable<AchievementState> after)
    {
        var was = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var a in before) was.TryAdd(a.Id, a.Achieved);
        return after.Where(a => was.TryGetValue(a.Id, out var w) && w != a.Achieved).Select(a => new AchievementChange { Id = a.Id, On = a.Achieved }).ToList();
    }

    /// <summary>Records a change; null when nothing changed (nothing to undo).</summary>
    public HistoryEntry Add(uint appId, string steamId, string game, string action, IEnumerable<AchievementState> before, IEnumerable<AchievementState> after, DateTime utc)
    {
        var changes = Diff(before, after);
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

    public IReadOnlyList<HistoryEntry> For(uint appId) { lock (Entries) return Entries.Where(e => e.AppId == appId).ToList(); }

    public static AchievementHistory Load(string path) => Store.Load(path, () => new AchievementHistory()) ?? new AchievementHistory();

    public void Save(string path) { lock (Entries) Store.Save(path, this); }
}
