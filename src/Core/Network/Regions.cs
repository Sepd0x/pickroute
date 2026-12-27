using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace SRT.Core;

/// <summary>One Valve relay: where CS2 sends its pings and, through it, its game traffic.</summary>
public sealed record Relay(string Ip, int PortLo, int PortHi);

/// <summary>A point of presence in Valve's SDR list ("fra" = Frankfurt). Pops without relays are reached through others.</summary>
public sealed record Pop(string Code, string Desc, double Lon, double Lat, IReadOnlyList<Relay> Relays);

/// <summary>Valve's relay list for CS2, as read from the API or from the copy saved on disk.</summary>
public sealed class SdrConfig
{
    public long Revision { get; init; }
    public IReadOnlyList<Pop> Pops { get; init; } = Array.Empty<Pop>();
    public DateTime FetchedAt { get; init; }
    /// <summary>The API didn't answer: this is the last list saved on this PC.</summary>
    public bool FromCache { get; init; }
    /// <summary>Relays left out because their address isn't on the internet (this PC, a home or carrier network, multicast, broadcast).</summary>
    public int IgnoredRelays { get; init; }
    /// <summary>
    /// Pops with no relays of their own ("dsto", Datapacket Stockholm): nothing to ping or block, but CS2 can still put a match there
    /// through another relay. <see cref="Regions.Group"/> counts their codes in the city that has relays, so a match there is told.
    /// </summary>
    public IReadOnlyList<Pop> Unrelayed { get; init; } = Array.Empty<Pop>();
    /// <summary>
    /// Valve's typical ping between two pops ("typical_pings": gru-eze 28), by <see cref="LegKey"/>. The relay-to-pop leg of a route
    /// CS2 rates through a relay: it doesn't depend on your connection (CS2 measured gru to eze 28, gru to scl 53, as here).
    /// </summary>
    public IReadOnlyDictionary<string, int> Legs { get; init; } = new Dictionary<string, int>();

    /// <summary>The key of a pair of pops in <see cref="Legs"/>, the same both ways.</summary>
    public static string LegKey(string a, string b) => string.CompareOrdinal(a, b) <= 0 ? a + "|" + b : b + "|" + a;

    /// <summary>Valve's typical ping between two pops (null: not in its list).</summary>
    public int? Leg(string a, string b) => a == null || b == null ? null : a == b ? 0 : Legs.TryGetValue(LegKey(a, b), out var ms) ? ms : null;
}

/// <summary>
/// One region on the Regions page: a city, with every pop Valve has there (Frankfurt = "fra" + "dfra").
/// Turning a region off blocks all of them, so CS2 can't reach the city through a partner's relay either.
/// </summary>
/// <remarks>Unrelayed: the codes in <see cref="Codes"/> of pops with no relays of their own ("dsto"), only there to name a match.</remarks>
public sealed record RegionInfo(string Id, string City, string Area, string Country, string Continent, IReadOnlyList<string> Codes, IReadOnlyList<string> RelayIps,
    IReadOnlyList<string> Unrelayed = null);

/// <summary>
/// CS2 matchmaking (Premier, Competitive, Casual, Deathmatch, Wingman) picks a server by ping to Valve's relays (SDR).
/// A region whose relays cs2.exe can't reach counts as unreachable, so the game plays somewhere else.
/// Only cs2.exe and only those relay IPs are blocked: Steam, friends and community servers are never touched.
/// </summary>
public static class Regions
{
    public const string Url = "https://api.steampowered.com/ISteamApps/GetSDRConfig/v1/?appid=730";
    public static string CachePath => Paths.File("sdrconfig.json");

    public static readonly string[] ContinentOrder = { "Europe", "North America", "South America", "Asia", "Middle East", "Africa", "Oceania" };

    // ------------------------------------------------------------ The list

