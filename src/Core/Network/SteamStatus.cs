using System.Net.Http;
using System.Text.Json;

namespace SRT.Core;

/// <summary>How one of Valve's services is doing, from the words Valve's status uses.</summary>
public enum ServiceLevel { Unknown, Ok, Slow, Down }

/// <summary>
/// Steam's Web API asked with no key (ISteamWebAPIUtil/GetServerInfo). <paramref name="Answered"/>: an HTTP answer came back at all
/// (Valve's side is reachable); <paramref name="Ok"/>: it was the server time as expected; <paramref name="Status"/>: the HTTP code (null
/// without an answer); <paramref name="Ms"/>: how long it took.
/// </summary>
public sealed record SteamWebProbe(bool Answered, bool Ok, int? Status, int Ms)
{
    public static readonly SteamWebProbe NoAnswer = new(false, false, null, 0);
}

/// <summary>One CS2 datacenter as Valve's status lists it ("EU West": capacity "full", load "low").</summary>
public sealed record Cs2Datacenter(string Name, string Capacity, string Load)
{
    public ServiceLevel Level => SteamStatus.DatacenterLevel(Capacity, Load);
}

/// <summary>CS2's game servers status (ICSGOServers_730/GetGameServersStatus, needs a Steam Web API key).</summary>
public sealed record Cs2ServersStatus(string SessionsLogon, string Community, string Scheduler, int? SearchSecondsAvg, int? OnlinePlayers,
    IReadOnlyList<Cs2Datacenter> Datacenters)
{
    /// <summary>Signing in to CS2's game coordinator.</summary>
    public ServiceLevel Logon => SteamStatus.Level(SessionsLogon);
    /// <summary>The matchmaking scheduler (finding a match).</summary>
    public ServiceLevel Matchmaking => SteamStatus.Level(Scheduler);
}

/// <summary>Is Steam down or is it you: the answer and the one thing to do.</summary>
public enum SteamVerdict { Unknown, AllGood, YourInternet, SteamDown, Cs2Down, Cs2Slow, DropsHere }

/// <summary>
/// "Is Steam down or is it me", from three places: Steam's Web API asked with no key (does Valve answer at all), CS2's status asked
/// with the Steam Web API key the person already put in Settings (the game coordinator and matchmaking), and this PC's Steam log
/// (<see cref="SteamLogWatcher"/>: drops from Valve in the last minutes). Valve has no public status page; this reads only what
/// its own API says. The key goes only to api.steampowered.com, never into a log or an error.
/// </summary>
public static class SteamStatus
{
    public const string ServerInfoUrl = "https://api.steampowered.com/ISteamWebAPIUtil/GetServerInfo/v1/";
    public const string Cs2StatusUrl = "https://api.steampowered.com/ICSGOServers_730/GetGameServersStatus/v1/";
    /// <summary>The window for this PC's drops, and how many in it say the problem is the connection here.</summary>
    public static readonly TimeSpan DropWindow = TimeSpan.FromMinutes(30);
    public const int DropsForProblem = 2;
    /// <summary>A drop this soon after the app changed the IP (it cuts Steam's old connections on purpose) doesn't count.</summary>
    public static readonly TimeSpan AfterAppCut = TimeSpan.FromSeconds(15);

    /// <summary>A service word from Valve's status: normal is fine, delayed or surge is slow, critical or offline is down.</summary>
    public static ServiceLevel Level(string word) => word?.Trim().ToLowerInvariant() switch
    {
        "normal" or "idle" or "low" or "medium" or "high" or "full" => ServiceLevel.Ok,
        "delayed" or "surge" or "slow" or "degraded" => ServiceLevel.Slow,
        "critical" or "offline" or "down" => ServiceLevel.Down,
        _ => ServiceLevel.Unknown,
    };

    /// <summary>
    /// A datacenter: offline capacity or load is down; low capacity or a surge is slow; full capacity with any normal load is fine
    /// (Valve says "full" when all of it is online, not when it is overloaded).
    /// </summary>
    public static ServiceLevel DatacenterLevel(string capacity, string load)
    {
        var c = capacity?.Trim().ToLowerInvariant();
        var l = load?.Trim().ToLowerInvariant();
        if (c == "offline" || l == "offline") return ServiceLevel.Down;
        if (c == "low" || l == "surge") return ServiceLevel.Slow;
        if (c is "full" or "high" or "medium" && l is "idle" or "low" or "medium" or "high" or "full") return ServiceLevel.Ok;
        return ServiceLevel.Unknown;
    }

