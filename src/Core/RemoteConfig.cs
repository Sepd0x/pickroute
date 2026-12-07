using System.Globalization;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SRT.Core;

/// <summary>
/// The parts of the app the project config can turn off. A closed list: nothing else can be named, and nothing on it can be turned
/// on by the config (it only ever turns things off). Protection, the kill switch, routes, firewall rules, --restore and Remove are not on
/// it and never will be: whoever has rules or routes in place always needs the app to take them away.
/// </summary>
public enum ProjectSwitch { Idle, Achievements, Discord, Ideas, CrashReports, Crosshairs, GameState, Automations, ServerAutomations, SteamCleanup }

/// <summary>Security notices show as a band in the window and can't be turned off; news go by the Project news switch.</summary>
public enum ProjectNoticeKind { News, Security }

/// <summary>One part turned off: what, why (per language), and for which versions (inclusive; null = any).</summary>
public sealed record ProjectOff(ProjectSwitch What, IReadOnlyDictionary<string, string> Reason, string From, string To);

/// <summary>
/// One notice from the project. Text only: no link, no button but the app's own Update (<see cref="Update"/>), never code.
/// <see cref="Until"/>: shown no more after it (UTC).
/// </summary>
public sealed record ProjectNotice(string Id, ProjectNoticeKind Kind, IReadOnlyDictionary<string, string> Text, string From, string To, DateTime? Until, bool Update);

/// <summary>
/// The project config: a small block signed on the maintainer's own PC (tools/config-key.mjs) with its own key (ConfigKey.cs), not the
/// release key. The server only hands the bytes over, in a header of the answer to the daily update check (<see cref="Header"/>): the
/// request is the same as before. What it can do is narrow on purpose, so a stolen key can do no harm: turn off parts of the closed
/// list (<see cref="ProjectSwitch"/>) and show notices. It never turns anything on, never touches protection, routes or the firewall,
/// never runs code and never stops the app from opening.
///
/// The block: base64 of the JSON, a dot, base64 of the ECDSA P-256 / SHA-256 signature (DER) over "Pickroute config\n" and the JSON.
/// The JSON: {"serial":12,"issued":"…Z","expires":"…Z","off":[{"what":"idle","reason":{"en":"…"},"from":"1.2.0","to":"1.2.3"}],
/// "notices":[{"id":"bug-1-2-0","kind":"security","text":{"en":"…"},"from":"…","to":"…","until":"…Z","update":true}]}.
/// Fields it doesn't know are left alone (a later block can carry more); a known field of the wrong kind refuses the block.
/// </summary>
public sealed partial class RemoteConfig
{
    /// <summary>The header of the update check's answer that carries the block (worker/stats/src/config.js).</summary>
    public const string Header = "X-Pickroute-Config";
    public const string FileName = "project-config.json";
    /// <summary>The most the signed JSON may be, and the whole header.</summary>
    public const int MaxBytes = 8192, MaxHeader = 12 * 1024;
    public const int MaxOff = 16, MaxNotices = 8, MaxReason = 200, MaxText = 400;
    /// <summary>The longest a block may last from when it was signed: past <see cref="Expires"/> everything is as it came.</summary>
    public static readonly TimeSpan MaxLife = TimeSpan.FromDays(60);
    /// <summary>How far ahead of this PC's clock a block may say it was signed (a clock a little behind).</summary>
    public static readonly TimeSpan Ahead = TimeSpan.FromDays(2);
    const string Domain = "Pickroute config\n";

    /// <summary>The names the JSON uses for <see cref="ProjectSwitch"/>.</summary>
    public static readonly IReadOnlyDictionary<string, ProjectSwitch> Names = new Dictionary<string, ProjectSwitch>
    {
        ["idle"] = ProjectSwitch.Idle, ["achievements"] = ProjectSwitch.Achievements, ["discord"] = ProjectSwitch.Discord,
        ["ideas"] = ProjectSwitch.Ideas, ["crash-reports"] = ProjectSwitch.CrashReports, ["crosshairs"] = ProjectSwitch.Crosshairs,
        ["game-state"] = ProjectSwitch.GameState, ["automations"] = ProjectSwitch.Automations, ["server-automations"] = ProjectSwitch.ServerAutomations,
        ["steam-cleanup"] = ProjectSwitch.SteamCleanup,
    };

