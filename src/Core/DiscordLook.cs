using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SRT.Core;

/// <summary>
/// Where CS2 is, as far as the app knows it (console.log, the server the app opened, CS2's Game State Integration): nothing more exact.
/// InMatch: CS2 is on a map, but not where (no console.log and no join of the app's): "In a match", with the lines for everywhere.
/// </summary>
public enum PlayWhere { Menu, Matchmaking, Community, InMatch }

/// <summary>
/// The server the app itself opened (Join on Servers, steam://connect), for when console.log can't say where CS2 is (CS2 opened
/// without -condebug). Believed while CS2's Game State Integration shows a map after it, or while that says nothing at all this run;
/// forgotten when CS2 goes back to the menu after the map, when no map came within <see cref="Wait"/>, when the console says CS2 went
/// somewhere else (<see cref="ConsoleSaid"/>), or when CS2 closes.
/// </summary>
public sealed class AppJoin
{
    /// <summary>How long a join may load before, with the Game State Integration talking and still no map, it counts as not made.</summary>
    public static readonly TimeSpan Wait = TimeSpan.FromMinutes(3);
    string _server;
    DateTime _at;
    bool _sawMap;

    public void Joined(string server, DateTime nowUtc)
    {
        _server = string.IsNullOrWhiteSpace(server) ? null : server.Trim();
        _at = nowUtc;
        _sawMap = false;
    }

    public void Forget() => _server = null;

    /// <summary>
    /// A line of CS2's console. A connect line (<see cref="Cs2Console.IsConnectLine"/>) says where CS2 went: the menu, a Valve server
    /// or another server than the one the app opened and the join is forgotten, so with no Game State Integration Discord doesn't stay
    /// on "Community server" with the old server's name until CS2 closes. The app's own server keeps it; other lines change nothing.
    /// </summary>
    public void ConsoleSaid(string line)
    {
        if (_server == null || !Cs2Console.IsConnectLine(line)) return;
        if (!string.Equals(Cs2Console.ConnectedServer(line), _server, StringComparison.OrdinalIgnoreCase)) _server = null;
    }

    /// <summary>The server the app opened while it is still believed, else null. <paramref name="gsiHeard"/>: CS2 posted at least once this run.</summary>
    public string Server(string gsiMap, bool gsiHeard, DateTime nowUtc)
    {
        if (_server == null) return null;
        if (gsiMap != null) { _sawMap = true; return _server; }
        if (_sawMap || gsiHeard && nowUtc - _at > Wait) { _server = null; return null; }   // left the server, or the join never happened
        return gsiHeard ? null : _server;   // loading: not there yet; nothing from CS2 at all: the join is all the app knows
    }
}

/// <summary>A button under the activity: its text and the https link it opens.</summary>
public sealed class DiscordButton
{
    public string Label { get; set; }
    public string Url { get; set; }
}

/// <summary>
/// How each person wants Discord to show them playing: two lines of their own with markers, the images, the type, the time and up to
/// two buttons. Saved in settings.json. A null line is the app's own (in the app's language).
/// </summary>
public sealed class DiscordLook
{
    /// <summary>The name on top, after "Playing" (markers work here too). Empty: the application's own (Pickroute, or the own Application ID's).</summary>
    public string Name { get; set; }
    /// <summary>The first line under the name. Null: <see cref="DiscordText.DefaultDetails"/>.</summary>
    public string Details { get; set; }
    /// <summary>The second line. Null: <see cref="DiscordText.DefaultState"/>.</summary>
    public string State { get; set; }
    public string LargeImage { get; set; } = "logo";
    public string SmallImage { get; set; } = "none";
    /// <summary>"Competing in" instead of "Playing".</summary>
    public bool Competing { get; set; }
    /// <summary>Discord counts the time played (00:42 elapsed).</summary>
    public bool ShowTime { get; set; } = true;
    public List<DiscordButton> Buttons { get; set; } = [];
    /// <summary>{map} shows the map. Off: it is always empty.</summary>
    public bool ShareMap { get; set; }
    /// <summary>{server} shows the server's name: yours from Servers, else the one it answers with, links taken out (never its IP). Off: always empty.</summary>
    public bool ShareServer { get; set; }
    /// <summary>{score} shows the match's score ("CT 8 : 5 T", from CS2's Game State Integration). Off: it is always empty.</summary>
    public bool ShareScore { get; set; }
    /// <summary>Someone's own Discord application, for another name than Pickroute on top. Empty: Pickroute's.</summary>
    public string OwnAppId { get; set; }

    /// <summary>The link of an own large image (<see cref="LargeImage"/> "url"): an https picture Discord downloads and shows to everyone.</summary>
    public string LargeUrl { get; set; }
    /// <summary>The link of an own small image (<see cref="SmallImage"/> "url").</summary>
    public string SmallUrl { get; set; }
    /// <summary>The large image's hover text, the person's own (markers work). Null: the image's own words.</summary>
    public string LargeText { get; set; }
    /// <summary>The small image's hover text, the person's own. Null: the image's own words.</summary>
    public string SmallText { get; set; }
    /// <summary>An https link the large image opens when someone clicks it on Discord. Null: none.</summary>
    public string LargeLink { get; set; }

    /// <summary>Lines of their own in the menu, in matchmaking and on a community server. Null: the same as <see cref="Details"/> and <see cref="State"/>.</summary>
    public string MenuDetails { get; set; }
    public string MenuState { get; set; }
    public string MatchDetails { get; set; }
    public string MatchState { get; set; }
    public string CommunityDetails { get; set; }
    public string CommunityState { get; set; }

    /// <summary>The time Discord counts: from when CS2 opened (as it comes) or from when the match started.</summary>
    public DiscordTimeFrom TimeFrom { get; set; }

