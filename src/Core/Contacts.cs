namespace SRT.Core;

/// <summary>
/// Every service the app itself talks to, what for and when, for Settings > Privacy > What the app contacts and
/// docs/TELEMETRY.md (the same list). A test (tests/ContatosVTests.cs) reads every address in the code and fails when one has no
/// line here, or when a line names an address the code no longer has, as the docs/TELEMETRY.md test does with the fields.
/// Links the app opens (GitHub issues, Leetify, csstats.gg, the release page) go through your browser, not the app: <see cref="BrowserOnly"/>.
/// </summary>
public static class Contacts
{
    /// <summary>
    /// The settings that decide whether a service is asked now. <paramref name="Following"/>: the phone features are on and a player is
    /// followed on Servers, whose Steam profile is read every 2 minutes. <paramref name="SteamGames"/>: Idle and Achievements are on.
    /// <paramref name="DiscordOwnApp"/>: an own Discord Application ID is typed in, so the Discord page asks for its name.
    /// <paramref name="Discord"/>: Show CS2 on Discord is on, so the app asks Pickroute's site whether it serves the pictures it would send.
    /// </summary>
    public sealed record State(bool CheckUpdates, bool CountUpdates, bool Stats, bool Phone, bool Accounts, bool Profiles, bool Following = false, bool SteamGames = false,
        bool DiscordOwnApp = false, bool Discord = false, bool DataUpdates = false);

    /// <summary>
    /// One line: the addresses (none for Valve's relays and your servers, which come from lists), what for and when, and whether it is on
    /// now. <paramref name="Redirects"/>: where those addresses send the app on (a download, a picture's link), which the code never
    /// writes out, so the test checks them against what the code accepts. "*." is any name under it.
    /// </summary>
    public sealed record Contact(string Name, string[] Hosts, string What, Func<State, bool> On, string[] Redirects = null)
    {
        /// <summary>The addresses shown: the code's, then the redirects'.</summary>
        public IEnumerable<string> Shown => Hosts.Concat(Redirects ?? Array.Empty<string>());
    }