    /// <summary>How the Log names each part.</summary>
    public static string NameOf(ProjectSwitch s) => s switch
    {
        ProjectSwitch.Idle => "Idle", ProjectSwitch.Achievements => "Achievements", ProjectSwitch.Discord => "Discord",
        ProjectSwitch.Ideas => "Feature ideas", ProjectSwitch.CrashReports => "Crash reports", ProjectSwitch.Crosshairs => "Crosshairs",
        ProjectSwitch.GameState => "Game State Integration", ProjectSwitch.Automations => "Automations",
        ProjectSwitch.ServerAutomations => "Automations about the server you are on", ProjectSwitch.SteamCleanup => "Steam cleanup",
        _ => s.ToString(),
    };

    public long Serial { get; private init; }
    public DateTime Issued { get; private init; }
    public DateTime Expires { get; private init; }
    public IReadOnlyList<ProjectOff> Off { get; private init; } = [];
    public IReadOnlyList<ProjectNotice> Notices { get; private init; } = [];
    /// <summary>The block as it came, signature included: what is kept on disk and checked again on every start.</summary>
    public string Raw { get; private init; }

    public bool Expired(DateTime nowUtc) => nowUtc >= Expires;

    /// <summary>What the key signs: <see cref="Domain"/> and the JSON as it is.</summary>
    public static byte[] SignedMessage(byte[] json) => [.. Encoding.UTF8.GetBytes(Domain), .. json];

    /// <summary>The key this build checks with: <see cref="PublicKey"/>; a development build may take another from SRT_CONFIG_KEY (a local test).</summary>
    public static string KeyInUse =>
#if DEBUG || PRIVADO
        Environment.GetEnvironmentVariable("SRT_CONFIG_KEY") is { Length: > 0 } k ? k : PublicKey;
#else
        PublicKey;
#endif

    static readonly Regex IdRx = new("^[a-z0-9][a-z0-9-]{0,39}$", RegexOptions.CultureInvariant);
    static readonly Regex LangRx = new("^[a-z]{2}(-[A-Z]{2})?$", RegexOptions.CultureInvariant);