    /// <summary>As the app comes: Pickroute's lines, the logo, Playing, the time, no buttons, nothing shared.</summary>
    public bool IsDefault => string.IsNullOrWhiteSpace(Name) && Details == null && State == null && LargeImage == "logo" && SmallImage == "none" && !Competing && ShowTime
        && (Buttons == null || Buttons.Count == 0) && !ShareMap && !ShareServer && !ShareScore && string.IsNullOrEmpty(OwnAppId)
        && string.IsNullOrWhiteSpace(LargeUrl) && string.IsNullOrWhiteSpace(SmallUrl) && string.IsNullOrWhiteSpace(LargeText) && string.IsNullOrWhiteSpace(SmallText)
        && string.IsNullOrWhiteSpace(LargeLink) && MenuDetails == null && MenuState == null && MatchDetails == null && MatchState == null
        && CommunityDetails == null && CommunityState == null && TimeFrom == DiscordTimeFrom.Cs2Opened;

    /// <summary>The lines written for <paramref name="where"/> (null where they are the same as everywhere).</summary>
    public (string Details, string State) LinesAt(PlayWhere? where) => where switch
    {
        PlayWhere.Menu => (MenuDetails, MenuState),
        PlayWhere.Matchmaking => (MatchDetails, MatchState),
        PlayWhere.Community => (CommunityDetails, CommunityState),
        _ => (Details, State),
    };

    /// <summary>Sets the lines for <paramref name="where"/> (null: everywhere).</summary>
    public void SetLinesAt(PlayWhere? where, string details, string state)
    {
        switch (where)
        {
            case PlayWhere.Menu: MenuDetails = details; MenuState = state; break;
            case PlayWhere.Matchmaking: MatchDetails = details; MatchState = state; break;
            case PlayWhere.Community: CommunityDetails = details; CommunityState = state; break;
            default: Details = details; State = state; break;
        }
    }

    /// <summary>A copy that shares nothing with this one (a saved look keeps its own).</summary>
    public DiscordLook Copy() =>
        System.Text.Json.JsonSerializer.Deserialize<DiscordLook>(System.Text.Json.JsonSerializer.Serialize(this)) ?? new DiscordLook();

    /// <summary>The same look (every field), as saved.</summary>
    public bool SameAs(DiscordLook other) =>
        other != null && System.Text.Json.JsonSerializer.Serialize(this) == System.Text.Json.JsonSerializer.Serialize(other);
}

/// <summary>What Discord's time counts from.</summary>
public enum DiscordTimeFrom { Cs2Opened = 0, MatchStarted = 1 }

/// <summary>A look saved under a name, to switch to it in one click on the Discord page.</summary>
public sealed class DiscordProfile
{
    public string Name { get; set; }
    public DiscordLook Look { get; set; }
}

/// <summary>The saved looks: at most <see cref="Max"/>, names of 1 to <see cref="MaxName"/> characters, one per name (case ignored).</summary>
public static class DiscordProfiles
{
    public const int Max = 10;
    public const int MaxName = 32;

    /// <summary>Why a name can't be used, or null.</summary>
    public static string NameProblem(string name)
    {
        var n = name?.Trim();
        if (string.IsNullOrEmpty(n)) return Loc.T("Write a name for this preset.");
        if (n.Length > MaxName) return Loc.F("A preset's name has at most {0} characters.", MaxName);
        if (n.Any(c => char.IsControl(c) || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.Format)) return Loc.T("A preset's name can't have special characters.");
        return null;
    }

    /// <summary>
    /// Saves a copy of <paramref name="look"/> under <paramref name="name"/>: the same name is replaced in its place, a new one goes at
    /// the end. False (nothing changes) for a bad name or an 11th look.
    /// </summary>
    public static bool Save(List<DiscordProfile> list, string name, DiscordLook look)
    {
        if (list == null || look == null || NameProblem(name) != null) return false;
        var n = name.Trim();
        var at = list.FindIndex(p => string.Equals(p?.Name, n, StringComparison.OrdinalIgnoreCase));
        var copy = new DiscordProfile { Name = n, Look = look.Copy() };
        if (at >= 0) { list[at] = copy; return true; }
        if (list.Count >= Max) return false;
        list.Add(copy);
        return true;
    }

    /// <summary>The saved look that is the same as <paramref name="look"/>, or null.</summary>
    public static DiscordProfile Matching(IEnumerable<DiscordProfile> list, DiscordLook look) =>
        (list ?? []).FirstOrDefault(p => p?.Look != null && p.Look.SameAs(look));
}

/// <summary>
/// An image Discord can show: from the Pickroute site, so it works with anyone's application ID too. <paramref name="Alt"/>: what it
/// shows, in words, as the image's hover text on Discord (a screen reader reads it there); if the site doesn't answer, Discord shows
/// the activity without the image and nothing else changes.
/// </summary>
public sealed record DiscordImage(string Key, string Name, string File, bool Small, string Alt = null);

/// <summary>
/// Turns what someone wrote into what Discord gets. Every text goes through <see cref="Clean"/>: no IP, no Steam ID, no control
/// characters, at most <see cref="MaxText"/> characters. {map} and {server} stay empty unless their switch is on.
/// </summary>
public static class DiscordText
{
    /// <summary>Discord's limit for details, state and the images' hover text (characters; longer and it drops the activity).</summary>
    public const int MaxText = 128;
    /// <summary>A line shorter than this is left out (Discord refuses one-character lines).</summary>
    public const int MinText = 2;
    public const int MaxButtons = 2;
    public const int MaxLabel = 32;
    public const int MaxUrl = 512;
    /// <summary>A map or server name longer than this is cut.</summary>
    public const int MaxName = 40;

    public const string SiteImages = "https://sepd0x.github.io/pickroute/img/discord/";

