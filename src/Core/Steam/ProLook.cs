using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SRT.Core;

// ------------------------------------------------------------ Pro players' crosshairs and viewmodels
//
// A short list, written by hand: each crosshair code and viewmodel as the player used it in a recent match, and the day of that match.
// Only the player's public name; no photos, team names or logos. A player who asks to be left out leaves the list in the next
// version. Nothing here is read from a website while the app runs.

/// <summary>CS2's viewmodel position: <c>viewmodel_fov</c> and the three offsets.</summary>
public sealed record ProViewmodel(double Fov, double X, double Y, double Z);

/// <summary>
/// A pro player's look: their crosshair code and their viewmodel (null: not known, the account keeps its own), as they used them,
/// as of <paramref name="Seen"/> (yyyy-MM-dd: the match or post they were seen in).
/// </summary>
public sealed record ProPlayer(string Nick, string Code, ProViewmodel Viewmodel, string Seen);

public static class ProLook
{
    /// <summary>The players, in the order the Crosshairs page shows them.</summary>
    public static readonly IReadOnlyList<ProPlayer> All = new ProPlayer[]
    {
        new("Aleksib", "CSDcomrJBKpqwRGP3676xoNKTGhHdCOaZ6xY5v5wUQHzyD", new(68, 2.5, 0, -1.5), "2026-12-13"),
        new("apEX", "CSssh7Eq7kTu7WGZrLuXeiHKnYBeYVafwmHrO5YROAh3HB", new(60, 2, 2, -2), "2026-12-11"),
        new("b1t", "CSqvLJtn4UrvzStpGJP9PjwVCYhsA44tkbwDWbeiLZKGhF", new(68, 2.5, 0, -1.5), "2026-12-13"),
        new("blameF", "CSpyvNTU8n7XfDtwjWvk9Hk96GisAXu5XOedd74EXvGZ2c", new(68, 2.5, 0, -1.5), "2026-11-19"),
        new("donk", "CSGNEeqn4GjWExbuYBxJPx5DsYYqONGV7S3jWGvCB6zeGG", new(68, 2.5, 0, -1.5), "2026-12-11"),
        new("EliGE", "CSCB5iAWxudyYWuvJQcdj2sf6OXesJSQ9MFzthpzpN2Nym", new(68, 1, 2, -1), "2026-11-30"),
        new("frozen", "CSaAsoy9DT4B5riyhSW3nbE7EfjF5ib5psc4LDd7byXdxJ", new(68, 2.5, 0, -1.5), "2026-11-26"),
        new("iM", "CSMtHicLQD56yYJJcoQVZMkHKJzBEFPOGqk2ZEvtnRhjyE", new(60, 0, 0, -2), "2026-12-13"),
        new("Jimpphat", "CSyPyLOSGxNCKGoH6EyOL4dYAtZsPLBdQtMycWzFfSjdrf", new(68, 2.5, 0, -1.5), "2026-12-06"),
        new("jL", "CSrSUSeb4VSYxmNKG64hKYC2nXKyi8mreHXdMYwcyiL5TV", new(68, 2.5, 2, -2), "2026-10-31"),
        new("karrigan", "CSeCp9XMQKXwce9Qh7kx6qMFeihKGPL5Qi6saXsfxtqpzA", new(68, 2.5, 0, -1.5), "2026-12-05"),
        new("KSCERATO", "CSOAprQvZsK5zjXAaEp5AV89v46yhxWzYZYwtumE8WnO6O", new(68, 2.5, 0, -1.5), "2026-12-13"),
        new("m0NESY", "CSAEKdatyxyWi78fN5TjTKEMyJ3P59VHNqrVAW7yuKT4PF", new(68, 2.5, 0, -1.5), "2026-12-05"),
        new("Magisk", "CStpcHaaJM5VVJk39iLJwPEyJf5zwouYZPnV3cBoQONEJf", new(68, 2.5, 0, -1.5), "2026-11-25"),
        new("NiKo", "CSwXddhGqBrC2XxYXWX3zbDnCz8e3MnDOyhaN7XKRe3Wab", new(68, 2.5, 0, -1.5), "2026-12-05"),
        new("ropz", "CSUxjvBKxbaTKG5sfdufqzDvzeAiaTuveQmT6XFOvWmvAc", new(68, 2.5, 0, -1.5), "2026-12-11"),
        new("sh1ro", "CSBxKrcaLUVjhUmOKLuKNiNL9ZnKVo475iaKFOGKEDDO3Z", new(68, 2.5, 0, -2), "2026-12-11"),
        new("siuhy", "CSxNamNvNf6tEfJchwOidtyr3NLKVvYy8tVBUpfvtmafVP", new(68, 2.5, 0, -1.5), "2026-12-04"),
        new("torzsi", "CSM9yeif5somwBWXz5xPknj5SjSSH6vKEODqo6d4eWmv9A", new(68, 2.5, 2, -2), "2026-12-06"),
        new("Twistzz", "CSFscmuTV5hDEztsry8cLXjfXSBRvkpYSpTFAnYxUrz4Qh", new(68, 2.5, 0, -1.5), "2026-11-26"),
        new("w0nderful", "CSnT6DSQpJDMBmnvrYd9iphetWCeFmhOGR8swTymaGSTBa", new(68, 2.5, 0, -1.5), "2026-12-13"),
        new("XANTARES", "CSbTEaGDR5GhNAifhXfx8dnavVdRCvsLSCeTDvSS8ndJQE", new(60, 1, 1, -1), "2026-12-06"),
        new("YEKINDAR", "CS8HQyFqkQbOCTdaOQ9c2Adkh6hK3JN6UoKwiEUnJ4XsbW", new(65, -0.5, 1, -2), "2026-12-13"),
    };