    /// <summary>
    /// Checks and reads a block. Null, with the reason in <paramref name="why"/>, when it is too big, not signed with
    /// <paramref name="publicKey"/>, not understood, or (with <paramref name="checkDates"/>) expired, made to last more than
    /// <see cref="MaxLife"/> or signed in the future. The copy kept on disk is read with <paramref name="checkDates"/> off: an expired one
    /// still says which number came last, so an older block can't come back.
    /// </summary>
    public static RemoteConfig Read(string raw, string publicKey, DateTime nowUtc, out string why, bool checkDates = true)
    {
        why = null;
        raw = raw?.Trim();
        if (string.IsNullOrEmpty(raw)) { why = "empty"; return null; }
        if (raw.Length > MaxHeader) { why = "too big"; return null; }
        if (string.IsNullOrWhiteSpace(publicKey)) { why = "this build has no key for it"; return null; }
        var parts = raw.Split('.');
        byte[] json, sig;
        try
        {
            if (parts.Length != 2) throw new FormatException();
            json = Convert.FromBase64String(parts[0]);
            sig = Convert.FromBase64String(parts[1]);
        }
        catch (FormatException) { why = "not a signed block"; return null; }
        if (json.Length > MaxBytes) { why = "too big"; return null; }
        try
        {
            using var ec = ECDsa.Create();
            ec.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey), out _);
            if (!ec.VerifyData(SignedMessage(json), sig, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence)) { why = "the signature isn't the project's"; return null; }
        }
        catch (Exception) { why = "the signature isn't the project's"; return null; }

        RemoteConfig cfg;
        try { cfg = Parse(json, raw); }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or FormatException or InvalidOperationException or ArgumentException)
        {
            why = "not understood (" + ex.Message + ")";
            return null;
        }
        if (!checkDates) return cfg;
        if (cfg.Expired(nowUtc)) { why = $"number {cfg.Serial} has expired"; return null; }
        if (cfg.Expires - cfg.Issued > MaxLife) { why = $"number {cfg.Serial} lasts longer than {MaxLife.TotalDays:0} days"; return null; }
        if (cfg.Issued > nowUtc + Ahead) { why = $"number {cfg.Serial} was signed in the future"; return null; }
        return cfg;
    }

    static RemoteConfig Parse(byte[] json, string raw)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 });
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("not an object");
        if (!root.TryGetProperty("serial", out var s) || s.ValueKind != JsonValueKind.Number || !s.TryGetInt64(out var serial) || serial < 1)
            throw new InvalidDataException("no serial");
        var issued = Date(root, "issued") ?? throw new InvalidDataException("no issued");
        var expires = Date(root, "expires") ?? throw new InvalidDataException("no expires");
        if (expires <= issued) throw new InvalidDataException("expires before it was issued");

        var off = new List<ProjectOff>();
        foreach (var o in Array(root, "off", MaxOff))
        {
            var what = Str(o, "what") ?? throw new InvalidDataException("off without what");
            var reason = Texts(o, "reason", MaxReason) ?? throw new InvalidDataException("off without a reason");
            var (from, to) = Range(o);
            // A part this version doesn't know is left alone (a later version may have it)
            if (Names.TryGetValue(what, out var sw)) off.Add(new ProjectOff(sw, reason, from, to));
        }
        var notices = new List<ProjectNotice>();
        foreach (var n in Array(root, "notices", MaxNotices))
        {
            var id = Str(n, "id");
            if (id == null || !IdRx.IsMatch(id)) throw new InvalidDataException("a notice without a good id");
            var kind = Str(n, "kind");
            var text = Texts(n, "text", MaxText) ?? throw new InvalidDataException("a notice without text");
            var (from, to) = Range(n);
            var until = Date(n, "until");
            var update = n.TryGetProperty("update", out var u) && (u.ValueKind == JsonValueKind.True || (u.ValueKind == JsonValueKind.False ? false : throw new InvalidDataException("update isn't true or false")));
            // A kind this version doesn't know is left alone
            if (kind is "security" or "news") notices.Add(new ProjectNotice(id, kind == "security" ? ProjectNoticeKind.Security : ProjectNoticeKind.News, text, from, to, until, update));
        }
        if (notices.Select(n => n.Id).Distinct().Count() != notices.Count) throw new InvalidDataException("two notices with the same id");
        return new RemoteConfig { Serial = serial, Issued = issued, Expires = expires, Off = off, Notices = notices, Raw = raw };
    }

    static IEnumerable<JsonElement> Array(JsonElement e, string name, int max)
    {
        if (!e.TryGetProperty(name, out var a) || a.ValueKind == JsonValueKind.Null) return [];
        if (a.ValueKind != JsonValueKind.Array) throw new InvalidDataException(name + " isn't a list");
        if (a.GetArrayLength() > max) throw new InvalidDataException(name + " has more than " + max);
        var list = a.EnumerateArray().ToList();
        if (list.Any(x => x.ValueKind != JsonValueKind.Object)) throw new InvalidDataException(name + " has something that isn't an object");
        return list;
    }

    static string Str(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null) return null;
        return v.ValueKind == JsonValueKind.String ? v.GetString() : throw new InvalidDataException(name + " isn't text");
    }

    static DateTime? Date(JsonElement e, string name) =>
        Str(e, name) is not string t ? null
        : DateTime.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) && t.EndsWith('Z') ? d
        : throw new InvalidDataException(name + " isn't a UTC date");

    internal static (string From, string To) Range(JsonElement e)
    {
        var from = Str(e, "from");
        var to = Str(e, "to");
        if (from != null && !Updater.IsValid(from) || to != null && !Updater.IsValid(to)) throw new InvalidDataException("from or to isn't a version");
        return (from, to);
    }

    /// <summary>Text in one language ("…", English) or several ({"en":"…","pt-BR":"…"}): one line each, no control characters. English is needed.</summary>
    internal static IReadOnlyDictionary<string, string> Texts(JsonElement e, string name, int max)
    {
        if (!e.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null) return null;
        var d = new Dictionary<string, string>();
        if (v.ValueKind == JsonValueKind.String) d["en"] = v.GetString();
        else if (v.ValueKind == JsonValueKind.Object)
            foreach (var p in v.EnumerateObject())
            {
                if (!LangRx.IsMatch(p.Name) || p.Value.ValueKind != JsonValueKind.String) throw new InvalidDataException(name + " has a language it can't read");
                d[p.Name] = p.Value.GetString();
            }
        else throw new InvalidDataException(name + " isn't text");
        foreach (var k in d.Keys.ToList())
        {
            var t = NoticeCenter.Clean(d[k]);
            if (t == null) { d.Remove(k); continue; }
            if (t.Length > max) throw new InvalidDataException(name + " is longer than " + max);
            d[k] = t;
        }
        return d.ContainsKey("en") ? d : throw new InvalidDataException(name + " has no English");
    }

    /// <summary>The text for a language: the language itself ("pt-BR"), its first part ("pt"), else English.</summary>
    public static string TextFor(IReadOnlyDictionary<string, string> t, string lang)
    {
        if (t == null) return null;
        lang ??= "en";
        if (t.TryGetValue(lang, out var s)) return s;
        var dash = lang.IndexOf('-');
        if (dash > 0 && t.TryGetValue(lang[..dash], out s)) return s;
        // a short code ("pt") also finds a long one ("pt-BR")
        var near = t.Keys.FirstOrDefault(k => k.StartsWith(lang + "-", StringComparison.Ordinal));
        return near != null ? t[near] : t.TryGetValue("en", out s) ? s : null;
    }

    /// <summary>The version is within from..to (each inclusive, null = no end).</summary>
    public static bool ForVersion(string version, string from, string to) =>
        (from == null || Updater.Compare(version, from) >= 0) && (to == null || Updater.Compare(version, to) <= 0);

    /// <summary>The entry that turns <paramref name="s"/> off for this version, or null (not expired: an expired block turns nothing off).</summary>
    public ProjectOff OffFor(ProjectSwitch s, string version, DateTime nowUtc) =>
        Expired(nowUtc) ? null : Off.FirstOrDefault(o => o.What == s && ForVersion(version, o.From, o.To));

    /// <summary>The Log's lines for going from <paramref name="old"/> (null: nothing) to this block, for this version: what turned off, what came back.</summary>
    public IReadOnlyList<string> Changes(RemoteConfig old, string version, DateTime nowUtc)
    {
        var lines = new List<string>();
        foreach (var s in Enum.GetValues<ProjectSwitch>())
        {
            var was = old?.OffFor(s, version, nowUtc) != null;
            var now = OffFor(s, version, nowUtc);
            if (now != null && !was) lines.Add($"Project config {Serial}: {NameOf(s)} turned off ({TextFor(now.Reason, "en")}).");
            else if (now == null && was) lines.Add($"Project config {Serial}: {NameOf(s)} back on.");
        }
        foreach (var n in Notices.Where(n => ForVersion(version, n.From, n.To) && old?.Notices.Any(o => o.Id == n.Id) != true))
            lines.Add($"Project config {Serial}: {(n.Kind == ProjectNoticeKind.Security ? "security notice" : "notice")} {n.Id} ({TextFor(n.Text, "en")}).");
        if (lines.Count == 0) lines.Add($"Project config {Serial}: nothing changes for this version.");
        return lines;
    }

    // ------------------------------------------------------------ From GitHub, for the copies that don't count their check

    /// <summary>The same block, as a file in the repo: the copies whose update check doesn't ask our server read it from GitHub.</summary>
    public const string RepoFile = "config/pickroute-config.sig";
    public const string GithubUrl = "https://raw.githubusercontent.com/" + Updater.Repo + "/main/" + RepoFile;
    /// <summary>Once a day at most.</summary>
    public static readonly TimeSpan GithubEvery = TimeSpan.FromHours(24);

    /// <summary>The file this build reads: GitHub's in a release build; a development build only a local one (SRT_CONFIG_URL), or none.</summary>
    public static string GithubInUse =>
