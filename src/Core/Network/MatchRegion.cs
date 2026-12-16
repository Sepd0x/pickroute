using System.Text.RegularExpressions;

namespace SRT.Core;

/// <summary>
/// The relay CS2 picked for a Valve match, from its console.log:
/// "[#831706730 SDR server steamid:9029… vport 0] Selecting mad#73 (203.0.113.39:27041) as primary.  (Ping = 35 = 35+0+0 (front+interior+remote)."
/// Front: the PC to the relay. Back: the relay to the match server (the interior and remote legs added up). A back of a few ms
/// means the server sits at the relay's own pop.
/// </summary>
public sealed record SdrPrimary(string Connection, string Pop, string RelayIp, int Ping, int Front, int Back);

/// <summary>
/// Where a match is, as far as CS2's console says. Cities: the regions it can be in (more than one when the legs fit several).
/// InOff: true when every one of them is turned off, false when none is, null when it can't be told. RelayOff: the relay CS2 used
/// is one the Firewall rule blocks, so the rule isn't stopping cs2.exe.
/// </summary>
public sealed record MatchPlace(IReadOnlyList<string> Cities, bool? InOff, bool RelayOff, string RelayCity);

/// <summary>
/// After the Regions page turned regions off, the proof that matchmaking kept to the regions left on: CS2 says which relay carries
/// the match and how far the server is from it; its ping table says which pop is that far through that relay.
/// </summary>
public static class MatchRegion
{
    /// <summary>The back leg a server at the relay's own pop has (seen: 0; a few ms of rounding).</summary>
    public const int SamePop = 3;

    /// <summary>How far a back leg may be from the one in CS2's ping table and still be that pop (the table was measured at start).</summary>
    public const int Slack = 4;