    public static readonly string[] Markers = ["{game}", "{mode}", "{time}", "{protected}", "{map}", "{server}", "{score}", "{round}", "{gamemode}", "{players}", "{phase}"];

    public static string DefaultDetails => "{game}";
    public static string DefaultState => "{mode}";

    public static readonly DiscordImage[] Images =
    [
        new("logo", Loc.Key("Pickroute logo"), "logo.png", false, Loc.Key("Pickroute logo")),
        new("route", Loc.Key("Route"), "route.png", false, Loc.Key("Pickroute: a route from a phone tower to game servers")),
        new("servers", Loc.Key("Servers"), "servers.png", false, Loc.Key("Pickroute: game servers at night")),
        // Transparent, not nothing: with no large_image Discord draws the application's icon (Pickroute's logo) in its place
        new("none", Loc.Key("No image"), "blank.png", false),
        new("none", Loc.Key("No small image"), null, true),
        new("protection", Loc.Key("Shield, only while protected"), "shield-on.png", true, Loc.Key("Protected")),
        new("logo", Loc.Key("Pickroute logo"), "logo.png", true, Loc.Key("Pickroute logo")),
        // Last in each list: a picture of the person's own, by its https link (LargeUrl, SmallUrl)
        new("url", Loc.Key("Custom image"), null, false),
        new("url", Loc.Key("Custom image"), null, true),
    ];

    /// <summary>Discord takes an image's link up to 300 characters and an image's click link up to 256: one limit for both, the smaller.</summary>
    public const int MaxImageUrl = 256;

    public static DiscordImage Large(string key) => Images.FirstOrDefault(i => !i.Small && i.Key == key) ?? Images[0];
    public static DiscordImage SmallOf(string key) => Images.FirstOrDefault(i => i.Small && i.Key == key) ?? Images.First(i => i.Small);

    /// <summary>
    /// The file for an image now, null for none. The shield shows only while protected: "not protected" on a public profile would tell
    /// everyone when your home IP is out there.
    /// </summary>
    public static string FileOf(DiscordImage img, bool prot) => img.Key == "protection" ? (prot ? img.File : null) : img.File;

    // ------------------------------------------------------------ Markers

    /// <summary>
    /// The line with its markers filled. Unknown markers stay as written (the preview shows the mistake). An empty marker takes its
    /// separator with it: "{mode} · {map}" with no map is "Matchmaking".
    /// </summary>
    public static string Fill(string template, PresenceState s, DiscordLook look, DateTime nowUtc)
    {
        if (string.IsNullOrEmpty(template)) return null;
        var t = MarkerRx.Replace(template, m => m.Value.ToLowerInvariant() switch
        {
            "{game}" => "Counter-Strike 2",
            "{mode}" => s.Hidden && s.Where == PlayWhere.Community ? "" : Mode(s.Where),
            "{time}" => s.Hidden ? "" : Played(s.Cs2Since, nowUtc),
            "{protected}" => s.Protected ? Loc.T("Protected") : "",   // never "not protected": that would say when the home IP is out
            "{map}" => !s.Hidden && look?.ShareMap == true ? MapName(s.Map) ?? "" : "",
            "{server}" => !s.Hidden && look?.ShareServer == true ? ServerName(s.Server) ?? "" : "",
            "{score}" => !s.Hidden && look?.ShareScore == true ? ScoreOf(s.Score) ?? "" : "",
            // The round goes with the score (its switch, hidden while streaming); the game mode says nothing about where you are
            "{round}" => !s.Hidden && look?.ShareScore == true && s.Round is int r and >= 1 and <= GameStateJson.MaxCount ? Loc.F("Round {0}", r) : "",
            "{gamemode}" => Cs2GameState.ModeName(s.GameMode) ?? "",
            // How full the server is goes with its name (its switch, hidden while streaming): with it, the server is easier to find
            "{players}" => !s.Hidden && look?.ShareServer == true && PlayersOf(s.Players) is string p ? Loc.F("{0} players", p) : "",
            "{phase}" => PhaseName(s.Phase) ?? "",
            _ => m.Value,
        });
        return Clean(t);
    }

    /// <summary>"8/10" as the server answers it (at most 3 digits each, the first not past the second); anything else is null.</summary>
    public static string PlayersOf(string players)
    {
        var m = players == null ? null : Regex.Match(players.Trim(), @"^(\d{1,3})\s*/\s*(\d{1,3})$", RegexOptions.CultureInvariant);
        return m is { Success: true } && int.Parse(m.Groups[1].Value) is var n && int.Parse(m.Groups[2].Value) is var max and > 0 && n <= max ? $"{n}/{max}" : null;
    }

    /// <summary>The match's phase in words, for {phase}: Warmup, Live, Half time, Match over; null outside a match.</summary>
    public static string PhaseName(MatchPhase p) => p switch
    {
        MatchPhase.Warmup => Loc.T("Warmup"),
        MatchPhase.Live => Loc.T("Live"),
        MatchPhase.Intermission => Loc.T("Half time"),
        MatchPhase.GameOver => Loc.T("Match over"),
        _ => null,
    };

    static readonly Regex MarkerRx = new(@"\{[A-Za-z]+\}", RegexOptions.CultureInvariant);

    public static string Mode(PlayWhere w) => w switch
    {
        PlayWhere.Matchmaking => Loc.T("Matchmaking"),
        PlayWhere.Community => Loc.T("Community server"),
        PlayWhere.InMatch => Loc.T("In a match"),
        _ => Loc.T("In the menu"),
    };