#if DEBUG || PRIVADO
        Environment.GetEnvironmentVariable("SRT_CONFIG_URL") is { Length: > 0 } local ? local : null;
#else
        GithubUrl;
#endif

    /// <summary>
    /// The file is read now: only with Check for updates on and its count off (with the count on, the block comes with the check's
    /// own answer), and not in the last <see cref="GithubEvery"/> (a date in the future, a clock put back, counts as due).
    /// </summary>
    public static bool GithubDue(bool checkUpdates, bool? countUpdateCheck, DateTime? last, DateTime now) =>
        checkUpdates && countUpdateCheck != true && (last is not DateTime t || now - t >= GithubEvery || now < t);

    /// <summary>
    /// GET <paramref name="url"/>, with only the app's constant User-Agent: no cookies, no body, no redirect, nothing about this copy.
    /// The block's text, or null when the file isn't there (no config published). Throws on anything else, or past <see cref="MaxHeader"/>.
    /// </summary>
    public static async Task<string> FromGithub(string url, HttpMessageHandler handler = null, CancellationToken ct = default)
    {
        using var http = new HttpClient(handler ?? new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false }, handler == null) { Timeout = TimeSpan.FromSeconds(20) };
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.UserAgent.ParseAdd(AppIds.UserAgent);
        using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        if (resp.StatusCode != System.Net.HttpStatusCode.OK) throw new HttpRequestException($"GitHub said {(int)resp.StatusCode}");
        if (resp.Content.Headers.ContentLength > MaxHeader + 16) throw new InvalidDataException("too big");
        using var src = await resp.Content.ReadAsStreamAsync(ct);
        using var ms = new MemoryStream();
        await Updater.CopyWithIdle(src, ms, TimeSpan.FromSeconds(20), MaxHeader + 16, null, ct);
        var text = Encoding.ASCII.GetString(ms.ToArray()).Trim();
        return text.Length == 0 ? null : text;
    }

    // ------------------------------------------------------------ From the update check

    /// <summary>A block came with the update check's answer (raised on the thread of the check). The window takes it from here.</summary>
    public static event Action<string> Received;

    /// <summary>
    /// The one call the update check makes (Updater.LatestFromWorker): the header's value, when there is exactly one, goes to
    /// <see cref="Received"/>. Nothing is sent for it: it only reads the answer the check already has.
    /// </summary>
    public static void Arrived(HttpResponseMessage resp)
    {
        try
        {
            if (resp?.Headers.TryGetValues(Header, out var values) == true && values.ToList() is [string one] && one.Length <= MaxHeader) Received?.Invoke(one);
        }
        catch (Exception ex) { Log.WarnOnce("project-config", "The project config couldn't be read (" + ex.Message + ")."); }
    }
}

