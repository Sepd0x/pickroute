using System.Net;
using System.Net.Sockets;

namespace SRT.Core;

/// <summary>A diagnosis line: fine, to watch, to fix, or not checked.</summary>
public enum DiagLevel { Bad, Warn, Ok, Skipped }

/// <summary>
/// One line of the diagnosis. <paramref name="Key"/>: a short name (the Checks rows' telemetry names, phone, dns, relays, steam, vpn);
/// <paramref name="Detail"/>: what was found; <paramref name="Fix"/>: what to do (empty when fine).
/// </summary>
public sealed record DiagItem(string Key, string Title, DiagLevel Level, string Detail, string Fix);

/// <summary>A row of the Connection page's Checks as it is now (the panel's own state, read, not measured again).</summary>
public sealed record DiagCheckRow(string Key, string Title, bool? Ok, bool Waiting, bool Chosen, string Detail);

/// <summary>One name looked up: answered or not, how long it took, and whether every address was a local one (a filter's block page).</summary>
public sealed record DnsProbe(string Host, bool Answered, int Ms, bool LocalOnly);

/// <summary>
/// The one-button diagnosis: everything the app already checks (the phone setup's next step, the Checks rows: routes, Firewall, kill
/// switch, CS2 lock, mobile data, quality, Steam, VPN) plus what it doesn't (names resolve, Valve's relays answer, Steam's own state),
/// as a list with what is wrong first and what to do about each. It reads the Checks panel instead of measuring again, so the two
/// never disagree.
/// </summary>
public static class Diagnosis
{
    /// <summary>The names looked up: Steam's Web API and its community site.</summary>
    public static readonly string[] DnsHosts = { "api.steampowered.com", "steamcommunity.com" };
    /// <summary>A lookup slower than this is "slow".</summary>
    public const int SlowDnsMs = 1000;
    /// <summary>The closest relay this far away or more is worth a look at the allowed regions.</summary>
    public const int FarRelayMs = 150;

    /// <summary>What to do for a Checks row that needs you, by its key (none for the rows that only inform).</summary>
    public static string CheckFix(string key) => key switch
    {
        "egress" => Loc.T("Press Phone setup on the Connection page."),
        "routes" or "cs2" or "kill" => Loc.T("Turn protection off and on again."),
        "firewall" => Loc.T("Turn Windows Firewall on: Windows Security > Firewall & network protection."),
        "diff" => Loc.T("Turn off the phone's Wi-Fi so it shares mobile data."),
        "data" => Loc.T("Turn on mobile data on the phone, or press Phone setup."),
        "quality" => Loc.T("Press Change IP for another cell, or move the phone near a window."),
        "steam" => Loc.T("Wait for Steam to log on again before joining a server."),
        "vpn" => Loc.T("Turn the VPN app off while you play."),
        _ => "",
    };

    /// <summary>
    /// The Checks rows as diagnosis lines: red is to fix, amber (not chosen by you, like blocked regions) to watch, green fine,
    /// grey not checked. The phone connection row is left out when the phone setup has its own line (<paramref name="phoneLine"/>).
    /// </summary>
    public static List<DiagItem> FromChecks(IEnumerable<DiagCheckRow> rows, bool phoneLine)
    {
        var list = new List<DiagItem>();
        foreach (var r in rows ?? Enumerable.Empty<DiagCheckRow>())
        {
            if (phoneLine && r.Key == "egress") continue;
            var level = r.Ok == false ? DiagLevel.Bad : r.Waiting && !r.Chosen ? DiagLevel.Warn : r.Ok == true && !r.Waiting ? DiagLevel.Ok : DiagLevel.Skipped;
            list.Add(new DiagItem(r.Key, r.Title, level, r.Detail ?? "", level is DiagLevel.Bad or DiagLevel.Warn ? CheckFix(r.Key) : ""));
        }
        return list;
    }

    /// <summary>
    /// The phone setup's next step (<see cref="PhoneSetup.Next"/>) as a line, with its own advice. Without USB debugging but with the
    /// connection up only Change IP is missing, so it is to watch, not to fix. No phone mode skips it.
    /// </summary>
    public static DiagItem Phone(PhoneSetupState s, bool noPhone, bool samsung = false)
    {
        var title = Loc.T("Phone setup");
        if (noPhone || s == null) return new DiagItem("phone", title, DiagLevel.Skipped, Loc.T("Off: no phone mode"), "");
        var step = PhoneSetup.Next(s);
        if (step == PhoneStep.Done) return new DiagItem("phone", title, DiagLevel.Ok, PhoneSetup.Advice(step), "");
        var onlyChangeIp = step == PhoneStep.NoUsbDebugging && (s.Tethered || s.Hotspot);
        return new DiagItem("phone", title, onlyChangeIp ? DiagLevel.Warn : DiagLevel.Bad, "", PhoneSetup.Advice(step, s.Usb?.Problem, samsung));
    }

