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
    /// <summary>The account that installed it on this PC (the appmanifest's LastOwner, a SteamID64), when the manifest says.</summary>
    public string InstalledBy { get; set; }
    /// <summary>"steam" (the library helper), "api" (Steam Web API), "local" (this PC's Steam files), or several.</summary>
    public string Source { get; set; }
    /// <summary>Last played, Unix seconds (0 = never or unknown).</summary>
    public long LastPlayed { get; set; }
}

/// <summary>
/// The account's games. The Idle and Achievements lists come from ForAccount:
/// the library Steam itself says the signed-in account owns (<see cref="SteamLibrary"/>, installed or not), with the hours and last
/// played of the account's localconfig.vdf and the installed mark of the appmanifests. Without Steam, <see cref="FromLocal"/> gives
/// what this PC's files say of that account alone. The Steam Web API (a key in Settings) reads the same list from Steam's servers.
/// Reading only: nothing is written to Steam's files.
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
            var owner = st.Get("LastOwner");
            return new OwnedGame { AppId = id, Name = Steam.Visible(st.Get("name")), Installed = true, InstalledBy = SteamIds.IsId64(owner) ? owner : null, Source = "local" };
        }
        catch { return null; }
    }

    /// <summary>
    /// The games an account ran on this PC, from its localconfig.vdf (UserLocalConfigStore > Software > Valve > Steam > apps), with
    /// minutes when Steam keeps them there ("Playtime") and the last time played ("LastPlayed"). No names: the file has none.
    /// Steam also writes LastPlayed when a game is installed, so it counts only with minutes played: a game installed and never
    /// played says never.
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
                int? minutes = int.TryParse(n.Get("Playtime"), NumberStyles.None, CultureInfo.InvariantCulture, out var m) ? m : null;
                list.Add(new OwnedGame
                {
                    AppId = id,
                    Minutes = minutes,
                    LastPlayed = minutes > 0 && long.TryParse(n.Get("LastPlayed"), NumberStyles.None, CultureInfo.InvariantCulture, out var t) ? t : 0,
                    Source = "local",
                });
            }
        }
        catch { }
        return list;
    }

    static string ReadText(string p) { try { return File.Exists(p) ? File.ReadAllText(p) : null; } catch { return null; } }

    /// <summary>Every game installed on this PC, by any account (its appmanifest in each Steam library).</summary>
    public static List<OwnedGame> Installed(string steamDir)
    {
        var installed = new List<OwnedGame>();
        if (string.IsNullOrEmpty(steamDir) || !Directory.Exists(steamDir)) return installed;
        foreach (var lib in Libraries(steamDir, ReadText(Path.Combine(steamDir, "steamapps", "libraryfolders.vdf"))))
        {
            string[] files;
            try { files = Directory.GetFiles(Path.Combine(lib, "steamapps"), "appmanifest_*.acf"); } catch { continue; }
            foreach (var f in files) if (ParseManifest(ReadText(f)) is OwnedGame g) installed.Add(g);
        }
        return installed;
    }

    /// <summary>The games the account's localconfig.vdf lists (what it ran), with minutes and last played. Empty without an account.</summary>
    public static List<OwnedGame> Played(string steamDir, string steamId64) =>
        !string.IsNullOrEmpty(steamDir) && SteamIds.Id32(steamId64) is string id32
            ? ParseLocalConfig(ReadText(Path.Combine(steamDir, "userdata", id32, "config", "localconfig.vdf"))) : new();

    /// <summary>
    /// The list for an account without Steam's word (Steam closed, or the library couldn't be read): the games its localconfig.vdf lists,
    /// plus the ones it installed itself (the appmanifest's LastOwner). Never a game installed by another account; nothing without an
    /// account. Games known only by number get no name (the page shows "App 12345"). Tools that aren't games are left out.
    /// </summary>
    public static List<OwnedGame> FromLocal(string steamDir, string steamId64)
    {
        if (string.IsNullOrEmpty(steamDir) || !Directory.Exists(steamDir) || !SteamIds.IsId64(steamId64)) return new();
        return Merge(Installed(steamDir).Where(g => g.InstalledBy == steamId64), Played(steamDir, steamId64));
    }

    /// <summary>
    /// The Idle and Achievements list: every game of <paramref name="library"/> (what Steam says the signed-in account owns), named by it,
    /// with the account's minutes and last played (<paramref name="played"/>, its localconfig.vdf) and installed when an appmanifest on
    /// this PC has it (whoever installed it: the files are there for this account too). A game of package 0, which Steam says every
    /// account owns, stays only when the account ran it or installed it itself. Nothing comes from the other two lists alone.
    /// </summary>
    public static List<OwnedGame> ForAccount(IEnumerable<LibraryApp> library, string steamId64, IEnumerable<OwnedGame> played, IEnumerable<OwnedGame> installed)
    {
        var ran = (played ?? []).GroupBy(g => g.AppId).ToDictionary(g => g.Key, g => g.First());
        var disk = (installed ?? []).GroupBy(g => g.AppId).ToDictionary(g => g.Key, g => g.ToList());
        var list = new List<OwnedGame>();
        foreach (var a in library ?? [])
        {
            if (a == null || a.AppId == 0) continue;
            ran.TryGetValue(a.AppId, out var r);
            disk.TryGetValue(a.AppId, out var d);
            if (a.ForEveryone && r == null && d?.Any(x => x.InstalledBy == steamId64) != true) continue;
            list.Add(new OwnedGame
            {
                AppId = a.AppId, Name = string.IsNullOrWhiteSpace(a.Name) ? d?.FirstOrDefault()?.Name : a.Name, Minutes = r?.Minutes,
                LastPlayed = r?.LastPlayed ?? 0, Installed = d != null, InstalledBy = d?.FirstOrDefault()?.InstalledBy, Source = "steam",
            });
        }
        return Merge(list);
    }

    /// <summary>ForAccount with this PC's files: the account's localconfig.vdf and every appmanifest.</summary>
    public static List<OwnedGame> ForAccount(IEnumerable<LibraryApp> library, string steamDir, string steamId64) =>
        ForAccount(library, steamId64, Played(steamDir, steamId64), Installed(steamDir));

    /// <summary>
    /// The two lists say the same: the same games in the same order, each with the same name, minutes, last played and installed. Idle
    /// and Achievements read the library again every 30 s; a list that didn't change is kept, and a library of hundreds of thousands
    /// isn't sorted and drawn again each time.
    /// </summary>
    public static bool Same(IReadOnlyList<OwnedGame> a, IReadOnlyList<OwnedGame> b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a == null || b == null || a.Count != b.Count) return false;
        for (var i = 0; i < a.Count; i++)
        {
            var (x, y) = (a[i], b[i]);
            if (x == null || y == null || x.AppId != y.AppId || x.Name != y.Name || x.Minutes != y.Minutes || x.LastPlayed != y.LastPlayed
                || x.Installed != y.Installed || x.InstalledBy != y.InstalledBy) return false;
        }
        return true;
    }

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
                    by[g.AppId] = new OwnedGame { AppId = g.AppId, Name = g.Name, Minutes = g.Minutes, Installed = g.Installed, InstalledBy = g.InstalledBy, Source = g.Source, LastPlayed = g.LastPlayed };
                    continue;
                }
                if (string.IsNullOrWhiteSpace(have.Name)) have.Name = g.Name;
                have.InstalledBy ??= g.InstalledBy;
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