/// <summary>
/// The copy the app keeps: the last good block, on disk (project-config.json) and checked again on every start, so it works without the
/// network. A new block is taken only with a higher number: an old one can't come back. An expired block turns nothing off, and everything
/// is as it came.
/// </summary>
public sealed class ProjectConfig
{
    public enum Outcome { Taken, Same, Refused }
    public sealed record Offered(Outcome Outcome, string Why, IReadOnlyList<string> Changes);

    readonly object _lock = new();
    readonly string _path, _key;

    /// <summary>The last good block (maybe expired), or null.</summary>
    public RemoteConfig Current { get; private set; }

    sealed class Saved { public string Block { get; set; } }

    /// <param name="path">project-config.json, or null to keep it in memory only (tests, a copy that writes nothing).</param>
    public ProjectConfig(string path, string publicKey)
    {
        _path = path;
        _key = publicKey;
        if (path == null) return;
        var raw = Store.Peek<Saved>(path)?.Block;
        if (raw == null) return;
        Current = RemoteConfig.Read(raw, publicKey, DateTime.UtcNow, out var why, checkDates: false);
        if (Current == null) Log.Warn("The project config on disk was left aside: " + why + ".");
    }

    /// <summary>A block from the update check: taken when it checks out and its number is higher than the one kept.</summary>
    public Offered Offer(string raw, string version, DateTime nowUtc)
    {
        var cfg = RemoteConfig.Read(raw, _key, nowUtc, out var why);
        if (cfg == null) return new(Outcome.Refused, why, []);
        RemoteConfig old;
        lock (_lock)
        {
            old = Current;
            if (old != null && cfg.Serial == old.Serial)
                // the JSON, not the signature (a signature made again of the same JSON is another string)
                return cfg.Raw.Split('.')[0] == old.Raw.Split('.')[0] ? new(Outcome.Same, null, []) : new(Outcome.Refused, $"number {cfg.Serial} came again with other content", []);
            if (old != null && cfg.Serial < old.Serial) return new(Outcome.Refused, $"number {cfg.Serial} is older than {old.Serial}", []);
            Current = cfg;
        }
        if (_path != null)
            try { Store.Save(_path, new Saved { Block = cfg.Raw }); }
            catch (Exception ex) { Log.WarnOnce("project-config-save", "Couldn't save the project config (" + ex.Message + ")."); }
        return new(Outcome.Taken, null, cfg.Changes(old?.Expired(nowUtc) == true ? null : old, version, nowUtc));
    }

    /// <summary>The block in force now: the kept one when it hasn't expired, else null (everything as it came).</summary>
    public RemoteConfig Active(DateTime nowUtc) => Current is { } c && !c.Expired(nowUtc) ? c : null;
}

