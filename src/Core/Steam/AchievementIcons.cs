using System.Globalization;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace SRT.Core;

public static partial class Steam
{
    // ------------------------------------------------------------ Achievement pictures (the Achievements page)

    /// <summary>The largest achievement picture read (Steam's are 64 x 64 jpg, a few KB).</summary>
    public const int MaxAchievementIcon = 256 * 1024;

    static readonly Regex AchievementIconFile = new(@"^[A-Za-z0-9_-]{1,64}\.(jpg|jpeg|png)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// Where Steam keeps a game's achievement picture: the file name comes from the game's stats schema on this PC
    /// (AchievementState.Icon and IconGray). Null when there is no game or the name isn't a plain picture file (no folders, no query).
    /// </summary>
    public static string AchievementIconUrl(uint appId, string file) =>
        appId == 0 || string.IsNullOrEmpty(file) || !AchievementIconFile.IsMatch(file) ? null
        : "https://cdn.steamstatic.com/steamcommunity/public/images/apps/" + appId.ToString(CultureInfo.InvariantCulture) + "/" + file;

    /// <summary>An achievement picture from Steam's CDN (no cookies, no key), at most <see cref="MaxAchievementIcon"/>. Null when it
    /// isn't Steam's or isn't there.</summary>
    public static async Task<byte[]> DownloadAchievementIcon(string url, CancellationToken ct = default)
    {
        if (!AvatarUrl(url)) return null;
        using var r = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!r.IsSuccessStatusCode || r.Content.Headers.ContentLength > MaxAchievementIcon) return null;
        await using var s = await r.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buf = new byte[16 * 1024];
        int n;
        while ((n = await s.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
        {
            if (ms.Length + n > MaxAchievementIcon) return null;
            ms.Write(buf, 0, n);
        }
        return ms.Length > 0 ? ms.ToArray() : null;
    }
}
