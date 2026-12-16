using System.Text;
using System.Text.RegularExpressions;

namespace SRT.Core;

/// <summary>
/// One site of CS2's own ping table in console.log: "dlhr: 38ms via mad (front=16ms, back=22ms)" is Via "mad", Back 22;
/// "mad: 16ms via direct route" is Via null.
/// </summary>
public sealed record Cs2Pop(string Code, int Ms, string Via, int Back);

/// <summary>
/// CS2's last ping table ("Measured RTT to 35 POPs.  mm_dedicated_search_maxping=150") and the max ping it had then. At: the time on
/// that line (null when the line has none).
/// </summary>
public sealed record Cs2PingTable(IReadOnlyDictionary<string, Cs2Pop> Pops, int? MaxPing, DateTime? At = null);

/// <summary>A region of the Regions page, as the max ping advice needs it. Ms: the app's ping (negative = not measured or no answer).</summary>
public sealed record RegionPing(string City, IReadOnlyList<string> Codes, bool Allowed, int Ms);

/// <summary>
/// The Max Acceptable Matchmaking Ping that fits the regions left on. Low: the slowest allowed region (under it CS2 never uses that
/// region). NearestOff: the closest region turned off, at the ping CS2 gives it through a relay you allowed (CS2 still
/// rates blocked regions through the allowed relays, "fra=/41" in its ping location, and the match can be there). High is one under
/// it. No NearestOff: nothing known caps it from above. Fits is false when a region turned off is closer than one left on.
/// Unsure: CS2's table doesn't say how close some region turned off is (no table, or one measured before it was turned off).
/// </summary>
public sealed record MaxPingRange(string Slowest, int Low, string NearestOff, int NearestOffMs, bool Unsure = false, string NearestVia = null)
{
    public bool HasTop => NearestOff != null;
    public int High => NearestOffMs - 1;
    public bool Fits => !HasTop || High >= Low;
    /// <summary>The middle of the range: a few ms of jitter either way keeps it right.</summary>
    public int Pick => HasTop && Fits ? (Low + High + 1) / 2 : Low;
}

/// <summary>What the Regions page says about CS2's max ping: the line, the text under it, and whether it is a warning (opens by itself).</summary>
public sealed record MaxPingAdvice(string Head, string Detail, bool Alert);

/// <summary>
/// CS2's Max Acceptable Matchmaking Ping (mm_dedicated_search_maxping) against the regions left on. A limit over the ping of a
/// region turned off lets matchmaking put you there through an allowed relay: with Madrid only and a limit of 150,
/// a Stockholm server came through Madrid ("Ping = 64 = 16+48"). So the page gives a range, not "or more".
/// </summary>
public static class MaxPing
{
    /// <summary>
    /// CS2's own default. CS2 keeps the setting in cs2_machine_convars.vcfg (four accounts here: 150, 150, 39, 65), not in
    /// cs2_user_convars, which leaves the line out.
    /// </summary>
    public const int Cs2Default = 150;

    const RegexOptions O = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled;
    // At the start of the line (after its time), as the Pop lines: the chat and community servers write to the same console.log, and
    // "Measured RTT to …" in someone's message must not start a table. "Measured RTT to 24 POPs.  mm_dedicated_search_maxping=228"
    // when a queue starts; "Measured RTT to 35 SDR points of presence." from net_print_sdr_ping_times typed in the console (the same
    // table, without the max ping)
    static readonly Regex Header = new(@"^\s*(?:\d{2}/\d{2}\s+\d{2}:\d{2}:\d{2}\s+)?Measured RTT to \d+ (?:POPs|SDR points of presence)\.(?:.*?mm_dedicated_search_maxping\s*=\s*(\d+))?", O);
    static readonly Regex Pop = new(@"^\s*(?:\d{2}/\d{2}\s+\d{2}:\d{2}:\d{2}\s+)?([a-z0-9]+):\s*(\d+)\s*ms\s+via\s+(?:direct route|([a-z0-9]+)\s*\(front=\d+\s*ms,\s*back=(\d+)\s*ms\))", O);
    static readonly Regex Convar = new("\"mm_dedicated_search_maxping\"\\s+\"(\\d+)\"", O);

    static readonly Regex Stamp = new(@"^\s*(\d{2})/(\d{2})\s+(\d{2}):(\d{2}):(\d{2})\s", O);

