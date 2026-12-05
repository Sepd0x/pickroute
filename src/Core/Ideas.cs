using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SRT.Core;

/// <summary>
/// Feature ideas (Log > Ideas): the list everyone sees, a new idea, a vote, Delete my votes, on the project's server
/// (worker/stats/src/ideas.js). Nothing goes out unless you open the panel (the list, no ID) or press Send, a vote button or Delete my
/// votes. Works with the usage stats off: an idea or a vote carries its own random ideas ID (ideas.json), made the first time you
/// send or vote, never the usage stats ID, so the two can't be joined. The server keeps a hash of it (one vote per PC), the cleaned
/// text, the state and the app version. No IP, name or account. Off in the demo and the recording build (a sample list, nothing sent).
/// </summary>
public static class Ideas
{
    public const int Min = 10, Max = 300;

    /// <summary>One idea of the list: its number, text, state (new, planned, done, wont) and votes.</summary>
    public sealed record Idea(int N, string T, string S, int K);

    /// <summary>What this PC remembers: its ideas ID, the ideas it voted for and the ones it sent. Never sent as a whole.</summary>
    public sealed class Local
    {
        public string Id { get; set; }
        public List<int> Voted { get; set; } = new();
        public List<int> Mine { get; set; } = new();
    }

    static string Server =>
#if DEBUG || PRIVADO
        Environment.GetEnvironmentVariable("SRT_IDEAS_URL") is { Length: > 0 } local ? local.TrimEnd('/') : Updater.WorkerBase;
#else
        Updater.WorkerBase;
#endif
    public static string ListUrl => Server + "/v1/ideas";

    /// <summary>Tests only: takes the place of the network (method, URL, body) and gives back the status and the answer.</summary>
    public static Func<string, string, string, Task<(int Status, string Body)>> TestHttp;

    static string _file;
    /// <summary>Tests only: where ideas.json is.</summary>
    public static string File_ { get => _file ?? Paths.File("ideas.json"); set => _file = value; }

    static readonly object Gate = new();
    public static Local Load() { lock (Gate) return Store.Load(File_, () => new Local()); }
    static void Save(Local l) { lock (Gate) Store.Save(File_, l); }

    static readonly Regex IdShape = new("^[0-9a-f]{32}$", RegexOptions.Compiled);

    /// <summary>The ideas ID, made and saved the first time it is needed (a send or a vote), never before.</summary>
    static string IdFor(Local l)
    {
        if (IdShape.IsMatch(l.Id ?? "")) return l.Id;
        l.Id = Guid.NewGuid().ToString("N");
        Save(l);
        return l.Id;
    }

    // ------------------------------------------------------------ the text, the same as the server's cleanIdea

