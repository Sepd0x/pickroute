namespace SRT.Core;

/// <summary>
/// Plan V (28 Nov.): every service the app itself talks to, what for and when, for Settings > Privacy > What the app contacts and
/// docs/TELEMETRY.md (the same list). A test (tests/ContatosVTests.cs) reads every address in the code and fails when one has no
/// line here, or when a line names an address the code no longer has, as the docs/TELEMETRY.md test does with the fields.
/// Links the app opens (GitHub issues, Leetify, csstats.gg, the release page) go through your browser, not the app: <see cref="BrowserOnly"/>.
/// </summary>
public static class Contacts
{
    /// <summary>The settings that decide whether a service is asked now.</summary>
    public sealed record State(bool CheckUpdates, bool CountUpdates, bool Stats, bool Phone, bool Accounts, bool Profiles);

    /// <summary>One line: the addresses (none for Valve's relays and your servers, which come from lists), what for and when, and whether it is on now.</summary>
    public sealed record Contact(string Name, string[] Hosts, string What, Func<State, bool> On);

    public static readonly Contact[] All =
    {
        new("Pickroute's server", ["stats.cs2ipchanger.workers.dev"],
            "The daily update check, counted per day and channel with no ID and no IP kept (Settings > Count my daily update check).", s => s.CheckUpdates && s.CountUpdates),
        new("Pickroute's server", ["stats.cs2ipchanger.workers.dev"],
            "Usage stats, only with Settings > Send usage stats on.", s => s.Stats),
        new("GitHub", ["api.github.com", "github.com"],
            "The update check when the count is off, once a week, by hand or when our server doesn't answer, and the download of an update you accept.", s => s.CheckUpdates),
        new("Steam", ["api.steampowered.com"],
            "Valve's list of regions (no key) at the start and every hour while regions are off; bans and profiles with your Steam Web API key.", _ => true),
        new("Steam", ["steamcommunity.com", "avatars.steamstatic.com", "avatars.akamai.steamstatic.com", "avatars.cloudflare.steamstatic.com", "avatars.fastly.steamstatic.com"],
            "Profiles, pictures and bans of your Steam accounts.", s => s.Accounts || s.Profiles),
        new("Steam", ["login.steampowered.com"],
            "Signing in to an account on the Profiles page, only when you do.", s => s.Profiles),
        new("Public IP", ["api.ipify.org", "ipv4.icanhazip.com", "checkip.amazonaws.com", Net.EchoIp],
            "Your home IP and the phone's IP, only with the phone features on.", s => s.Phone),
        new("ipwho.is", ["ipwho.is"],
            "The carrier and city of your home IP and of the phone's IP, each asked through its own connection, only with the phone features on.", s => s.Phone),
        new("Google", ["dl.google.com"],
            "The ADB phone tool, when Phone setup or Install downloads it.", s => s.Phone),
        new("Valve's relays", [],
            "Their IPs from Valve's list: the ping and Test the connection on the Regions page (ICMP).", _ => true),
        new("Your servers", [],
            "The game servers on your Servers page: their name, map and players (A2S) and their ping.", s => s.Phone),
    };

    /// <summary>Addresses in the code that the app only opens in your browser (or that aren't addresses at all, like XAML's namespaces).</summary>
    public static readonly string[] BrowserOnly = { "leetify.com", "csstats.gg", "schemas.microsoft.com" };

    /// <summary>Every address of the list, once.</summary>
    public static IEnumerable<string> Hosts => All.SelectMany(c => c.Hosts).Distinct(StringComparer.OrdinalIgnoreCase);
}