    /// <summary>The viewmodel's keys in the user convars (the hand, the preset and the bob are left as the account has them).</summary>
    public static readonly string[] ViewmodelKeys = { "viewmodel_fov", "viewmodel_offset_x", "viewmodel_offset_y", "viewmodel_offset_z" };

    public static bool IsViewmodelKey(string k) => ViewmodelKeys.Contains(k, StringComparer.OrdinalIgnoreCase);

    /// <summary>What a pro look sets, and what the sync keeps on an account that has one: the crosshair and the viewmodel.</summary>
    public static bool IsLookKey(string k) => Cs2Config.IsCrosshairKey(k) || IsViewmodelKey(k);

    /// <summary>The range CS2 takes for each viewmodel key (outside it the game clamps the value).</summary>
    public const double FovMin = 54, FovMax = 68, OffsetXMax = 2.5, OffsetMax = 2;

    public static ProPlayer Find(string nick) => All.FirstOrDefault(p => string.Equals(p.Nick, nick, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The player an account gets: the same one every time for the same account (SHA-256 of its SteamID64, not a hash that changes
    /// with each run), different ones across accounts.
    /// </summary>
    public static ProPlayer Pick(string steamId64, IReadOnlyList<ProPlayer> from = null)
    {
        from ??= All;
        if (from.Count == 0 || string.IsNullOrEmpty(steamId64)) return null;
        var h = SHA256.HashData(Encoding.UTF8.GetBytes("pro-look:" + steamId64));
        return from[(int)(BitConverter.ToUInt64(h, 0) % (ulong)from.Count)];
    }

    /// <summary>How a new account's pro is picked (settings.json ConfigProPick): at random, one the others don't have yet, one of the
    /// starred ones, or always the same one ("pro:" and the name).</summary>
    public const string PickRandom = "random", PickDifferent = "different", PickFavourites = "favourites", PickAlways = "pro:";

    /// <summary>
    /// The pro a new account gets, by <paramref name="mode"/>. <paramref name="inUse"/>: the pros the accounts on this PC have now
    /// ("different" picks among the ones used least); <paramref name="favourites"/>: the starred ones ("favourites", all when none).
    /// The same account gets the same one for the same state, so the tests and a second look give the same answer.
    /// </summary>
    public static ProPlayer Choose(string mode, string steamId64, IEnumerable<string> inUse = null, IEnumerable<string> favourites = null)
    {
        if (mode != null && mode.StartsWith(PickAlways, StringComparison.Ordinal) && Find(mode[PickAlways.Length..]) is ProPlayer always) return always;
        if (mode == PickFavourites)
        {
            var fav = (favourites ?? Enumerable.Empty<string>()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var list = All.Where(p => fav.Contains(p.Nick)).ToList();
            return Pick(steamId64, list.Count > 0 ? list : All);
        }
        if (mode == PickDifferent)
        {
            var used = (inUse ?? Enumerable.Empty<string>()).GroupBy(n => n, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
            var least = All.Min(p => used.GetValueOrDefault(p.Nick));
            return Pick(steamId64, All.Where(p => used.GetValueOrDefault(p.Nick) == least).ToList());
        }
        return Pick(steamId64);
    }

    /// <summary>
    /// "Another pro player's look" on an account: never the one it has (<paramref name="current"/>), drawn again each click
    /// (<paramref name="salt"/>: the time by default; a test passes its own).
    /// </summary>
    public static ProPlayer Another(string steamId64, string current, string salt = null) =>
        Pick(steamId64 + "|" + current + "|" + (salt ?? DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture)),
            All.Where(p => !string.Equals(p.Nick, current, StringComparison.OrdinalIgnoreCase)).ToList());

    /// <summary>A number the way CS2 writes it: a dot, never a comma, whatever the PC's language.</summary>
    public static string Num(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>"FOV 68 · 2.5 / 0 / -1.5" (null without a viewmodel).</summary>
    public static string ViewmodelText(ProViewmodel v) => v == null ? null : $"FOV {Num(v.Fov)} · {Num(v.X)} / {Num(v.Y)} / {Num(v.Z)}";

    /// <summary>The viewmodel inside the range CS2 takes.</summary>
    public static ProViewmodel Clamp(ProViewmodel v) => v == null ? null : new(Math.Clamp(v.Fov, FovMin, FovMax),
        Math.Clamp(v.X, -OffsetXMax, OffsetXMax), Math.Clamp(v.Y, -OffsetMax, OffsetMax), Math.Clamp(v.Z, -OffsetMax, OffsetMax));

    /// <summary>The user convars of an account with no such file yet: CS2 uses its defaults for every key that isn't in it.</summary>
    public const string EmptyConvars = "\"config\"\r\n{\r\n\t\"convars\"\r\n\t{\r\n\t}\r\n}\r\n";

    /// <summary>
    /// The account's user convars with the player's crosshair and viewmodel put in, and nothing else changed; a file with only them
    /// when the account has none. Null when the code isn't one or the file isn't one this parser keeps exactly.
    /// </summary>
    public static string Apply(string convars, ProPlayer p)
    {
        if (p == null || !CrosshairCode.TryDecode(p.Code, out var x)) return null;
        if (CrosshairCode.Apply(convars ?? EmptyConvars, x) is not string put) return null;
        if (Clamp(p.Viewmodel) is not ProViewmodel v) return put;
        var root = Vcfg.Parse(put);
        if (root.Child("config")?.Child("convars") is not VdfNode d) return null;
        // every line of a key goes (a file edited by hand can have one twice, and the last one is the one read), then one of each
        d.Items.RemoveAll(i => i.Value is string && IsViewmodelKey(i.Key));
        d.Items.Add(new("viewmodel_fov", Num(v.Fov)));
        d.Items.Add(new("viewmodel_offset_x", Num(v.X)));
        d.Items.Add(new("viewmodel_offset_y", Num(v.Y)));
        d.Items.Add(new("viewmodel_offset_z", Num(v.Z)));
        return Cs2Config.Crlf(Vcfg.Write(root));
    }

    /// <summary>
    /// A sync's user convars for an account with a pro look, or from one: the crosshair and viewmodel stay as the target has them (none
    /// when it has no file), the rest as the sync made it. Null when a file isn't one this parser keeps exactly.
    /// </summary>
    public static string KeepLook(string merged, string target)
    {
        if (merged == null) return null;
        if (!Vcfg.RoundTrips(merged) || (target != null && !Vcfg.RoundTrips(target))) return null;
        var root = Vcfg.Parse(merged);
        if (root.Child("config")?.Child("convars") is not VdfNode d) return null;
        d.Items.RemoveAll(i => i.Value is string && IsLookKey(i.Key));
        if (target != null && Vcfg.Parse(target).Child("config")?.Child("convars") is VdfNode t)
            foreach (var (k, v) in t.Items) if (v is string s && IsLookKey(k)) d.Items.Add(new(k, s));
        return Cs2Config.Crlf(Vcfg.Write(root));
    }

    /// <summary>
    /// The pro whose crosshair and viewmodel an account's user convars have now (null: none), as after an Undo or a restore: the file
    /// says whose look it is, so donk, then ropz, then Undo is donk again.
    /// </summary>
    public static ProPlayer Match(string convars, string prefer = null)
    {
        if (convars == null) return null;
        // the crosshair says whose it is (a Copy of game settings may have changed the viewmodel since); two pros with the same
        // crosshair: the one the account had, else the one whose viewmodel it has too
        var same = All.Where(p => HasCrosshairOf(convars, p)).ToList();
        return same.FirstOrDefault(p => string.Equals(p.Nick, prefer, StringComparison.OrdinalIgnoreCase))
            ?? same.FirstOrDefault(p => Apply(convars, p) is string put && Cs2Config.SameSettings(CfgPart.Convars, put, convars))
            ?? same.FirstOrDefault();
    }

    /// <summary>
    /// The account's user convars have this pro's crosshair: the crosshair read from the file, as a code, is the pro's. Read, not
    /// compared as text: CS2 saves the switches as "true"/"false" and the numbers as "2.000000" where the app wrote "1" and "2".
    /// </summary>
    public static bool HasCrosshairOf(string convars, ProPlayer p) =>
        convars != null && p != null && CrosshairCode.ToCurrent(p.Code) is string want
        && Cs2Config.Flatten(convars, CfgPart.Convars) is { } m && CrosshairCode.FromConvars(m) is ShareCrosshair x && CrosshairCode.Encode(x) == want;

    /// <summary>The day the player was seen with it, "11 Dec 2026" in the app's language (null when the date isn't one).</summary>
    public static string SeenDate(ProPlayer p, CultureInfo culture = null) =>
        DateTime.TryParseExact(p?.Seen, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.ToString("d MMM yyyy", culture ?? CultureInfo.InvariantCulture) : null;
}