    /// <summary>
    /// Where CS2 is and on which server (its address, for the list's name): console.log first (it knows Valve's servers from the
    /// others), then the server the app opened (<see cref="AppJoin"/>), then a map from the Game State Integration with nothing else
    /// known (<see cref="PlayWhere.InMatch"/>). CS2 opened without -condebug no longer leaves Discord on "In the menu" in a match.
    /// </summary>
    public static (PlayWhere Where, string Server) WhereNow(bool consoleOnValve, string consoleServer, string appJoined, string gsiMap) =>
        consoleOnValve ? (PlayWhere.Matchmaking, null)
        : consoleServer != null ? (PlayWhere.Community, consoleServer)
        : appJoined != null ? (PlayWhere.Community, appJoined)
        : gsiMap != null ? (PlayWhere.InMatch, null)
        : (PlayWhere.Menu, null);

    /// <summary>"45 min", "1 h 05 min"; empty before a minute or with no start.</summary>
    public static string Played(DateTime? since, DateTime nowUtc)
    {
        if (since is not DateTime s) return "";
        var m = (int)Math.Floor((nowUtc - DropReset.Utc(s)).TotalMinutes);
        if (m < 1) return "";
        return m < 60 ? Loc.F("{0} min", m) : Loc.F("{0} h {1:00} min", m / 60, m % 60);
    }

    /// <summary>
    /// The map to keep after the console says CS2 joined a server (<see cref="Cs2Console.Joined"/>): a join with no map yet
    /// forgets the old server's map, so Discord never shows the previous one; a map line keeps the new one.
    /// </summary>
    public static string MapAfterJoin(string map) => string.IsNullOrWhiteSpace(map) ? null : map.Trim();

    /// <summary>A score as <see cref="Cs2GameState.ScoreText"/> writes it ("CT 8 : 5 T"); anything else is null.</summary>
    public static string ScoreOf(string score) =>
        score != null && Regex.IsMatch(score, @"^CT \d{1,3} : \d{1,3} T$", RegexOptions.CultureInvariant) ? score : null;

    /// <summary>"de_dust2" is "Dust2", "workshop/123/de_ancient_night" is "Ancient Night". Anything else than a map's name: null.</summary>
    public static string MapName(string map)
    {
        if (string.IsNullOrWhiteSpace(map)) return null;
        var m = map.Trim().Replace('\\', '/');
        m = m[(m.LastIndexOf('/') + 1)..];
        if (m.EndsWith(".vpk", StringComparison.OrdinalIgnoreCase)) m = m[..^4];
        if (!Regex.IsMatch(m, @"^[A-Za-z0-9_\-]{1,40}$")) return null;
        m = Regex.Replace(m, @"^(de|cs|ar|dz|gd|aim|awp|fy|surf|kz|bhop|mg|ze|zm|jb|hns|1v1)_", "", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var words = m.Split('_', StringSplitOptions.RemoveEmptyEntries).Select(w => char.ToUpperInvariant(w[0]) + w[1..]);
        var name = string.Join(' ', words);
        return name.Length >= MinText && !LooksPrivate(name) ? name : null;
    }

    /// <summary>
    /// A server's name for {server}: yours from Servers, or the one the server answers with (A2S, written by whoever runs it). Links,
    /// domains, e-mails, discord.gg invites and long numbers are taken out the way feature ideas are (<see cref="Ideas.Clean"/>), so
    /// "FREE KNIFE >> skins-drop.gg/claim" never reaches a profile as a link; then cleaned and cut. Null if nothing is left.
    /// </summary>
    public static string ServerName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var n = Clean(Unlinked(name));
        if (n == null) return null;
        return n.Length > MaxName ? Cut(n, MaxName).TrimEnd() : n;
    }

    static readonly Regex IdeaTokens = new(@"\[(?:link|e-mail|IP|number)\]", RegexOptions.CultureInvariant);

    /// <summary>The text with links, domains, e-mails, IPs, invites and long numbers taken out (the feature ideas' cleaning, tokens dropped).</summary>
    public static string Unlinked(string s) => string.IsNullOrEmpty(s) ? s : IdeaTokens.Replace(Ideas.Clean(Cut(s, 2 * Ideas.Max)).Text, " ");

    // ------------------------------------------------------------ Cleaning

