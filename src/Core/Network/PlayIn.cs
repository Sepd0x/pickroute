namespace SRT.Core;

/// <summary>What a place on the Play in list is: one city, a country, or an area of several cities (a continent, the US coasts).</summary>
public enum PlayKind { City, Country, Area }

/// <summary>
/// A place Play in can keep CS2 in. Key: what the app saves ("city:sao-paulo-brazil", "country:Brazil", "area:us-east",
/// "continent:Asia"). Name: what the page shows, in English (the page translates it). Regions: the region ids it is made of.
/// </summary>
public sealed record PlayPlace(string Key, string Name, PlayKind Kind, IReadOnlyList<string> Regions)
{
    /// <summary>Pops with no relays and no row of their own inside the place (Wenatchee in the US): CS2 may play there, and that is the place too.</summary>
    public IReadOnlyList<string> Extra { get; init; } = Array.Empty<string>();
}

/// <summary>Why Play in can't keep CS2 in a place.</summary>
public enum PlayFail
{
    None,
    /// <summary>No region of the place answered the ping (or none was measured yet).</summary>
    NoPing,
    /// <summary>A region outside it is too close: CS2 rates it through the place's own relay at about the same ping.</summary>
    TooClose,
    /// <summary>The room between them is under the lowest max ping CS2 takes (25).</summary>
    TooLow,
    /// <summary>The place is further than the highest max ping CS2 takes (350).</summary>
    TooFar,
    /// <summary>CS2's own ping table doesn't list the place: CS2 doesn't use it from here (Valve's China pops, a place with no servers).</summary>
    NotInCs2,
    /// <summary>
    /// The place is only relays, with no CS2 servers (Paris, Guam: <see cref="Cs2Sites"/>): through it matches go elsewhere
    /// (<see cref="PlayPlan.NearestOff"/> names where).
    /// </summary>
    RelayOnly,
}

/// <summary>
/// What Play in does for a place. Keep: the regions left on (the place's, or the part of an area that fits). Dropped: the place's
/// regions that don't fit and stay off. MaxPing: CS2's max ping to set (null when it can't: <see cref="Fail"/> says why).
/// Best/Worst: the ping of the closest and furthest region kept. NearestOff: the closest place outside, at NearestOffMs through
/// NearestVia (a city kept). Estimated: some leg came from the distance alone, not from CS2 or Valve: checked again when CS2 measures.
/// </summary>
public sealed record PlayPlan(PlayPlace Place, IReadOnlyList<string> Keep, IReadOnlyList<string> Dropped, int? MaxPing, int Best, int Worst,
    string NearestOff, int NearestOffMs, string NearestVia, bool Estimated, PlayFail Fail)
{
    public bool Ok => Fail == PlayFail.None && MaxPing != null;
    /// <summary>Places with no relays of their own that come along, too close to keep apart and impossible to turn off (Helsinki with Stockholm).</summary>
    public IReadOnlyList<string> Along { get; init; } = Array.Empty<string>();
    /// <summary>It fits only with a steady link's few ms each side: a ping that moves more (mobile data) can take the place out of the limit.</summary>
    public bool Tight { get; init; }
}

/// <summary>
/// Play in a place, all at once: only that place's regions on (the Firewall rule) and CS2's max ping between the place and the
/// closest place outside it. Blocking a region's relays doesn't take it out of CS2's list: CS2 still rates it through a relay left on
/// (with only São Paulo on, "eze: 241ms via gru (front=213ms, back=28ms)"), and matchmaking can put the match there. A max ping over
/// the place and under that rating keeps it out: São Paulo only and 228 put a Deathmatch on gru, at 213.
/// The rating is worked out before CS2 measures again, so the max ping can be set at once: the place's ping now plus the leg from its
/// relay to each pop outside it, from CS2's own table when it rates that pop through that relay, else Valve's typical ping between the
/// two (the same as CS2's: gru-eze 28, gru-scl 53), else an estimate (<see cref="Leg"/>) that CS2's table checks after the first queue.
/// </summary>
public static class PlayIn
{
    /// <summary>
    /// The longitude east of which a US city is on the East and Central list (Sterling -77, Atlanta -84, Chicago -88, Dallas -97: a list
    /// without Dallas can't be kept apart from it, 16 ms from Atlanta), and west of which on the West list (Los Angeles, Seattle).
    /// </summary>
    const double UsEastOf = -100, UsWestOf = -110;

