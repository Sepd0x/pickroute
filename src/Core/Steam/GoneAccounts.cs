namespace SRT.Core;

/// <summary>
/// Accounts the app still keeps things for (notes and tags in accounts.json, the Steam picture, config backups, profile copies, a
/// saved sign-in) that Steam no longer has on this PC. Nothing goes by itself: the Accounts page counts them and a click cleans
/// them up. Steam's own files are never touched.
/// </summary>
public static class GoneAccounts
{
    /// <summary>Where the app keeps each part. The tests point these at a folder of their own.</summary>
    public sealed record Folders(string Avatars, string ConfigBackups, string ProfileSnapshots, string Sessions, string Top);

    public static Folders App() => new(Paths.Avatars, Path.Combine(Paths.Data, "configs", "backups"), ProfilePaths.Snapshots, ProfilePaths.Sessions, Paths.AppDir);

    /// <summary>
    /// The SteamID64s in <paramref name="known"/> that Steam's list doesn't have, in the order of <paramref name="known"/>. An empty
    /// Steam list (no Steam, or loginusers.vdf not read) gives none: it would count every account as gone.
    /// </summary>
    public static List<string> Find(IEnumerable<string> known, IEnumerable<string> steam)
    {
        var have = (steam ?? Enumerable.Empty<string>()).Where(SteamIds.IsId64).ToHashSet();
        if (have.Count == 0) return new();
        return (known ?? Enumerable.Empty<string>()).Where(id => SteamIds.IsId64(id) && !have.Contains(id)).Distinct().ToList();
    }

    /// <summary>The files the app keeps for <paramref name="steamId"/> (none through a link).</summary>
    public static IEnumerable<string> FilesOf(string steamId, Folders f)
    {
        if (!SteamIds.IsId64(steamId)) yield break;
        foreach (var p in new[] { Path.Combine(f.Avatars, steamId + ".jpg"), Path.Combine(f.Sessions, steamId + ".bin") })
            if (File.Exists(p) && !Paths.IsLink(p)) yield return p;
        foreach (var dir in new[] { Path.Combine(f.ConfigBackups, SteamIds.Id32(steamId)), Path.Combine(f.ProfileSnapshots, steamId) })
            foreach (var file in RealFiles(dir)) yield return file;
    }

    static IEnumerable<string> RealFiles(string dir)
    {
        if (!Directory.Exists(dir) || Paths.IsLink(dir)) yield break;
        foreach (var file in Directory.GetFiles(dir)) if (!Paths.IsLink(file)) yield return file;
        foreach (var sub in Directory.GetDirectories(dir)) foreach (var file in RealFiles(sub)) yield return file;
    }

    /// <summary>What the files of these accounts take on disk.</summary>
    public static long Size(IEnumerable<string> ids, Folders f)
    {
        long n = 0;
        foreach (var id in ids)
            foreach (var file in FilesOf(id, f))
                try { n += new FileInfo(file).Length; } catch { }
        return n;
    }

    /// <summary>
    /// Deletes what the app keeps for these accounts: the files (each through <see cref="Paths.NoLink"/>), then the folders that are
    /// left empty. The caller takes them out of accounts.json. Returns how many files went and the ids that still have a file left.
    /// </summary>
    public static (int Deleted, List<string> Left) Clean(IEnumerable<string> ids, Folders f)
    {
        var deleted = 0;
        var left = new List<string>();
        foreach (var id in ids.Where(SteamIds.IsId64).ToList())
        {
            foreach (var file in FilesOf(id, f).ToList())
                try { File.Delete(Paths.NoLink(file, f.Top)); deleted++; } catch { }
            foreach (var dir in new[] { Path.Combine(f.ConfigBackups, SteamIds.Id32(id)), Path.Combine(f.ProfileSnapshots, id) }) DropEmpty(dir);
            if (FilesOf(id, f).Any()) left.Add(id);
        }
        return (deleted, left);
    }

    /// <summary>The folder and its sub-folders, from the bottom up, when they have nothing left. A link is never followed nor removed.</summary>
    static void DropEmpty(string dir)
    {
        if (!Directory.Exists(dir) || Paths.IsLink(dir)) return;
        foreach (var sub in Directory.GetDirectories(dir)) DropEmpty(sub);
        try { if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); } catch { }
    }

    /// <summary>The part of the Accounts title's line: "No longer in Steam on this PC: 3 accounts (12 MB)".</summary>
    public static string Text(int n, long bytes) =>
        n == 0 ? "" : bytes > 0
            ? Loc.F("No longer in Steam on this PC: {0} ({1})", Fmt.Count(n, "account"), DataMeter.Text(bytes))
            : Loc.F("No longer in Steam on this PC: {0}", Fmt.Count(n, "account"));

    /// <summary>The question before Clean up: who, what goes and what stays.</summary>
    public static string AskText(IReadOnlyList<string> names, long bytes)
    {
        var shown = string.Join(", ", names.Take(8)) + (names.Count > 8 ? Loc.F(" and {0} more", names.Count - 8) : "");
        return Loc.F("Delete what the app keeps for {0}: {1}?", Fmt.Count(names.Count, "account"), shown) + "\n\n"
            + Loc.F("Notes, tags, Steam pictures, config backups, profile copies and saved sign-ins go ({0}). Steam and its files are not touched. This can't be undone.", DataMeter.Text(bytes));
    }
}