    /// <summary>
    /// Reads the API's JSON. Pops without relays stay out of <see cref="SdrConfig.Pops"/> (nothing to ping or block there) and go in
    /// <see cref="SdrConfig.Unrelayed"/>, only to name a match CS2 puts there. A relay whose address isn't on the
    /// internet (<see cref="PublicHosts.IsPublic"/>) is left out too: these addresses go into the firewall rule and the pings, and a
    /// list that isn't Valve's could otherwise block the router or the home network. A relay whose port_range isn't two ports in
    /// 1..65535, low first, is left out the same way (one bad relay never throws the whole list away), and so is a relay or a pop of the
    /// wrong type (a number for a relay, an address that isn't text); a desc or geo of the wrong type reads as missing.
    /// </summary>
    public static SdrConfig Parse(string json, DateTime fetchedAt, bool fromCache = false, RegionGame game = null)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("response", out var inner)) root = inner;   // the same JSON, wrapped, in case Valve moves it
        if (!root.TryGetProperty("pops", out var pops) || pops.ValueKind != JsonValueKind.Object) throw new InvalidDataException("No pops in the relay list");
        var list = new List<Pop>();
        var unrelayed = new List<Pop>();
        var ignored = 0;
        foreach (var p in pops.EnumerateObject())
        {
            if (p.Value.ValueKind != JsonValueKind.Object) continue;   // a pop that isn't an object has nothing to read
            var relays = new List<Relay>();
            if (p.Value.TryGetProperty("relays", out var rs) && rs.ValueKind == JsonValueKind.Array)
                foreach (var r in rs.EnumerateArray())
                {
                    if (r.ValueKind != JsonValueKind.Object) { ignored++; continue; }
                    if (!r.TryGetProperty("ipv4", out var ip) || ip.ValueKind != JsonValueKind.String || !IPAddress.TryParse(ip.GetString(), out var a) || a.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) continue;
                    if (!PublicHosts.IsPublic(a)) { ignored++; continue; }
                    int lo = 0, hi = 0;
                    if (r.TryGetProperty("port_range", out var pr) && !PortRange(pr, out lo, out hi)) { ignored++; continue; }
                    relays.Add(new Relay(a.ToString(), lo, hi));
                }
            double lon = 0, lat = 0;
            // A geo or desc of the wrong type is left out as if it weren't there: the pop keeps its relays
            if (p.Value.TryGetProperty("geo", out var geo) && geo.ValueKind == JsonValueKind.Array && geo.GetArrayLength() == 2
                && geo[0].ValueKind == JsonValueKind.Number && geo[1].ValueKind == JsonValueKind.Number && geo[0].TryGetDouble(out var x) && geo[1].TryGetDouble(out var y)) { lon = x; lat = y; }
            var desc = p.Value.TryGetProperty("desc", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : p.Name;
            // No relay to ping or block: kept apart, only so a match CS2 puts there (through another relay) has a city
            if (relays.Count == 0) { unrelayed.Add(new Pop(p.Name, desc, lon, lat, Array.Empty<Relay>())); continue; }
            list.Add(new Pop(p.Name, desc, lon, lat, relays));
        }
        if (ignored > 0) Log.WarnOnce(IgnoredLogKey(game), $"The relay list has {ignored} relay(s) that aren't on the internet or have a bad port range: left out ({(game ?? RegionGames.Cs2).Name})");
        if (list.Count == 0) throw new InvalidDataException("The relay list is empty");
        var rev = root.TryGetProperty("revision", out var rv) && rv.ValueKind == JsonValueKind.Number && rv.TryGetInt64(out var n) ? n : 0;
        return new SdrConfig { Revision = rev, Pops = list, FetchedAt = fetchedAt, FromCache = fromCache, IgnoredRelays = ignored, Unrelayed = unrelayed, Legs = TypicalPings(root) };
    }

    /// <summary>
    /// "typical_pings": [["gru","eze",28], …]. A pair that isn't two codes and a whole number of 0..1000 ms is left out (one bad pair
    /// never throws the list away); a pair twice keeps its lower number.
    /// </summary>
    static Dictionary<string, int> TypicalPings(JsonElement root)
    {
        var legs = new Dictionary<string, int>(StringComparer.Ordinal);
        if (!root.TryGetProperty("typical_pings", out var tp) || tp.ValueKind != JsonValueKind.Array) return legs;
        foreach (var p in tp.EnumerateArray())
        {
            if (p.ValueKind != JsonValueKind.Array || p.GetArrayLength() != 3) continue;
            if (p[0].ValueKind != JsonValueKind.String || p[1].ValueKind != JsonValueKind.String || p[2].ValueKind != JsonValueKind.Number) continue;
            if (!p[2].TryGetInt32(out var ms) || ms < 0 || ms > 1000) continue;
            string a = p[0].GetString(), b = p[1].GetString();
            if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) continue;
            var key = SdrConfig.LegKey(a.Trim().ToLowerInvariant(), b.Trim().ToLowerInvariant());
            legs[key] = legs.TryGetValue(key, out var had) ? Math.Min(had, ms) : ms;
        }
        return legs;
    }

    /// <summary>The Log says once per game how many relays its list left out.</summary>
    public static string IgnoredLogKey(RegionGame game) => $"regions-ignored|{(game ?? RegionGames.Cs2).AppId}";

    /// <summary>A relay's port_range: two whole numbers, each 1..65535, the low one first.</summary>
    static bool PortRange(JsonElement pr, out int lo, out int hi)
    {
        lo = hi = 0;
        if (pr.ValueKind != JsonValueKind.Array || pr.GetArrayLength() != 2) return false;
        if (pr[0].ValueKind != JsonValueKind.Number || pr[1].ValueKind != JsonValueKind.Number) return false;
        if (!pr[0].TryGetInt32(out lo) || !pr[1].TryGetInt32(out hi)) return false;
        return lo >= 1 && hi <= 65535 && lo <= hi;
    }

    /// <summary>
    /// The list from Valve; if that fails (offline, API down), the last good copy on this PC. Null only when there's neither.
    /// <paramref name="fetch"/> replaces the download (tests).
    /// </summary>
    public static async Task<SdrConfig> Load(string cachePath = null, Func<Task<string>> fetch = null, RegionGame game = null)
    {
        game ??= RegionGames.Cs2;
        cachePath ??= Paths.File(game.CacheFile);
        var logKey = $"regions-valve|{game.AppId}";
        try
        {
            var json = await (fetch ?? (() => Download(game.ConfigUrl)))();
            var cfg = Parse(json, DateTime.Now, game: game);
            try { File.WriteAllText(cachePath + ".tmp", json); File.Move(cachePath + ".tmp", cachePath, true); } catch { }
            Log.Again(logKey);
            return cfg;
        }
        catch (Exception ex)
        {
            // Said before the saved copy is used (with a copy the failure never reached the Log), once until Valve answers again
            Log.WarnOnce(logKey, $"Couldn't get Valve's relay list for {game.Name}: " + (ex.InnerException ?? ex).Message);
            try
            {
                if (File.Exists(cachePath)) return Parse(File.ReadAllText(cachePath), File.GetLastWriteTime(cachePath), fromCache: true, game: game);
            }
            catch (Exception cex) { Log.Warn("The saved relay list can't be read: " + cex.Message); }
            return null;
        }
    }

    static async Task<string> Download(string url)
    {
        // Steam's relay list is a few hundred KB: at most 4 MB is read
        // Steam's own address, never another: an answer that sends the app elsewhere is not followed
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }, true) { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 4 * 1024 * 1024 };
        return await http.GetStringAsync(url);
    }

    // ------------------------------------------------------------ Cities, countries, continents

    // Valve writes US states (and England) where the country goes.
    static readonly HashSet<string> UsStates = new(StringComparer.OrdinalIgnoreCase)
    {
        "Alabama", "Alaska", "Arizona", "Arkansas", "California", "Colorado", "Connecticut", "Delaware", "Florida", "Georgia", "Hawaii", "Idaho",
        "Illinois", "Indiana", "Iowa", "Kansas", "Kentucky", "Louisiana", "Maine", "Maryland", "Massachusetts", "Michigan", "Minnesota",
        "Mississippi", "Missouri", "Montana", "Nebraska", "Nevada", "New Hampshire", "New Jersey", "New Mexico", "New York", "North Carolina",
        "North Dakota", "Ohio", "Oklahoma", "Oregon", "Pennsylvania", "Rhode Island", "South Carolina", "South Dakota", "Tennessee", "Texas",
        "Utah", "Vermont", "Virginia", "Washington", "West Virginia", "Wisconsin", "Wyoming",
    };

    // The tables below are the data the app came with; a data update (Core/DataUpdates.cs) can add to them (a country Valve adds, a
    // new partner network) without a new version. The names in use are the built-in ones with its entries on top.
    static IReadOnlyDictionary<string, string> CountryNames => DataNow.Merge("countryNames", BuiltInCountryNames, d => d.CountryNames);
    static IReadOnlyDictionary<string, string> ContinentOf => DataNow.Merge("continents", BuiltInContinentOf, d => d.Continents);
    static IReadOnlyDictionary<string, string> CityNames => DataNow.Merge("cityNames", BuiltInCityNames, d => d.CityNames);
    static IReadOnlyList<string> Providers => DataNow.Providers(BuiltInProviders);

    static readonly Dictionary<string, string> BuiltInCountryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["England"] = "United Kingdom", ["Scotland"] = "United Kingdom", ["Wales"] = "United Kingdom", ["UAE"] = "United Arab Emirates",
    };

    static readonly Dictionary<string, string> BuiltInContinentOf = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Netherlands"] = "Europe", ["Germany"] = "Europe", ["Finland"] = "Europe", ["United Kingdom"] = "Europe", ["Spain"] = "Europe",
        ["France"] = "Europe", ["Sweden"] = "Europe", ["Austria"] = "Europe", ["Poland"] = "Europe", ["Italy"] = "Europe", ["Portugal"] = "Europe",
        ["Turkey"] = "Europe", ["Russia"] = "Europe", ["Norway"] = "Europe", ["Denmark"] = "Europe", ["Romania"] = "Europe",
        ["United States"] = "North America", ["Canada"] = "North America", ["Mexico"] = "North America",
        ["Argentina"] = "South America", ["Brazil"] = "South America", ["Peru"] = "South America", ["Chile"] = "South America", ["Colombia"] = "South America",
        ["China"] = "Asia", ["Hong Kong"] = "Asia", ["South Korea"] = "Asia", ["Singapore"] = "Asia", ["Japan"] = "Asia", ["India"] = "Asia",
        ["United Arab Emirates"] = "Middle East", ["Saudi Arabia"] = "Middle East", ["Bahrain"] = "Middle East", ["Israel"] = "Middle East",
        ["South Africa"] = "Africa",
        ["Australia"] = "Oceania", ["Guam"] = "Oceania", ["New Zealand"] = "Oceania",
    };

    /// <summary>The countries this table knows, in English (share codes read a region's id back into its city with them).</summary>
    public static IEnumerable<string> KnownCountries => ContinentOf.Keys;

    /// <summary>
    /// The country in the app's language, for the Regions list (it said "Spain", "United States · Virginia" in pt-BR). The
    /// literals are here so tools/loc-keys.mjs and tests/LocTests.cs find them; a country Valve adds later shows in English.
    /// </summary>
    public static string CountryName(string country) => country switch
    {
        "Netherlands" => Loc.T("Netherlands"), "Germany" => Loc.T("Germany"), "Finland" => Loc.T("Finland"), "United Kingdom" => Loc.T("United Kingdom"),
        "Spain" => Loc.T("Spain"), "France" => Loc.T("France"), "Sweden" => Loc.T("Sweden"), "Austria" => Loc.T("Austria"), "Poland" => Loc.T("Poland"),
        "Italy" => Loc.T("Italy"), "Portugal" => Loc.T("Portugal"), "Turkey" => Loc.T("Turkey"), "Russia" => Loc.T("Russia"), "Norway" => Loc.T("Norway"),
        "Denmark" => Loc.T("Denmark"), "Romania" => Loc.T("Romania"), "United States" => Loc.T("United States"), "Canada" => Loc.T("Canada"),
        "Mexico" => Loc.T("Mexico"), "Argentina" => Loc.T("Argentina"), "Brazil" => Loc.T("Brazil"), "Peru" => Loc.T("Peru"), "Chile" => Loc.T("Chile"),
        "Colombia" => Loc.T("Colombia"), "China" => Loc.T("China"), "Hong Kong" => Loc.T("Hong Kong"), "South Korea" => Loc.T("South Korea"),
        "Singapore" => Loc.T("Singapore"), "Japan" => Loc.T("Japan"), "India" => Loc.T("India"), "United Arab Emirates" => Loc.T("United Arab Emirates"),
        "Saudi Arabia" => Loc.T("Saudi Arabia"), "Bahrain" => Loc.T("Bahrain"), "Israel" => Loc.T("Israel"), "South Africa" => Loc.T("South Africa"),
        "Australia" => Loc.T("Australia"), "Guam" => Loc.T("Guam"), "New Zealand" => Loc.T("New Zealand"),
        _ => country,
    };

    static readonly Dictionary<string, string> BuiltInCityNames = new(StringComparer.OrdinalIgnoreCase) { ["Tokyo Koto City"] = "Tokyo" };

    // Partner networks in the name ("Datapacket Frankfurt"): the same city as Valve's own pop.
    static readonly string[] BuiltInProviders = { "Alibaba Cloud ", "Tencent ", "Datapacket ", "Hetzner " };

    /// <summary>"Datapacket Frankfurt (Germany)" -> Frankfurt, Germany; "Atlanta (Georgia)" -> Atlanta, Georgia, United States.</summary>
    public static (string City, string Area, string Country) Describe(Pop p)
    {
        var desc = (p.Desc ?? p.Code).Trim();
        foreach (var pre in Providers) if (desc.StartsWith(pre, StringComparison.OrdinalIgnoreCase)) desc = desc[pre.Length..];
        string inside = null;
        var open = desc.IndexOf(" (", StringComparison.Ordinal);
        if (open > 0 && desc.EndsWith(')')) { inside = desc[(open + 2)..^1].Trim(); desc = desc[..open]; }
        var dash = desc.IndexOf(" - ", StringComparison.Ordinal);
        if (dash > 0) desc = desc[..dash];   // "Stockholm - Kista", "Chengdu - Mobile"
        var city = CityNames.GetValueOrDefault(desc.Trim(), desc.Trim());
        if (inside == null) return (city, null, city);   // Hong Kong, Singapore, Guam
        if (UsStates.Contains(inside) && p.Lon < -30) return (city, inside, "United States");
        return (city, null, CountryNames.GetValueOrDefault(inside, inside));
    }

    /// <summary>From the country, or from where the pop is on the map when Valve adds a country this table doesn't know.</summary>
    public static string Continent(string country, double lon, double lat)
    {
        if (country != null && ContinentOf.TryGetValue(country, out var c)) return c;
        if (lon < -30) return lat > 12 ? "North America" : "South America";
        if (lat < -10 && lon > 110) return "Oceania";
        if (lon < 60 && lat > 36) return "Europe";
        if (lon < 60 && lat < 12) return "Africa";
        if (lon < 60) return "Middle East";
        return "Asia";
    }

    /// <summary>The pops grouped by city, in continent order, then by name.</summary>
    public static List<RegionInfo> Group(SdrConfig cfg)
    {
        var byId = new Dictionary<string, (string City, string Area, string Country, string Continent, List<string> Codes, List<string> Ips)>();
        foreach (var p in cfg.Pops)
        {
            var (city, area, country) = Describe(p);
            var id = Slug(city + "-" + country);
            if (!byId.TryGetValue(id, out var r))
                byId[id] = r = (city, area, country, Continent(country, p.Lon, p.Lat), new List<string>(), new List<string>());
            r.Codes.Add(p.Code);
            foreach (var relay in p.Relays) if (!r.Ips.Contains(relay.Ip)) r.Ips.Add(relay.Ip);
        }
        // A pop with no relays joins its city when that city has relays ("dsto" in Stockholm), so a match CS2 puts there through
        // another relay is told as Stockholm. No IP is added, and a city with none of its own (Helsinki) gets no row: nothing to block.
        var unrelayed = new Dictionary<string, List<string>>();
        foreach (var p in cfg.Unrelayed ?? Array.Empty<Pop>())
        {
            var (city, _, country) = Describe(p);
            var id = Slug(city + "-" + country);
            if (!byId.TryGetValue(id, out var r) || r.Codes.Contains(p.Code)) continue;
            r.Codes.Add(p.Code);
            if (!unrelayed.TryGetValue(id, out var u)) unrelayed[id] = u = new();
            u.Add(p.Code);
        }
        return byId.Select(kv => new RegionInfo(kv.Key, kv.Value.City, kv.Value.Area, kv.Value.Country, kv.Value.Continent, kv.Value.Codes, kv.Value.Ips,
                unrelayed.GetValueOrDefault(kv.Key)))
            .OrderBy(r => ContinentRank(r.Continent)).ThenBy(r => r.City, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Same rows to show: the same regions, names, pops and relay IPs, in the same order (the hourly read rebuilds the list only when this is false).</summary>
    public static bool SameRows(IReadOnlyList<RegionInfo> a, IReadOnlyList<RegionInfo> b) =>
        a != null && b != null && a.Count == b.Count && a.Zip(b).All(p =>
            p.First.Id == p.Second.Id && p.First.City == p.Second.City && p.First.Area == p.Second.Area
            && p.First.Country == p.Second.Country && p.First.Continent == p.Second.Continent
            && p.First.Codes.SequenceEqual(p.Second.Codes) && p.First.RelayIps.SequenceEqual(p.Second.RelayIps));

    public static int ContinentRank(string continent) { var i = Array.IndexOf(ContinentOrder, continent); return i < 0 ? 99 : i; }

    static string Slug(string s) => new string(s.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');

    // ------------------------------------------------------------ Picking

    /// <summary>The <paramref name="n"/> measured regions with the lowest ping (no answer = left out).</summary>
    public static List<string> Closest(IReadOnlyDictionary<string, int> pings, int n) =>
        pings.Where(kv => kv.Value >= 0).OrderBy(kv => kv.Value).ThenBy(kv => kv.Key).Take(n).Select(kv => kv.Key).ToList();

    /// <summary>What Closest 3 picked from one round, and what that round had: regions measured in it and regions with a usable number.</summary>
    public sealed record ClosestPick(List<string> Ids, int Measured, int Valid, bool FromTest);

    /// <summary>
    /// The closest <paramref name="n"/> from one kind of measurement, made in one round, never two mixed. When the
    /// newest round on the page is Test the connection (<paramref name="testRound"/>), only the regions it measured count, by their
    /// average over the 20 echoes; one with no answer, or weak by loss alone (<see cref="Quality.BadLossPct"/> or more), never wins
    /// on its average. Otherwise the Refresh's ping (one per region; -1 no answer, -2 not measured). No answer is never 0.
    /// </summary>
    public static ClosestPick ClosestOfRound(IEnumerable<(string Id, int PingMs, RegionQuality Test)> rows, bool testRound, int n)
    {
        var (measured, valid) = OfRound(rows, testRound);
        return new ClosestPick(Closest(valid, n), measured, valid.Count, testRound);
    }

    /// <summary>
    /// Ping under <paramref name="maxMs"/> from the same one round as Closest 3 (it once mixed a test's average
    /// with an older single ping). The regions kept are the valid ones at or under the limit, lowest first.
    /// </summary>
    public static ClosestPick UnderOfRound(IEnumerable<(string Id, int PingMs, RegionQuality Test)> rows, bool testRound, int maxMs)
    {
        var (measured, valid) = OfRound(rows, testRound);
        var keep = valid.Where(p => p.Value <= maxMs).OrderBy(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key).ToList();
        return new ClosestPick(keep, measured, valid.Count, testRound);
    }

    /// <summary>The regions one round measured, and those with a usable number (the test's average, or the Refresh's ping).</summary>
    static (int Measured, Dictionary<string, int> Valid) OfRound(IEnumerable<(string Id, int PingMs, RegionQuality Test)> rows, bool testRound)
    {
        var list = rows.ToList();
        var measured = testRound ? list.Where(r => r.Test != null).ToList() : list.Where(r => r.PingMs > -2).ToList();
        var valid = testRound
            ? measured.Where(r => r.Test is { Sent: > 0, NoAnswer: false } q && q.LossPct < DataNow.Value(DataParam.BadLossPercent)).ToDictionary(r => r.Id, r => r.Test.AvgMs)
            : measured.Where(r => r.PingMs >= 0).ToDictionary(r => r.Id, r => r.PingMs);
        return (measured.Count, valid);
    }

    /// <summary>Everything except <paramref name="keep"/>: what a shortcut turns off.</summary>
    public static HashSet<string> AllExcept(IEnumerable<RegionInfo> regions, IEnumerable<string> keep)
    {
        var k = keep.ToHashSet();
        return regions.Select(r => r.Id).Where(id => !k.Contains(id)).ToHashSet();
    }

    /// <summary>
    /// The continent for the "<continent> only" shortcut: the one of the region with the lowest ping, else the one of your home
    /// country (a region in that country, or the country table), else null (the button hides). Only continents on the page count.
    /// </summary>
    public static string HomeContinent(IReadOnlyCollection<RegionInfo> regions, IReadOnlyDictionary<string, int> pings, string homeCountry)
    {
        if (regions == null || regions.Count == 0) return null;
        var byId = regions.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First());
        var best = (pings ?? new Dictionary<string, int>()).Where(p => p.Value >= 0 && byId.ContainsKey(p.Key))
            .OrderBy(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key).FirstOrDefault();
        if (best != null) return byId[best].Continent;
        if (string.IsNullOrWhiteSpace(homeCountry)) return null;
        var name = CountryNames.GetValueOrDefault(homeCountry.Trim(), homeCountry.Trim());
        var same = regions.FirstOrDefault(r => string.Equals(r.Country, name, StringComparison.OrdinalIgnoreCase));
        if (same != null) return same.Continent;
        return ContinentOf.TryGetValue(name, out var c) && regions.Any(r => r.Continent == c) ? c : null;
    }

    /// <summary>"continent:Europe" in a shortcut's keep list: every city of that continent, new ones included.</summary>
    public static string ContinentKey(string continent) => "continent:" + continent;

    /// <summary>
    /// What a shortcut's keep list turns off in today's list: everything else, cities Valve added since then included.
    /// Null when none of the kept regions is in the list any more (a rename): the saved set stays, so nothing blocks every region.
    /// </summary>
    public static HashSet<string> KeepOnly(IEnumerable<RegionInfo> regions, IEnumerable<string> keep)
    {
        var k = keep.ToHashSet();
        var list = regions.ToList();
        var kept = list.Where(r => k.Contains(r.Id) || k.Contains(ContinentKey(r.Continent))).Select(r => r.Id).ToList();
        return kept.Count == 0 ? null : AllExcept(list, kept);
    }

    /// <summary>
    /// The regions rule (or the leftover of an interrupted update) is among these Firewall rule names (<see cref="Firewall.Remaining"/>).
    /// <paramref name="unreadableCounts"/>: a Firewall that couldn't be read counts as the rule still being there.
    /// </summary>
    public static bool RuleLeft(IEnumerable<string> remaining, bool unreadableCounts = false, RegionGame game = null) =>
        remaining is FirewallRules { Error: not null } ? unreadableCounts
        : remaining.Any(n => Firewall.IsRegionRule(n, game ?? RegionGames.Cs2));

    /// <summary>
    /// Writes the regions rule and reads it back: null when it blocks what was asked, else why not. A write that ended with an error
    /// still counts when the rule there is exactly this one and the only one: Windows can fail after the rule is in place, and saying
    /// the block is off would be false. An old rule with another choice, or a leftover, doesn't pass and is written again later.
    /// </summary>
    public static string WriteRule(Firewall.FwRule rule, RegionGame game, Action write, Func<Firewall.FwRule, bool> verify, Func<FirewallRules> remaining)
    {
        string failed = null;
        try { write(); }
        catch (Exception ex) { failed = (ex.InnerException ?? ex).Message; }
        if (failed == null) return verify(rule) ? null : Loc.T("the rule didn't check out after writing it");
        if (!verify(rule) || remaining() is not { Error: null } left || left.Count(n => Firewall.IsRegionRule(n, game)) != 1) return failed;
        Log.Warn($"Regions: {game.Name}: Windows ended the write with an error ({failed}), but the rule is there as asked: the block is on.");
        return null;
    }

    /// <summary>
    /// Whether the 30 s check writes the rule again: regions are blocked and the rule isn't on (not written yet, CS2 not found,
    /// or a failed write once <paramref name="retryAt"/> passed), or Allow all failed to remove it and the wait passed.
    /// </summary>
    public static bool ApplyDue(int blocked, bool ruleOn, string error, bool noCs2, DateTime now, DateTime retryAt) =>
        blocked > 0 ? !ruleOn && (error == null || noCs2 || now >= retryAt)
                    : error != null && !noCs2 && now >= retryAt;

    /// <summary>
    /// Every region of this list is in <paramref name="blocked"/>: a rule for it leaves the game with no match. SetBlocked refuses such a
    /// set, and ApplyRegions doesn't write it when Valve took the last region left on out of its list.
    /// By the relays the rule really blocks, not only by the cities: a region left on whose every
    /// relay a blocked city also has (the same IPv4, another port) has nothing left open, so that set blocks every region too.
    /// </summary>
    public static bool BlocksAll(IEnumerable<RegionInfo> regions, IEnumerable<string> blocked)
    {
        var list = regions.ToList();
        var b = blocked as ISet<string> ?? blocked.ToHashSet();
        return list.Count > 0 && list.Any(r => b.Contains(r.Id)) && AllowedIps(list, b).Count == 0;
    }

    /// <summary>The relay IPs of the blocked regions that exist in this list (a blocked city Valve dropped adds nothing).</summary>
    public static List<string> BlockedIps(IEnumerable<RegionInfo> regions, IEnumerable<string> blocked)
    {
        var b = blocked.ToHashSet();
        return regions.Where(r => b.Contains(r.Id)).SelectMany(r => r.RelayIps).Distinct().OrderBy(ip => ip, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// The one Firewall rule: outbound, cs2.exe only, to the blocked relays only, every protocol, from every local IP.
    /// Null when nothing is blocked (the rule is removed). Its <see cref="Firewall.FwRule.KeepOpen"/> is every relay of the regions
    /// left on (<see cref="AllowedIps"/>), so the 30 s check also puts the rule back when it blocks one of them.
    /// </summary>
    public static Firewall.FwRule Rule(IEnumerable<RegionInfo> regions, IEnumerable<string> blocked, string gamePath, RegionGame game = null)
    {
        var list = regions.ToList();
        var ips = BlockedIps(list, blocked);
        if (ips.Count == 0 || string.IsNullOrEmpty(gamePath)) return null;
        game ??= RegionGames.Cs2;
        return new Firewall.FwRule(game.RuleName, ips, gamePath, null,
            $"Managed by Pickroute (Regions page). Stops {game.Name} from reaching Valve's relays in the regions you turned off, so matchmaking plays elsewhere. Steam and other programs are not affected.",
            KeepOpen: AllowedIps(list, blocked));
    }

    /// <summary>
    /// The relay IPs of the regions left on, without any IP a blocked region also has (that one is blocked on purpose, so the
    /// check never fights its own rule).
    /// </summary>
    public static List<string> AllowedIps(IEnumerable<RegionInfo> regions, IEnumerable<string> blocked)
    {
        var list = regions.ToList();
        var b = blocked.ToHashSet();
        var off = BlockedIps(list, b).ToHashSet(StringComparer.Ordinal);
        return list.Where(r => !b.Contains(r.Id)).SelectMany(r => r.RelayIps).Where(ip => !off.Contains(ip))
            .Distinct().OrderBy(ip => ip, StringComparer.Ordinal).ToList();
    }

    /// <summary>Puts the rule in place (or removes it when nothing is blocked). Needs administrator.</summary>
    public static void Apply(IEnumerable<RegionInfo> regions, IEnumerable<string> blocked, string gamePath, RegionGame game = null)
    {
        game ??= RegionGames.Cs2;
        NetworkBroker.Current.SetRegionRule(Rule(regions, blocked, gamePath, game), game);
    }

    // ------------------------------------------------------------ Ping

    // ICMP echo, not a real SDR ping: the relays' own ping protocol (UDP, signed) isn't public. The relays answer ICMP,
    // and the request leaves from the local IP of the protected connection, so Windows sends it out the phone, the
    // same path CS2's packets take. The number is close to what the game shows, usually within a few ms.
    [DllImport("iphlpapi.dll", SetLastError = true)]
    static extern IntPtr IcmpCreateFile();

    [DllImport("iphlpapi.dll", SetLastError = true)]
    static extern bool IcmpCloseHandle(IntPtr handle);

    [DllImport("iphlpapi.dll", SetLastError = true)]
    static extern uint IcmpSendEcho2Ex(IntPtr handle, IntPtr ev, IntPtr apc, IntPtr apcContext, uint source, uint destination,
        byte[] data, ushort dataSize, IntPtr options, byte[] reply, uint replySize, uint timeoutMs);

    static uint Addr(string ip) => BitConverter.ToUInt32(IPAddress.Parse(ip).GetAddressBytes(), 0);

    /// <summary>One ICMP echo from <paramref name="sourceIp"/> to <paramref name="ip"/>. Round trip in ms, or -1 without an answer.</summary>
    public static int PingFrom(string ip, string sourceIp, int timeoutMs = 1000)
    {
        var h = IcmpCreateFile();
        if (h == IntPtr.Zero || h == new IntPtr(-1)) return -1;
        try
        {
            var data = new byte[32];
            var reply = new byte[256];
            var n = IcmpSendEcho2Ex(h, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, Addr(sourceIp), Addr(ip), data, (ushort)data.Length, IntPtr.Zero, reply, (uint)reply.Length, (uint)timeoutMs);
            // ICMP_ECHO_REPLY: Address (4), Status (4), RoundTripTime (4)…
            if (n == 0 || BitConverter.ToUInt32(reply, 4) != 0) return -1;
            return (int)BitConverter.ToUInt32(reply, 8);
        }
        catch { return -1; }
        finally { IcmpCloseHandle(h); }
    }

    /// <summary>
    /// A region's ping: the best of 2 tries to each of its first 2 relays (one relay down doesn't make the region look far).
    /// -1 when none answered.
    /// </summary>
    public static async Task<int> PingRegion(RegionInfo r, string sourceIp, int timeoutMs = 1000)
    {
        var tries = r.RelayIps.Take(2).SelectMany(ip => new[] { ip, ip }).Select(ip => Task.Run(() => PingFrom(ip, sourceIp, timeoutMs)));
        var results = await Task.WhenAll(tries);
        var ok = results.Where(x => x >= 0).ToList();
        return ok.Count == 0 ? -1 : ok.Min();
    }

    /// <summary>Every region at once (16 at a time), through <paramref name="sourceIp"/>. Region id -> ms (-1 = no answer).</summary>
    public static async Task<Dictionary<string, int>> PingAll(IReadOnlyList<RegionInfo> regions, string sourceIp, int timeoutMs = 1000)
    {
        var gate = new SemaphoreSlim(16);
        var result = new System.Collections.Concurrent.ConcurrentDictionary<string, int>();
        await Task.WhenAll(regions.Select(async r =>
        {
            await gate.WaitAsync();
            try { result[r.Id] = await PingRegion(r, sourceIp, timeoutMs); }
            finally { gate.Release(); }
        }));
        return new Dictionary<string, int>(result);
    }
}
