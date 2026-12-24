using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32.SafeHandles;

namespace SRT.Core;

// ------------------------------------------------------------ A copy to an account that was cut short
// A copy writes up to four files. If the app closed between two of them (a crash, the PC turned off), the account was left with
// some files of the source and some of its own. With Latest change wins that half counted as "changed last", and its old files went
// to every other account, over the change the player had made. So the account is marked in state.json before its first file, and
// the mark goes with the last one.

/// <summary>
/// The mark of an account whose copy hasn't finished (<see cref="CfgState.Cut"/>). Per file CS2 reads (a <see cref="CfgPart"/> by
/// name), the <see cref="Cs2Config.SettingsSha"/> of what was there and of what the copy writes: a file with neither was changed in
/// game since. Written the same way by every version that knows it.
/// </summary>
public sealed class CfgCut
{
    public DateTime At { get; set; }
    /// <summary>What was there before (every part; one that isn't here had no file).</summary>
    public Dictionary<string, string> Before { get; set; } = new();
    /// <summary>What the copy writes, only the parts still to be copied whole.</summary>
    public Dictionary<string, string> Writes { get; set; } = new();
    /// <summary>The entry as it is in the file, when it can't be understood: the account is still never copied from by itself.</summary>
    internal JsonElement? Raw { get; init; }
    public bool Damaged => Raw != null;

    CfgCut Copy() => new() { At = At, Before = new(Before), Writes = new(Writes), Raw = Raw };

    static string Get(Dictionary<string, string> d, CfgPart p) => d.GetValueOrDefault(p.ToString());

    static void Set(Dictionary<string, string> d, CfgPart p, string sha)
    {
        if (sha == null) d.Remove(p.ToString()); else d[p.ToString()] = sha;
    }

    /// <summary>The file still has what it had before the copy or what the copy wrote (null: it couldn't be read, so it counts as changed).</summary>
    public bool Knows(CfgPart p, string sha) => sha != null && (sha == Get(Before, p) || sha == Get(Writes, p));

    /// <summary>The file has what the copy wrote.</summary>
    public bool Wrote(CfgPart p, string sha) => sha != null && sha == Get(Writes, p);

    /// <summary>
    /// The mark as a copy starts: what the account has now and what is written. On an account marked already, "before" stays what it had
    /// before the first copy, but a part the first copy did write is the app's too: that is what this copy finds there.
    /// <paramref name="whole"/>: the parts this copy brings whole. One it only changes a line of keeps counting as changed in game.
    /// </summary>
    public static CfgCut Starting(CfgCut old, IReadOnlyDictionary<CfgPart, string> now, IReadOnlyDictionary<CfgPart, string> writes, ICollection<CfgPart> whole)
    {
        var c = old?.Copy() ?? new CfgCut();
        c.At = AppClock.Now;
        foreach (var (p, sha) in now)
            if (old == null || old.Wrote(p, sha)) Set(c.Before, p, sha);
        foreach (var (p, sha) in writes)
            if (old == null || whole.Contains(p) || !now.TryGetValue(p, out var had) || old.Knows(p, had)) Set(c.Writes, p, sha);
        return c;
    }

    /// <summary>
    /// The mark once the copy finished (null: none left). A part copied whole is done. In one where the app only changed something of
    /// the account's own (the max ping, a crosshair), the new text takes the place of the one it had: before the copy, or written by it.
    /// </summary>
    /// <param name="wrote">What was written now, or null for a part without its file now.</param>
    public CfgCut Finished(IReadOnlyDictionary<CfgPart, string> now, IReadOnlyDictionary<CfgPart, string> wrote, ICollection<CfgPart> whole)
    {
        var c = Copy();
        foreach (var p in whole)
        {
            Set(c.Writes, p, null);
            Set(c.Before, p, wrote.TryGetValue(p, out var sha) ? sha : now.GetValueOrDefault(p));
        }
        foreach (var (p, sha) in wrote)
        {
            if (whole.Contains(p)) continue;
            var had = now.GetValueOrDefault(p);
            if (Wrote(p, had)) Set(c.Writes, p, sha);
            else if (had == Get(Before, p)) Set(c.Before, p, sha);
        }
        return c.Writes.Count == 0 ? null : c;
    }

