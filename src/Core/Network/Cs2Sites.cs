namespace SRT.Core;

/// <summary>
/// Where CS2's official servers are, by Valve's pop code. CS2's relay list (GetSDRConfig) also has pops that are only relays for CS2:
/// a way in to Valve's network, with no CS2 server behind it. CS2's own list of official datacenters (the names it shows for them)
/// has no Paris, Guam or Wenatchee, and with only Paris on and a max ping of 38 a Deathmatch went to Frankfurt at 43, through Paris
/// ("fra: 43ms via par"). CS2's own rule, in its settings text: when no official server is under the max ping, matchmaking still uses
/// the closest one. So a relay-only region is never a place a match is in: it only says where matches go through it.
/// </summary>
public static class Cs2Sites
{
    /// <summary>The pops in CS2's relay list with no CS2 servers of their own (Paris, Guam, Wenatchee).</summary>
    public static readonly IReadOnlySet<string> RelayOnly = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "par", "gum", "eat" };

    /// <summary>A pop CS2 can put a match on (not one of <see cref="RelayOnly"/>).</summary>
    public static bool HasServers(string code) => code != null && !RelayOnly.Contains(code);

    /// <summary>A region with no CS2 servers: none of its pops has any.</summary>
    public static bool IsRelayOnly(IReadOnlyList<string> codes) => codes is { Count: > 0 } && codes.All(c => !HasServers(c));

    /// <summary>The same, for a region of the page.</summary>
    public static bool IsRelayOnly(RegionInfo r) => IsRelayOnly(r?.Codes);

    /// <summary>
    /// Where CS2 puts a match through a relay-only region: the closest cities with servers from its relays, closest first (London,
    /// Frankfurt, Amsterdam through Paris). The leg from CS2's own table when it rates the pop through that relay, else Valve's typical
    /// ping between the two. Empty when neither is known.
    /// </summary>
    public static List<string> Through(RegionInfo relay, SdrConfig cfg, Cs2PingTable table, IReadOnlyList<RegionInfo> regions, int count = 3)
    {
        var legs = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        void Add(string pop, int ms) { if (HasServers(pop) && (!legs.TryGetValue(pop, out var was) || ms < was)) legs[pop] = ms; }
        foreach (var code in relay?.Codes ?? Array.Empty<string>())
        {
            foreach (var p in table?.Pops.Values ?? Enumerable.Empty<Cs2Pop>())
                if (string.Equals(p.Via, code, StringComparison.OrdinalIgnoreCase)) Add(p.Code, p.Back);
            foreach (var kv in cfg?.Legs ?? new Dictionary<string, int>())
            {
                var two = kv.Key.Split('|');
                if (two.Length != 2) continue;
                if (string.Equals(two[0], code, StringComparison.OrdinalIgnoreCase)) Add(two[1], kv.Value);
                else if (string.Equals(two[1], code, StringComparison.OrdinalIgnoreCase)) Add(two[0], kv.Value);
            }
        }
        return legs.OrderBy(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => CityOf(kv.Key, cfg, regions))
            .Where(c => c != null).Distinct(StringComparer.OrdinalIgnoreCase).Take(count).ToList();
    }

    /// <summary>
    /// The city of a pop: its region's, else Valve's name for it (Falkenstein, Helsinki have no region). Null when the list doesn't have
    /// it: a code ("dlhr") is no place name for a player.
    /// </summary>
    public static string CityOf(string code, SdrConfig cfg, IReadOnlyList<RegionInfo> regions)
    {
        if (regions?.FirstOrDefault(r => r.Codes.Contains(code, StringComparer.OrdinalIgnoreCase)) is { } row) return row.City;
        var pop = (cfg?.Pops ?? Array.Empty<Pop>()).Concat(cfg?.Unrelayed ?? Array.Empty<Pop>()).FirstOrDefault(p => string.Equals(p.Code, code, StringComparison.OrdinalIgnoreCase));
        return pop != null ? Regions.Describe(pop).City : null;
    }
}