    // Control, zero-width and direction characters; then e-mails, links, IPs, names with a known ending and long numbers
    static readonly Regex Hidden = new(@"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]", RegexOptions.Compiled);
    static readonly Regex Email = new(@"[\p{L}\p{N}._%+-]+@[\p{L}\p{N}-]+(?:\.[\p{L}\p{N}-]+)+", RegexOptions.Compiled);
    static readonly Regex Url = new(@"\b(?:[a-z][a-z0-9+.-]{1,15}://|www\.)\S+", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex Ipv4 = new(@"\b(?:[0-9]{1,3}\.){3}[0-9]{1,3}(?::[0-9]{1,5})?\b", RegexOptions.Compiled);
    static readonly Regex Ipv6 = new(@"(?<![\w:])(?:[0-9a-f]{0,4}:){2,7}[0-9a-f]{0,4}(?![\w:])", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    const string Tld = "com|net|org|io|gg|me|co|tv|ru|br|pt|es|de|uk|fr|it|pl|tr|cn|ua|info|xyz|app|dev|link|ly|to|cc|biz|online|site|store|shop|club|top|live|pro|eu|us|ca|au|in|jp|kr|nl|se|no|fi|dk|cz|ar|mx|cl|ch|at|be|gl|gd|sh|ws|tk|ml|ga|cf|gq|ai|so|su|kz|by|lt|lv|ee|ro|hu|gr|bg|sk|si|hr|rs"
        + "|lol|vip|icu|win|bet|fun|cfd|sbs|buzz|rest|cyou|skin|skins|gift|gifts|trade|market|monster";
    static readonly Regex Domain = new(@"\b(?:[\p{L}\p{N}](?:[\p{L}\p{N}-]{0,61}[\p{L}\p{N}])?\.)+(?:" + Tld + @")\b(?:/\S*)?", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    // The dot written another way: [.] (.) [dot] (dot), or the word dot between spaces
    const string Dot = @"(?:\s*(?:\[\.\]|\(\.\)|\[dot\]|\(dot\))\s*|\s+dot\s+)";
    static readonly Regex DomainDot = new(@"\b[\p{L}\p{N}](?:[\p{L}\p{N}-]{0,61}[\p{L}\p{N}])?" + Dot + "(?:" + Tld + @")\b(?:/\S*)?", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex Ipv4Dot = new(@"\b[0-9]{1,3}(?:(?:" + Dot + @"|\.\s+)[0-9]{1,3}){3}\b", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex Discord = new(@"\bdiscord\s*\.?\s*gg\s*/\s*\S+", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex Number = new(@"\+?[0-9][0-9\s().,/_-]{7,}[0-9]", RegexOptions.Compiled);
    static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);
    static readonly Regex BeforePunct = new(@" ([.,;:!?)])", RegexOptions.Compiled);
    static readonly Regex Tokens = new(@"\[(?:link|e-mail|IP|number)\]", RegexOptions.Compiled);
    static readonly Regex NotLetter = new(@"[^\p{L}\p{N}]", RegexOptions.Compiled);

    /// <summary>
    /// The idea as the server keeps it (worker/stats/src/ideas.js cleanIdea, the same cases in worker/stats/test/ideas-cases.json):
    /// links, e-mails, IPs and long numbers replaced, spaces collapsed, at most <see cref="Max"/> characters. Why: null, "short" (fewer
    /// than <see cref="Min"/> letters and digits left) or "long". Removed: something was replaced, so the panel can say so before sending.
    /// </summary>
    public static (string Text, string Why, bool Removed) Clean(string raw)
    {
        if (raw == null) return ("", "short", false);
        if (raw.Length > Max * 2) return ("", "long", false);
        string t;
        // NFKC, not NFC: full-width digits and dots become the plain ones the patterns know. A lone surrogate: kept as it is
        try { t = raw.Normalize(NormalizationForm.FormKC); } catch (ArgumentException) { t = raw; }
        t = Hidden.Replace(t, " ");
        var before = t;
        t = Email.Replace(t, " [e-mail] ");
        t = Url.Replace(t, " [link] ");
        t = Ipv4.Replace(t, " [IP] ");
        t = Ipv4Dot.Replace(t, " [IP] ");
        t = Ipv6.Replace(t, m => IsIpv6(m.Value) ? " [IP] " : m.Value);
        t = Domain.Replace(t, " [link] ");
        t = DomainDot.Replace(t, " [link] ");
        t = Discord.Replace(t, " [link] ");
        t = Number.Replace(t, m => m.Value.Count(char.IsAsciiDigit) >= 9 ? " [number] " : m.Value);
        var removed = t != before;
        t = BeforePunct.Replace(Spaces.Replace(t, " "), "$1").Trim();
        if (t.Length > Max) t = t[..Max].TrimEnd();
        var letters = NotLetter.Replace(Tokens.Replace(t, ""), "").Length;
        return (t, letters < Min ? "short" : null, removed);
    }

    /// <summary>10:20:30 stays a time: an IPv6 has "::", 4 colons or more, or a hex letter.</summary>
    static bool IsIpv6(string m) => m.Contains("::") || m.Count(c => c == ':') >= 4 || m.Replace(":", "").Any(c => c is >= 'a' and <= 'f' or >= 'A' and <= 'F');

    // ------------------------------------------------------------ the requests

    public static string SendBody(string id, string app, string text) => JsonSerializer.Serialize(new { v = 1, id, app, t = text });
    public static string VoteBody(string id, string app, int n, bool on) => JsonSerializer.Serialize(new { v = 1, id, app, n, on });
    public static string ForgetBody(string id, string app) => JsonSerializer.Serialize(new { v = 1, id, app });
    static string App => Updater.Clean(AppInfo.Version.Split('+')[0]);

    /// <summary>The most the server's answer may be (500 ideas fit many times over).</summary>
    public const int MaxListBytes = 2 * 1024 * 1024;

    static async Task<(int Status, string Body)> Http(string method, string url, string body)
    {
        if (TestHttp != null) return await TestHttp(method, url, body).ConfigureAwait(false);
        // No redirects (a 307 or 308 would send the idea and the ID again to wherever it points) and at most 2 MB read back
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }, true)
            { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = MaxListBytes };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(AppIds.Name);
        using var resp = method == "GET" ? await http.GetAsync(url).ConfigureAwait(false)
            : await http.PostAsync(url, new StringContent(body, Encoding.UTF8, "application/json")).ConfigureAwait(false);
        return ((int)resp.StatusCode, await resp.Content.ReadAsStringAsync().ConfigureAwait(false));
    }

    /// <summary>The list as the server gives it, or null with what went wrong. Only ideas with a number, a text and a known state are kept.</summary>
    public static async Task<(List<Idea> List, string Error)> List()
    {
        try
        {
            var (status, body) = await Http("GET", ListUrl, null).ConfigureAwait(false);
            if (status != 200) return (null, status == 429 ? "busy" : "server");
            return (ParseList(body), null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException) { return (null, "offline"); }
    }

    public static readonly string[] States = { "new", "planned", "done", "wont" };
    /// <summary>Delete my votes asks at most this many times in one go (the server deletes a batch each time).</summary>
    public const int ForgetRounds = 10;

    // The server's answers, read so that nothing odd in them (a number as text, a body that isn't JSON) can throw
    static JsonDocument Doc(string body)
    {
        try { return JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body); } catch (JsonException) { return JsonDocument.Parse("{}"); }
    }
    static bool Has(JsonElement o, string name, out JsonElement v) { v = default; return o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out v); }
    static int? Int(JsonElement o, string name) => Has(o, name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : null;
    static string Str(JsonElement o, string name) => Has(o, name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public static List<Idea> ParseList(string json)
    {
        using var doc = Doc(json);
        var list = new List<Idea>();
        if (!Has(doc.RootElement, "ideas", out var arr) || arr.ValueKind != JsonValueKind.Array) return list;
        foreach (var e in arr.EnumerateArray())
        {
            if (Int(e, "n") is not int num || num < 1) continue;
            // Other people's words: without the marks that turn text around or hide it, on one line, never half a character
            var t = PlainText.Cut(PlainText.Strip(Str(e, "t")), Max);
            var s = Str(e, "s");
            if (string.IsNullOrWhiteSpace(t) || !States.Contains(s)) continue;
            list.Add(new Idea(num, t, s, Math.Max(0, Int(e, "k") ?? 0)));
            if (list.Count >= 500) break;
        }
        return list;
    }

    /// <summary>
    /// A send's outcome: the idea's number and votes, Dup when it was already on the list (the send became a vote), or an error word.
    /// Held: the idea waits for the developer before it is listed (new ideas are checked first on the server, HOLD_NEW in
    /// worker/stats/src/ideas.js).
    /// </summary>
    public sealed record Sent(int N, int K, bool Dup, string Error, string Text = null, bool Held = false);

    public static async Task<Sent> Send(string text)
    {
        var c = Clean(text);
        if (c.Why != null) return new Sent(0, 0, false, c.Why);
        var l = Load();
        try
        {
            var (status, body) = await Http("POST", ListUrl, SendBody(IdFor(l), App, c.Text)).ConfigureAwait(false);
            using var doc = Doc(body);
            var root = doc.RootElement;
            if (status is 200 or 201 && Int(root, "n") is int num && num > 0)
            {
                var dup = Has(root, "dup", out var d) && d.ValueKind == JsonValueKind.True;
                lock (Gate)
                {
                    l = Load();
                    if (!l.Voted.Contains(num)) l.Voted.Add(num);
                    if (!dup && !l.Mine.Contains(num)) l.Mine.Add(num);
                    Save(l);
                }
                var held = Has(root, "held", out var h) && h.ValueKind == JsonValueKind.True;
                return new Sent(num, Int(root, "k") ?? 1, dup, null, c.Text, held);
            }
            var err = Str(root, "error");
            return new Sent(0, 0, false, err is "short" or "long" or "limit" or "full" or "closed" ? err : status == 429 ? "busy" : "server");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return new Sent(0, 0, false, "offline"); }
    }

    /// <summary>A vote's outcome: the idea it went to (a merged one goes on to the other) and its votes now, or an error word.</summary>
    public sealed record Voted(int N, int K, bool On, string Error);

    public static async Task<Voted> Vote(int n, bool on)
    {
        var l = Load();
        try
        {
            var (status, body) = await Http("POST", ListUrl + "/vote", VoteBody(IdFor(l), App, n, on)).ConfigureAwait(false);
            using var doc = Doc(body);
            var root = doc.RootElement;
            if (status == 200 && Int(root, "n") is int to && to > 0 && Int(root, "k") is int k)
            {
                lock (Gate)
                {
                    l = Load();
                    l.Voted.Remove(n);
                    l.Voted.Remove(to);
                    if (on) l.Voted.Add(to);
                    Save(l);
                }
                return new Voted(to, k, on, null);
            }
            return new Voted(n, 0, on, status switch { 404 => "gone", 409 => "closed", 429 => "busy", _ => "server" });
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return new Voted(n, 0, on, "offline"); }
    }

    /// <summary>
    /// Delete my votes: the server takes this PC's votes back and its name off its ideas (the text stays), then this PC forgets its
    /// ideas ID and what it voted. True also when there was nothing to delete (no ID was ever made). False when the server couldn't be reached
    /// or didn't finish: the ID is then kept, so Delete my votes can be asked again.
    /// </summary>
    public static async Task<bool> Forget()
    {
        var l = Load();
        if (!IdShape.IsMatch(l.Id ?? "")) { Save(new Local()); return true; }
        try
        {
            // The server deletes a batch of votes a request and answers { "more": true } while some are left: ask again, and forget
            // the ID only once it says nothing is left (with the ID gone, the votes left could never be deleted)
            for (var round = 1; ; round++)
            {
                var (status, body) = await Http("POST", ListUrl + "/forget", ForgetBody(l.Id, App)).ConfigureAwait(false);
                if (status is not (200 or 204)) return false;
                using var d = Doc(body);
                if (!(Has(d.RootElement, "more", out var more) && more.ValueKind == JsonValueKind.True)) break;
                if (round >= ForgetRounds) return false;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return false; }
        Save(new Local());
        return true;
    }

    /// <summary>The demo's list (and the recording build's): made-up ideas, nothing asked from the server.</summary>
    public static List<Idea> Sample() => new()
    {
        new(14, "Show the ping of the server I'm on in the tray icon", "planned", 41),
        new(9, "Change IP automatically when the ping goes over a limit", "new", 33),
        new(21, "Export and import the Servers list", "new", 17),
        new(3, "Remember the last region set for each account", "new", 12),
        new(27, "Dark and light theme", "wont", 6),
        new(5, "Copy the new IP with one click", "done", 25),
    };
}