    static readonly Regex Ipv4 = new(@"(?<![\d.])(?:\d{1,3}\s*[.,]\s*){3}\d{1,3}(?:\s*:\s*\d{1,5})?(?![\d.])", RegexOptions.CultureInvariant);
    static readonly Regex Ipv6 = new(@"(?<![\w:])\[?(?:[0-9A-Fa-f]{0,4}:){2,7}[0-9A-Fa-f]{0,4}(?:%\w+)?(?:\](?:\s*:\s*\d{1,5})?)?(?![\w:])", RegexOptions.CultureInvariant);
    static readonly Regex SteamId = new(SteamIds.Id64Pattern + @"|STEAM_[0-5]:[01]:\d+|\[U:1:\d+\]", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    static readonly Regex Separators = new(@"^[\s·•|/\\,;:–—\-]+|[\s·•|/\\,;:–—\-]+$", RegexOptions.CultureInvariant);
    static readonly Regex Spaces = new(@"\s{2,}", RegexOptions.CultureInvariant);
    static readonly Regex EmptyJoins = new(@"\s*([·•|/–—\-])(\s*[·•|/–—\-])+\s*", RegexOptions.CultureInvariant);

    /// <summary>An IP (v4 or v6, with or without the port) or a Steam ID is in the text.</summary>
    public static bool LooksPrivate(string s) => !string.IsNullOrEmpty(s) && (Ipv4.IsMatch(Fold(s)) || Ipv6.IsMatch(Fold(s)) || SteamId.IsMatch(Fold(s)));

    /// <summary>
    /// What may go to Discord: the text without IPs, Steam IDs and control characters, separators left hanging by an empty marker
    /// taken away, cut to <see cref="MaxText"/>. Null when less than <see cref="MinText"/> characters are left.
    /// </summary>
    public static string Clean(string s)
    {
        if (string.IsNullOrEmpty(s)) return null;
        var sb = new StringBuilder(s.Length);
        foreach (var c in Fold(s))
            sb.Append(char.IsControl(c) || CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator ? ' ' : c);
        var t = sb.ToString();
        t = Ipv4.Replace(t, " ");
        t = Ipv6.Replace(t, " ");
        t = SteamId.Replace(t, " ");
        t = EmptyJoins.Replace(t, m => " " + m.Groups[1].Value + " ");
        t = Spaces.Replace(t, " ");
        t = Separators.Replace(t, "");
        t = Cut(t, MaxText).Trim();
        return t.Length >= MinText ? t : null;
    }

    /// <summary>Full-width digits and the like as plain ones, so an IP written in full-width digits is caught as one.</summary>
    static string Fold(string s) => s.Normalize(NormalizationForm.FormKC);

    /// <summary>At most <paramref name="max"/> characters, never half an emoji.</summary>
    public static string Cut(string s, int max)
    {
        if (s == null || s.Length <= max) return s;
        var n = max;
        if (char.IsHighSurrogate(s[n - 1])) n--;
        return s[..n];
    }

    // ------------------------------------------------------------ Buttons and the application ID

    /// <summary>Why a button can't go, or null. Text 1 to 32 characters; link https only, a real host, no name or password in it, 512 at most.</summary>
    public static string ButtonProblem(string label, string url)
    {
        if (string.IsNullOrWhiteSpace(label)) return Loc.T("Write the button's text.");
        var l = Fold(label).Trim();
        if (LooksPrivate(l) || l.Any(c => char.IsControl(c) || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.Format))
            return Loc.T("The button's text can't have an IP, a Steam ID or special characters.");
        if (l.Length > MaxLabel) return Loc.F("The button's text has at most {0} characters.", MaxLabel);
        return UrlProblem(url);
    }

    public static string UrlProblem(string url) => UrlProblem(url, Loc.T("Paste the link the button opens."), MaxUrl);

    /// <summary>Why an own image's link can't go, or null: as a button's link, and at most <see cref="MaxImageUrl"/> characters.</summary>
    public static string ImageUrlProblem(string url) => UrlProblem(url, Loc.T("Paste the image's link."), MaxImageUrl);

    /// <summary>Why the large image's click link can't go, or null (empty is fine: the image opens nothing).</summary>
    public static string ImageLinkProblem(string url) => string.IsNullOrWhiteSpace(url) ? null : UrlProblem(url, null, MaxImageUrl);

    /// <summary>
    /// A link to a file sent in Discord (cdn.discordapp.com, media.discordapp.net with its "ex=" signature): Discord stops serving those
    /// after about a day, so the picture would vanish from the profile. Said under the field, not refused.
    /// </summary>
    public static bool ExpiresSoon(string url) =>
        Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var u)
        && (u.Host.Equals("cdn.discordapp.com", StringComparison.OrdinalIgnoreCase) || u.Host.Equals("media.discordapp.net", StringComparison.OrdinalIgnoreCase))
        && Regex.IsMatch(u.Query, @"(^\?|&)ex=", RegexOptions.CultureInvariant);

    static string UrlProblem(string url, string empty, int max)
    {
        if (string.IsNullOrWhiteSpace(url)) return empty;
        var u = url.Trim();
        if (u.Length > max) return Loc.F("The link has at most {0} characters.", max);
        if (u.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c > '~')) return Loc.T("The link can't have spaces or special characters.");
        if (!Uri.TryCreate(u, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return Loc.T("Only https:// links.");
        if (!string.IsNullOrEmpty(uri.UserInfo)) return Loc.T("The link can't have a name or password in it.");
        if (uri.HostNameType != UriHostNameType.Dns || !uri.Host.Contains('.') || uri.Host.EndsWith('.')) return Loc.T("The link needs a site's name, not an IP.");
        if (uri.Host is "localhost" || uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase))
            return Loc.T("The link needs a site's name, not an IP.");
        if (LooksPrivate(Uri.UnescapeDataString(uri.PathAndQuery + uri.Fragment))) return Loc.T("The link can't have an IP or a Steam ID in it.");
        return null;
    }

    /// <summary>The buttons that may go: those without a problem, two at most.</summary>
    public static List<DiscordButton> GoodButtons(IEnumerable<DiscordButton> buttons) =>
        (buttons ?? []).Where(b => b != null && ButtonProblem(b.Label, b.Url) == null)
            .Select(b => new DiscordButton { Label = Fold(b.Label).Trim(), Url = b.Url.Trim() }).Take(MaxButtons).ToList();

    /// <summary>Why an application ID can't be used, or null. Empty is fine: Pickroute's own.</summary>
    public static string AppIdProblem(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        return DiscordPresence.IsId(id.Trim()) ? null : Loc.T("An Application ID is a long number, only digits, from General Information in Discord's Developer Portal.");
    }

    /// <summary>The application Discord shows: someone's own when it is valid, else Pickroute's.</summary>
    public static string AppIdFor(DiscordLook look) =>
        !string.IsNullOrWhiteSpace(look?.OwnAppId) && DiscordPresence.IsId(look.OwnAppId.Trim()) ? look.OwnAppId.Trim() : DiscordPresence.ApplicationId;

    // ------------------------------------------------------------ The activity

    /// <summary>The person's own name for the top line, filled and cleaned like the lines; null for the application's own.</summary>
    public static string NameOf(DiscordLook look, PresenceState s, DateTime nowUtc) =>
        string.IsNullOrWhiteSpace(look?.Name) ? null : Fill(look.Name, s, look, nowUtc);

