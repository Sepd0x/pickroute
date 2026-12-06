using System.Text.Json;
using System.Text.Json.Serialization;

namespace SRT.Core;

/// <summary>
/// What the network side wants, what it wrote and what Windows showed when read back, one entry per thing it touches (a Firewall
/// rule, a route, an adapter's metric). A restore works from it: it undoes only what is still exactly as it was written, forgets
/// what Windows already dropped, and leaves alone what someone else changed afterwards. Doing the same restore twice does nothing
/// the second time. Self-contained (no other file of the app), so a service can share it.
/// </summary>
/// <remarks>
/// Fingerprints are plain text the writer chooses (a rule's fields, a route's key, "900|Enabled" for a metric); null means "not
/// there". The journal never runs anything: it only says what to do (<see cref="Plan"/>, <see cref="Drift"/>).
/// </remarks>
public sealed class RecoveryJournal
{
    public enum Kind { Rule, Route, Metric }

    /// <summary>One thing the network side touches. <see cref="Desired"/> null: not wanted any more; <see cref="Applied"/> null: not written (or undone).</summary>
    public sealed record Entry(Kind Kind, string Key, string Desired, string Applied, string Observed, DateTime At);

    /// <summary>What a restore does with one entry.</summary>
    public enum Step { Undo, Forget, Leave }

    public sealed record UndoStep(Entry Entry, Step Step, string Why);

    /// <summary>More than this is not a journal the app wrote: a file that big is refused whole.</summary>
    public const int MaxEntries = 512;
    public const int MaxText = 4096;

    readonly Dictionary<(Kind, string), Entry> _entries = new();
    readonly Func<DateTime> _now;

    public RecoveryJournal(Func<DateTime> now = null) => _now = now ?? (() => DateTime.UtcNow);

    public IReadOnlyList<Entry> Entries => _entries.Values.OrderBy(e => e.Kind).ThenBy(e => e.Key, StringComparer.Ordinal).ToList();

    public Entry Find(Kind kind, string key) => _entries.TryGetValue((kind, key), out var e) ? e : null;

    Entry Put(Kind kind, string key, Func<Entry, Entry> change)
    {
        if (string.IsNullOrEmpty(key) || key.Length > MaxText) throw new ArgumentException("key");
        var was = Find(kind, key) ?? new Entry(kind, key, null, null, null, default);
        var now = change(was) with { At = _now() };
        if (now.Desired == null && now.Applied == null) { _entries.Remove((kind, key)); return null; }
        if (!_entries.ContainsKey((kind, key)) && _entries.Count >= MaxEntries) throw new InvalidOperationException("journal full");
        _entries[(kind, key)] = now;
        return now;
    }

    /// <summary>The caller asked for this (null: it is not wanted any more).</summary>
    public Entry Want(Kind kind, string key, string desired) => Put(kind, key, e => e with { Desired = Check(desired) });

    /// <summary>Written to Windows with this fingerprint. Recorded before the write is confirmed, so a crash in between still finds it.</summary>
    public Entry Applied(Kind kind, string key, string fingerprint) => Put(kind, key, e => e with { Applied = Check(fingerprint) });

    /// <summary>Undone by the network side itself, or Windows dropped it: nothing of it is left to undo.</summary>
    public Entry Removed(Kind kind, string key) => Put(kind, key, e => e with { Applied = null, Observed = null });

    /// <summary>What reading Windows back found (null: not there).</summary>
    public Entry Observed(Kind kind, string key, string fingerprint) =>
        Find(kind, key) == null ? null : Put(kind, key, e => e with { Observed = Check(fingerprint) });

    static string Check(string text) => text != null && text.Length > MaxText ? throw new ArgumentException("fingerprint too long") : text;

    /// <summary>
    /// What a restore does, read against Windows now (<paramref name="observeNow"/>: the fingerprint there now, null when it isn't):
    /// Undo what is still exactly as written, Forget what is gone, Leave what someone changed after the write.
    /// </summary>
    public static List<UndoStep> Plan(IEnumerable<Entry> entries, Func<Kind, string, string> observeNow)
    {
        var steps = new List<UndoStep>();
        foreach (var e in entries ?? Enumerable.Empty<Entry>())
        {
            if (e?.Applied == null) continue;
            var now = observeNow(e.Kind, e.Key);
            if (now == null) steps.Add(new(e, Step.Forget, "already gone"));
            else if (now == e.Applied) steps.Add(new(e, Step.Undo, "still as written"));
            else steps.Add(new(e, Step.Leave, "changed after it was written"));
        }
        return steps;
    }

    /// <summary>
    /// Entries still wanted whose last reading isn't what is wanted (a rule another program removed, a route that went with its
    /// adapter): what a reconcile writes again.
    /// </summary>
    public List<Entry> Drift() => Entries.Where(e => e.Desired != null && e.Observed != e.Desired).ToList();

    // ------------------------------------------------------------ On disk

    static readonly JsonSerializerOptions Json = new() { WriteIndented = false, Converters = { new JsonStringEnumConverter() } };

    public string ToJson() => JsonSerializer.Serialize(Entries, Json);

    /// <summary>
    /// A journal read back. Entries that don't look like one (no key, an unknown kind, text past <see cref="MaxText"/>, nothing
    /// applied nor wanted) are left out and counted in <paramref name="dropped"/>; past <see cref="MaxEntries"/> or unreadable, an
    /// empty journal with every entry dropped.
    /// </summary>
    public static RecoveryJournal FromJson(string json, out int dropped, Func<DateTime> now = null)
    {
        var j = new RecoveryJournal(now);
        dropped = 0;
        List<Entry> list;
        try { list = JsonSerializer.Deserialize<List<Entry>>(json ?? "", Json); }
        catch (JsonException) { dropped = -1; return j; }
        if (list == null) return j;
        if (list.Count > MaxEntries) { dropped = list.Count; return j; }
        foreach (var e in list)
        {
            var ok = e != null && Enum.IsDefined(e.Kind) && !string.IsNullOrEmpty(e.Key) && e.Key.Length <= MaxText
                && (e.Desired?.Length ?? 0) <= MaxText && (e.Applied?.Length ?? 0) <= MaxText && (e.Observed?.Length ?? 0) <= MaxText
                && (e.Desired != null || e.Applied != null) && !j._entries.ContainsKey((e.Kind, e.Key));
            if (ok) j._entries[(e.Kind, e.Key)] = e;
            else dropped++;
        }
        return j;
    }
}
