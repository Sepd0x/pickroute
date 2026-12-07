using System.Globalization;
using System.Text.RegularExpressions;

namespace SRT.Core;

/// <summary>
/// Steam account ids. A SteamID64 (7656119…, 17 digits) is the id in loginusers.vdf, in profile links and in the app's file names;
/// the account id (id32) is the SteamID64 minus <see cref="Base"/>: Steam's userdata folder and the ActiveUser in the registry.
/// </summary>
public static class SteamIds
{
    public const long Base = 76561197960265728;

    static readonly Regex Id64 = new(@"^7656[0-9]{13}\z", RegexOptions.Compiled);

    /// <summary>
    /// A SteamID64 inside other text (profile links, the masks of the Log and Discord): the whole range up to 76561202255233023. Only
    /// "7656119…" missed the ids from 76561200000000000 on, which Steam hands out once its accounts pass about 2 billion.
    /// </summary>
    public const string Id64Pattern = @"76561[12]\d{11}";

    /// <summary>
    /// A real SteamID64: 17 ASCII digits, the base plus an account id of 1 to 2^32-1. Ids become file names (avatars, sign-ins) and
    /// parts of URLs, so nothing else gets through. The whole range <see cref="FromId32"/> makes, not only "7656119…".
    /// </summary>
    public static bool IsId64(string s) =>
        s != null && Id64.IsMatch(s) && long.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > Base && id - Base <= uint.MaxValue;

    /// <summary>Steam's userdata folder id (SteamID64 minus the base), or null.</summary>
    public static string Id32(string steamId64) =>
        long.TryParse(steamId64, out var id) && id > Base && id - Base <= uint.MaxValue ? (id - Base).ToString(CultureInfo.InvariantCulture) : null;

    /// <summary>The SteamID64 of an account id (ActiveUser).</summary>
    public static string FromId32(uint accountId) => (Base + accountId).ToString(CultureInfo.InvariantCulture);
}