    public static readonly Contact[] All =
    {
        new("Pickroute's server", ["stats.cs2ipchanger.workers.dev"],
            "An anonymous signal with no ID, to check for updates and now and then while the app is open (Settings > Updates > Count my daily update check).", s => s.CheckUpdates && s.CountUpdates),
        new("Pickroute's server", ["stats.cs2ipchanger.workers.dev"],
            "Usage stats, only with Settings > Privacy > Send usage stats on.", s => s.Stats),
        new("Pickroute's server", ["stats.cs2ipchanger.workers.dev"],
            "Feature ideas: the list when you open Log > Feature ideas, and an idea or a vote only when you press its button.", _ => true),
        new("Pickroute's server", ["stats.cs2ipchanger.workers.dev"],
            "Report a problem: what you write and, when ticked, the bug report's .zip, only when you press Send after checking it.", _ => true),
        new("Pickroute's server", ["stats.cs2ipchanger.workers.dev"],
            "Replies from the developer: at most once a day, only while a report you sent in the last 90 days is open, the app asks for them with each report's own random token; your answer only when you press Send reply.", _ => true),
        new("Pickroute's server", ["stats.cs2ipchanger.workers.dev"],
            "The test under load on the Network test page, only when you press Test under load: up to 16 MB down and up through the phone and 48 MB at home, nothing kept.", _ => true),
        new("GitHub", ["api.github.com", "github.com"],
            "The update check when the count is off, once a week, by hand, when our server doesn't answer or for a second check on the same UTC day when the app opens, and the download of an update you accept.", s => s.CheckUpdates,
            ["*.githubusercontent.com"]),   // github.com/.../releases/download/... answers with a redirect to GitHub's file servers
        new("GitHub", ["raw.githubusercontent.com"],
            "The project config, once a day, only with the update check on and its count off (with the count on, it comes with our server's answer).", s => s.CheckUpdates && !s.CountUpdates),
        new("Steam", ["api.steampowered.com"],
            "Valve's list of regions (no key) at the start and every hour while regions are off; bans and profiles with your Steam Web API key; Steam's state and CS2 matchmaking when you run the Network test.", _ => true),
        new("Steam", ["steamcommunity.com", "avatars.steamstatic.com", "avatars.akamai.steamstatic.com", "avatars.cloudflare.steamstatic.com", "avatars.fastly.steamstatic.com"],
            "Profiles, pictures and bans of your Steam accounts, and the Steam profile of a player you flag or follow on Servers.", s => s.Accounts || s.Profiles || s.Following,
            ["*.steamstatic.com", "steamcdn-a.akamaihd.net"]),   // a picture's link comes from the profile (SteamProfiles.AvatarUrl accepts these)
        new("Steam", ["cdn.steamstatic.com"],
            "The pictures of a game's achievements, when you open that game on the Achievements page.", s => s.SteamGames),
        new("Steam", ["login.steampowered.com"],
            "Signing in to an account on the Profiles page, only when you do.", s => s.Profiles),
        new("Public IP", ["api.ipify.org", "ipv4.icanhazip.com", "checkip.amazonaws.com", Net.EchoIp],
            "Your home IP and the phone's IP, only with the phone features on.", s => s.Phone),
        new("ipwho.is", ["ipwho.is"],
            "The carrier and city of your home IP and of the phone's IP, each asked through its own connection, only with the phone features on.", s => s.Phone),
        new("Google", ["dl.google.com"],
            "The ADB phone tool, when Phone setup or Install downloads it.", s => s.Phone),
        new("Discord", ["discord.com"],
            "The public name of the Discord application whose ID you typed under Discord > Advanced, once, so the preview shows the name Discord will show; nothing about you goes with it.", s => s.DiscordOwnApp),
        new("catbox.moe", ["catbox.moe"],
            "A picture you pick with Upload image on the Discord page, only after you press Upload: it goes to this free image host so Discord can show it, and anyone with its link can see it. Only the picture goes, without its name, place or camera.", s => s.Discord),
        new("Pickroute's site", ["sepd0x.github.io"],
            "Whether it serves the Discord page's pictures you picked (Route, Servers, the shield, No image), once per picture, only with Show CS2 on Discord on, so Discord never gets a link that doesn't work; nothing about you goes with it.", s => s.Discord),
        new("Pickroute's site", ["sepd0x.github.io"],
            "Data updates: the signed lists and settings for this version, once a day and when you press Check now, only with Check for updates and Data updates on; nothing about you goes with it.", s => s.CheckUpdates && s.DataUpdates),
        new("Valve's relays", [],
            "Their IPs from Valve's list: the ping and Test each region on the Regions page (ICMP).", _ => true),
        new("Your servers", [],
            "The game servers on your Servers page: their name, map and players (A2S) and their ping.", s => s.Phone),
    };

    /// <summary>
    /// Addresses in the code that the app only opens in your browser (or that aren't addresses at all, like XAML's namespaces). The
    /// Discord page's images are addresses the app hands to Discord, which Discord fetches (the app draws its own copies): the logo,
    /// Pickroute's application icon on cdn.discordapp.com, is one.
    /// </summary>
    public static readonly string[] BrowserOnly = { "leetify.com", "csstats.gg", "schemas.microsoft.com", "www.virustotal.com", "cdn.discordapp.com" };

    /// <summary>Every address of the list that the code writes out, once.</summary>
    public static IEnumerable<string> Hosts => All.SelectMany(c => c.Hosts).Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every address shown, the redirects too, once.</summary>
    public static IEnumerable<string> Shown => All.SelectMany(c => c.Shown).Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>The list names <paramref name="host"/>, itself or under a "*." line (which also covers the name without a part in front).</summary>
    public static bool Listed(string host) => Shown.Any(h => h.StartsWith("*.", StringComparison.Ordinal)
        ? host.EndsWith(h[1..], StringComparison.OrdinalIgnoreCase) || host.Equals(h[2..], StringComparison.OrdinalIgnoreCase)
        : host.Equals(h, StringComparison.OrdinalIgnoreCase));
}