    /// <summary>
    /// The places the list offers for these regions: each city; each country with its cities (one row per country, even with one
    /// city: "Brazil" reads better than "São Paulo" for most players); the US coasts; each continent with more than one city.
    /// </summary>
    /// <remarks>
    /// <paramref name="relayOnly"/> (CS2: <see cref="Cs2Sites.RelayOnly"/>): pops with no servers. A country or area leaves their
    /// regions out (Europe without Paris), and one made only of them keeps them so its plan says why it can't (France: Paris only).
    /// A relay-only city stays on the list, with the reason, so a search for it finds it.
    /// </remarks>
    public static List<PlayPlace> Places(IReadOnlyList<RegionInfo> regions, SdrConfig cfg = null, IReadOnlySet<string> relayOnly = null)
    {
        var all = AllPlaces(regions, cfg);
        if (relayOnly == null || regions == null) return all;
        bool NoServers(string id) => regions.FirstOrDefault(r => r.Id == id) is { } r && r.Codes.Count > 0 && r.Codes.All(relayOnly.Contains);
        return all.Select(p => p.Kind == PlayKind.City || p.Regions.All(NoServers) ? p : p with { Regions = p.Regions.Where(id => !NoServers(id)).ToList() }).ToList();
    }

    static List<PlayPlace> AllPlaces(IReadOnlyList<RegionInfo> regions, SdrConfig cfg)
    {
        var list = new List<PlayPlace>();
        if (regions == null || regions.Count == 0) return list;
        var geoOf = GeoOf(cfg);
        // The pops with no relays and no row (Wenatchee, Helsinki), with their country, continent and longitude
        var rowless = (cfg?.Unrelayed ?? Array.Empty<Pop>()).Where(p => !regions.Any(r => r.Codes.Contains(p.Code, StringComparer.OrdinalIgnoreCase)))
            .Select(p => (p.Code, Regions.Describe(p).Country, Lon: geoOf(p.Code)?.Lon ?? p.Lon, Lat: geoOf(p.Code)?.Lat ?? p.Lat)).ToList();
        List<string> Extra(Func<(string Code, string Country, double Lon, double Lat), bool> inside) => rowless.Where(inside).Select(p => p.Code).ToList();
        foreach (var g in regions.GroupBy(r => r.Country).Where(g => g.Key != null && !string.Equals(g.Key, g.First().City, StringComparison.OrdinalIgnoreCase)))
            list.Add(new PlayPlace("country:" + g.Key, g.Key, PlayKind.Country, g.Select(r => r.Id).ToList()) { Extra = Extra(p => p.Country == g.Key) });
        var us = regions.Where(r => r.Country == "United States").ToList();
        if (us.Count > 2)
        {
            double? Lon(RegionInfo r) => r.Codes.Select(c => geoOf(c)).FirstOrDefault(x => x != null)?.Lon;
            var east = us.Where(r => Lon(r) is double lon && lon > UsEastOf).Select(r => r.Id).ToList();
            var west = us.Where(r => Lon(r) is double lon && lon < UsWestOf).Select(r => r.Id).ToList();
            if (east.Count > 0 && east.Count < us.Count)
                list.Add(new PlayPlace("area:us-east", "USA, East and Central", PlayKind.Area, east) { Extra = Extra(p => p.Country == "United States" && p.Lon > UsEastOf) });
            if (west.Count > 0 && west.Count < us.Count)
                list.Add(new PlayPlace("area:us-west", "USA, West", PlayKind.Area, west) { Extra = Extra(p => p.Country == "United States" && p.Lon < UsWestOf) });
        }
        foreach (var g in regions.GroupBy(r => r.Continent).Where(g => g.Count() > 1))
            list.Add(new PlayPlace(Regions.ContinentKey(g.Key), g.Key, PlayKind.Area, g.Select(r => r.Id).ToList())
                { Extra = Extra(p => Regions.Continent(p.Country, p.Lon, p.Lat) == g.Key) });
        foreach (var r in regions)
            list.Add(new PlayPlace("city:" + r.Id, r.City, PlayKind.City, new[] { r.Id }));
        return list;
    }

