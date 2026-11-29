using System.Text;
using System.Text.RegularExpressions;

namespace SRT.Core;

/// <summary>
/// One site of CS2's own ping table in console.log: "dlhr: 38ms via mad (front=16ms, back=22ms)" is Via "mad", Back 22;
/// "mad: 16ms via direct route" is Via null.
/// </summary>
public sealed record Cs2Pop(string Code, int Ms, string Via, int Back);

/// <summary>CS2's last ping table ("Measured RTT to 35 POPs.  mm_dedicated_search_maxping=150") and the max ping it had then.</summary>
public sealed record Cs2PingTable(IReadOnlyDictionary<string, Cs2Pop> Pops, int? MaxPing);

/// <summary>A region of the Regions page, as the max ping advice needs it. Ms: the app's ping (negative = not measured or no answer).</summary>
public sealed record RegionPing(string City, IReadOnlyList<string> Codes, bool Allowed, int Ms);

/// <summary>
/// The Max Acceptable Matchmaking Ping that fits the regions left on. Low: the slowest allowed region (under it CS2 never uses that
/// region). NearestOff: the closest region turned off, at the ping CS2 gives it through a relay you allowed (29 Nov: CS2 still
/// rates blocked regions through the allowed relays, "fra=/41" in its ping location, and the match can be there). High is one under
/// it. No NearestOff: nothing caps it from above. Fits is false when a region turned off is closer than one left on.
/// </summary>
public sealed record MaxPingRange(string Slowest, int Low, string NearestOff, int NearestOffMs)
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
/// region turned off lets matchmaking put you there through an allowed relay: the owner had Madrid only, a limit of 150, and got
/// a Stockholm server through Madrid (29 Nov, "Ping = 64 = 16+48"). So the page gives a range, not "or more".
/// </summary>
public static class MaxPing
{
    /// <summary>CS2's own default. Its convars file leaves the line out at the default (four accounts seen on 29 Nov, CS2 said 150).</summary>
    public const int Cs2Default = 150;

    const RegexOptions O = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled;
    static readonly Regex Header = new(@"Measured RTT to \d+ POPs\.(?:.*?mm_dedicated_search_maxping\s*=\s*(\d+))?", O);
    static readonly Regex Pop = new(@"^\s*(?:\d{2}/\d{2}\s+\d{2}:\d{2}:\d{2}\s+)?([a-z0-9]+):\s*(\d+)\s*ms\s+via\s+(?:direct route|([a-z0-9]+)\s*\(front=\d+\s*ms,\s*back=(\d+)\s*ms\))", O);
    static readonly Regex Convar = new("\"mm_dedicated_search_maxping\"\\s+\"(\\d+)\"", O);

    /// <summary>The last whole table in CS2's console lines (null when there is none).</summary>
    public static Cs2PingTable ReadTable(IEnumerable<string> lines)
    {
        Dictionary<string, Cs2Pop> cur = null, last = null;
        int? max = null, lastMax = null;
        void Close()
        {
            if (cur?.Count > 0) { last = cur; lastMax = max; }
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
        return last == null ? null : new Cs2PingTable(last, lastMax);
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
            return ReadTable(text.Split('\n').Select(l => l.TrimEnd('\r')));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The max ping in an account's cs2_user_convars file: its line, or CS2's default when the file leaves it out. Null: no file.</summary>
    public static int? ReadConvars(string text)
    {
        if (text == null) return null;
        var m = Convar.Match(text);
        return m.Success && int.TryParse(m.Groups[1].Value, out var v) ? v : Cs2Default;
    }

    /// <summary>The max ping CS2 has now: the newer of the convars file (saved when the setting changes) and the last table of the log.</summary>
    public static int? Current(int? file, DateTime? fileAt, int? log, DateTime? logAt) =>
        file == null ? log : log == null ? file : (logAt ?? DateTime.MinValue) > (fileAt ?? DateTime.MinValue) ? log : file;

    /// <summary>
    /// How close CS2 sees a region turned off. Through an allowed relay when CS2's table says so: that region's ping now plus the
    /// relay's leg to it (the leg doesn't depend on your connection, so a table of another connection still counts). Else the app's
    /// own ping to it (only cs2.exe is blocked), close to what CS2 gets. -1: neither is known.
    /// </summary>
    public static int Reach(RegionPing off, IReadOnlyList<RegionPing> regions, Cs2PingTable table)
    {
        var best = int.MaxValue;
        if (table != null)
            foreach (var code in off.Codes ?? Array.Empty<string>())
                if (table.Pops.TryGetValue(code, out var p) && p.Via != null
                    && regions.FirstOrDefault(r => r.Allowed && r.Ms >= 0 && (r.Codes ?? Array.Empty<string>()).Contains(p.Via, StringComparer.OrdinalIgnoreCase)) is { } via)
                    best = Math.Min(best, via.Ms + p.Back);
        if (best == int.MaxValue && off.Ms >= 0) best = off.Ms;
        return best == int.MaxValue ? -1 : best;
    }

    /// <summary>The range for the regions left on (null when no allowed region has a ping).</summary>
    public static MaxPingRange Range(IReadOnlyList<RegionPing> regions, Cs2PingTable table)
    {
        var slowest = regions.Where(r => r.Allowed && r.Ms >= 0).OrderByDescending(r => r.Ms).FirstOrDefault();
        if (slowest == null) return null;
        string near = null;
        var nearMs = int.MaxValue;
        foreach (var r in regions.Where(r => !r.Allowed))
            if (Reach(r, regions, table) is var ms and >= 0 && ms < nearMs) (near, nearMs) = (r.City, ms);
        return new MaxPingRange(slowest.City, slowest.Ms, near, near == null ? -1 : nearMs);
    }

    /// <summary>"between 32 and 37", or "to 32" when the range is one number.</summary>
    static string Between(MaxPingRange r) => r.High > r.Low ? Loc.F("between {0} and {1}", r.Low, r.High) : Loc.F("to {0}", r.Low);

    /// <summary>The page's line and text. <paramref name="current"/>: CS2's max ping now (null: not known). Null when there is nothing to say.</summary>
    public static MaxPingAdvice Advice(MaxPingRange r, int? current)
    {
        if (r == null) return null;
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
        var detail = Loc.F("Your slowest allowed region is {0} at {1} ms. CS2 can still reach {2}, which is off, at about {3} ms through a region you left on, and can put you on a server there. In CS2, open Settings > Game and set Max Acceptable Matchmaking Ping {4} ({5} is a safe pick; in the console: mm_dedicated_search_maxping {5}).",
            r.Slowest, r.Low, r.NearestOff, r.NearestOffMs, range, r.Pick);
        if (current is not int now) return new MaxPingAdvice(Loc.F("In CS2, set Max Acceptable Matchmaking Ping {0}.", range), detail, false);
        if (now > r.High) return new MaxPingAdvice(Loc.F("CS2's Max Acceptable Matchmaking Ping is {0}, so it can still put you in {1}. Set it {2}.", now, r.NearestOff, range), detail, true);
        if (now < r.Low) return new MaxPingAdvice(Loc.F("CS2's Max Acceptable Matchmaking Ping is {0}, so it won't use {1}. Set it {2}.", now, r.Slowest, range), detail, true);
        return new MaxPingAdvice(Loc.F("CS2's Max Acceptable Matchmaking Ping is {0}: right for these regions.", now), detail, false);
    }
}