    /// <summary>
    /// The lines for where CS2 is now: that place's own, else the ones for everywhere, else the app's. Hide usernames on a community
    /// server uses the ones for everywhere: the community lines would tell a stream's viewers where you are.
    /// </summary>
    public static (string Details, string State) LinesFor(DiscordLook look, PresenceState s)
    {
        look ??= new DiscordLook();
        var (d, st) = s.Hidden && s.Where == PlayWhere.Community ? (null, null) : look.LinesAt(s.Where);
        return (d ?? look.Details ?? DefaultDetails, st ?? look.State ?? DefaultState);
    }

    /// <summary>When Discord's time starts: the match's start (while one is on, if chosen), else when CS2 opened.</summary>
    public static DateTime? TimeStart(DiscordLook look, PresenceState s) =>
        look?.TimeFrom == DiscordTimeFrom.MatchStarted && s.MatchSince is DateTime m ? m : s.Cs2Since;

    /// <summary>The large image shown: an own image with a bad link is the logo (as Discord shows with no image), never a broken one.</summary>
    public static DiscordImage LargeShown(DiscordLook look)
    {
        var i = Large(look?.LargeImage);
        return i.Key == "url" && ImageUrlProblem(look.LargeUrl) != null ? Large("logo") : i;
    }

    /// <summary>The small image shown: an own image with a bad link is none.</summary>
    public static DiscordImage SmallShown(DiscordLook look)
    {
        var i = SmallOf(look?.SmallImage);
        return i.Key == "url" && ImageUrlProblem(look.SmallUrl) != null ? SmallOf("none") : i;
    }

    /// <summary>The link Discord gets for an image: the site's file, the person's own link, or null for none.</summary>
    /// <param name="siteHas">Whether the site has the file now (<see cref="DiscordSiteImages.Has"/>); null takes it as there. A file the
    /// site doesn't serve is never sent: Discord would show a broken "?" where the picture should be.</param>
    public static string ImageUrl(DiscordImage img, string ownUrl, bool prot, Func<string, bool> siteHas = null) =>
        img.Key == "url" ? (ImageUrlProblem(ownUrl) == null ? ownUrl.Trim() : null)
        : FileOf(img, prot) is string f && (siteHas == null || siteHas(f)) ? SiteImages + f : null;

    /// <summary>
    /// The logo goes as no large image at all when it is the only picture and the application is Pickroute's: Discord then draws the
    /// application's own icon, which is the logo, from Discord itself (nothing to download from the site, nothing to break).
    /// </summary>
    public static bool LogoAsAppIcon(DiscordLook look, DiscordImage large, string smallUrl) =>
        large.Key == "logo" && smallUrl == null && AppIdFor(look) == DiscordPresence.ApplicationId;

    /// <summary>
    /// Pickroute's application icon on Discord's own servers (the logo): Discord's image proxy takes it as an outside picture. With
    /// Pickroute's application the logo always goes by it, never by the site: the logo never depends on a website.
    /// </summary>
    public const string AppIconUrl = "https://cdn.discordapp.com/app-icons/" + DiscordPresence.ApplicationId + "/20b871578bb04b40a09e3aa50aaf4b87.png?size=512";

    /// <summary>The logo comes from Discord itself (Pickroute's application icon), not from the site.</summary>
    public static bool LogoFromDiscord(DiscordImage img, DiscordLook look) => img.Key == "logo" && AppIdFor(look) == DiscordPresence.ApplicationId;

    /// <summary>The image's link, the logo by Pickroute's application icon (<see cref="LogoFromDiscord"/>).</summary>
    static string LogoOr(string url, DiscordImage img, DiscordLook look) => LogoFromDiscord(img, look) ? AppIconUrl : url;

    /// <summary>An image's hover text: the person's own (filled and cleaned like a line), else the image's own words; null for none.</summary>
    public static string HoverText(string own, DiscordImage img, PresenceState s, DiscordLook look, DateTime nowUtc) =>
        !string.IsNullOrWhiteSpace(own) ? Fill(own, s, look, nowUtc) : img.Key == "url" ? null : Clean(Loc.T(img.Alt ?? img.Name));

    /// <summary>The activity for Discord, or null (CS2 closed). Only the fields below; every text cleaned.</summary>
    /// <param name="siteHas">Which of the site's pictures it serves now (<see cref="DiscordSiteImages.Has"/>); null: all of them.</param>
    public static JsonObject Activity(PresenceState s, DiscordLook look, DateTime nowUtc, Func<string, bool> siteHas = null)
    {
        if (!s.Cs2Running) return null;
        look ??= new DiscordLook();
        var a = new JsonObject { ["type"] = look.Competing ? 5 : 0 };
        // Discord writes "name" on top instead of the application's name, and in the member list ("Playing <name>", status_display_type 0)
        if (NameOf(look, s, nowUtc) is string name)
        {
            a["name"] = name;
            a["status_display_type"] = 0;
        }
        var (dt, st) = LinesFor(look, s);
        var details = Fill(dt, s, look, nowUtc);
        var state = Fill(st, s, look, nowUtc);
        if (details != null) a["details"] = details;
        if (state != null) a["state"] = state;
        if (look.ShowTime && !s.Hidden && TimeStart(look, s) is DateTime since)
            a["timestamps"] = new JsonObject { ["start"] = new DateTimeOffset(DropReset.Utc(since)).ToUnixTimeSeconds() };
        var assets = new JsonObject();
        var large = LargeShown(look);
        var small = SmallShown(look);
        // The small image only on a large one, as the preview draws it: with No image there is no picture at all
        var su = large.Key != "none" ? LogoOr(ImageUrl(small, look.SmallUrl, s.Protected, siteHas), small, look) : null;
        var lu = LogoAsAppIcon(look, large, su) ? null : LogoOr(ImageUrl(large, look.LargeUrl, s.Protected, siteHas), large, look);
        if (lu != null)
        {
            assets["large_image"] = lu;
            if (large.Key != "none" && HoverText(look.LargeText, large, s, look, nowUtc) is string lt) assets["large_text"] = lt;
            if (large.Key != "none" && ImageLinkProblem(look.LargeLink) == null && !string.IsNullOrWhiteSpace(look.LargeLink)) assets["large_url"] = look.LargeLink.Trim();
            if (su != null)
            {
                assets["small_image"] = su;
                if (HoverText(look.SmallText, small, s, look, nowUtc) is string sht) assets["small_text"] = sht;
            }
        }
        if (assets.Count > 0) a["assets"] = assets;
        var buttons = GoodButtons(look.Buttons);
        if (buttons.Count > 0)
            a["buttons"] = new JsonArray(buttons.Select(b => (JsonNode)new JsonObject { ["label"] = b.Label, ["url"] = b.Url }).ToArray());
        return a;
    }
}

