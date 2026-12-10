using System.Text.RegularExpressions;

namespace SRT.Core;

/// <summary>Matching flagged players to the names a server shares, and reading a Steam profile link.</summary>
public static class PlayerMatch
{
    static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);
    // The number ends the link's part (a digit more after it is another person's SteamID cut short, not this one)
    static readonly Regex ProfileUrl = new(@"steamcommunity\.com/profiles/(" + SteamIds.Id64Pattern + @")(?!\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    static readonly Regex VanityUrl = new(@"steamcommunity\.com/id/([A-Za-z0-9_-]{2,32})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    static readonly Regex VanityName = new(@"^[A-Za-z0-9_-]{2,32}$", RegexOptions.Compiled);

    /// <summary>Same name for A2S: trimmed, spaces collapsed, case ignored. Anyone can pick the same name.</summary>
    public static bool SameName(string a, string b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        return string.Equals(Norm(a), Norm(b), StringComparison.OrdinalIgnoreCase);
    }

    static string Norm(string s) => Spaces.Replace(s.Trim(), " ");

    /// <summary>
    /// A player's name from a server (A2S) or a Steam profile, or a flag's label, as the app keeps and shows it: without the characters
    /// that turn text around or hide it (RLO, RLI, zero width, the tag characters above U+FFFF), control characters and line breaks as
    /// a space, trimmed. A name that was only such characters is "?", so it still shows and can be flagged. Null stays null.
    /// </summary>
    public static string CleanName(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        var t = PlainText.Strip(s).Trim();
        return t.Length == 0 && s.Trim().Length > 0 ? "?" : t;
    }

    /// <summary>
    /// The flags by name, built once per change of the list: each player on a server is one look-up, not a <see cref="SameName"/>
    /// against every flag (with 20 000 flags, the rows of 500 servers took close to a minute on the UI thread). The same answer as the
    /// first item in <paramref name="items"/> with a name that <see cref="SameName"/> matches: the first one wins a name two items share.
    /// </summary>
    public static Dictionary<string, T> Index<T>(IEnumerable<T> items, Func<T, IEnumerable<string>> names) where T : class
    {
        var map = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            if (item == null) continue;
            foreach (var n in names(item))
                if (!string.IsNullOrWhiteSpace(n)) map.TryAdd(Norm(n), item);
        }
        return map;
    }

    /// <summary>The item <see cref="Index"/> has for <paramref name="playerName"/>, or null.</summary>
    public static T Find<T>(Dictionary<string, T> index, string playerName) where T : class =>
        index == null || string.IsNullOrWhiteSpace(playerName) ? null : index.GetValueOrDefault(Norm(playerName));

    /// <summary>A SteamID64, a /profiles/ link, a /id/ link or a bare custom URL name (with a letter, so a typo'd number isn't one). Returns (steamId, vanity); both null if it isn't one.</summary>
    public static (string SteamId, string Vanity) ParseProfile(string input)
    {
        var t = (input ?? "").Trim();
        if (t.Length == 0) return (null, null);
        if (SteamIds.IsId64(t)) return (t, null);
        if (ProfileUrl.Match(t) is { Success: true } p && SteamIds.IsId64(p.Groups[1].Value)) return (p.Groups[1].Value, null);
        if (VanityUrl.Match(t) is { Success: true } v) return (null, v.Groups[1].Value);
        if (!t.Contains('/') && !t.Contains('.') && VanityName.IsMatch(t) && t.Any(char.IsLetter)) return (null, t);
        return (null, null);
    }

    /// <summary>"203.0.113.10:27015" from the profile's game server, if it's a plain IPv4:port.</summary>
    public static string ServerKey(string gameServerIp)
    {
        var m = Regex.Match(gameServerIp ?? "", @"^(\d{1,3}(?:\.\d{1,3}){3}):(\d{1,5})$");
        return m.Success ? $"{m.Groups[1].Value}:{int.Parse(m.Groups[2].Value)}" : null;
    }
}