    /// <summary>GetServerInfo's answer is right: a JSON object with the server time.</summary>
    public static bool ServerInfoOk(string json)
    {
        try
        {
            using var d = JsonDocument.Parse(json);
            return d.RootElement.ValueKind == JsonValueKind.Object && d.RootElement.TryGetProperty("servertime", out var t) && t.ValueKind == JsonValueKind.Number;
        }
        catch (JsonException) { return false; }
    }

    /// <summary>CS2's status from its JSON, or null when it isn't the shape Valve sends.</summary>
    public static Cs2ServersStatus ParseCs2(string json)
    {
        try
        {
            using var d = JsonDocument.Parse(json);
            if (!d.RootElement.TryGetProperty("result", out var r) || r.ValueKind != JsonValueKind.Object) return null;
            static string Str(JsonElement o, string name) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            static int? Num(JsonElement o, string name) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;
            var services = r.TryGetProperty("services", out var s) ? s : default;
            var mm = r.TryGetProperty("matchmaking", out var m) ? m : default;
            var dcs = new List<Cs2Datacenter>();
            if (r.TryGetProperty("datacenters", out var dc) && dc.ValueKind == JsonValueKind.Object)
                foreach (var p in dc.EnumerateObject()) dcs.Add(new Cs2Datacenter(p.Name, Str(p.Value, "capacity"), Str(p.Value, "load")));
            if (services.ValueKind != JsonValueKind.Object && mm.ValueKind != JsonValueKind.Object) return null;
            return new Cs2ServersStatus(Str(services, "SessionsLogon"), Str(services, "SteamCommunity"), Str(mm, "scheduler"),
                Num(mm, "search_seconds_avg"), Num(mm, "online_players"), dcs);
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Asks GetServerInfo (no key). Never throws: no answer is <see cref="SteamWebProbe.NoAnswer"/>.</summary>
    public static async Task<SteamWebProbe> ProbeWeb(HttpClient http, CancellationToken ct = default)
    {
        var t0 = Environment.TickCount64;
        try
        {
            using var r = await http.GetAsync(ServerInfoUrl, ct);
            var body = await r.Content.ReadAsStringAsync(ct);
            return new SteamWebProbe(true, r.IsSuccessStatusCode && ServerInfoOk(body), (int)r.StatusCode, (int)(Environment.TickCount64 - t0));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { return SteamWebProbe.NoAnswer; }
    }

    /// <summary>The URL for CS2's status with the key. Only for <see cref="FetchCs2"/>: it holds the key, so it is never written anywhere.</summary>
    public static string Cs2Url(string apiKey) => Cs2StatusUrl + "?key=" + Uri.EscapeDataString(apiKey.Trim());

    /// <summary>
    /// CS2's status with the person's Steam Web API key. Null without a key, or when Valve refuses it (403: a wrong or revoked key)
    /// or doesn't answer. Never throws, and nothing it returns holds the key.
    /// </summary>
    public static async Task<Cs2ServersStatus> FetchCs2(HttpClient http, string apiKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey)) return null;
        try
        {
            using var r = await http.GetAsync(Cs2Url(apiKey), ct);
            if (!r.IsSuccessStatusCode) return null;
            return ParseCs2(await r.Content.ReadAsStringAsync(ct));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { return null; }
    }

    /// <summary>
    /// This PC's drops from Valve in the last <see cref="DropWindow"/> (Steam's log, local time), without the ones right after the app
    /// itself changed the IP (<paramref name="appCuts"/>): those are on purpose.
    /// </summary>
    public static int RecentDrops(IEnumerable<DateTime> drops, DateTime now, IEnumerable<DateTime> appCuts = null)
    {
        var cuts = appCuts?.ToList() ?? new();
        return drops?.Count(d => d <= now && now - d <= DropWindow && !cuts.Any(c => d >= c && d - c <= AfterAppCut)) ?? 0;
    }

    /// <summary>
    /// The answer. <paramref name="internet"/>: another site answered through the same connection (null = not asked).
    /// <paramref name="cs2"/>: null without a key. <paramref name="recentDrops"/>: <see cref="RecentDrops"/>.
    /// Valve not answering while the internet works is Steam; nothing answering is your connection; Valve fine while this PC's Steam
    /// keeps dropping is your connection too. <paramref name="localBlock"/>: Steam's names resolved to a local address (a filter on
    /// this PC or network): then a Steam that doesn't answer, or answers with something else, is that filter, not Valve, so it can't tell.
    /// </summary>
    public static SteamVerdict Verdict(SteamWebProbe web, bool? internet, Cs2ServersStatus cs2, int recentDrops, bool localBlock = false)
    {
        if (web == null || localBlock && !web.Ok) return SteamVerdict.Unknown;
        if (!web.Answered) return internet switch { false => SteamVerdict.YourInternet, true => SteamVerdict.SteamDown, _ => SteamVerdict.Unknown };
        // An answer that isn't the server time (a 5xx, a busy page) is Valve's side: the request reached it
        if (!web.Ok) return SteamVerdict.SteamDown;
        if (cs2 != null)
        {
            if (cs2.Logon == ServiceLevel.Down || cs2.Matchmaking == ServiceLevel.Down) return SteamVerdict.Cs2Down;
            if (cs2.Logon == ServiceLevel.Slow || cs2.Matchmaking == ServiceLevel.Slow) return SteamVerdict.Cs2Slow;
        }
        return recentDrops >= DropsForProblem ? SteamVerdict.DropsHere : SteamVerdict.AllGood;
    }

    /// <summary>Whose problem it is: Valve's, yours, or nobody's (fine or unknown).</summary>
    public static bool IsValves(SteamVerdict v) => v is SteamVerdict.SteamDown or SteamVerdict.Cs2Down or SteamVerdict.Cs2Slow;
    public static bool IsYours(SteamVerdict v) => v is SteamVerdict.YourInternet or SteamVerdict.DropsHere;

    /// <summary>The answer in one line.</summary>
    public static string Text(SteamVerdict v, int recentDrops = 0) => v switch
    {
        SteamVerdict.AllGood => Loc.T("Steam is fine."),
        SteamVerdict.YourInternet => Loc.T("It's your connection: nothing on the internet answers."),
        SteamVerdict.SteamDown => Loc.T("Steam is down: Valve doesn't answer, but your internet works."),
        SteamVerdict.Cs2Down => Loc.T("CS2 matchmaking is down at Valve."),
        SteamVerdict.Cs2Slow => Loc.T("CS2 matchmaking is slow at Valve right now."),
        SteamVerdict.DropsHere => Loc.F("Steam is fine, but Steam on this PC dropped {0} times in 30 minutes.", recentDrops),
        _ => Loc.T("Couldn't tell: Steam didn't answer."),
    };

    /// <summary>What to do about it (empty when nothing).</summary>
    public static string Fix(SteamVerdict v) => v switch
    {
        SteamVerdict.YourInternet => Loc.T("Check the phone's mobile data, the cable or the router."),
        SteamVerdict.SteamDown or SteamVerdict.Cs2Down => Loc.T("Nothing to fix on your side, and a new IP won't help. Try again in a few minutes."),
        SteamVerdict.Cs2Slow => Loc.T("Searches may take longer. A new IP won't help."),
        SteamVerdict.DropsHere => Loc.T("The phone and route lines of this test show what drops."),
        SteamVerdict.Unknown => Loc.T("Try again in a minute."),
        _ => "",
    };

    /// <summary>The line under the answer when there is no key: what the key would add.</summary>
    public static string NoKeyHint => Loc.T("Add a Steam Web API key in Settings > Steam and CS2 to also see CS2 matchmaking.");

    /// <summary>The datacenters Valve lists as down, by name (empty when none or no key).</summary>
    public static List<string> DatacentersDown(Cs2ServersStatus cs2) =>
        cs2?.Datacenters.Where(d => d.Level == ServiceLevel.Down).Select(d => d.Name).ToList() ?? new();
}