    /// <summary>The last whole table in CS2's console lines (null when there is none).</summary>
    public static Cs2PingTable ReadTable(IEnumerable<string> lines) => ReadTable(lines, DateTime.Now);

    /// <summary>
    /// The time on a console line ("12/07 16:01:46 ..."), in the year that puts it at or before <paramref name="now"/> (a day of
    /// slack for the clock). Null when the line has none.
    /// </summary>
    public static DateTime? LineTime(string line, DateTime now)
    {
        var m = Stamp.Match(line ?? "");
        if (!m.Success) return null;
        int N(int g) => int.Parse(m.Groups[g].Value, System.Globalization.CultureInfo.InvariantCulture);
        int mo = N(1), d = N(2), h = N(3), mi = N(4), s = N(5);
        if (mo is < 1 or > 12 || d < 1 || h > 23 || mi > 59 || s > 59) return null;
        for (var year = now.Year; year >= now.Year - 1; year--)
            if (d <= DateTime.DaysInMonth(year, mo) && new DateTime(year, mo, d, h, mi, s) is var at && at <= now.AddDays(1)) return at;
        return null;
    }

    static Cs2PingTable ReadTable(IEnumerable<string> lines, DateTime now)
    {
        Dictionary<string, Cs2Pop> cur = null, last = null;
        int? max = null, lastMax = null;
        DateTime? at = null, lastAt = null;
        void Close()
        {
            if (cur?.Count > 0) { last = cur; lastMax = max; lastAt = at; }
            cur = null;
        }
        foreach (var line in lines ?? Enumerable.Empty<string>())
        {
            var h = Header.Match(line);
            if (h.Success)
            {
                Close();
                cur = new(StringComparer.OrdinalIgnoreCase);
                max = h.Groups[1].Success && int.TryParse(h.Groups[1].Value, out var v) ? v : null;
                at = LineTime(line, now);
                continue;
            }
            if (cur == null) continue;
            var m = Pop.Match(line);
            if (m.Success && int.TryParse(m.Groups[2].Value, out var ms))
            {
                var via = m.Groups[3].Success ? m.Groups[3].Value.ToLowerInvariant() : null;
                var back = m.Groups[4].Success && int.TryParse(m.Groups[4].Value, out var b) ? b : 0;
                cur[m.Groups[1].Value] = new Cs2Pop(m.Groups[1].Value.ToLowerInvariant(), ms, via, back);
                continue;
            }
            // The two notes inside the table; any other line ends it
            if (line.Contains("ping exceeds", StringComparison.OrdinalIgnoreCase) || line.Contains("This list may include", StringComparison.OrdinalIgnoreCase)) continue;
            Close();
        }
        Close();
        return last == null ? null : new Cs2PingTable(last, lastMax, lastAt);
    }