    /// <summary>The place saved under <paramref name="key"/> in today's list (null: gone, or the key is unknown).</summary>
    public static PlayPlace Find(IReadOnlyList<RegionInfo> regions, string key, SdrConfig cfg = null, IReadOnlySet<string> relayOnly = null) =>
        key == null ? null : Places(regions, cfg, relayOnly).FirstOrDefault(p => p.Key == key);

    /// <summary>The position of each pop in Valve's list (relays or not), for the distance legs and the US coasts.</summary>
    /// <remarks>
    /// Valve's list has some partner pops with the two numbers the other way round ("dfra" at 50.11, 8.68 is Frankfurt read as
    /// latitude first, a spot off Africa): a pop whose position, as given, is on another continent than its country, and read the other
    /// way round is on its country's, is read the other way round.
    /// </remarks>
    public static Func<string, (double Lon, double Lat)?> GeoOf(SdrConfig cfg)
    {
        var map = new Dictionary<string, (double, double)>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in (cfg?.Pops ?? Array.Empty<Pop>()).Concat(cfg?.Unrelayed ?? Array.Empty<Pop>()).Where(p => p.Lon != 0 || p.Lat != 0))
        {
            (double Lon, double Lat) at = (p.Lon, p.Lat);
            if (Math.Abs(p.Lon) <= 90)
            {
                var home = Regions.Continent(Regions.Describe(p).Country, p.Lon, p.Lat);
                if (Regions.Continent(null, p.Lon, p.Lat) != home && Regions.Continent(null, p.Lat, p.Lon) == home) at = (p.Lat, p.Lon);
            }
            map.TryAdd(p.Code, at);
        }
        return code => code != null && map.TryGetValue(code, out var g) ? g : null;
    }

    /// <summary>The great-circle distance in km.</summary>
    public static double Km((double Lon, double Lat) a, (double Lon, double Lat) b)
    {
        const double R = 6371, Rad = Math.PI / 180;
        var dLat = (b.Lat - a.Lat) * Rad;
        var dLon = (b.Lon - a.Lon) * Rad;
        var h = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(a.Lat * Rad) * Math.Cos(b.Lat * Rad) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * R * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }

    /// <summary>The most ms between two pops that count as one place for a leg (Stockholm's two, Frankfurt and Datapacket Frankfurt: 0 or 1).</summary>
    const int TwinMs = 2;

    /// <summary>
    /// The relay-to-pop leg CS2 adds when it rates <paramref name="pop"/> through <paramref name="relay"/>: from CS2's table when it rates
    /// it through that relay, else Valve's typical ping between the two. Else an estimate (Estimated), never under a floor the real
    /// leg can't be under: the shortest way through one pop between them in Valve's typical pings (Sterling-Los Angeles: 29 to Dallas
    /// + 32 on, 61), raised to the floor when that is more. The floor: the distance (light in fibre, 1 ms of round trip per 100 km;
    /// Valve's own legs are 1.0 to 2 times that), or a typical ping between their twins less the twins' own few ms (dlhr is at least
    /// 23 from sto2: sto2-lhr 24, lhr-dlhr 1). CS2's own table after the first queue checks it (<see cref="Recheck"/>).
    /// Null: nothing known (no table line, no typical ping, no position).
    /// </summary>
    public static (int Ms, bool Estimated)? Leg(string relay, string pop, SdrConfig cfg, Cs2PingTable table, Func<string, (double Lon, double Lat)?> geoOf)
    {
        if (string.Equals(relay, pop, StringComparison.OrdinalIgnoreCase)) return (0, false);
        if (table?.Pops.TryGetValue(pop, out var p) == true && string.Equals(p.Via, relay, StringComparison.OrdinalIgnoreCase)) return (p.Back, false);
        if (cfg?.Leg(relay, pop) is int typical) return (typical, false);
        int? floor = null, through = null;
        if (geoOf?.Invoke(relay) is { } a && geoOf(pop) is { } b) floor = (int)Math.Floor(Km(a, b) / 100);
        if (cfg != null)
        {
            var next = Neighbours(cfg);
            foreach (var (a2, da) in Twins(next, relay))
                foreach (var (p2, dp) in Twins(next, pop))
                    if (cfg.Leg(a2, p2) is int t && t - da - dp is var lb && lb > (floor ?? -1)) floor = lb;
            if (next.TryGetValue(relay, out var hops))
                foreach (var (x, ax) in hops)
                    if (cfg.Leg(x, pop) is int xp && ax + xp < (through ?? int.MaxValue)) through = ax + xp;
        }
        if (through is int via) return (Math.Max(via, floor ?? 0), true);
        return floor is int f ? (Math.Max(0, f), true) : null;
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<SdrConfig, Dictionary<string, List<(string Code, int Ms)>>> _neighbours = new();

    /// <summary>Each pop's pops in Valve's typical pings, with their ms (worked out once per list).</summary>
    static Dictionary<string, List<(string Code, int Ms)>> Neighbours(SdrConfig cfg) => _neighbours.GetValue(cfg, c =>
    {
        var map = new Dictionary<string, List<(string, int)>>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in c.Legs)
        {
            var two = kv.Key.Split('|');
            if (two.Length != 2) continue;
            (map.TryGetValue(two[0], out var x) ? x : map[two[0]] = new()).Add((two[1], kv.Value));
            (map.TryGetValue(two[1], out var y) ? y : map[two[1]] = new()).Add((two[0], kv.Value));
        }
        return map;
    });

    /// <summary>The pop and the pops at most <see cref="TwinMs"/> from it in Valve's typical pings, with those ms.</summary>
    static IEnumerable<(string Code, int Ms)> Twins(Dictionary<string, List<(string Code, int Ms)>> next, string code) =>
        new[] { (code, 0) }.Concat(next.TryGetValue(code, out var n) ? n.Where(x => x.Ms <= TwinMs) : Enumerable.Empty<(string, int)>());

    /// <summary>
    /// The plan for <paramref name="place"/>. <paramref name="pings"/>: the app's ping to each region now (region id, ms; negative =
    /// no answer). <paramref name="table"/>: CS2's last ping table, when there is one (its legs come first, and a pop it doesn't list
    /// is one CS2 can't reach: Valve's China pops). <paramref name="margin"/>: the ms the ping moves on its own, left on each side
    /// (<see cref="MaxPing.Margin"/>, more on a shaky phone link: <see cref="MarginFor"/>). An area keeps as many of its regions as
    /// fit, closest first: with the US from Europe, the West Coast can be too far to keep with the East.
    /// <paramref name="rated"/>: without a table, the pops CS2 rated the last time one was read (saved: a table is in console.log only
    /// after a queue), so Valve's China pops, which CS2 never rates, don't count as close to Tokyo or Hong Kong.
    /// </summary>
    /// <remarks>
    /// A place that fits only with the steady link's margin (<see cref="MaxPing.Margin"/>), not with the wider one asked for (mobile
    /// data), is still offered, as <see cref="PlayPlan.Tight"/>: Madrid at 14 ms with Paris at 33 through it gets 25, CS2's lowest,
    /// and the card says that a ping moving past it can leave CS2 with no match or another place.
    /// </remarks>
    /// <remarks>
    /// <paramref name="relayOnly"/> (CS2: <see cref="Cs2Sites.RelayOnly"/>): pops with no servers. They are never kept as the place
    /// (a place of only them fails as <see cref="PlayFail.RelayOnly"/>, naming where matches go through it) and never count as a place
    /// outside that could take the match: through London's relay CS2 rates Paris at +7, but there is no server in Paris to put it on.
    /// </remarks>
    public static PlayPlan Plan(PlayPlace place, IReadOnlyList<RegionInfo> regions, IReadOnlyDictionary<string, int> pings, SdrConfig cfg,
        Cs2PingTable table, int margin = MaxPing.Margin, IReadOnlyCollection<string> rated = null, IReadOnlySet<string> relayOnly = null)
    {
        var plan = PlanAt(place, regions, pings, cfg, table, margin, rated, relayOnly);
        if (plan.Ok || margin <= MaxPing.Margin || plan.Fail is not (PlayFail.TooClose or PlayFail.TooLow)) return plan;
        var loose = PlanAt(place, regions, pings, cfg, table, MaxPing.Margin, rated, relayOnly);
        return loose.Ok ? loose with { Tight = true } : plan;
    }

    static PlayPlan PlanAt(PlayPlace place, IReadOnlyList<RegionInfo> regions, IReadOnlyDictionary<string, int> pings, SdrConfig cfg,
        Cs2PingTable table, int margin, IReadOnlyCollection<string> rated, IReadOnlySet<string> relayOnly)
    {
        regions ??= Array.Empty<RegionInfo>();
        pings ??= new Dictionary<string, int>();
        var geoOf = GeoOf(cfg);
        bool NoServers(RegionInfo r) => relayOnly != null && r.Codes.Count > 0 && r.Codes.All(relayOnly.Contains);
        var mine = regions.Where(r => place.Regions.Contains(r.Id)).ToList();
        if (mine.Count > 0 && mine.All(NoServers))
        {
            // Where matches go through it: CS2's own legs from its relays, else Valve's typical pings (Paris: London, Frankfurt, Amsterdam)
            var to = mine.SelectMany(r => Cs2Sites.Through(r, cfg, table, regions)).Distinct(StringComparer.OrdinalIgnoreCase).Take(3).ToList();
            var ms = mine.Select(r => pings.TryGetValue(r.Id, out var p) ? p : -1).Where(p => p >= 0).DefaultIfEmpty(-1).Min();
            return new PlayPlan(place, Array.Empty<string>(), place.Regions.ToList(), null, ms, ms, to.Count > 0 ? Cities(to) : null, -1, null, false, PlayFail.RelayOnly);
        }
        var inPlace = place.Regions.Where(id => mine.FirstOrDefault(r => r.Id == id) is not { } r || !NoServers(r)).ToHashSet(StringComparer.Ordinal);
        var measured = regions.Where(r => inPlace.Contains(r.Id) && pings.TryGetValue(r.Id, out var ms) && ms >= 0)
            .OrderBy(r => pings[r.Id]).ThenBy(r => r.Id, StringComparer.Ordinal).ToList();
        if (measured.Count == 0)
            return new PlayPlan(place, Array.Empty<string>(), place.Regions.ToList(), null, -1, -1, null, -1, null, false, PlayFail.NoPing);
        // The pops CS2 rates: its table's, else the ones it rated last time (null: not known, every pop counts)
        HashSet<string> rates = table != null ? table.Pops.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase)
            : rated is { Count: > 0 } ? rated.ToHashSet(StringComparer.OrdinalIgnoreCase) : null;
        // A region CS2 doesn't rate at all (no servers for this player) is never kept
        if (rates != null && measured.Where(r => r.Codes.Any(rates.Contains)).ToList() is var inCs2 && inCs2.Count < measured.Count)
        {
            if (inCs2.Count == 0)
                return new PlayPlan(place, Array.Empty<string>(), place.Regions.ToList(), null, pings[measured[0].Id], pings[measured[^1].Id], null, -1, null, false, PlayFail.NotInCs2);
            measured = inCs2;
        }
        // Every pop CS2 could put a match at: Valve's list (relays or not), only those CS2 rates when that is known
        var allPops = (cfg?.Pops ?? Array.Empty<Pop>()).Select(p => p.Code).Concat((cfg?.Unrelayed ?? Array.Empty<Pop>()).Select(p => p.Code))
            .Concat(regions.SelectMany(r => r.Codes)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (rates != null) allPops = allPops.Where(rates.Contains).ToList();
        if (relayOnly != null) allPops = allPops.Where(c => !relayOnly.Contains(c)).ToList();
        string CityOf(string code)
        {
            if (regions.FirstOrDefault(r => r.Codes.Contains(code, StringComparer.OrdinalIgnoreCase)) is { } row) return row.City;
            var pop = (cfg?.Pops ?? Array.Empty<Pop>()).Concat(cfg?.Unrelayed ?? Array.Empty<Pop>()).FirstOrDefault(p => string.Equals(p.Code, code, StringComparison.OrdinalIgnoreCase));
            return pop != null ? Regions.Describe(pop).City : code;
        }

        // A pop with no relays and no row of its own (Helsinki, Falkenstein) can't be turned off: CS2 reaches it only through a relay
        // nearby, so when it is too close to keep apart it comes along ("Stockholm or Helsinki") instead of making the place impossible
        bool Rowless(string code) => !regions.Any(r => r.Codes.Contains(code, StringComparer.OrdinalIgnoreCase));

        PlayPlan last = null;
        for (var k = measured.Count; k >= 1; k--)
        {
            var kept = measured.Take(k).ToList();
            var keptCodes = kept.SelectMany(r => r.Codes).Concat(place.Extra ?? Array.Empty<string>()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            int best = pings[kept[0].Id], worst = pings[kept[^1].Id];
            var along = new List<string>();
            PlayPlan plan;
            while (true)
            {
                var nearMs = int.MaxValue;
                string near = null, via = null;
                var estimated = false;
                foreach (var pop in allPops.Where(c => !keptCodes.Contains(c)))
                    foreach (var r in kept)
                        foreach (var relay in r.Codes.Where(c => r.Unrelayed?.Contains(c, StringComparer.OrdinalIgnoreCase) != true))
                        {
                            if (Leg(relay, pop, cfg, table, geoOf) is not { } leg) continue;
                            var ms = pings[r.Id] + leg.Ms;
                            if (ms < nearMs || ms == nearMs && leg.Estimated && !estimated) (nearMs, near, via, estimated) = (ms, pop, r.City, leg.Estimated);
                        }
                int? value = null;
                var fail = PlayFail.None;
                if (near == null)
                {
                    // Nothing outside is known to be close: as high as CS2 takes, with room over the place
                    if (worst + margin <= MaxPing.Cs2Highest) value = MaxPing.Cs2Highest; else fail = PlayFail.TooFar;
                }
                else
                {
                    var high = nearMs - 1;
                    var v = Math.Clamp((worst + high + 1) / 2, MaxPing.Cs2Lowest, MaxPing.Cs2Highest);
                    if (v >= worst + margin && v <= high - margin) value = v;
                    else if (worst + margin > MaxPing.Cs2Highest) fail = PlayFail.TooFar;
                    else if (high - worst >= 2 * margin && high - margin < MaxPing.Cs2Lowest) fail = PlayFail.TooLow;
                    else fail = PlayFail.TooClose;
                }
                if (fail is PlayFail.TooClose or PlayFail.TooLow && Rowless(near))
                {
                    keptCodes.Add(near);
                    if (!along.Contains(CityOf(near))) along.Add(CityOf(near));
                    continue;
                }
                plan = new PlayPlan(place, kept.Select(r => r.Id).ToList(), place.Regions.Where(id => !kept.Any(r => r.Id == id)).ToList(), value, best, worst,
                    near == null ? null : CityOf(near), near == null ? -1 : nearMs, via, estimated, fail) { Along = along };
                break;
            }
            if (plan.Ok) return plan;
            last = plan;
        }
        // Nothing fits: the reason of the closest region alone (an area can't be kept apart when its closest city can't)
        return last;
    }

    /// <summary>
    /// The ms left on each side for a link whose ping moves by <paramref name="jitterMs"/> (null: not known): <see cref="MaxPing.Margin"/>
    /// on a steady link, twice the jitter on a shaky one (mobile data), up to 25.
    /// </summary>
    public static int MarginFor(int? jitterMs) => Math.Clamp(Math.Max(MaxPing.Margin, 2 * (jitterMs ?? 0)), MaxPing.Margin, 25);

    /// <summary>
    /// After CS2 measured again (a table newer than the plan): the max ping set still holds when it is still in the safe room the
    /// fresh numbers give. Null: it holds (or nothing new to say); else the value to set instead (or <see cref="PlayPlan.Fail"/>).
    /// </summary>
    public static PlayPlan Recheck(PlayPlan was, int setTo, IReadOnlyList<RegionInfo> regions, IReadOnlyDictionary<string, int> pings, SdrConfig cfg,
        Cs2PingTable fresh, int margin = MaxPing.Margin, IReadOnlySet<string> relayOnly = null)
    {
        if (was == null || fresh == null) return null;
        var now = Plan(was.Place with { Regions = was.Keep }, regions, pings, cfg, fresh, margin, relayOnly: relayOnly);
        if (!now.Ok) return now with { Place = was.Place };
        var low = now.Worst + margin;
        var high = now.NearestOff == null ? MaxPing.Cs2Highest : now.NearestOffMs - 1 - margin;
        return setTo >= low && setTo <= high ? null : now with { Place = was.Place, Dropped = was.Dropped };
    }

    // ------------------------------------------------------------ Words

    /// <summary>A place's name in the app's language (the US areas, a country, a continent; a city as Valve writes it).</summary>
    public static string NameOf(PlayPlace p) => p?.Key switch
    {
        null => "",
        "area:us-east" => Loc.T("USA, East and Central"),
        "area:us-west" => Loc.T("USA, West"),
        _ when p.Kind == PlayKind.Country => Regions.CountryName(p.Name),
        _ when p.Kind == PlayKind.Area => Loc.T(p.Name),
        _ => p.Name,
    };

    /// <summary>The kind of place a saved key is ("country:Brazil", "city:…", the rest areas).</summary>
    public static PlayKind KindOf(string key) =>
        key?.StartsWith("country:", StringComparison.Ordinal) == true ? PlayKind.Country
        : key?.StartsWith("city:", StringComparison.Ordinal) == true ? PlayKind.City : PlayKind.Area;

    /// <summary>The name of a saved place in the app's language.</summary>
    public static string NameOf(string key, string name) => NameOf(new PlayPlace(key, name, KindOf(key), Array.Empty<string>()));

    /// <summary>"São Paulo" for one city, "Sterling, Chicago or Atlanta" for a few, "6 cities" for many.</summary>
    public static string Cities(IReadOnlyList<string> names) => names.Count switch
    {
        0 => "",
        1 => names[0],
        <= 4 => Loc.F("{0} or {1}", string.Join(", ", names.Take(names.Count - 1)), names[^1]),
        _ => Fmt.Count(names.Count, "city", "cities"),
    };

    /// <summary>
    /// The line of where the server should be: "Expected server: São Paulo · ~213 ms", or a range for several cities. Never a promise
    /// ("next match", "always"): Valve decides, and Premier may not follow the limit.
    /// </summary>
    public static string ExpectedText(int best, int worst, IReadOnlyList<string> keptNames) =>
        best == worst || keptNames.Count == 1
            ? Loc.F("Expected server: {0} · ~{1} ms", Cities(keptNames), best)
            : Loc.F("Expected server: {0} · {1} to {2} ms", Cities(keptNames), best, worst);

    /// <summary>The line under it: what is allowed and what that can cost.</summary>
    public static string AllowedText(IReadOnlyList<string> keptNames) =>
        Loc.F("Only {0} is on in Pickroute. Valve still picks the server: matchmaking may take longer or find no match, and Premier may not follow it.", Cities(keptNames));

    /// <summary>The warning of a <see cref="PlayPlan.Tight"/> place: the limit is only a few ms over its ping.</summary>
    public static string TightText(int worst, int limit, int? now) =>
        Loc.F("Tight: the limit is {0} ms and the place is at {1} ms. If your ping goes over the limit (mobile data moves), CS2 may find no match or use another place.", limit, worst)
        + (now is int ms && ms >= 0 ? " " + Loc.F("Ping now: {0} ms.", ms) : "");

    /// <summary>Why a place can't be played in, in a player's words (null when it can).</summary>
    public static string FailText(PlayPlan p) => p.Fail switch
    {
        PlayFail.NoPing => Loc.F("{0} didn't answer the ping. Press Refresh and try again.", NameOf(p.Place)),
        // Only a floor was known for the leg to it: CS2's own numbers, after a queue, can show there is room
        PlayFail.TooClose or PlayFail.TooLow when p.Estimated => Loc.F("{0} may be too close to keep apart. Queue once in CS2 (any mode) so Pickroute can read CS2's own numbers, then try again.", p.NearestOff),
        PlayFail.TooClose => Loc.F("Too close to {0} to keep apart: CS2 would still use {0}.", p.NearestOff),
        PlayFail.TooLow => Loc.F("Too close to {0} to keep apart: CS2's ping limit doesn't go that low.", p.NearestOff),
        PlayFail.TooFar => Loc.F("Too far: CS2's ping limit stops at {0} ms.", MaxPing.Cs2Highest),
        PlayFail.NotInCs2 => Loc.F("CS2 doesn't list {0} in its own ping table, so it won't put a match there from here.", NameOf(p.Place)),
        PlayFail.RelayOnly when p.NearestOff != null => Loc.F("{0} has no CS2 servers, only a relay: through it, matches go to {1}. Pick one of those instead.", NameOf(p.Place), p.NearestOff),
        PlayFail.RelayOnly => Loc.F("{0} has no CS2 servers, only a relay.", NameOf(p.Place)),
        _ => null,
    };

    /// <summary>The short reason on the list's row ("too close to London").</summary>
    public static string FailShort(PlayPlan p) => p.Fail switch
    {
        PlayFail.NoPing => Loc.T("no answer"),
        PlayFail.TooClose or PlayFail.TooLow when p.Estimated => Loc.F("maybe too close to {0}", p.NearestOff),
        PlayFail.TooClose or PlayFail.TooLow => Loc.F("too close to {0}", p.NearestOff),
        PlayFail.TooFar => Loc.T("too far for CS2"),
        PlayFail.NotInCs2 => Loc.T("not in CS2's list"),
        PlayFail.RelayOnly => Loc.T("relay only"),
        _ => null,
    };

    /// <summary>The Log line of a plan (English, as the Log is; no account names).</summary>
    public static string LogLine(PlayPlan p) => p.Ok
        ? $"Play in {p.Place.Name}: kept {p.Keep.Count} region(s){(p.Dropped.Count > 0 && p.Place.Kind == PlayKind.Area ? $" ({p.Dropped.Count} of the area too far to keep)" : "")}, ping {p.Best}{(p.Worst != p.Best ? $"-{p.Worst}" : "")} ms; "
          + (p.NearestOff == null ? "nothing outside is close, " : $"closest outside {p.NearestOff} at {p.NearestOffMs} ms through {p.NearestVia}{(p.Estimated ? " (estimated)" : "")}, ")
          + $"CS2's max ping {p.MaxPing}{(p.Tight ? " (tight: fits only with a steady ping)" : "")}."
        : $"Play in {p.Place.Name}: not possible ({p.Fail}{(p.NearestOff != null ? $", {p.NearestOff} at {p.NearestOffMs} ms, place at {p.Worst} ms" : "")}).";
}