/// <summary>
/// An own image, fetched once for the preview only (Discord fetches its own copy). Only a link that may go to Discord
/// (<see cref="DiscordText.ImageUrlProblem"/>), at most <see cref="MaxBytes"/>, and only PNG, JPEG, GIF or WebP by their first bytes:
/// anything else is never handed to the image decoder. Nothing about the person goes with it.
/// </summary>
public static class DiscordOwnImages
{
    public const int MaxBytes = 4 * 1024 * 1024;
    public const int MaxRedirects = 3;
    static readonly HttpClient Http = MakeHttp();

    // Redirects are followed by hand (Get): each next address is checked before it is asked, never after. A name that passes can
    // still lead to this PC or the home network ("127.0.0.1.nip.io"), so the handler connects only to addresses on the internet.
    static HttpClient MakeHttp()
    {
        var h = new HttpClient(PublicHosts.Handler()) { Timeout = TimeSpan.FromSeconds(8) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd(AppIds.UserAgent);
        return h;
    }

    /// <summary>The bytes start as a PNG, JPEG, GIF or WebP file.</summary>
    public static bool IsPicture(ReadOnlySpan<byte> b) =>
        b.Length >= 12 && (b[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })
            || b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF
            || b[..4].SequenceEqual("GIF8"u8)
            || b[..4].SequenceEqual("RIFF"u8) && b[8..12].SequenceEqual("WEBP"u8));

    /// <summary>
    /// Where a redirect landed is still an https site by name (not an IP, not this PC), as a link that may go would be. Only the
    /// name is seen here; where the name leads is checked when the app connects (<see cref="PublicHosts.Handler"/>).
    /// </summary>
    public static bool GoodEnd(Uri u) =>
        u != null && u.Scheme == Uri.UriSchemeHttps && u.HostNameType == UriHostNameType.Dns && u.Host.Contains('.') && !u.Host.EndsWith('.')
        && !u.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) && !u.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase);

    /// <summary>The picture's bytes, or null (a bad link, no answer, too big, a redirect off https, or not a picture).</summary>
    public static Task<byte[]> Get(string url) => Get(url, Http);

    /// <summary><see cref="Get(string)"/> through a given client, which must not follow redirects itself.</summary>
    public static async Task<byte[]> Get(string url, HttpClient http)
    {
        if (DiscordText.ImageUrlProblem(url) != null) return null;
        try
        {
            var at = new Uri(url.Trim());
            HttpResponseMessage r = null;
            for (var hop = 0; ; hop++)
            {
                // A redirect may only go to another https site that would pass too, checked before it is asked
                if (!GoodEnd(at)) return null;
                r = await http.GetAsync(at, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
                if ((int)r.StatusCode is not (301 or 302 or 303 or 307 or 308)) break;
                var next = r.Headers.Location;
                r.Dispose();
                if (next == null || hop == MaxRedirects) return null;
                at = next.IsAbsoluteUri ? next : new Uri(at, next);
            }
            using var _ = r;
            if (!r.IsSuccessStatusCode || r.Content.Headers.ContentLength > MaxBytes) return null;
            using var src = await r.Content.ReadAsStreamAsync().ConfigureAwait(false);
            using var ms = new MemoryStream();
            await Updater.CopyWithIdle(src, ms, TimeSpan.FromSeconds(8), MaxBytes, null, CancellationToken.None).ConfigureAwait(false);
            var bytes = ms.ToArray();
            return IsPicture(bytes) ? bytes : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or InvalidDataException or TimeoutException)
        {
            Log.WarnOnce("discord-own-image", "Couldn't load the Discord image for the preview (" + ex.Message + ").");
            return null;
        }
    }
}

/// <summary>
/// Whether the site serves each of Pickroute's own pictures (<see cref="DiscordText.SiteImages"/>), asked once per picture while the
/// app runs (again <see cref="Retry"/> after a miss). Until a picture is confirmed it isn't sent: a link the site doesn't answer gives a
/// broken "?" on Discord, and the preview, drawn from the app's own copy, would show something Discord doesn't. Only the file's
/// address goes out, nothing about the person.
/// </summary>
public static class DiscordSiteImages
{
    public static readonly TimeSpan Retry = TimeSpan.FromMinutes(10);
    const int MaxBytes = 512 * 1024;
    static readonly HttpClient Http = MakeHttp();
    static readonly Dictionary<string, (bool Ok, DateTime At)> _seen = new();
    static readonly HashSet<string> _asking = new();

    static HttpClient MakeHttp()
    {
        var h = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(8) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd(AppIds.UserAgent);
        return h;
    }

    /// <summary>The site answered with this picture (false: not asked yet, asking, or it didn't).</summary>
    public static bool Has(string file) { lock (_seen) return file != null && _seen.TryGetValue(file, out var v) && v.Ok; }