    /// <summary>Every address is loopback, private, link-local or 0.0.0.0: a filter or ad blocker answering instead of Steam.</summary>
    public static bool LocalOnly(IReadOnlyCollection<IPAddress> addrs) => addrs.Count > 0 && addrs.All(IsLocal);

    static bool IsLocal(IPAddress a)
    {
        if (IPAddress.IsLoopback(a) || a.Equals(IPAddress.Any) || a.Equals(IPAddress.IPv6Any)) return true;
        if (a.AddressFamily == AddressFamily.InterNetworkV6) return a.IsIPv6LinkLocal || a.IsIPv6SiteLocal || a.IsIPv6UniqueLocal;
        var b = a.GetAddressBytes();
        return b[0] == 10 || b[0] == 127 || b[0] == 0 || b[0] == 172 && b[1] >= 16 && b[1] <= 31 || b[0] == 192 && b[1] == 168 || b[0] == 169 && b[1] == 254;
    }

    /// <summary>
    /// Looks <paramref name="host"/> up through Windows' own resolver, <paramref name="timeoutMs"/> at most.
    /// <paramref name="resolve"/> stands in for it in tests.
    /// </summary>
    public static async Task<DnsProbe> Resolve(string host, int timeoutMs = 3000, Func<string, CancellationToken, Task<IPAddress[]>> resolve = null)
    {
        resolve ??= System.Net.Dns.GetHostAddressesAsync;
        using var limit = new CancellationTokenSource(timeoutMs);
        var t0 = Environment.TickCount64;
        try
        {
            var addrs = await resolve(host, limit.Token);
            var ms = (int)(Environment.TickCount64 - t0);
            return addrs == null || addrs.Length == 0 ? new DnsProbe(host, false, ms, false) : new DnsProbe(host, true, ms, LocalOnly(addrs));
        }
        catch { return new DnsProbe(host, false, (int)(Environment.TickCount64 - t0), false); }
    }

    /// <summary>The names line: none answered, a local answer (blocked), slow, or fine with the slowest time.</summary>
    public static DiagItem Dns(IReadOnlyList<DnsProbe> probes)
    {
        var title = Loc.T("Addresses (DNS)");
        if (probes == null || probes.Count == 0) return new DiagItem("dns", title, DiagLevel.Skipped, "", "");
        if (probes.All(p => !p.Answered))
            return new DiagItem("dns", title, DiagLevel.Bad, Loc.T("Steam's addresses don't load: the DNS server doesn't answer."),
                Loc.T("Restart the router or the phone's mobile data. If it keeps failing, set another DNS (like 1.1.1.1) in Windows."));
        if (probes.Any(p => p.LocalOnly))
            return new DiagItem("dns", title, DiagLevel.Bad, Loc.T("Steam's addresses come back as local ones: a filter or ad blocker is blocking Steam."),
                Loc.T("Allow Steam in that filter, or set another DNS in Windows."));
        var slowest = probes.Where(p => p.Answered).Max(p => p.Ms);
        if (probes.Any(p => !p.Answered) || slowest >= SlowDnsMs)
            return new DiagItem("dns", title, DiagLevel.Warn, Loc.F("Steam's addresses load slowly or not every time ({0} ms).", slowest),
                Loc.T("Restart the router or the phone's mobile data."));
        return new DiagItem("dns", title, DiagLevel.Ok, Loc.F("Steam's addresses load ({0} ms).", slowest), "");
    }

    /// <summary>
    /// The relays line, from the ping of the allowed regions (region id to ms, -1 without an answer: the Regions page's own ping).
    /// None answering is to watch, not to fix: some networks just don't answer pings.
    /// </summary>
    public static DiagItem Relays(IReadOnlyDictionary<string, int> pings)
    {
        var title = Loc.T("Valve relays");
        if (pings == null || pings.Count == 0) return new DiagItem("relays", title, DiagLevel.Skipped, Loc.T("Measure the ping first: press Refresh."), "");
        var answered = pings.Values.Where(v => v >= 0).ToList();
        if (answered.Count == 0)
            return new DiagItem("relays", title, DiagLevel.Warn, Loc.T("No Valve relay answered the ping."),
                Loc.T("Some networks block pings. If CS2 can't find a match either, try Change IP or another network."));
        var best = answered.Min();
        if (best >= FarRelayMs)
            return new DiagItem("relays", title, DiagLevel.Warn, Loc.F("The closest allowed region is {0} ms away.", best),
                Loc.T("Allow a closer region on the Regions page."));
        return new DiagItem("relays", title, DiagLevel.Ok, Loc.F("{0} of {1} regions answer, the closest in {2} ms.", answered.Count, pings.Count, best), "");
    }