    static readonly Regex Selecting = new(
        // At the start of the line (its time, then CS2's [SteamNetSockets]): the same words in the chat are not CS2's
        @"^\s*(?:\d{2}/\d{2}\s+\d{2}:\d{2}:\d{2}\s+)?(?:\[SteamNetSockets\]\s+)?\[#(\d+)\s+SDR server[^\]]*\]\s+Selecting\s+([a-z0-9]+)#\d+\s+\((\d{1,3}(?:\.\d{1,3}){3}):\d+\)\s+as primary\.\s*\(Ping\s*=\s*(\d+)\s*=\s*(\d+)\+(\d+)(?:\+(\d+))?",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>The relay of a "Selecting … as primary" line (null for any other line).</summary>
    public static SdrPrimary Primary(string line)
    {
        if (string.IsNullOrEmpty(line) || !line.Contains("as primary", StringComparison.Ordinal)) return null;
        var m = Selecting.Match(line);
        if (!m.Success) return null;
        int N(int g) => m.Groups[g].Success && int.TryParse(m.Groups[g].Value, out var v) ? v : 0;
        return new SdrPrimary(m.Groups[1].Value, m.Groups[2].Value.ToLowerInvariant(), m.Groups[3].Value, N(4), N(5), N(6) + N(7));
    }

    /// <summary>
    /// The pops the match server can be at: the relay's own when the back leg is a few ms, else every pop CS2's table reaches
    /// through that relay at that back leg. Empty when it can't be told (no table, or nothing fits).
    /// </summary>
    public static List<string> ServerPops(SdrPrimary route, Cs2PingTable table)
    {
        if (route == null) return new();
        if (route.Back <= SamePop) return new() { route.Pop };
        return table?.Pops.Values.Where(p => string.Equals(p.Via, route.Pop, StringComparison.OrdinalIgnoreCase) && Math.Abs(p.Back - route.Back) <= Slack)
            .Select(p => p.Code).Distinct().OrderBy(c => c, StringComparer.Ordinal).ToList() ?? new();
    }

    /// <summary>Where the match is against the regions turned off (<paramref name="blocked"/>, region ids).</summary>
    public static MatchPlace Place(SdrPrimary route, Cs2PingTable table, IReadOnlyList<RegionInfo> regions, IEnumerable<string> blocked)
    {
        regions ??= Array.Empty<RegionInfo>();
        var off = (blocked ?? Enumerable.Empty<string>()).ToHashSet(StringComparer.Ordinal);
        RegionInfo Of(string code) => regions.FirstOrDefault(r => r.Codes.Contains(code, StringComparer.OrdinalIgnoreCase));
        var relayRegion = Of(route.Pop);
        var relayOff = Regions.BlockedIps(regions, off).Contains(route.RelayIp, StringComparer.Ordinal);
        var places = ServerPops(route, table).Select(Of).ToList();
        // A pop outside the list (no relays of its own) can't be said to be on or off
        if (places.Count == 0 || places.Any(r => r == null)) return new MatchPlace(places.Where(r => r != null).Select(r => r.City).Distinct().ToList(), null, relayOff, relayRegion?.City);
        var cities = places.Select(r => r.City).Distinct().ToList();
        var offCount = places.Select(r => r.Id).Distinct().Count(off.Contains);
        var ids = places.Select(r => r.Id).Distinct().Count();
        bool? inOff = offCount == 0 ? false : offCount == ids ? true : null;
        return new MatchPlace(cities, inOff, relayOff, relayRegion?.City);
    }

    /// <summary>The Log line for the match (English, as the Log is). <paramref name="anyOff"/>: regions are turned off on the page.</summary>
    public static string LogLine(SdrPrimary route, MatchPlace place, bool anyOff)
    {
        var where = place.Cities.Count == 0 ? "a place CS2's ping table doesn't show" : string.Join(" or ", place.Cities);
        var head = $"Regions: CS2's match server is in {where} (relay {route.Pop} {route.RelayIp}, ping {route.Ping} = {route.Front} to the relay + {route.Back} behind it).";
        if (place.RelayOff) return head + " That relay is in a region you turned off: the Firewall rule isn't stopping cs2.exe.";
        if (!anyOff) return head;
        return place.InOff switch
        {
            true => head + " That region is off: CS2 reached it through a relay you left on. Lower Max Acceptable Matchmaking Ping in CS2 (the Regions page says to what).",
            false => head + " A region you left on.",
            _ => head + " Whether that region is on or off can't be told.",
        };
    }

    /// <summary>
    /// What to tell on screen (null: nothing, the match is where you asked or it can't be told). In the page's word (blocked), and
    /// never "leave": the match has started, so the max ping is for the next queue. <paramref name="ping"/>: the max ping that keeps
    /// CS2 out of the blocked regions (<see cref="NoticePing"/>), null when none is known.
    /// </summary>
    public static string Notice(MatchPlace place, bool anyOff, int? ping = null)
    {
        if (!anyOff) return null;
        if (place.RelayOff) return Loc.F("CS2 reached {0}, a region you blocked: the block isn't working. Open Regions to see why.", place.RelayCity ?? "?");
        if (place.InOff != true) return null;
        var cities = string.Join(" / ", place.Cities);
        return ping is int ms
            ? Loc.F("This match is in {0}, a region you blocked. Before your next queue, set Max Acceptable Matchmaking Ping to {1} in CS2.", cities, ms)
            : Loc.F("This match is in {0}, a region you blocked. Before your next queue, open Regions to see how to keep CS2 out of it.", cities);
    }

    /// <summary>
    /// The max ping the notice gives: the Regions page's safe pick, when one fits between the slowest region left on and the closest
    /// blocked one (<see cref="MaxPing.SafeValue"/>). A range too narrow for the ping's own swing, or under the lowest max ping CS2
    /// is known to take, gives none: the page says what to do instead.
    /// </summary>
    public static int? NoticePing(MaxPingRange range) => MaxPing.SafeValue(range);

    /// <summary>The Regions page's "Last match" line: the notice of the last Valve match, said again on the page (null: nothing to say).</summary>
    public static string PageLine(MatchPlace place, bool anyOff, int? ping = null)
    {
        if (!anyOff) return null;
        if (place.RelayOff) return Loc.F("Last match: {0}, a region you blocked. The block isn't working: CS2 reached it anyway.", place.RelayCity ?? "?");
        if (place.InOff != true) return null;
        var cities = string.Join(" / ", place.Cities);
        return ping is int ms
            ? Loc.F("Last match: {0}, a region you blocked. Before your next queue, set Max Acceptable Matchmaking Ping to {1} in CS2.", cities, ms)
            : Loc.F("Last match: {0}, a region you blocked. Before your next queue, follow the max ping tip above.", cities);
    }

    /// <summary>
    /// The "Last match" line stays while the regions blocked are the ones it was said for: a change of regions (the page, a preset,
    /// an automation) takes it away, as does a next match outside them.
    /// </summary>
    public static bool PageLineStays(IEnumerable<string> blockedThen, IEnumerable<string> blockedNow) =>
        (blockedThen ?? Enumerable.Empty<string>()).ToHashSet(StringComparer.Ordinal).SetEquals(blockedNow ?? Enumerable.Empty<string>());
}