    /// <summary>Asked and the site didn't serve it (the page says so; false while not known yet).</summary>
    public static bool Missing(string file) { lock (_seen) return file != null && _seen.TryGetValue(file, out var v) && !v.Ok; }

    /// <summary>The site's pictures <paramref name="look"/> would send now (the shield even when not protected: it may come on).</summary>
    public static IEnumerable<string> FilesOf(DiscordLook look)
    {
        var large = DiscordText.LargeShown(look);
        var small = DiscordText.SmallShown(look);
        // The logo with Pickroute's application comes from Discord itself (DiscordText.AppIconUrl): nothing to ask the site
        if (large.File != null && !DiscordText.LogoFromDiscord(large, look)) yield return large.File;
        if (large.Key != "none" && small.File is string f && !DiscordText.LogoFromDiscord(small, look)) yield return f;
    }

    /// <summary>Asks the site for the pictures not known yet (or missed more than <see cref="Retry"/> ago); <paramref name="done"/> after each answer.</summary>
    public static void Check(IEnumerable<string> files, DateTime nowUtc, Action done = null)
    {
        foreach (var file in files.Distinct())
        {
            lock (_seen)
            {
                if (_seen.TryGetValue(file, out var v) && (v.Ok || nowUtc - v.At < Retry)) continue;
                if (!_asking.Add(file)) continue;
            }
            _ = Ask(file, nowUtc, done);
        }
    }

    static async Task Ask(string file, DateTime nowUtc, Action done)
    {
        var ok = false;
        try
        {
            using var r = await Http.GetAsync(DiscordText.SiteImages + file, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            if (r.IsSuccessStatusCode && r.Content.Headers.ContentLength is null or <= MaxBytes)
            {
                using var src = await r.Content.ReadAsStreamAsync().ConfigureAwait(false);
                using var ms = new MemoryStream();
                await Updater.CopyWithIdle(src, ms, TimeSpan.FromSeconds(8), MaxBytes, null, CancellationToken.None).ConfigureAwait(false);
                ok = DiscordOwnImages.IsPicture(ms.ToArray());   // GitHub Pages answers a missing file with its own page, sometimes 200
            }
            if (!ok) Log.WarnOnce("discord-site-" + file, "Discord: the site doesn't serve " + file + " yet, so that picture isn't sent (Discord shows Pickroute's icon instead) until it does.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or InvalidDataException or TimeoutException)
        {
            Log.WarnOnce("discord-site", "Discord: couldn't reach the site for Pickroute's pictures (" + ex.Message + "); they aren't sent until it answers.");
        }
        lock (_seen)
        {
            _seen[file] = (ok, nowUtc);
            _asking.Remove(file);
        }
        try { done?.Invoke(); } catch { }
    }

    /// <summary>For the tests: what the site answered, as if asked.</summary>
    public static void Note(string file, bool ok, DateTime nowUtc) { lock (_seen) _seen[file] = (ok, nowUtc); }

    /// <summary>For the tests: nothing known.</summary>
    public static void Forget() { lock (_seen) { _seen.Clear(); _asking.Clear(); } }
}

/// <summary>
/// The name Discord writes on top for an application ID: the preview shows it, so an ID that came from somewhere else can't hide
/// whose application it is. Asked from Discord's public application endpoint (no token, no account: the same thing Discord itself
/// shows), only for an own ID, once per ID while the app runs. Nothing about the person goes with it.
/// </summary>
public static class DiscordApps
{
    public const int MaxName = 64;
    const int MaxBody = 64 * 1024;
    static readonly HttpClient Http = MakeHttp();
    static readonly Dictionary<string, string> _names = new();

    static HttpClient MakeHttp()
    {
        // One address at discord.com, never another: an answer that sends the app elsewhere is not followed
        var h = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(6) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd(AppIds.UserAgent);
        return h;
    }

    public static string Url(string id) => "https://discord.com/api/v10/applications/" + id + "/rpc";

    /// <summary>The name in Discord's answer, cleaned (no IP, link or control characters) and cut; null if there is none.</summary>
    public static string NameIn(string json)
    {
        try
        {
            return JsonNode.Parse(json) is JsonObject o && o["name"] is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.String
                ? DiscordText.Cut(DiscordText.Clean((string)v), MaxName) : null;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or ArgumentException) { return null; }
    }

    /// <summary>Known already (null: not asked yet or no answer).</summary>
    public static string Known(string id) { lock (_names) return id != null && _names.TryGetValue(id, out var n) ? n : null; }

    /// <summary>Asks Discord for the name of <paramref name="id"/> (a valid ID only); null when it doesn't answer or doesn't know it.</summary>
    public static async Task<string> Name(string id)
    {
        if (!DiscordPresence.IsId(id)) return null;
        if (Known(id) is string known) return known;
        try
        {
            using var r = await Http.GetAsync(Url(id), HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            if (!r.IsSuccessStatusCode || r.Content.Headers.ContentLength > MaxBody) return null;
            // Refused past MaxBody while it is still coming, never read whole first (an answer with no Content-Length)
            using var src = await r.Content.ReadAsStreamAsync().ConfigureAwait(false);
            using var ms = new MemoryStream();
            await Updater.CopyWithIdle(src, ms, TimeSpan.FromSeconds(6), MaxBody, null, CancellationToken.None).ConfigureAwait(false);
            var body = System.Text.Encoding.UTF8.GetString(ms.ToArray());
            if (NameIn(body) is not string name) return null;
            lock (_names) _names[id] = name;
            return name;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or InvalidDataException or TimeoutException)
        {
            Log.WarnOnce("discord-app-name", "Couldn't read the Discord application's name (" + ex.Message + ").");
            return null;
        }
    }
}
