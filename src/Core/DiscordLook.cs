using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SRT.Core;

/// <summary>Where CS2 is, as far as the app knows it from console.log: nothing more exact than this.</summary>
public enum PlayWhere { Menu, Matchmaking, Community }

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

    /// <summary>As the app comes: Pickroute's lines, the logo, Playing, the time, no buttons, nothing shared.</summary>
    public bool IsDefault => string.IsNullOrWhiteSpace(Name) && Details == null && State == null && LargeImage == "logo" && SmallImage == "none" && !Competing && ShowTime
        && (Buttons == null || Buttons.Count == 0) && !ShareMap && !ShareServer && !ShareScore && string.IsNullOrEmpty(OwnAppId);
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

    public static readonly string[] Markers = ["{game}", "{mode}", "{time}", "{protected}", "{map}", "{server}", "{score}"];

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
    ];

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
            _ => m.Value,
        });
        return Clean(t);
    }

    static readonly Regex MarkerRx = new(@"\{[A-Za-z]+\}", RegexOptions.CultureInvariant);

    public static string Mode(PlayWhere w) => w switch
    {
        PlayWhere.Matchmaking => Loc.T("Matchmaking"),
        PlayWhere.Community => Loc.T("Community server"),
        _ => Loc.T("In the menu"),
    };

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
    static readonly Regex SteamId = new(@"7656119\d{10}|STEAM_[0-5]:[01]:\d+|\[U:1:\d+\]", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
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

    public static string UrlProblem(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return Loc.T("Paste the link the button opens.");
        var u = url.Trim();
        if (u.Length > MaxUrl) return Loc.F("The link has at most {0} characters.", MaxUrl);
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

    /// <summary>The activity for Discord, or null (CS2 closed). Only the fields below; every text cleaned.</summary>
    public static JsonObject Activity(PresenceState s, DiscordLook look, DateTime nowUtc)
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
        var details = Fill(look.Details ?? DefaultDetails, s, look, nowUtc);
        var state = Fill(look.State ?? DefaultState, s, look, nowUtc);
        if (details != null) a["details"] = details;
        if (state != null) a["state"] = state;
        if (look.ShowTime && !s.Hidden && s.Cs2Since is DateTime since)
            a["timestamps"] = new JsonObject { ["start"] = new DateTimeOffset(DropReset.Utc(since)).ToUnixTimeSeconds() };
        var assets = new JsonObject();
        var large = Large(look.LargeImage);
        if (FileOf(large, s.Protected) is string lf)
        {
            assets["large_image"] = SiteImages + lf;
            if (large.Key != "none") assets["large_text"] = Clean(Loc.T(large.Alt ?? large.Name));
        }
        // The small image only on a large one, as the preview draws it: with No image there is no picture at all
        var small = SmallOf(look.SmallImage);
        if (large.Key != "none" && FileOf(small, s.Protected) is string sf)
        {
            assets["small_image"] = SiteImages + sf;
            assets["small_text"] = Clean(Loc.T(small.Alt ?? small.Name));
        }
        if (assets.Count > 0) a["assets"] = assets;
        var buttons = GoodButtons(look.Buttons);
        if (buttons.Count > 0)
            a["buttons"] = new JsonArray(buttons.Select(b => (JsonNode)new JsonObject { ["label"] = b.Label, ["url"] = b.Url }).ToArray());
        return a;
    }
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
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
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