    // ---- state.json

    /// <summary>The marks in state.json. An entry that can't be understood stays as it is, and never makes the rest of the file unreadable.</summary>
    public sealed class Json : JsonConverter<Dictionary<string, CfgCut>>
    {
        public override Dictionary<string, CfgCut> Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            var root = JsonElement.ParseValue(ref reader);
            if (root.ValueKind != JsonValueKind.Object) return null;
            var all = new Dictionary<string, CfgCut>();
            foreach (var e in root.EnumerateObject()) all[e.Name] = One(e.Value) ?? new CfgCut { Raw = e.Value.Clone() };
            return all.Count == 0 ? null : all;
        }

        static CfgCut One(JsonElement e)
        {
            if (e.ValueKind != JsonValueKind.Object || Shas(e, nameof(Before)) is not { } before || Shas(e, nameof(Writes)) is not { Count: > 0 } writes) return null;
            var at = e.TryGetProperty(nameof(At), out var t) && t.ValueKind == JsonValueKind.String && t.TryGetDateTime(out var d) ? d : default;
            return new CfgCut { At = at, Before = before, Writes = writes };
        }

        static Dictionary<string, string> Shas(JsonElement e, string name)
        {
            if (!e.TryGetProperty(name, out var o) || o.ValueKind != JsonValueKind.Object) return null;
            var d = new Dictionary<string, string>();
            foreach (var p in o.EnumerateObject())
            {
                if (!Enum.GetNames<CfgPart>().Contains(p.Name) || p.Value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(p.Value.GetString())) return null;
                d[p.Name] = p.Value.GetString();
            }
            return d;
        }

        public override void Write(Utf8JsonWriter w, Dictionary<string, CfgCut> all, JsonSerializerOptions options)
        {
            w.WriteStartObject();
            foreach (var (id, c) in all)
            {
                w.WritePropertyName(id);
                if (c.Raw is JsonElement raw) { raw.WriteTo(w); continue; }
                w.WriteStartObject();
                w.WriteString(nameof(At), c.At);
                foreach (var (name, d) in new[] { (nameof(Before), c.Before), (nameof(Writes), c.Writes) })
                {
                    w.WriteStartObject(name);
                    foreach (var (p, sha) in d) w.WriteString(p, sha);
                    w.WriteEndObject();
                }
                w.WriteEndObject();
            }
            w.WriteEndObject();
        }
    }
}

/// <summary>
/// Why the sync copies nothing by itself. <paramref name="Source"/>: the account it copies from has only half of a copy (the main one, the
/// previous one). Otherwise, with Latest change wins, these accounts changed in game after a copy to them was cut short: picking an
/// older account would write over that change.
/// </summary>
public sealed record CfgWait(IReadOnlyList<string> Ids, bool Source);

public sealed partial class Cs2ConfigStore
{
    /// <summary>The sync's mode now (<see cref="CfgMode"/>), from the app's settings.</summary>
    public Func<string> Mode { get; set; } = () => null;

    /// <summary>What is ticked in What to copy now, from the app's settings.</summary>
    public Func<IEnumerable<string>> Ticked { get; set; } = () => Cs2Config.Categories;

    /// <summary>
    /// The mark of an account whose copy was cut short, while it counts: null too when its CS2 folder is gone or is a link (nothing is
    /// read or written there; the mark stays, for when the folder is back), and when none of <paramref name="cats"/> is in a file
    /// still to be copied (null: any).
    /// </summary>
    public CfgCut CutOf(string steamId, IEnumerable<string> cats = null)
    {
        if (steamId == null || State.Cut?.GetValueOrDefault(steamId) is not CfgCut cut) return null;
        if (Dir(steamId) is not string d || !Directory.Exists(d) || Redirected(d)) return null;
        return cut.Damaged || cats == null || PartsIn(cats).Any(p => cut.Writes.ContainsKey(p.ToString())) ? cut : null;
    }

    static HashSet<CfgPart> PartsIn(IEnumerable<string> cats) => cats.SelectMany(Cs2Config.PartsOf).ToHashSet();