    /// <summary>
    /// The last table in console.log: its last 2 MB (a table is a few KB, and -conclearlog starts the file again with each CS2).
    /// Null when the file isn't there or is older than <paramref name="maxAge"/>: an old table can be of another connection.
    /// </summary>
    public static Cs2PingTable ReadTableFile(string path, DateTime now, TimeSpan maxAge)
    {
        try
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path) || now - File.GetLastWriteTime(path) > maxAge) return null;
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            const long Tail = 2 * 1024 * 1024;
            if (fs.Length > Tail) fs.Seek(-Tail, SeekOrigin.End);
            var text = new StreamReader(fs, Encoding.UTF8).ReadToEnd();
            return ReadTable(text.Split('\n').Select(l => l.TrimEnd('\r')), now);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The max ping in one of an account's convars files: its line, or CS2's default when the file leaves it out. Null: no file.</summary>
    public static int? ReadConvars(string text)
    {
        if (text == null) return null;
        var m = Convar.Match(text);
        return m.Success && int.TryParse(m.Groups[1].Value, out var v) ? v : DataNow.Value(DataParam.Cs2MaxPingDefault);
    }

    /// <summary>
    /// The max ping CS2 saved for an account: the line in cs2_machine_convars, where CS2 keeps it, else the one in cs2_user_convars;
    /// CS2's default when neither has it. Null: no file. Reading only the user file gave 150 with 65 set.
    /// </summary>
    public static int? ReadSaved(string machine, string user)
    {
        foreach (var text in new[] { machine, user })
            if (text != null && Convar.Match(text) is { Success: true } m && int.TryParse(m.Groups[1].Value, out var v)) return v;
        return machine == null && user == null ? null : DataNow.Value(DataParam.Cs2MaxPingDefault);
    }

    /// <summary>
    /// A file with the max ping line more than once, not all the same (edited by hand): <see cref="ReadSaved"/> reads the first and a
    /// comparison of settings the last, so it is never "already set" and a write puts every line to the one value.
    /// </summary>
    public static bool Conflicting(string text) =>
        text != null && Convar.Matches(text).Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal).Skip(1).Any();

    /// <summary>
    /// The max ping CS2 has now: the newer of the convars file (saved when the setting changes) and the last table of the log, by the
    /// time on the table's own line (the log file is written all the time CS2 runs, so the file's time says nothing).
    /// </summary>
    public static int? Current(int? file, DateTime? fileAt, int? log, DateTime? logAt) =>
        file == null ? log : log == null ? file : (logAt ?? DateTime.MinValue) > (fileAt ?? DateTime.MinValue) ? log : file;

    /// <summary><see cref="Reach"/>: CS2 can't reach the region (none of its pops is in CS2's table).</summary>
    public const int Unreachable = int.MaxValue;

    /// <summary>
    /// How close CS2 sees a region turned off, only from CS2's own table: through an allowed relay, that region's ping now plus the
    /// relay's leg to it (the leg doesn't depend on your connection, so a table of another connection still counts; CS2's own total
    /// when the app has no ping to that relay). None of its pops in the table: CS2 couldn't reach it, <see cref="Unreachable"/>.
    /// -1, not known: no table, or the table has the region straight or through a relay now off (measured before it was turned off).
    /// The app's own ping is never used here: from Frankfurt only, Madrid was 56 for the app and 98 for CS2 (69 + 29 through fra).
    /// </summary>
    public static int Reach(RegionPing off, IReadOnlyList<RegionPing> regions, Cs2PingTable table) => Reach(off, regions, table, out _);

    /// <summary>The same, with the region left on whose relay gives that ping (null when none does).</summary>
    static int Reach(RegionPing off, IReadOnlyList<RegionPing> regions, Cs2PingTable table, out string through)
    {
        through = null;
        if (table == null) return -1;
        var best = int.MaxValue;
        var seen = false;
        foreach (var code in (off.Codes ?? Array.Empty<string>()).Where(Cs2Sites.HasServers))
        {
            if (!table.Pops.TryGetValue(code, out var p)) continue;
            seen = true;
            if (p.Via != null && regions.FirstOrDefault(r => r.Allowed && (r.Codes ?? Array.Empty<string>()).Contains(p.Via, StringComparer.OrdinalIgnoreCase)) is { } via)
            {
                var ms = via.Ms >= 0 ? via.Ms + p.Back : p.Ms;
                if (ms < best) (best, through) = (ms, via.City);
            }
        }
        return best != int.MaxValue ? best : seen ? -1 : Unreachable;
    }

    /// <summary>
    /// The range for the regions left on (null when no allowed region with CS2 servers has a ping). Only regions with CS2 servers
    /// count (<see cref="Cs2Sites"/>): a relay-only region on (Paris) is a way in, never where the match is, and one off can't hold
    /// a match, so neither sets an end.
    /// </summary>
    public static MaxPingRange Range(IReadOnlyList<RegionPing> regions, Cs2PingTable table)
    {
        var slowest = regions.Where(r => r.Allowed && r.Ms >= 0 && !Cs2Sites.IsRelayOnly(r.Codes)).OrderByDescending(r => r.Ms).FirstOrDefault();
        if (slowest == null) return null;
        string near = null, nearVia = null;
        var nearMs = int.MaxValue;
        var unsure = false;
        foreach (var r in regions.Where(r => !r.Allowed && !Cs2Sites.IsRelayOnly(r.Codes)))
        {
            var ms = Reach(r, regions, table, out var through);
            if (ms < 0) unsure = true;
            else if (ms != Unreachable && ms < nearMs) (near, nearMs, nearVia) = (r.City, ms, through);
        }
        return new MaxPingRange(slowest.City, slowest.Ms, near, near == null ? -1 : nearMs, unsure, nearVia);
    }

    /// <summary>
    /// Every city with CS2 servers that CS2's table rates through the regions left on, at CS2's own total for it (what CS2 compares
    /// with its max ping), closest first. These are the places a max ping lets in or keeps out:
    /// with only Frankfurt on, Falkenstein and Helsinki (no relays, no row) count too, and Paris (a relay, no servers) doesn't.
    /// A pop CS2 rated straight or through a relay now off was measured before the change: left out. Empty with no table.
    /// <paramref name="cityOf"/>: the name of a pop with no row (null: the code).
    /// </summary>
    public static List<(string City, int Ms)> Reached(IReadOnlyList<RegionPing> regions, Cs2PingTable table, Func<string, string> cityOf = null)
    {
        var best = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (table == null) return new();
        RegionPing RowOf(string code) => regions.FirstOrDefault(r => (r.Codes ?? Array.Empty<string>()).Contains(code, StringComparer.OrdinalIgnoreCase));
        foreach (var p in table.Pops.Values.Where(p => Cs2Sites.HasServers(p.Code)))
        {
            var own = RowOf(p.Code);
            // CS2's own total, the number it sends to Valve's matchmaking: through dfra Helsinki was 63 (42 + 21), not the Frankfurt
            // row's ping plus 21. Only for a pop of a region on, or rated through a relay on
            if (own is not { Allowed: true } && (p.Via == null || RowOf(p.Via) is not { Allowed: true })) continue;
            var ms = p.Ms;
            // A pop the list doesn't name is left out (a code is no place for a player); without a namer the code stands in
            var city = own?.City ?? (cityOf != null ? cityOf(p.Code) : p.Code);
            if (city == null) continue;
            if (!best.TryGetValue(city, out var was) || ms < was) best[city] = ms;
        }
        return best.OrderBy(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => (kv.Key, kv.Value)).ToList();
    }

    /// <summary>"Frankfurt 47 ms, Amsterdam 54 ms" (the first few; "and 3 more" after them).</summary>
    static string Listed(IReadOnlyList<(string City, int Ms)> list, int most)
    {
        var shown = string.Join(" · ", list.Take(most).Select(x => Loc.F("{0} {1} ms", x.City, x.Ms)));
        return list.Count > most ? Loc.F("{0} and {1} more", shown, list.Count - most) : shown;
    }

    /// <summary>
    /// What a max ping of <paramref name="limit"/> lets CS2 use and what it leaves out, from <see cref="Reached"/>, and CS2's own rule
    /// when nothing is under it: matchmaking still uses the closest official server. Never a promise that a place is blocked: Valve
    /// decides. Null with nothing reached (no table).
    /// </summary>
    public static string LetsInText(IReadOnlyList<(string City, int Ms)> reached, int limit)
    {
        if (reached == null || reached.Count == 0) return null;
        var inside = reached.Where(x => x.Ms <= limit).ToList();
        var outside = reached.Where(x => x.Ms > limit).ToList();
        if (inside.Count == 0)
            // Valve doesn't say which of the closest: only Paris on and 38, the match was in Frankfurt (43), with London at 41
            return Loc.F("No CS2 datacenter is within your {0} ms limit, so Valve still uses one of the closest: {1}.", limit, Listed(outside.Take(3).ToList(), 3));
        // Two short lines, not one long sentence: what the limit may let in, then the closest over it
        var text = Loc.F("Your {0} ms limit may let in: {1}.", limit, Listed(inside, 8));
        return outside.Count > 0 ? text + "\n" + Loc.F("Above {0} ms: {1}.", limit, Listed(outside.Take(3).ToList(), 3)) : text;
    }

    /// <summary>
    /// The page's line when the only regions on are relays with no CS2 servers (Paris): where matches go through them, and what the
    /// max ping lets in. <paramref name="relays"/>: their names; <paramref name="to"/>: the cities through them, closest first.
    /// </summary>
    public static MaxPingAdvice RelayOnlyAdvice(IReadOnlyList<string> relays, IReadOnlyList<string> to, IReadOnlyList<(string City, int Ms)> reached, int? current)
    {
        if (relays == null || relays.Count == 0) return null;
        var names = Cities(relays);
        var head = Loc.F("{0} is relay only", names);
        var detail = (to is { Count: > 0 } ? Loc.F("{0} has no CS2 servers. Matches may use {1} through its relay.", names, Cities(to)) : Loc.F("{0} has no CS2 servers, only a relay.", names))
            + " " + Loc.T("To play in one of those, turn it on instead.")
            + (current is int now && LetsInText(reached, now) is string lets ? "\n\n" + lets : "");
        return new MaxPingAdvice(head, detail, true);
    }

    /// <summary>"Paris", "London or Frankfurt", "London, Frankfurt or Amsterdam".</summary>
    static string Cities(IReadOnlyList<string> names) => names.Count == 1 ? names[0] : Loc.F("{0} or {1}", string.Join(", ", names.Take(names.Count - 1)), names[^1]);

    /// <summary>
    /// What the Regions page's button sets CS2's max ping to: the safe pick, when one keeps the blocked regions out and lets every
    /// region left on in, and CS2's max ping now isn't already in that range (not known counts as not in it). Null: no button.
    /// </summary>
    public static int? FixValue(MaxPingRange r, int? current) =>
        SafeValue(r) is int v && (current is not int now || !StillSafe(r, now)) ? v : null;

    /// <summary>
    /// The lowest and highest max ping the app writes: CS2's own setting goes from 25 to 350, and whether CS2 takes a value outside
    /// that isn't known (it may turn it into the nearest end, letting in a blocked region closer than that).
    /// </summary>
    public const int Cs2Lowest = 25, Cs2Highest = 350;

    /// <summary>
    /// The value the button and the match notice give, one rule: the middle of the range put inside
    /// <see cref="Cs2Lowest"/>..<see cref="Cs2Highest"/>, and still <see cref="Margin"/> clear of both ends. Null: no such value
    /// (no range, one region blocked not measured since it was turned off (<see cref="MaxPingRange.Unsure"/>: the pick could let
    /// it in), too narrow, or no room inside CS2's own range).
    /// </summary>
    public static int? SafeValue(MaxPingRange r)
    {
        if (r is not { HasTop: true, Fits: true, Unsure: false }) return null;
        var v = Math.Clamp(r.Pick, Cs2Lowest, Cs2Highest);
        return v >= r.Low + Margin && v <= r.High - Margin ? v : null;
    }

    /// <summary>Is <paramref name="value"/> still one the rule gives for this range (anywhere in the safe part, not only the middle)?</summary>
    public static bool StillSafe(MaxPingRange r, int value) =>
        r is { HasTop: true, Fits: true, Unsure: false } && value >= Cs2Lowest && value <= Cs2Highest && value >= r.Low + Margin && value <= r.High - Margin;

    /// <summary>A range with room for the ping to move but none at or over <see cref="Cs2Lowest"/>: no button either.</summary>
    public static bool UnderCs2Lowest(MaxPingRange r) => r is { HasTop: true, Fits: true, Unsure: false } && !Tight(r) && r.High - Margin < Cs2Lowest;

    /// <summary>What the page says instead of the button when the range is under <see cref="Cs2Lowest"/> (null: it isn't).</summary>
    public static string LowText(MaxPingRange r) => UnderCs2Lowest(r)
        ? Loc.F("{0} is only {1} ms away through {2}, and CS2's max ping may not go that low. To stay out of {0}, turn {2} off too.", r.NearestOff, r.NearestOffMs, r.NearestVia ?? r.Slowest)
        : null;

    /// <summary>
    /// The ms a ping moves on its own (mobile data more than a cable) that the button leaves on each side of its pick: a max ping
    /// closer than that to the slowest region left on can shut it out on a slow moment (longer queues), and one closer to the
    /// region blocked lets it in on a fast one.
    /// </summary>
    public const int Margin = 5;

    /// <summary>A range that fits but is narrower than <see cref="Margin"/> on each side: no number is safe both ways, so no button.</summary>
    public static bool Tight(MaxPingRange r) => r is { HasTop: true, Fits: true } && r.High - r.Low < 2 * Margin;

    /// <summary>What the page says instead of the button when the range is <see cref="Tight"/> (null: it isn't).</summary>
    public static string TightText(MaxPingRange r) => Tight(r)
        ? Loc.F("Too close to set safely: {0} is only {1} ms under {2}, and the ping moves a few ms. To stay out of {2}, turn {0} off too.", r.Slowest, r.NearestOffMs - r.Low, r.NearestOff)
        : null;

    /// <summary>"between 32 and 37", or "to 32" when the range is one number.</summary>
    static string Between(MaxPingRange r) => r.High > r.Low ? Loc.F("between {0} and {1}", r.Low, r.High) : Loc.F("to {0}", r.Low);

    /// <summary>The page's line and text. <paramref name="current"/>: CS2's max ping now (null: not known). Null when there is nothing to say.</summary>
    public static MaxPingAdvice Advice(MaxPingRange r, int? current)
    {
        if (r == null) return null;
        if (!r.HasTop && r.Unsure)
            return new MaxPingAdvice(current < r.Low
                    ? Loc.F("CS2's Max Acceptable Matchmaking Ping is {0}, so it won't use {1}. Set it {2}.", current, r.Slowest, Loc.F("to {0}", r.Low))
                    : Loc.F("In CS2, set Max Acceptable Matchmaking Ping to {0} or a little more, then restart CS2.", r.Low),
                Loc.F("Your slowest allowed region is {0} at {1} ms. CS2 can still reach regions you turned off through the ones you left on. Restart CS2 after changing regions, and this shows how high you can go.", r.Slowest, r.Low),
                current < r.Low);
        if (!r.HasTop)
            return new MaxPingAdvice(Loc.F("In CS2, set Max Acceptable Matchmaking Ping to {0} or more.", r.Low),
                Loc.F("Your slowest allowed region is {0} at {1} ms. In CS2, open Settings > Game and set Max Acceptable Matchmaking Ping to {1} or more, or CS2 won't use {0}.", r.Slowest, r.Low),
                current < r.Low);
        if (!r.Fits)
            return new MaxPingAdvice(Loc.F("No max ping keeps CS2 out of {0}: it's closer than {1}.", r.NearestOff, r.Slowest),
                Loc.F("CS2 can reach {0}, which is off, at about {1} ms through a region you left on, and {2}, which is on, is at {3} ms. Any Max Acceptable Matchmaking Ping that lets in {2} also lets in {0}. To stay out of {0}, turn {2} off too.",
                    r.NearestOff, r.NearestOffMs, r.Slowest, r.Low),
                true);
        var range = Between(r);
        var unsure = r.Unsure ? " " + Loc.T("CS2 measured some regions you turned off before they were off: restart CS2 so the range counts them too.") : "";
        // The same rule as the button and the match notice (SafeValue): with no safe value, no number is given as one
        if (SafeValue(r) is not int safe)
        {
            var why = TightText(r) ?? LowText(r);
            return new MaxPingAdvice(Loc.F("No safe max ping keeps CS2 out of {0}.", r.NearestOff),
                Loc.F("CS2 can still reach {0}, which is off, at about {1} ms through a region you left on.", r.NearestOff, r.NearestOffMs) + (why != null ? " " + why : "") + unsure,
                current != null);
        }
        // short: the number and where it goes (it was 60 words of how it works, and it opens by itself with the warning)
        var detail = Loc.F("CS2 can still reach {0}, which is off, at about {1} ms through a region you left on. In CS2, Settings > Game, set Max Acceptable Matchmaking Ping {2}. {3} is a safe pick (console: mm_dedicated_search_maxping {3}).",
            r.NearestOff, r.NearestOffMs, range, safe) + unsure;
        if (current is not int now) return new MaxPingAdvice(Loc.F("In CS2, set Max Acceptable Matchmaking Ping {0}.", range), detail, false);
        if (now > r.High) return new MaxPingAdvice(Loc.F("CS2's Max Acceptable Matchmaking Ping is {0}, so it can still put you in {1}. Set it {2}.", now, r.NearestOff, range), detail, true);
        if (now < r.Low) return new MaxPingAdvice(Loc.F("CS2's Max Acceptable Matchmaking Ping is {0}, so it won't use {1}. Set it {2}.", now, r.Slowest, range), detail, true);
        // In the range but less than the margin from an end: a few ms either way and it lets a region in or out
        if (!StillSafe(r, now)) return new MaxPingAdvice(Loc.F("CS2's Max Acceptable Matchmaking Ping is {0}, too close to the edge of the range. Set it to {1}.", now, safe), detail, true);
        return new MaxPingAdvice(Loc.F("CS2's Max Acceptable Matchmaking Ping is {0}: right for these regions.", now), detail, false);
    }
}