/// <summary>
/// What the rest of the app asks: is this part turned off by the project? <see cref="Config"/> is set by the window at start; null (a
/// test, the demo) means nothing is ever off.
/// </summary>
public static class ProjectSwitches
{
    public static ProjectConfig Config { get; set; }

    /// <summary>
    /// The entry that turns <paramref name="s"/> off now for this version, or null: the project config's, else the data update's in
    /// force (Core/DataUpdates.cs). Either only ever turns off.
    /// </summary>
    public static ProjectOff Off(ProjectSwitch s) => Config?.Active(DateTime.UtcNow)?.OffFor(s, AppInfo.Version, DateTime.UtcNow) ?? DataNow.Off(s, AppInfo.Version);

    /// <summary>"Turned off by the project: &lt;reason&gt;. It comes back with an update." in the app's language, or null when it is on.</summary>
    public static string Says(ProjectSwitch s) => Off(s) is { } o ? Text(o) : null;

    public static string Text(ProjectOff o) => Loc.F("Turned off by the project: {0}. It comes back with an update.", (RemoteConfig.TextFor(o.Reason, Loc.Lang) ?? "").TrimEnd('.', ' '));
}

/// <summary>What the app remembers about the project's notices (project-notices.json): the ones put away with Got it, and when each showed.</summary>
public sealed class ProjectNoticeState
{
    public const string FileName = "project-notices.json";
    public const int MaxGone = 200;
    /// <summary>Put away with Got it: never shown again. Oldest first, at most <see cref="MaxGone"/>.</summary>
    public List<string> Gone { get; set; } = [];
    /// <summary>When each notice first showed (UTC).</summary>
    public Dictionary<string, DateTime> Shown { get; set; } = [];
    /// <summary>When the last new news notice showed (UTC): the next waits a week.</summary>
    public DateTime? LastNews { get; set; }
}

/// <summary>
/// The rules of the project's notices: never while CS2 is open; a security one first, always (it can't be turned off); news only with
/// Project news on, one new at most every <see cref="Every"/>, and the one showing stays until Got it; each by version and with its end
/// date. Got it puts one away for good.
/// </summary>
public static class ProjectNotices
{
    public static readonly TimeSpan Every = TimeSpan.FromDays(7);

    /// <summary>The notice to show now, or null.</summary>
    public static ProjectNotice Pick(RemoteConfig cfg, ProjectNoticeState st, string version, bool news, bool cs2Running, DateTime nowUtc)
    {
        if (cfg == null || cfg.Expired(nowUtc) || cs2Running) return null;
        st ??= new();
        var live = cfg.Notices.Where(n => !st.Gone.Contains(n.Id) && (n.Until is not DateTime u || nowUtc < u) && RemoteConfig.ForVersion(version, n.From, n.To)).ToList();
        if (live.FirstOrDefault(n => n.Kind == ProjectNoticeKind.Security) is { } sec) return sec;
        if (!news) return null;
        if (live.FirstOrDefault(n => n.Kind == ProjectNoticeKind.News && st.Shown.ContainsKey(n.Id)) is { } showing) return showing;
        if (st.LastNews is DateTime last && nowUtc >= last && nowUtc - last < Every) return null;
        return live.FirstOrDefault(n => n.Kind == ProjectNoticeKind.News);
    }

    /// <summary>The notice is on screen: noted once (a new news one starts the week). True the first time.</summary>
    public static bool MarkShown(ProjectNoticeState st, ProjectNotice n, DateTime nowUtc)
    {
        if (st.Shown.ContainsKey(n.Id)) return false;
        foreach (var old in st.Shown.Where(p => nowUtc - p.Value > TimeSpan.FromDays(180)).Select(p => p.Key).ToList()) st.Shown.Remove(old);
        st.Shown[n.Id] = nowUtc;
        if (n.Kind == ProjectNoticeKind.News) st.LastNews = nowUtc;
        return true;
    }

    /// <summary>Got it: put away for good.</summary>
    public static void GotIt(ProjectNoticeState st, string id)
    {
        if (string.IsNullOrEmpty(id) || st.Gone.Contains(id)) return;
        st.Gone.Add(id);
        if (st.Gone.Count > ProjectNoticeState.MaxGone) st.Gone.RemoveRange(0, st.Gone.Count - ProjectNoticeState.MaxGone);
        st.Shown.Remove(id);
    }
}
