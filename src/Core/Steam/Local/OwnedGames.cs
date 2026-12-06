using System.Globalization;
using System.Net.Http;
using System.Text.Json;

namespace SRT.Core;

/// <summary>A game of the account, for the Idle and Achievements lists.</summary>
public sealed class OwnedGame
{
    public uint AppId { get; init; }
    public string Name { get; set; }
    /// <summary>Total minutes played, as Steam counts them (null when the source doesn't say).</summary>
    public int? Minutes { get; set; }
    public bool Installed { get; set; }
    /// <summary>"api" (Steam Web API), "local" (this PC's Steam files) or both.</summary>
    public string Source { get; set; }
    /// <summary>Last played, Unix seconds (0 = never or unknown).</summary>
    public long LastPlayed { get; set; }
}

/// <summary>
/// The account's games from two places, merged: the Steam Web API with the key you put in Settings (every game, with names and
/// hours), and this PC's Steam files without any key (installed games by their appmanifest, and every game the account ran here
/// from its localconfig.vdf, named when it is installed). Reading only: nothing is written to Steam's files.
/// </summary>
public static class OwnedGames
{
    /// <summary>The Web API address for an account's games (names and free games included). The key travels in the query, as Steam asks.</summary>
    public static string ApiUrl(string key, string steamId64) =>
        "https://api.steampowered.com/IPlayerService/GetOwnedGames/v1/?key=" + Uri.EscapeDataString(key.Trim()) + "&steamid=" + Uri.EscapeDataString(steamId64)
        + "&include_appinfo=1&include_played_free_games=1&format=json";