    /// <summary>
    /// The marked account was changed in game after its copy was cut short: a file of <paramref name="cats"/> has neither what it had
    /// before nor what the copy wrote. By what is in the file, not its date (CS2 can save it again with nothing changed). A file that
    /// isn't there any more has no change to keep. The other files don't count: the sync neither reads nor writes them.
    /// </summary>
    public bool ChangedAfterCut(string steamId, CfgCut cut, IEnumerable<string> cats)
    {
        if (cut.Damaged) return false;
        var parts = PartsIn(cats);
        return Shas(steamId, Read(steamId)).Any(x => parts.Contains(x.Key) && !cut.Knows(x.Key, x.Value));
    }

    /// <summary>The settings each part has now (<see cref="Cs2Config.SettingsSha"/>); null for one that is there and can't be read.</summary>
    Dictionary<CfgPart, string> Shas(string steamId, CfgSet read)
    {
        var shas = new Dictionary<CfgPart, string>();
        foreach (var p in Enum.GetValues<CfgPart>())
            if (read.Get(p) is string text) shas[p] = Cs2Config.SettingsSha(p, text);
            else if (Dir(steamId) is string d && File.Exists(Path.Combine(d, Cs2Config.PathsOf(p).Local))) shas[p] = null;
        return shas;
    }

    /// <summary>
    /// A copy of <paramref name="cats"/> brings this file whole: every category of it that is ticked. The crosshair and the game settings
    /// share one; with only the crosshair ticked, the game settings go from no account to another, so nothing old of them can spread.
    /// </summary>
    bool Whole(CfgPart p, ICollection<string> cats)
    {
        var inFile = Cs2Config.Categories.Where(c => Cs2Config.PartsOf(c).Contains(p)).ToList();
        return inFile.Any(cats.Contains) && inFile.Intersect(Ticked() ?? Cs2Config.Categories).All(cats.Contains);
    }

    void SetCut(string steamId, CfgCut cut)
    {
        if (cut != null) (State.Cut ??= new())[steamId] = cut;
        else if (State.Cut?.Remove(steamId) == true && State.Cut.Count == 0) State.Cut = null;
    }

    /// <summary>The mark on the disk before the first file. Throws when it isn't there: then nothing may be written to the account.</summary>
    void SaveCut(string steamId, CfgCut cut)
    {
        var was = State.Cut?.GetValueOrDefault(steamId);
        SetCut(steamId, cut);
        try
        {
            if (Store.IsHeld(StatePath)) throw new IOException(Store.HeldText(StatePath));
            SaveState();
        }
        catch { SetCut(steamId, was); throw; }
    }

    /// <summary>
    /// The parts of a marked account that <paramref name="whole"/> takes out of its mark (all of them for a mark that can't be understood, once
    /// a Copy settles it).
    /// </summary>
    List<CfgPart> Leaving(string steamId, IEnumerable<CfgPart> whole, bool chosen) =>
        State.Cut?.GetValueOrDefault(steamId) is not CfgCut cut ? new()
        : whole.Where(p => cut.Damaged ? chosen : cut.Writes.ContainsKey(p.ToString())).ToList();

    /// <summary>
    /// The "last sent to the cloud" and Steam Cloud copies of <paramref name="parts"/> get the text of the file CS2 reads, where they have another
    /// one: a copy cut short between the three left them old, and with that file already the same nothing wrote them again. The rules of a
    /// copy for which of them exist, with a backup of its own (not part of the last sync: an Undo would bring the old ones back). One
    /// that is read-only stays as it is.
    /// </summary>
    void MatchTwins(string steamId, CfgSet read, IReadOnlyCollection<CfgPart> parts, string reason)
    {
        if (parts.Count == 0) return;
        if (Dir(steamId) is not string dir || Redirected(dir)) return;
        var clouded = File.Exists(Path.Combine(dir, "remotecache.vdf"));
        var plan = new Dictionary<string, string>();
        void Match(string rel, string text)
        {
            var path = Path.Combine(dir, rel);
            if (!ReadOnly(path) && !Cs2Config.SameText(ReadText(path), text)) plan[rel] = text;
        }
        foreach (var p in parts)
        {
            if (read.Get(p) is not string text || Cs2Config.Blank(text)) continue;
            var (_, last, remote) = Cs2Config.PathsOf(p);
            if (last != null && (clouded || File.Exists(Path.Combine(dir, last)))) Match(last, Cs2Config.Crlf(text));
            if (remote != null && clouded) Match(remote, Cs2Config.Lf(text));
        }
        if (plan.Count == 0) return;
        var held = new List<SafeFileHandle>();
        try
        {
            var real = Pin(steamId, plan.Keys, held);
            Backup(steamId, dir, plan.Keys, reason, null, null, real);
            foreach (var (rel, text) in plan) WriteHeld(real, rel, text);
        }
        finally { foreach (var h in held) h.Dispose(); }
    }