    /// <summary>
    /// CS2's Max Acceptable Matchmaking Ping against the regions you turned off (<see cref="MaxPing"/>): a max ping that lets CS2 put
    /// you in a region that is off, or keeps out one you left on, is to watch; one in the range is fine. Not checked with every region
    /// on (<paramref name="off"/> 0), without a ping, or when CS2's setting isn't known yet (CS2 not started on this account).
    /// </summary>
    public static DiagItem MaxPingLine(MaxPingRange range, int? current, int off)
    {
        var title = Loc.T("CS2 max ping");
        if (off <= 0) return new DiagItem("maxping", title, DiagLevel.Skipped, Loc.T("Every region is on: nothing to match."), "");
        var advice = MaxPing.Advice(range, current);
        if (advice == null) return new DiagItem("maxping", title, DiagLevel.Skipped, Loc.T("Measure the ping first: press Refresh."), "");
        // Not known how close the regions turned off are (CS2 hasn't measured them since): nothing to call fine yet
        if (current == null || (!advice.Alert && range is { HasTop: false, Unsure: true })) return new DiagItem("maxping", title, DiagLevel.Skipped, advice.Head, "");
        if (advice.Alert) return new DiagItem("maxping", title, DiagLevel.Warn, advice.Head, Loc.T("In CS2: Settings > Game > Max Acceptable Matchmaking Ping."));
        return new DiagItem("maxping", title, DiagLevel.Ok, Loc.F("CS2's max ping ({0}) fits the regions you allow.", current.Value), "");
    }

    /// <summary>Steam's state as a line: your side is to fix, Valve's to watch (nothing to fix here), unknown not checked.</summary>
    public static DiagItem Steam(SteamVerdict v, int recentDrops, bool hasKey)
    {
        var level = SteamStatus.IsYours(v) ? DiagLevel.Bad : SteamStatus.IsValves(v) ? DiagLevel.Warn : v == SteamVerdict.AllGood ? DiagLevel.Ok : DiagLevel.Skipped;
        var detail = SteamStatus.Text(v, recentDrops) + (hasKey || v == SteamVerdict.Unknown ? "" : " " + SteamStatus.NoKeyHint);
        return new DiagItem("steamstatus", Loc.T("Steam status"), level, detail, SteamStatus.Fix(v));
    }

    /// <summary>
    /// The Steam line of a run through the phone when Windows sends Steam's Web API through another connection (Game only without
    /// Steam on the phone): what Steam answered came through home, and the line says so instead of passing it as the phone's.
    /// </summary>
    public static DiagItem CheckedAtHome(DiagItem steam) => steam == null ? null
        : steam with { Detail = (steam.Detail + " " + Loc.T("Checked through the home network: Steam doesn't go through the phone in this mode.")).Trim() };

    /// <summary>To fix first, then to watch, then fine, then not checked; the order inside each kept.</summary>
    public static List<DiagItem> Order(IEnumerable<DiagItem> items) => items.Where(i => i != null).OrderBy(i => (int)i.Level).ToList();

    /// <summary>The line above the list.</summary>
    public static string Summary(IReadOnlyCollection<DiagItem> items)
    {
        int bad = items.Count(i => i.Level == DiagLevel.Bad), warn = items.Count(i => i.Level == DiagLevel.Warn);
        return bad == 0 && warn == 0 ? Loc.T("Nothing wrong found.") : Loc.F("To fix: {0}. To watch: {1}.", bad, warn);
    }

    /// <summary>The result as plain text, to copy for help: one line per item, the fix under it.</summary>
    public static string Text(IReadOnlyCollection<DiagItem> items)
    {
        var sb = new System.Text.StringBuilder(Summary(items)).AppendLine();
        foreach (var i in items)
        {
            var mark = i.Level switch { DiagLevel.Bad => "[x]", DiagLevel.Warn => "[!]", DiagLevel.Ok => "[ok]", _ => "[-]" };
            sb.Append(mark).Append(' ').Append(i.Title);
            if (!string.IsNullOrEmpty(i.Detail)) sb.Append(": ").Append(i.Detail);
            sb.AppendLine();
            if (!string.IsNullOrEmpty(i.Fix)) sb.Append("     ").AppendLine(i.Fix);
        }
        return sb.ToString().TrimEnd();
    }
}