    /// <summary>Steam's answer as games, or null when it isn't one (a private profile answers with an empty "response").</summary>
    public static List<OwnedGame> ParseApi(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
            if (!doc.RootElement.TryGetProperty("response", out var r) || r.ValueKind != JsonValueKind.Object) return null;
            if (!r.TryGetProperty("games", out var games) || games.ValueKind != JsonValueKind.Array) return new List<OwnedGame>();
            var list = new List<OwnedGame>();
            foreach (var g in games.EnumerateArray())
            {
                if (!g.TryGetProperty("appid", out var id) || !id.TryGetUInt32(out var appId) || appId == 0) continue;
                list.Add(new OwnedGame
                {
                    AppId = appId,
                    Name = g.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? Steam.Visible(n.GetString()) : null,
                    Minutes = g.TryGetProperty("playtime_forever", out var m) && m.TryGetInt32(out var min) ? min : null,
                    LastPlayed = g.TryGetProperty("rtime_last_played", out var lp) && lp.TryGetInt64(out var t) ? t : 0,
                    Source = "api",
                });
            }
            return list;
        }
        catch (JsonException) { return null; }
    }

    public static async Task<List<OwnedGame>> FromApi(string key, string steamId64, HttpClient http, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(key) || !SteamIds.IsId64(steamId64)) return null;
        using var res = await http.GetAsync(ApiUrl(key, steamId64), ct).ConfigureAwait(false);
        if ((int)res.StatusCode is 401 or 403) throw new InvalidOperationException("Steam refused the Web API key (Settings > Steam).");
        res.EnsureSuccessStatusCode();
        var games = ParseApi(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        return games ?? throw new InvalidDataException("Steam's answer with the games didn't read.");
    }

    /// <summary>Steam's library folders (its own first), from libraryfolders.vdf.</summary>
    public static List<string> Libraries(string steamDir, string libraryFoldersVdf)
    {
        var libs = new List<string> { steamDir };
        try
        {
            foreach (var (_, v) in VdfNode.Parse(libraryFoldersVdf ?? "").Child("libraryfolders")?.Items ?? new())
                // Only paths with a drive letter: a \\server\share written there would be reached out to, as admin (Steam.OnThisPc)
                if (v is VdfNode n && n.Get("path") is string p && Steam.OnThisPc(p) && !libs.Contains(p, StringComparer.OrdinalIgnoreCase)) libs.Add(p);
        }
        catch { }
        return libs;
    }

    /// <summary>An appmanifest_&lt;id&gt;.acf as a game (installed), or null.</summary>
    public static OwnedGame ParseManifest(string acf)
    {
        try
        {
            var st = VdfNode.Parse(acf ?? "").Child("AppState");
            if (st == null || !uint.TryParse(st.Get("appid"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id == 0) return null;
            return new OwnedGame { AppId = id, Name = Steam.Visible(st.Get("name")), Installed = true, Source = "local" };
        }
        catch { return null; }
    }

    /// <summary>
    /// The games an account ran on this PC, from its localconfig.vdf (UserLocalConfigStore > Software > Valve > Steam > apps), with
    /// minutes when Steam keeps them there ("Playtime") and the last time played ("LastPlayed"). No names: the file has none.
    /// </summary>
    public static List<OwnedGame> ParseLocalConfig(string localConfigVdf)
    {
        var list = new List<OwnedGame>();
        try
        {
            var apps = VdfNode.Parse(localConfigVdf ?? "").At(new[] { "UserLocalConfigStore", "Software", "Valve", "Steam", "apps" });
            foreach (var (k, v) in apps?.Items ?? new())
            {
                if (v is not VdfNode n || !uint.TryParse(k, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id == 0) continue;
                list.Add(new OwnedGame
                {
                    AppId = id,
                    Minutes = int.TryParse(n.Get("Playtime"), NumberStyles.None, CultureInfo.InvariantCulture, out var m) ? m : null,
                    LastPlayed = long.TryParse(n.Get("LastPlayed"), NumberStyles.None, CultureInfo.InvariantCulture, out var t) ? t : 0,
                    Source = "local",
                });
            }
        }
        catch { }
        return list;
    }

    /// <summary>
    /// The local list for an account: installed games, plus the ones its localconfig.vdf lists. Games known only by number get no
    /// name (the page shows "App 12345" and the Web API fills it in when there is a key). Tools that aren't games are left out:
    /// Steam's own redistributables (228980) and anything the manifests name "Steamworks Common Redistributables".
    /// </summary>
    public static List<OwnedGame> FromLocal(string steamDir, string steamId64)
    {
        if (string.IsNullOrEmpty(steamDir) || !Directory.Exists(steamDir)) return new();
        string Read(string p) { try { return File.Exists(p) ? File.ReadAllText(p) : null; } catch { return null; } }
        // Idle and Achievements read this on each visit: with a library of hundreds of thousands, the localconfig.vdf alone took
        // seconds. The files' names, sizes and times say whether anything changed; when nothing did, the last reading is given again.
        var libs = Libraries(steamDir, Read(Path.Combine(steamDir, "steamapps", "libraryfolders.vdf")));
        var manifests = new List<FileInfo>();
        var stamp = new System.Text.StringBuilder();
        foreach (var lib in libs)
        {
            try
            {
                foreach (var fi in new DirectoryInfo(Path.Combine(lib, "steamapps")).EnumerateFiles("appmanifest_*.acf"))
                {
                    manifests.Add(fi);
                    stamp.Append(fi.FullName).Append('|').Append(fi.Length).Append('|').Append(fi.LastWriteTimeUtc.Ticks).Append('\n');
                }
            }
            catch { }
        }
        var config = SteamIds.Id32(steamId64) is string id32 ? Path.Combine(steamDir, "userdata", id32, "config", "localconfig.vdf") : null;
        var cfg = config != null ? new FileInfo(config) : null;
        if (cfg?.Exists == true) stamp.Append(cfg.FullName).Append('|').Append(cfg.Length).Append('|').Append(cfg.LastWriteTimeUtc.Ticks);
        var key = Path.GetFullPath(steamDir) + "\n" + steamId64;
        var now = stamp.ToString();
        lock (Last)
            if (Last.Key == key && Last.Stamp == now && Last.Games != null) return Last.Games;
        var installed = new List<OwnedGame>();
        foreach (var f in manifests) if (ParseManifest(Read(f.FullName)) is OwnedGame g) installed.Add(g);
        var local = config != null ? ParseLocalConfig(Read(config)) : new();
        var games = Merge(installed, local);
        lock (Last) (Last.Key, Last.Stamp, Last.Games) = (key, now, games);
        return games;
    }

    /// <summary>The last reading of <see cref="FromLocal"/>: for which Steam and account, the files' stamp, and the games.</summary>
    sealed class Reading { public string Key, Stamp; public List<OwnedGame> Games; }
    static readonly Reading Last = new();

    /// <summary>Steam's tools that show up as apps but aren't games to idle.</summary>
    public static bool IsTool(OwnedGame g) => g.AppId == 228980 || (g.Name ?? "").Contains("Redistributable", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Merges lists of the same account: one entry per game; the first non-empty name wins (pass the Web API first), the larger
    /// minutes, installed if any says so. Sorted by name, games without one at the end by number.
    /// </summary>
    public static List<OwnedGame> Merge(params IEnumerable<OwnedGame>[] lists)
    {
        var by = new Dictionary<uint, OwnedGame>();
        foreach (var list in lists)
            foreach (var g in list ?? Enumerable.Empty<OwnedGame>())
            {
                if (IsTool(g)) continue;
                if (!by.TryGetValue(g.AppId, out var have))
                {
                    by[g.AppId] = new OwnedGame { AppId = g.AppId, Name = g.Name, Minutes = g.Minutes, Installed = g.Installed, Source = g.Source, LastPlayed = g.LastPlayed };
                    continue;
                }
                if (string.IsNullOrWhiteSpace(have.Name)) have.Name = g.Name;
                if (g.Minutes is int m && (have.Minutes ?? -1) < m) have.Minutes = m;
                have.Installed |= g.Installed;
                have.LastPlayed = Math.Max(have.LastPlayed, g.LastPlayed);
                if (have.Source != g.Source && !have.Source.Contains(g.Source)) have.Source += "+" + g.Source;
            }
        return by.Values.OrderBy(g => string.IsNullOrWhiteSpace(g.Name) ? 1 : 0).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(g => g.AppId).ToList();
    }

    /// <summary>What the list shows for a game without a name.</summary>
    public static string Shown(OwnedGame g) => string.IsNullOrWhiteSpace(g.Name) ? "App " + g.AppId.ToString(CultureInfo.InvariantCulture) : g.Name;
}