    /// <summary>
    /// The parts of a marked account that are done now: the mark loses them, and the ones that have what the cut copy wrote, or what this
    /// one was going to write, count as written by the app. Otherwise the half, with its new dates, would pass for the last change made in
    /// game. Anything else there is the player's and stays a change. In memory; the caller saves.
    /// </summary>
    /// <param name="same">The files this copy found already as it was going to write them, every setting of them from its source.</param>
    /// <param name="chosen">The player picked this config or this account by hand: also a mark that can't be understood goes.</param>
    void FinishCut(string steamId, CfgSet read, IReadOnlyDictionary<CfgPart, string> now, IReadOnlyDictionary<CfgPart, string> wrote, ICollection<CfgPart> whole,
        ICollection<CfgPart> same, bool chosen)
    {
        if (State.Cut?.GetValueOrDefault(steamId) is not CfgCut cut || (cut.Damaged && !chosen)) return;
        foreach (var p in Leaving(steamId, whole, chosen))
            if (!wrote.ContainsKey(p) && (same.Contains(p) || cut.Wrote(p, now.GetValueOrDefault(p))))
            {
                if (!State.Written.TryGetValue(steamId, out var mine)) State.Written[steamId] = mine = new();
                mine[p.ToString()] = Cs2Config.Sha(read.Get(p));
            }
        SetCut(steamId, cut.Damaged ? null : cut.Finished(now, wrote, whole));
    }

    /// <summary>
    /// The copies for a sync mode, as <see cref="Cs2Config.Plan"/>, from an account with a whole config: one whose copy was cut short is
    /// never the source, in any mode. <paramref name="wait"/>: why nothing is copied by itself (null: no reason). Sync now (Manual) in Latest
    /// change wins still copies to the others, and the account that changed in game is left as it is when its turn comes (<see cref="Push"/>).
    /// </summary>
    public List<CfgJob> Plan(string mode, string mainId, string previousId, string trigger, string target, IReadOnlyCollection<string> all,
        ICollection<string> optOut, IReadOnlyCollection<string> cats, out CfgWait wait)
    {
        // An account with Sync off is never the source: the latest change among the others wins.
        var synced = all.Where(i => optOut?.Contains(i) != true).ToList();
        var latest = mode == CfgMode.Latest ? PickLatest(synced, cats) : null;
        var jobs = Cs2Config.Plan(mode, mainId, previousId, latest, trigger, target, all, optOut, cats);
        wait = null;
        if (mode == CfgMode.Latest)
        {
            if (trigger is not (CfgTrigger.New or CfgTrigger.Login) || synced.Contains(target)) wait = LatestWait(synced, cats);
            if (wait != null && trigger != CfgTrigger.Manual) jobs.Clear();
        }
        else if (jobs.Count > 0 && CutOf(jobs[0].SourceId, cats) != null)
        {
            wait = new CfgWait(new[] { jobs[0].SourceId }, true);
            jobs.Clear();
        }
        return jobs;
    }

    /// <summary>Latest change wins, by itself, waits for these accounts of <paramref name="synced"/>: they changed in game after a copy to them was cut short.</summary>
    public CfgWait LatestWait(IEnumerable<string> synced, IReadOnlyCollection<string> cats)
    {
        if (State.Cut == null || cats.Count == 0) return null;
        var changed = synced.Where(i => CutOf(i, cats) is CfgCut cut && ChangedAfterCut(i, cut, cats)).ToList();
        return changed.Count > 0 ? new CfgWait(changed, false) : null;
    }
}
