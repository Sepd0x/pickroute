using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SRT.Core;

/// <summary>
/// Update from the GitHub releases: only installs an exe whose SHA-256 matches the .sha256 file of the same release,
/// and only if that .sha256 (with the version) is signed with the project's key (.sha256.sig). The private half of the key stays
/// off GitHub, so someone who gets into the repo or its releases can't sign an exe of their own (tools/release-key.mjs).
/// </summary>
public static partial class Updater
{
    public const string Repo = "Sepd0x/pickroute";
    public const string ApiUrl = "https://api.github.com/repos/" + Repo + "/releases";
    public const string ReleasesPage = "https://github.com/" + Repo + "/releases";
    const string ExeName = AppIds.ExeName;

    /// <summary>
    /// The repo's name and the one it had before it was renamed (GitHub still answers the old address with links under the new one):
    /// links under either are accepted.
    /// </summary>
    public static readonly string[] Repos = [Repo, "Sepd0x/cs2-ip-changer"];

    /// <summary>The exe names a release may carry, the new one first: with both, Pickroute.exe (with its .sha256 and .sig) is taken.</summary>
    public static readonly string[] AssetNames = [ReleaseExe, AppIds.LegacyExeName];

    /// <summary>
    /// The exe a release carries from 1.1.0 on, alone; the installed copy has the same name. The older name
    /// (<see cref="AppIds.LegacyExeName"/>) stays in <see cref="AssetNames"/> so the releases up to 1.0.1 are still read.
    /// </summary>
    public const string ReleaseExe = AppIds.ExeName;

    /// <summary>A release on GitHub. <see cref="Size"/> is the exe's size in bytes (0 = not known). <see cref="Test"/>: marked
    /// pre-release, a test version (Settings > Updates > Get test versions). <see cref="Asset"/>: the exe's name in the release.</summary>
    public sealed record Release(string Version, string Tag, string PageUrl, string ExeUrl, string ShaUrl, long Size = 0, string SigUrl = null, bool Test = false, string Asset = ExeName)
    {
        /// <summary>A newer release on GitHub that can't be installed yet (its .sha256 or .sig isn't there): its version. Null when none.
        /// Then this one is the newest the app can install, and the app doesn't call it the latest version.</summary>
        public string Pending { get; init; }

        /// <summary>When it was last touched on GitHub: published, moved from test to stable or edited, or one of its three files
        /// uploaded again, whichever came last. Null when GitHub didn't say (the redirect and the Worker only name a tag).</summary>
        public DateTimeOffset? Since { get; init; }

        /// <summary>GitHub's own clock when it answered (the Date header), so the PC's clock never counts. Null: not known.</summary>
        public DateTimeOffset? AnsweredAt { get; init; }
    }

    // ------------------------------------------------------------ Versions (SemVer 2.0)

    static readonly Regex SemVer = new(@"^(\d+)\.(\d+)\.(\d+)(?:-([0-9A-Za-z.-]+))?$", RegexOptions.Compiled);

    /// <summary>"v0.1.0-alpha.3+dev" -> "0.1.0-alpha.3".</summary>
    public static string Clean(string v)
    {
        v = (v ?? "").Trim();
        if (v.StartsWith("v", StringComparison.OrdinalIgnoreCase)) v = v[1..];
        var plus = v.IndexOf('+');
        return plus >= 0 ? v[..plus] : v;
    }

    public static bool IsValid(string v) => SemVer.IsMatch(Clean(v));

    /// <summary>A number of a stable version: 1.4.0, not 1.4.0-beta.1.</summary>
    public static bool IsPlain(string v) => IsValid(v) && !Clean(v).Contains('-');

    /// <summary>&lt; 0 if a is older than b. An invalid version is older than any valid one.</summary>
    public static int Compare(string a, string b)
    {
        var ma = SemVer.Match(Clean(a));
        var mb = SemVer.Match(Clean(b));
        if (!ma.Success || !mb.Success) return ma.Success.CompareTo(mb.Success);
        for (var i = 1; i <= 3; i++)
        {
            var c = NumCmp(ma.Groups[i].Value, mb.Groups[i].Value);
            if (c != 0) return c;
        }
        var pa = ma.Groups[4].Success ? ma.Groups[4].Value.Split('.') : null;
        var pb = mb.Groups[4].Success ? mb.Groups[4].Value.Split('.') : null;
        if (pa == null || pb == null) return (pa == null).CompareTo(pb == null);   // a release beats its pre-releases
        for (var i = 0; i < Math.Min(pa.Length, pb.Length); i++)
        {
            var na = pa[i].All(char.IsAsciiDigit);
            var nb = pb[i].All(char.IsAsciiDigit);
            var c = na && nb ? NumCmp(pa[i], pb[i])
                : na != nb ? (na ? -1 : 1)
                : string.CompareOrdinal(pa[i], pb[i]);
            if (c != 0) return Math.Sign(c);
        }
        return pa.Length.CompareTo(pb.Length);
    }

    // Digits of any length: "10" > "9" without overflowing.
    static int NumCmp(string a, string b)
    {
        a = a.TrimStart('0'); b = b.TrimStart('0');
        return a.Length != b.Length ? a.Length.CompareTo(b.Length) : Math.Sign(string.CompareOrdinal(a, b));
    }

    public static bool IsNewer(string latest, string current) => IsValid(latest) && Compare(latest, current) > 0;

    // ------------------------------------------------------------ The release list

    /// <summary>
    /// The highest version in the /releases answer. Drafts never (a release taken back is a draft, docs/RELEASING.md). Pre-releases
    /// are the test channel: left out unless <paramref name="test"/> (Settings > Updates > Get test versions). Links outside this repo are dropped.
    /// The highest one the app can install (an exe with its .sha256 and .sig), as the Worker picks (worker/stats/src/latest.js),
    /// so a newer release still without its files doesn't hide a signed one; only when none can be installed, the highest (Update opens its page).
    /// </summary>
    /// <param name="plainOnly">Also leaves out a number with "-" (1.4.0-beta.1), whatever GitHub's mark says: that mark isn't signed, the number is.</param>
    public static Release PickLatest(string json, bool test = false, bool plainOnly = false)
    {
        Release best = null, installable = null;
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            if (r.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True) continue;
            // Each new version goes out first as a pre-release, the test channel; it becomes stable (Latest) once it has been tested.
            var isTest = r.TryGetProperty("prerelease", out var pre) && pre.ValueKind == JsonValueKind.True;
            if (isTest && !test) continue;
            var tag = Str(r, "tag_name");
            if (!IsValid(tag) || plainOnly && !IsPlain(tag)) continue;
            // per exe name: its link, size, .sha256 and .sig; the first name with all three wins (or the first with an exe)
            var released = Later(Date(r, "published_at"), r.TryGetProperty("updated_at", out _) ? Date(r, "updated_at") : DateTimeOffset.MinValue);
            var found = AssetNames.ToDictionary(n => n, _ => (Exe: (string)null, Sha: (string)null, Sig: (string)null, Size: 0L, Since: released));
            if (r.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                foreach (var a in assets.EnumerateArray())
                {
                    var name = Str(a, "name");
                    var url = Str(a, "browser_download_url");
                    if (name == null || !IsRepoUrl(url, "/releases/download/")) continue;
                    foreach (var n in AssetNames)
                    {
                        var f = found[n];
                        if (name == n)
                        {
                            f.Exe = url;
                            if (a.TryGetProperty("size", out var sz) && sz.ValueKind == JsonValueKind.Number && sz.TryGetInt64(out var len)) f.Size = len;
                        }
                        else if (name == n + ".sha256") f.Sha = url;
                        else if (name == n + ".sha256.sig") f.Sig = url;
                        else continue;
                        f.Since = Later(f.Since, Date(a, "updated_at"));
                        found[n] = f;
                    }
                }
            var asset = AssetNames.FirstOrDefault(n => found[n] is { Exe: not null, Sha: not null, Sig: not null })
                ?? AssetNames.FirstOrDefault(n => found[n].Exe != null) ?? ExeName;
            var (exe, sha, sig, size, since) = found[asset];
            var page = Str(r, "html_url");
            var rel = new Release(Clean(tag), tag, IsRepoUrl(page, "/releases/") ? page : ReleasesPage, exe, sha, size, sig, isTest, asset) { Since = since };
            if (best == null || Compare(rel.Version, best.Version) > 0) best = rel;
            if (exe != null && sha != null && sig != null && (installable == null || Compare(rel.Version, installable.Version) > 0)) installable = rel;
        }
        if (installable == null) return best;
        return Compare(best.Version, installable.Version) > 0 ? installable with { Pending = best.Version } : installable;
    }

    static string Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    static DateTimeOffset? Date(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.TryGetDateTimeOffset(out var t) ? t : null;

    /// <summary>The later of the two; null when either isn't known.</summary>
    static DateTimeOffset? Later(DateTimeOffset? a, DateTimeOffset? b) => a is { } x && b is { } y ? (x > y ? x : y) : null;

    public static bool IsRepoUrl(string url, string under) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.Host == "github.com"
        && Repos.Any(repo => u.AbsolutePath.StartsWith("/" + repo + under, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// "&lt;sha256&gt;  Pickroute.exe" (sha256sum format, also with "*"), and nothing else in the file. Null otherwise.
    /// A file with more lines is refused: tools/release-key.mjs only signs the exact line the Release workflow writes, and a second
    /// line could carry another hash past it.
    /// </summary>
    public static string ParseSha256(string text, string fileName = ExeName)
    {
        var lines = (text ?? "").Replace("﻿", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        if (lines.Count != 1) return null;
        var m = Regex.Match(lines[0], @"^([0-9a-fA-F]{64})(?:\s+\*?(.+))?$");
        if (!m.Success) return null;
        var name = m.Groups[2].Success ? Path.GetFileName(m.Groups[2].Value.Trim()) : null;
        return name == null || name.Equals(fileName, StringComparison.OrdinalIgnoreCase) ? m.Groups[1].Value.ToLowerInvariant() : null;
    }

    /// <summary>
    /// The rest of the method that awaits this runs on a worker, never on the window's thread: making a request looks up Windows' proxy
    /// first, and that alone held the window for seconds.
    /// </summary>
    static System.Runtime.CompilerServices.ConfiguredTaskAwaitable OffWindow() => Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);

    static HttpClient Http(int timeoutSec, HttpMessageHandler handler = null)
    {
        // The release list is read whole: at most 8 MB of it (the exe itself comes as a stream, with its own limits)
        var h = new HttpClient(handler ?? new HttpClientHandler(), handler == null) { Timeout = TimeSpan.FromSeconds(timeoutSec), MaxResponseContentBufferSize = 8 * 1024 * 1024 };
        h.DefaultRequestHeaders.UserAgent.ParseAdd(AppIds.UserAgent);
        h.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return h;
    }

    public const string LatestPage = "https://github.com/" + Repo + "/releases/latest";

    /// <summary>
    /// The newest release. The API first; when it refuses (60 requests an hour per IP without a token, and mobile data shares one IP
    /// between many people) or fails, the redirect of github.com/.../releases/latest, which has no such limit. The
    /// download is the same either way: only an exe with the project's signature is installed. <paramref name="test"/>: the test
    /// channel too (pre-releases). The redirect only knows the stable one, so without the API a test version waits for the next check.
    /// </summary>
    public static async Task<Release> Latest(bool test, CancellationToken ct = default)
    {
        if (Rec.On) return null;   // the recording build never replaces itself with the normal one
        await OffWindow();
        try { return await LatestFromApi(test, null, ct); }
        catch (Exception api) when (!ct.IsCancellationRequested)
        {
            try
            {
                if (await LatestByRedirect(null, ct) is { } r) return r;
            }
            catch (Exception) when (!ct.IsCancellationRequested) { }
            throw new HttpRequestException($"{api.Message} (and github.com/…/releases/latest didn't answer)", api);
        }
    }

    /// <summary>The newest release, from the API only: the one answer that says when each version came out (<see cref="Release.Since"/>)
    /// and what time it is there (<see cref="Release.AnsweredAt"/>). Throws when it refuses or fails.</summary>
    public static async Task<Release> LatestFromApi(bool test, HttpMessageHandler handler = null, CancellationToken ct = default, bool plainOnly = false)
    {
        if (Rec.On) return null;
        await OffWindow();
        using var http = Http(15, handler);
        using var resp = await http.GetAsync(ApiUrl + "?per_page=50", ct);
        resp.EnsureSuccessStatusCode();
        return PickLatest(await resp.Content.ReadAsStringAsync(ct), test, plainOnly) is { } r ? r with { AnsweredAt = resp.Headers.Date } : null;
    }

    /// <summary>
    /// The release the redirect of github.com/.../releases/latest names, without the API (its fallback). Since the repo became
    /// Sepd0x/pickroute, GitHub first answers the old address with a 301 to the new repo's releases/latest and only then a 302 to the
    /// tag, so the old code found no tag there and the fallback never worked. It now follows that one hop, only to another of
    /// <see cref="Repos"/> on github.com, and at most twice. Null when no hop names a tag.
    /// </summary>
    public static async Task<Release> LatestByRedirect(HttpMessageHandler handler = null, CancellationToken ct = default)
    {
        using var h = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false }, handler == null) { Timeout = TimeSpan.FromSeconds(15) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd(AppIds.UserAgent);
        var url = new Uri(LatestPage);
        for (var hop = 0; hop < 3; hop++)
        {
            using var resp = await h.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            var to = resp.Headers.Location is { } l ? (l.IsAbsoluteUri ? l : new Uri(url, l)) : null;
            if (FromLatestRedirect(to) is { } r) return r;
            if (RenamedLatest(to) is not { } next) return null;
            url = next;
        }
        return null;
    }

    /// <summary>A redirect to releases/latest of one of <see cref="Repos"/> (the repo was renamed): the next address to ask. Null otherwise.</summary>
    public static Uri RenamedLatest(Uri location) =>
        location is { IsAbsoluteUri: true } && location.Scheme == Uri.UriSchemeHttps && location.Host == "github.com" && string.IsNullOrEmpty(location.Query)
        && Repos.Any(r => location.AbsolutePath.TrimEnd('/').Equals("/" + r + "/releases/latest", StringComparison.OrdinalIgnoreCase)) ? location : null;

    /// <summary>
    /// The newest release for a click on Update. When GitHub's search fails or takes over <paramref name="limit"/>, the release the last
    /// check found (<paramref name="known"/>) goes on, if it is newer than this version and has all its files: the search only names a
    /// version, and <see cref="Download"/> checks the signature and SHA-256 either way. <paramref name="failed"/> gets the search's error
    /// then; with no such release the error is thrown.
    /// </summary>
    public static async Task<Release> LatestOrKnown(Func<CancellationToken, Task<Release>> search, Release known, string current, TimeSpan limit, Action<Exception> failed)
    {
        try
        {
            using var cts = new CancellationTokenSource(limit);
            return await UpdateFailure.At(UpdateStep.Search, () => search(cts.Token)) ?? known;
        }
        catch (Exception ex) when (known is { ExeUrl: not null, ShaUrl: not null, SigUrl: not null } && IsNewer(known.Version, current))
        {
            failed?.Invoke(ex);
            return known;
        }
    }

    /// <summary>
    /// The release that "releases/latest" redirects to (".../releases/tag/v0.1.0-beta.11"). The tag must be a version, so nothing
    /// else gets into the download links; the files are the ones each release has, next to the tag.
    /// </summary>
    public static Release FromLatestRedirect(Uri location)
    {
        if (location == null || !location.IsAbsoluteUri || location.Scheme != Uri.UriSchemeHttps || location.Host != "github.com") return null;
        // after a rename the redirect names the new repo: the links stay under the repo it named
        var repo = Repos.FirstOrDefault(r => location.AbsolutePath.StartsWith("/" + r + "/releases/tag/", StringComparison.OrdinalIgnoreCase));
        if (repo == null) return null;
        var prefix = "/" + repo + "/releases/tag/";
        var tag = Uri.UnescapeDataString(location.AbsolutePath[prefix.Length..]);
        if (!IsValid(tag) || tag.Contains('/') || tag.Contains('+')) return null;
        // From 1.1.0 (the old name confuses people downloading) a release carries only Pickroute.exe, with its .sha256
        // and .sig. 1.0.1 had both names; the latest release is never older than that now, so the links are Pickroute.exe's
        var dl = $"https://github.com/{repo}/releases/download/{tag}/{ReleaseExe}";
        return new Release(Clean(tag), tag, $"https://github.com/{repo}/releases/tag/{tag}", dl, dl + ".sha256", 0, dl + ".sha256.sig", Asset: ReleaseExe);
    }

    // ------------------------------------------------------------ The daily check through the project's server

    /// <summary>
    /// The project's own Cloudflare Worker (worker/stats, GET /v1/latest). Since 1.1.0 the automatic check asks it for the newest
    /// tags: one Worker with the answer kept doesn't run into GitHub's 60 requests an hour per IP that mobile data shares,
    /// and it counts those requests per UTC day and channel, nothing else (no ID, no IP, no version: README > Telemetry > Update check).
    /// </summary>
    public const string WorkerBase = "https://stats.cs2ipchanger.workers.dev";

    /// <summary>
    /// The Worker the automatic check uses: the real one only in a release build without the dev folder. Debug builds, the dev build
    /// (PRIVADO) and the tests use SRT_UPDATE_URL (a local Worker) or none, and then go to GitHub as before: they never add to the count.
    /// </summary>
    public static string WorkerInUse =>
#if DEBUG || PRIVADO
        Environment.GetEnvironmentVariable("SRT_UPDATE_URL") is { Length: > 0 } local ? local : null;
#else
        WorkerBase;
#endif

    /// <summary>The one request: GET &lt;worker&gt;/v1/latest?ch=stable or ?ch=test. Never the app's version, an ID or anything else.</summary>
    public static string LatestUrl(string worker, bool test) => worker.TrimEnd('/') + "/v1/latest?ch=" + (test ? "test" : "stable");

    /// <summary>Once a week the automatic check goes to GitHub itself, so a Worker that stopped or was tampered with can't keep anyone on an old version.</summary>
    public static readonly TimeSpan GithubEvery = TimeSpan.FromDays(7);

    /// <summary>
    /// The automatic check asks the Worker: only when it isn't a check by hand (Update, the switches), the count is on, there is a
    /// Worker in this build, and GitHub itself was asked less than a week ago (never: GitHub first). Anything else goes to GitHub.
    /// </summary>
    public static bool ViaWorker(bool manual, bool count, string worker, DateTime? lastGithub, DateTime now) =>
        !manual && count && !string.IsNullOrEmpty(worker) && lastGithub is DateTime g && g <= now && now - g < GithubEvery;

    /// <summary>
    /// The Worker's answer, {"stable":"v1.1.0","test":"v1.2.0-beta.1"} (test may be null): only tags, which this app checks and
    /// turns into GitHub links itself (<see cref="FromTag"/>). <paramref name="test"/>: the test channel, so the newer of the two.
    /// Throws on anything else (not an object, a tag that isn't a version, another field): the caller then asks GitHub. Returns null
    /// when the tag isn't newer than <paramref name="current"/>: an equal or older version is never offered.
    /// </summary>
    public static Release FromWorker(string json, bool test, string current)
    {
        using var doc = JsonDocument.Parse(json ?? "");
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("not an object");
        string tag(string name) => root.TryGetProperty(name, out var v) ? v.ValueKind switch
        {
            JsonValueKind.String when TagOk(v.GetString()) => v.GetString(),
            JsonValueKind.Null => null,
            _ => throw new InvalidDataException($"{name} isn't a version"),
        } : null;
        if (root.EnumerateObject().Any(p => p.Name is not ("stable" or "test"))) throw new InvalidDataException("unknown field");
        var stable = tag("stable") ?? throw new InvalidDataException("no stable version");
        var testTag = tag("test");
        var pick = test && testTag != null && Compare(testTag, stable) > 0 ? testTag : stable;
        if (!IsNewer(pick, current)) return null;
        return FromTag(pick, test: pick == testTag && pick != stable);
    }

    /// <summary>A tag that can go into a link: a version, nothing after it, no slash.</summary>
    static bool TagOk(string t) => t != null && t.Length <= 40 && IsValid(t) && !t.Contains('/') && !t.Contains('+') && !t.Any(char.IsWhiteSpace);

    /// <summary>The release of a tag, with the links the redirect of releases/latest gives (<see cref="FromLatestRedirect"/>), under the repo's name now.</summary>
    public static Release FromTag(string tag, bool test = false) =>
        TagOk(tag) && FromLatestRedirect(new Uri($"https://github.com/{Repo}/releases/tag/{tag}")) is { } r ? r with { Test = test } : null;

    /// <summary>
    /// GET <see cref="LatestUrl"/>, with only the app's constant User-Agent (no version in it), no cookies and no body. Throws when the
    /// Worker doesn't answer 200 with JSON in 15 s, or the answer is odd: the caller asks GitHub then, without counting.
    /// </summary>
    public static async Task<Release> LatestFromWorker(string worker, bool test, string current, HttpMessageHandler handler = null, CancellationToken ct = default)
    {
        // One limit for the whole answer, headers and body. HttpClient.Timeout ends with the headers (ResponseHeadersRead),
        // so a body that trickled in held the check until the caller's own limit ran out, and then GitHub wasn't asked at all. This limit is
        // the Worker's own: when it runs out, Check still has the caller's time to ask GitHub.
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(WorkerLimit);
        using var http = new HttpClient(handler ?? new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false }, handler == null) { Timeout = Timeout.InfiniteTimeSpan };
        using var req = new HttpRequestMessage(HttpMethod.Get, LatestUrl(worker, test));
        req.Headers.UserAgent.ParseAdd(AppIds.UserAgent);
        try
        {
            using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            RemoteConfig.Arrived(resp);   // the project config, when the answer carries it (a header; nothing more is sent)
            if (resp.StatusCode != System.Net.HttpStatusCode.OK) throw new HttpRequestException($"the server said {(int)resp.StatusCode}");
            if (resp.Content.Headers.ContentType?.MediaType != "application/json") throw new InvalidDataException("not JSON");
            if (resp.Content.Headers.ContentLength > 4096) throw new InvalidDataException("too big");
            // Refused past 4096 bytes while it is still coming, never read whole first (an answer with no Content-Length)
            // WaitAsync: a body that only starts after a while (buffered by its content) still ends with the limit
            using var src = await resp.Content.ReadAsStreamAsync(limit.Token).WaitAsync(limit.Token);
            using var ms = new MemoryStream();
            await CopyWithIdle(src, ms, WorkerLimit, 4096, null, limit.Token);
            var body = Encoding.UTF8.GetString(ms.ToArray());
            if (body.Length > 4096) throw new InvalidDataException("too big");
            return FromWorker(body, test, current);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException($"no whole answer in {WorkerLimit.TotalSeconds:0} s");
        }
    }

    /// <summary>How long the Worker has for its whole answer, headers and body (tests make it shorter).</summary>
    public static TimeSpan WorkerLimit { get; set; } = TimeSpan.FromSeconds(15);

    // ------------------------------------------------------------ 1.2.0: the open-app signal

    /// <summary>
    /// While the app is open: GET &lt;worker&gt;/v1/open?ch=stable or ?ch=test, one when it opens and then one every
    /// <see cref="OpenEvery"/>. The Worker adds 1 to the 30-minute window it arrives in, so a window's number is about the apps open
    /// in it (README > Telemetry > Open apps). Never the app's version, an ID or anything else; the answer is empty.
    /// </summary>
    public static string OpenUrl(string worker, bool test) => worker.TrimEnd('/') + "/v1/open?ch=" + (test ? "test" : "stable");

    /// <summary>Sent as "1" with each signal. A web page can't add it to a request to another site without asking first (and the
    /// Worker never allows that), so no page can make its visitors' browsers count as open apps; without it the Worker doesn't count.</summary>
    public const string OpenHeader = "x-pickroute-open";

    /// <summary>One signal a window on average: every 30 minutes, give or take <see cref="OpenJitter"/>, so apps opened at the same
    /// moment don't all ask together.</summary>
    public static readonly TimeSpan OpenEvery = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan OpenJitter = TimeSpan.FromMinutes(3);

    /// <summary>
    /// The signal is sent: Check for updates and Count daily update checks both on (turning either off stops it), a build with the
    /// project's server (<see cref="WorkerInUse"/>: never Debug, the dev build or the tests), not the demo and not the recording build.
    /// </summary>
    public static bool OpenSignalOn(bool checkUpdates, bool? count, bool demo, string worker) =>
        checkUpdates && count == true && !demo && !Rec.On && !string.IsNullOrEmpty(worker);

    /// <summary>When the next signal goes, after one sent at <paramref name="now"/> (UTC): <see cref="OpenEvery"/> with
    /// <paramref name="u"/> in [0, 1) moving it up to <see cref="OpenJitter"/> either way, so the average stays 30 minutes.</summary>
    public static DateTime NextOpenSignal(DateTime now, double u) =>
        now + OpenEvery + TimeSpan.FromTicks((long)((Math.Clamp(u, 0, 1) * 2 - 1) * OpenJitter.Ticks));

    /// <summary>A signal is due: its time came, or it is further away than one gap can be (the clock was put back).</summary>
    public static bool OpenSignalDue(DateTime next, DateTime now) => now >= next || next - now > OpenEvery + OpenJitter;

    /// <summary>
    /// One open-app signal: GET <see cref="OpenUrl"/> with only the app's constant User-Agent, no cookies, no body, no redirects, 15 s
    /// at most. True when the server took it (204). Never throws: a signal that doesn't arrive is just not counted.
    /// </summary>
    public static async Task<bool> SignalOpen(string worker, bool test, HttpMessageHandler handler = null, CancellationToken ct = default)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(15));
            using var http = new HttpClient(handler ?? new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false }, handler == null) { Timeout = Timeout.InfiniteTimeSpan };
            using var req = new HttpRequestMessage(HttpMethod.Get, OpenUrl(worker, test));
            req.Headers.UserAgent.ParseAdd(AppIds.UserAgent);
            req.Headers.Add(OpenHeader, "1");
            using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            return resp.StatusCode == System.Net.HttpStatusCode.NoContent;
        }
        catch (Exception) { return false; }
    }

    // ------------------------------------------------------------ 1.2.3: the first-start count

    /// <summary>
    /// A new install's first start, counted once: GET &lt;worker&gt;/v1/first?ch=stable or ?ch=test. The Worker adds 1 to the UTC day and
    /// channel it arrives in: a number and nothing else (README > Telemetry > Open apps). Never the app's version, an ID or anything else.
    /// </summary>
    public static string FirstUrl(string worker, bool test) => worker.TrimEnd('/') + "/v1/first?ch=" + (test ? "test" : "stable");

    /// <summary>
    /// The first-start count: GET <see cref="FirstUrl"/>, sent like <see cref="SignalOpen"/> (its header, the constant User-Agent, no
    /// cookies, no body, no redirects, 15 s at most). True when the server took it (204). Never throws: one that doesn't arrive is sent again
    /// at the next start.
    /// </summary>
    public static async Task<bool> SignalFirst(string worker, bool test, HttpMessageHandler handler = null, CancellationToken ct = default)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(15));
            using var http = new HttpClient(handler ?? new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false }, handler == null) { Timeout = Timeout.InfiniteTimeSpan };
            using var req = new HttpRequestMessage(HttpMethod.Get, FirstUrl(worker, test));
            req.Headers.UserAgent.ParseAdd(AppIds.UserAgent);
            req.Headers.Add(OpenHeader, "1");
            using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            return resp.StatusCode == System.Net.HttpStatusCode.NoContent;
        }
        catch (Exception) { return false; }
    }

    /// <summary>What one check found: the release (null: nothing newer from the Worker), and whether the Worker answered (then it was counted).</summary>
    public sealed record CheckResult(Release Release, bool Worker)
    {
        /// <summary>1.2.4: a check by hand, or an early one at start on the same UTC day as the last daily one, which asked GitHub: it doesn't move the daily one (MainWindow.TakeCheck).</summary>
        public bool NotDaily { get; init; }
    }

    /// <summary>
    /// One update check. The Worker when <see cref="ViaWorker"/> says so; GitHub (<paramref name="github"/>, <see cref="Latest"/> by
    /// default) otherwise, and also when the Worker fails or answers oddly. Nothing is sent to the Worker by a check that goes to GitHub.
    /// </summary>
    public static async Task<CheckResult> Check(bool test, bool manual, bool count, DateTime? lastGithub, DateTime now, string current,
        string worker, HttpMessageHandler handler = null, Func<bool, CancellationToken, Task<Release>> github = null, CancellationToken ct = default)
    {
        if (Rec.On) return new(null, false);   // the recording build never replaces itself, so it asks nobody
        if (ViaWorker(manual, count, worker, lastGithub, now))
        {
            try { return new(await LatestFromWorker(worker, test, current, handler, ct), true); }
            catch (Exception ex) when (!ct.IsCancellationRequested) { Log.Info("Update check: the project's server didn't answer (" + ex.Message + "), so GitHub is asked."); }
        }
        github ??= Latest;
        return new(await github(test, ct), false);
    }

    // ------------------------------------------------------------ The release signature

    /// <summary>What the key signs: <see cref="AppIds.SignedName"/>, a space, the version and "\n", followed by the .sha256 file as
    /// it is. The version is in it, so an old signed release can't come back under a newer tag.</summary>
    public static byte[] SignedMessage(string version, byte[] shaFile) => [.. Encoding.UTF8.GetBytes($"{AppIds.SignedName} {Clean(version)}\n"), .. shaFile];

    /// <summary>ECDSA P-256 / SHA-256, signature in DER and base64 (what Node's crypto.sign gives). False with no key in the build.</summary>
    public static bool SignedByProject(string version, byte[] shaFile, string sigBase64, string publicKey = PublicKey)
    {
        if (string.IsNullOrWhiteSpace(publicKey) || string.IsNullOrWhiteSpace(sigBase64) || shaFile == null) return false;
        try
        {
            using var ec = ECDsa.Create();
            ec.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey), out _);
            return ec.VerifyData(SignedMessage(version, shaFile), Convert.FromBase64String(sigBase64.Trim()), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        }
        catch { return false; }
    }

    // ------------------------------------------------------------ Download and swap

    /// <summary>Only the single-file exe can replace itself (a dev build has its DLLs next to it).</summary>
    public static bool CanSelfUpdate => !Rec.On &&
        Environment.ProcessPath != null && !File.Exists(Path.Combine(AppContext.BaseDirectory, AppIds.DllName));

    static string Dir => Path.GetDirectoryName(Environment.ProcessPath)!;
    static string NewExe => Path.Combine(Dir, AppIds.NewExeName);
    static string OldExe => Environment.ProcessPath + AppIds.OldSuffix;

    public static string Sha256Of(string path)
    {
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    }

    /// <summary>How long the download may go without receiving a byte before it gives up.</summary>
    public static readonly TimeSpan DownloadIdle = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Copies <paramref name="src"/> into <paramref name="dst"/>, giving up (TimeoutException) after <paramref name="idle"/> without a byte.
    /// With ResponseHeadersRead the request's timeout ends when the headers arrive, so a server that sent them and
    /// then nothing left Update waiting for good. Throws past <paramref name="limit"/> bytes. Returns the bytes copied.
    /// </summary>
    public static async Task<long> CopyWithIdle(Stream src, Stream dst, TimeSpan idle, long limit, Action<long> progress, CancellationToken ct)
    {
        using var quiet = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var buf = new byte[81920];
        long got = 0;
        while (true)
        {
            quiet.CancelAfter(idle);
            int n;
            try { n = await src.ReadAsync(buf, quiet.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TimeoutException(Loc.F("the download received nothing for {0} s", (int)idle.TotalSeconds));
            }
            if (n <= 0) return got;
            await dst.WriteAsync(buf.AsMemory(0, n), ct);
            got += n;
            if (got > limit) throw new InvalidDataException(Loc.T("the file is too big"));
            progress?.Invoke(got);
        }
    }

    /// <summary>The most a release's .sha256 or .sig may be (the real ones are about 100 bytes).</summary>
    public const int SmallLimit = 4096;

    /// <summary>
    /// U4 (1.1.2): a release's .sha256 or .sig, refused past <see cref="SmallLimit"/> bytes while it is still coming (never read whole
    /// into memory first), and after 30 s without a byte.
    /// </summary>
    public static async Task<byte[]> GetSmall(HttpClient http, string url, CancellationToken ct = default)
    {
        using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();
        if (resp.Content.Headers.ContentLength > SmallLimit) throw new InvalidDataException(Loc.T("the file is too big"));
        using var src = await resp.Content.ReadAsStreamAsync(ct);
        using var ms = new MemoryStream();
        await CopyWithIdle(src, ms, DownloadIdle, SmallLimit, null, ct);
        return ms.ToArray();
    }

    static readonly SemaphoreSlim _oneDownload = new(1, 1);
    static CancellationTokenSource _byItself;

    /// <summary>
    /// Downloads the exe as Pickroute.new.exe next to the app. Returns its SHA-256, already checked. The tests put their own
    /// <paramref name="handler"/> and <paramref name="newExe"/>; the checks are the same.
    /// One at a time, because they write the same file: a click on Update stops the one the app started (<paramref name="byItself"/>) and
    /// waits for it to let go; the app's own never starts over another.
    /// </summary>
    /// <param name="percent">How much of it is here, about every MB; not told when GitHub doesn't say the size.</param>
    public static async Task<string> Download(Release r, IProgress<string> progress, CancellationToken ct = default, HttpMessageHandler handler = null, string newExe = null, bool byItself = false, IProgress<int> percent = null)
    {
        if (byItself)
        {
            if (!await _oneDownload.WaitAsync(0, ct)) throw new OperationCanceledException("another download runs");
        }
        else
        {
            try { Volatile.Read(ref _byItself)?.Cancel(); } catch (ObjectDisposedException) { }   // it has just ended
            await _oneDownload.WaitAsync(ct);
        }
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            if (byItself) Volatile.Write(ref _byItself, stop);
            return await DownloadNow(r, progress, percent, handler, newExe, stop.Token);
        }
        finally
        {
            if (byItself) Volatile.Write(ref _byItself, null);
            _oneDownload.Release();
        }
    }

    static async Task<string> DownloadNow(Release r, IProgress<string> progress, IProgress<int> percent, HttpMessageHandler handler, string newExe, CancellationToken ct)
    {
        await OffWindow();
        newExe ??= NewExe;
        using var http = Http(600, handler);
        var want = await SignedHash(http, r, ct);
        var part = newExe + ".part";
        async Task<long> Fetch()
        {
            using var resp = await http.GetAsync(r.ExeUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();
            if (resp.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps) throw new InvalidDataException(Loc.T("the download left HTTPS"));
            var total = resp.Content.Headers.ContentLength;
            if (total > 400_000_000) throw new InvalidDataException(Loc.T("the file is too big"));
            using var src = await resp.Content.ReadAsStreamAsync(ct);
            // A new file each time: over a link, the exe would be written wherever it points, as admin. Deleting takes the link, not its target
            File.Delete(part);
            using var fs = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            NotALink(part);
            long shown = 0;
            return await CopyWithIdle(src, fs, DownloadIdle, 400_000_000, got =>
            {
                if (got - shown < 1_000_000) return;
                shown = got;
                if (total > 0) percent?.Report((int)Math.Min(100, got * 100 / total.Value));
                progress?.Report(total > 0 ? Loc.F("Downloading the update… {0}%", got * 100 / total) : Loc.F("Downloading the update… {0} MB", got / 1_000_000));
            }, ct);
        }
        try { await UpdateFailure.At(UpdateStep.Download, Fetch); }
        catch when (ct.IsCancellationRequested)
        {
            try { File.Delete(part); } catch { }   // stopped by the app, not failed: what came so far isn't kept
            throw;
        }
        progress?.Report(Loc.T("Checking the SHA-256…"));
        return await UpdateFailure.At(UpdateStep.Check, async () =>
        {
            // Off the caller's thread (the window's, for Update): hashing the whole exe held it
            var have = await Task.Run(() => Sha256Of(part), ct);
            if (have != want)
            {
                try { File.Delete(part); } catch { }
                throw new InvalidDataException(Loc.T("the SHA-256 doesn't match the release, so nothing was installed"));
            }
            Rename(part, newExe, true);
            return have;
        });
    }

    /// <summary>The exe's SHA-256 as the release gives it, once its .sha256 file is proven to be signed with the project's key for this
    /// version. Throws for anything else.</summary>
    static async Task<string> SignedHash(HttpClient http, Release r, CancellationToken ct)
    {
        if (r.SigUrl == null) throw UpdateFailure.Mark(new InvalidDataException(Loc.T("the release isn't signed, so nothing was installed")), UpdateStep.Check);
        var shaFile = await UpdateFailure.At(UpdateStep.Download, () => GetSmall(http, r.ShaUrl, ct));
        var sig = await UpdateFailure.At(UpdateStep.Download, () => GetSmall(http, r.SigUrl, ct));
        if (!SignedByProject(r.Version, shaFile, Encoding.UTF8.GetString(sig)))
            throw UpdateFailure.Mark(new InvalidDataException(Loc.T("the release isn't signed with the project's key, so nothing was installed")), UpdateStep.Check);
        return ParseSha256(Encoding.UTF8.GetString(shaFile), r.Asset ?? ExeName)
            ?? throw UpdateFailure.Mark(new InvalidDataException(Loc.F("the release's .sha256 file has no hash for {0}", r.Asset ?? ExeName)), UpdateStep.Check);
    }

    /// <summary>
    /// Puts the new exe in place (the running one becomes .old) and starts it. <paramref name="beforeStart"/> frees what the
    /// new instance needs (the mutex, the hotkeys) and gives back protection as it is at that moment, on or off
    /// (<see cref="AppIds.Args.UpdateState"/>), passed on after --updated: Windows' refusals and a file in use can take half a minute, and
    /// protection turned on meanwhile must stay on. Puts everything back if something fails. Before anything is renamed Windows is asked whether
    /// it lets the new exe start (<see cref="StartProbe"/>); refused, it asks again (<see cref="BlockedWaits"/>) and <paramref name="status"/> says so.
    /// <paramref name="goOn"/> is only for the later try nobody is waiting for (<see cref="UpdateRetry"/>): Windows is asked once (each
    /// refusal can show a notification of its own), and once it accepts, goOn says whether to install now. <paramref name="visible"/> and
    /// <paramref name="minimized"/>: how the window is, and so starts the new copy. <paramref name="still"/> is goOn's last look, right before the start.
    /// <paramref name="maySwap"/>: the last question before the waits for a file in use; false (the app is closing) leaves everything as it
    /// is. <paramref name="leaving"/>: the same after them.
    /// </summary>
    public static void Install(string sha, Func<string> beforeStart, Action<string> status = null, Func<bool> goOn = null, bool visible = true, bool minimized = false, Func<bool> still = null, bool byItself = false,
        Func<bool> maySwap = null, Func<bool> leaving = null)
    {
        var exe = Environment.ProcessPath!;
        InstallAt(exe, NewExe, OldExe, sha, StepsFor(args => Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, WorkingDirectory = Dir })?.Dispose(),
            beforeStart, status, goOn, visible, minimized, still, byItself, maySwap, leaving));
    }

    /// <summary><see cref="Install"/>'s steps, with <paramref name="start"/> for the start itself (what comes after the exe's name): the tests
    /// put their own there.</summary>
    public static InstallSteps StepsFor(Action<string> start, Func<string> beforeStart, Action<string> status = null, Func<bool> goOn = null, bool visible = true, bool minimized = false, Func<bool> still = null, bool byItself = false,
        Func<bool> maySwap = null, Func<bool> leaving = null) => new(
            Ask: f => StartProbe.Ask(f),
            GoOn: () => goOn?.Invoke() != false && maySwap?.Invoke() != false,
            Still: still,
            Leaving: leaving,
            Waits: goOn == null ? BlockedWaits : [],
            Sleep: Thread.Sleep,
            Retrying: (n, wait) =>
            {
                Log.Warn($"Update: Windows didn't let the new version start yet. Trying again in {wait.TotalSeconds:0} s ({n} of {BlockedWaits.Length}).");
                status?.Invoke(Loc.T("Windows is still checking the new version…"));
            },
            Start: () =>
            {
                var state = beforeStart?.Invoke();
                start(AppIds.Args.ForUpdate(state, visible, minimized, byItself));
            },
            RestoreAtReboot: RestoreAtReboot);

    /// <summary>What <see cref="InstallAt"/> does outside its three files; the tests put their own.</summary>
    /// <param name="Ask">0 when Windows lets this exe start, otherwise its error code (<see cref="StartProbe.Ask"/>).</param>
    /// <param name="Waits">How long to wait before asking again after each refusal.</param>
    /// <param name="GoOn">Asked once Windows accepted: false leaves everything as it is. Null: go on.</param>
    /// <param name="Still">Asked again with the new exe in place and checked (hashing it takes a moment), right before it starts: false puts
    /// the version before back, as if nothing had happened. Null: start it.</param>
    /// <param name="Leaving">Asked right before the first rename (<see cref="Swap"/>).</param>
    public sealed record InstallSteps(Func<string, int> Ask, IReadOnlyList<TimeSpan> Waits, Action<TimeSpan> Sleep, Action<int, TimeSpan> Retrying, Action Start, Func<string, string, bool> RestoreAtReboot, Func<bool> GoOn = null, Func<bool> Still = null,
        Func<bool> Leaving = null);

    /// <summary>
    /// <see cref="Install"/>'s order. A new exe that Windows refuses never gets to the renames: <paramref name="exe"/> stays as it is and
    /// the open app keeps loading its own parts from it. Smart App Control can still refuse the real start after it accepted the question:
    /// then the version before goes back to its name, without waiting to try again with the open app renamed.
    /// </summary>
    public static void InstallAt(string exe, string newExe, string oldExe, string sha, InstallSteps steps)
    {
        // Held with no write or delete sharing from the hash to the last answer: what Windows is asked about is the file that was checked
        NotALink(newExe);
        using (var asked = new FileStream(newExe, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            NotALink(newExe);   // again with it held: it can't be put there any more
            if (!Same(asked, sha)) throw UpdateFailure.Mark(new InvalidDataException(Loc.T("the downloaded file changed after the check")), UpdateStep.Check);
            UpdateFailure.At(UpdateStep.Start, () => StartAgainIfBlocked(() => AskStart(newExe, steps.Ask), steps.Waits, steps.Sleep, steps.Retrying));
        }
        if (steps.GoOn?.Invoke() == false) return;
        var swapped = false;
        UpdateFailure.At(UpdateStep.Swap, () => { swapped = Swap(exe, newExe, oldExe, steps.RestoreAtReboot, steps.Leaving); });
        if (!swapped) return;
        FileStream hold = null;
        var start = true;
        try
        {
            // Checked again in place and held with no write or delete sharing until it has started:
            // nothing can swap it between the check and the start (that copy runs as admin without a UAC prompt).
            NotALink(exe);
            hold = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.Read);
            NotALink(exe);
            if (!Same(hold, sha)) throw UpdateFailure.Mark(new InvalidDataException(Loc.T("the downloaded file changed after the check")), UpdateStep.Check);
            start = steps.Still?.Invoke() != false;
            if (start) UpdateFailure.At(UpdateStep.Start, steps.Start);
        }
        catch (Exception failed)
        {
            hold?.Dispose(); hold = null;
            if (!Rollback(exe, newExe, oldExe)) throw new RollbackFailedException(exe, oldExe, failed, File.Exists(exe));
            throw;
        }
        finally { hold?.Dispose(); }
        if (!start && !Rollback(exe, newExe, oldExe, tried: false)) throw new RollbackFailedException(exe, oldExe, new OperationCanceledException("not started: something came up"), File.Exists(exe), tried: false);
    }

    /// <summary>
    /// Throws when a link is where the exe should be: what is checked and held open is then the link's target, and the link itself can
    /// be pointed at another file before it starts as admin.
    /// </summary>
    static void NotALink(string path)
    {
        if (Paths.IsLink(path)) throw UpdateFailure.Mark(new InvalidDataException(Loc.T("the downloaded file changed after the check")), UpdateStep.Check);
    }

    static bool Same(FileStream file, string sha) => Convert.ToHexString(SHA256.HashData(file)).Equals(sha, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Throws the Windows error when it doesn't let the exe start. A question that breaks by itself (it isn't Windows' answer) is only a
    /// Log line: the update goes on to the real start, which has its own way back, instead of never updating again.
    /// </summary>
    static bool AskStart(string newExe, Func<string, int> ask)
    {
        int code;
        try { code = ask(newExe); }
        catch (Exception ex) { Log.Warn("Update: couldn't ask Windows about the new version before starting it: " + ErrorWords.Of(ex)); return true; }
        return code == 0 ? true : throw new System.ComponentModel.Win32Exception(code);
    }

    /// <summary>
    /// Puts the version that was running back at the usual name after a start that failed: the new exe goes aside to
    /// <paramref name="newExe"/>, then <paramref name="oldExe"/> back to <paramref name="exe"/>. Two separate steps: if the new exe
    /// can't be moved aside, the old one must still go back in place. False when the old exe isn't at the usual name afterwards: the
    /// shortcuts and the sign-in task point to nothing, or to the new exe that didn't start (another program held it for the whole wait),
    /// until <paramref name="oldExe"/> is renamed back or the app is installed again. <paramref name="tried"/> false: the install stopped
    /// before anybody started the new exe, so one still in place is the checked one, and the next start opens it: nothing to fix.
    /// </summary>
    public static bool Rollback(string exe, string newExe, string oldExe, bool tried = true)
    {
        try { Rename(exe, newExe, true); } catch (Exception ex) { Log.Warn("Update rollback: could not move the new exe aside: " + ex.Message); }
        try { if (!File.Exists(exe)) Rename(oldExe, exe); }
        catch (Exception ex) { Log.Error($"Update rollback failed: the app is at {oldExe}; rename it to {Path.GetFileName(exe)} to start it. ({ex.Message})"); }
        if (!File.Exists(oldExe)) return File.Exists(exe);
        if (File.Exists(exe) && tried) Log.Error($"Update rollback failed: the new exe that didn't start is still at {exe}, and the app is at {oldExe}; delete the first and give the second its name.");
        return false;
    }

    /// <summary>
    /// The new version didn't start (<see cref="Exception.InnerException"/> says why) and the version before it couldn't go back to its
    /// name: there is no exe at <see cref="Exe"/>, or the new one that didn't start is still there (<see cref="NewInPlace"/>), and the app
    /// that runs now is at <see cref="OldExe"/>. Update must not say that nothing changed. <see cref="Tried"/> false: nobody tried to start
    /// it, the install stopped right before (a game opened, protection was turned on).
    /// </summary>
    public sealed class RollbackFailedException(string exe, string oldExe, Exception inner, bool newInPlace = false, bool tried = true)
        : Exception(tried ? $"the new version didn't start and the app couldn't be put back: it is at {oldExe}"
            : $"the install stopped before the new version started, and the app couldn't be put back: it is at {oldExe}", inner)
    {
        public bool NewInPlace { get; } = newInPlace;
        public bool Tried { get; } = tried;
        /// <summary>The checked new version is at the usual name and nothing is wrong with it: it opens the next time the app does.</summary>
        public bool OpensNextTime => NewInPlace && !Tried;
        public string Exe { get; } = exe;
        public string OldExe { get; } = oldExe;
    }

    /// <summary>
    /// The Windows error codes of a program Windows refuses to start by policy: 4551 (ERROR_SYSTEM_INTEGRITY_POLICY_VIOLATION, "An
    /// Application Control policy has blocked this file"), 4556 to 4559 (the same, with a reason added) and 1260
    /// (ERROR_ACCESS_DISABLED_BY_POLICY, "This program is blocked by group policy"), and 4580 to 4582 (the reputation ones of Smart App
    /// Control in newer Windows: an unfriendly file, "Failed to obtain file reputation ... Try again later", an explicitly denied file).
    /// </summary>
    public static readonly int[] WindowsBlockCodes = [4551, 4556, 4557, 4558, 4559, 1260, 4580, 4581, 4582];

    /// <summary>
    /// How long to wait before each new try when Windows refused to start the new exe. Smart App Control asks Microsoft's cloud about
    /// a new unsigned exe and its answer isn't the same each time: on a PC with it on, the start of a new version waited about 10 s
    /// and was refused, and the same version started at the next click 15 s later (Code Integrity logged the first, not the second).
    /// Update had to be clicked again for what these tries now do by themselves.
    /// </summary>
    public static readonly TimeSpan[] BlockedWaits = [TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20)];

    /// <summary>
    /// Runs <paramref name="start"/>; when Windows refuses the exe (<see cref="BlockedByWindows"/>), waits and tries again, once per
    /// entry of <paramref name="waits"/>, telling <paramref name="retrying"/> the try's number and the wait first. Any other error, or
    /// the last refusal, is thrown as it came.
    /// </summary>
    public static T StartAgainIfBlocked<T>(Func<T> start, IReadOnlyList<TimeSpan> waits, Action<TimeSpan> sleep, Action<int, TimeSpan> retrying = null)
    {
        for (var i = 0; ; i++)
        {
            try { return start(); }
            catch (Exception ex) when (i < waits.Count && BlockedByWindows(ex))
            {
                retrying?.Invoke(i + 1, waits[i]);
                sleep(waits[i]);
            }
        }
    }

    /// <summary>The exception (or one inside it) says Windows refused to start the exe by policy (<see cref="WindowsBlockCodes"/>).</summary>
    public static bool BlockedByWindows(Exception ex)
    {
        for (var e = ex; e != null; e = e.InnerException)
            if (e is System.ComponentModel.Win32Exception w && WindowsBlockCodes.Contains(w.NativeErrorCode)) return true;
        return false;
    }

    /// <summary>The Windows error code of <see cref="BlockedByWindows"/> (0 when it isn't one), for the Log.</summary>
    public static int WindowsBlockCode(Exception ex)
    {
        for (var e = ex; e != null; e = e.InnerException)
            if (e is System.ComponentModel.Win32Exception w && WindowsBlockCodes.Contains(w.NativeErrorCode)) return w.NativeErrorCode;
        return 0;
    }

    /// <summary>
    /// What Update says when Windows wouldn't let the new version start: no path, no exe name; the version that stays, and who tries
    /// next. <paramref name="later"/>: the refusal is one Windows can take back (Smart App Control) and the app tries again by itself
    /// (<see cref="UpdateRetry"/>). Otherwise no cause is guessed. Smart App Control and the error code are in the Log
    /// (<see cref="UpdateFailure.LogLine"/>).
    /// </summary>
    /// <param name="next">The version Windows blocked; null: said without its number.</param>
    public static string BlockedSays(string current, string next, bool later = false)
    {
        var blocked = ("Pickroute " + Clean(next)).Trim();
        return later ? Loc.F("Windows is blocking {0} for now. Pickroute will try again by itself. You're still on {1}.", blocked, Clean(current))
            : Loc.F("Windows is blocking {0}. You're still on {1} and it works. Click Update to try again.", blocked, Clean(current));
    }

    /// <summary>
    /// The two renames of an update: the running exe to .old (Windows lets a running exe be renamed, not overwritten), then the new
    /// one to the usual name. A crash or a power cut between the two left no file at the usual name,
    /// and the shortcuts and the sign-in task pointed to nothing. So before the first rename Windows is asked to put .old back at the
    /// usual name on the next start of the PC (<paramref name="restoreAtReboot"/>). That rename never replaces a file: after an update
    /// that went through, the usual name is taken (the new exe) or .old is already gone, and it does nothing. Nothing about the new exe
    /// changes: it is still checked against the signed SHA-256 before and after it is in place.
    /// A new exe an antivirus still holds is waited for first, with the app at its name: between the two renames the wait is under a second.
    /// </summary>
    /// <param name="leaving">Asked after those waits, right before the first rename: true (Windows is signing out or shutting down) changes nothing.</param>
    /// <returns>False when <paramref name="leaving"/> stopped it.</returns>
    public static bool Swap(string exe, string newExe, string oldExe, Func<string, string, bool> restoreAtReboot, Func<bool> leaving = null)
    {
        WaitUntilFree(newExe);
        WaitUntilFree(exe);
        if (leaving?.Invoke() == true) return false;
        if (File.Exists(oldExe)) File.Delete(oldExe);
        if (restoreAtReboot?.Invoke(oldExe, exe) != true) Log.Warn("Update: Windows couldn't be asked to put the app back if the PC stops during the update.");
        Rename(exe, oldExe);
        try { Rename(newExe, exe, waits: GapWaits); }
        catch (Exception failed)
        {
            // The app held at .old too: there is no exe at the usual name now, which isn't "a file in use, nothing changed"
            try { Rename(oldExe, exe); }
            catch (Exception ex)
            {
                Log.Error($"Update: the app couldn't get its name back: it is at {oldExe}; rename it to {Path.GetFileName(exe)} to start it. ({ex.Message})");
                throw new RollbackFailedException(exe, oldExe, failed, File.Exists(exe));
            }
            throw;
        }
        return true;
    }

    /// <summary>
    /// Waits, at most <paramref name="most"/>, until there is an exe at the usual name again (the middle of <see cref="Swap"/>, which runs on
    /// another thread). Only looks at the file, so the window's thread can wait here without holding the swap up.
    /// </summary>
    public static bool WaitForExe(string exe, TimeSpan most)
    {
        var since = Stopwatch.GetTimestamp();
        while (!File.Exists(exe))
        {
            if (Stopwatch.GetElapsedTime(since) >= most) return false;
            Thread.Sleep(10);
        }
        return true;
    }

    const uint MoveFileDelayUntilReboot = 0x4;   // and not MOVEFILE_REPLACE_EXISTING (0x1): the usual name is never replaced

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    static extern bool MoveFileEx(string existing, string target, uint flags);

    /// <summary>Asks Windows to rename <paramref name="from"/> to <paramref name="to"/> when the PC starts, only if nothing is at <paramref name="to"/> then (admin only).</summary>
    static bool RestoreAtReboot(string from, string to)
    {
        try { return MoveFileEx(from, to, MoveFileDelayUntilReboot); }
        catch { return false; }
    }

    /// <summary>On start: removes the old exe and leftovers from an update (the old process may take a moment to exit).</summary>
    public static async Task CleanupOld()
    {
        if (Environment.ProcessPath == null) return;
        try { if (File.Exists(NewExe + ".part")) File.Delete(NewExe + ".part"); } catch { }
        // The download stays only when Windows blocked it and the app is going to ask again (UpdateRetry)
        var (kept, now) = (UpdateRetry.Read(), DateTime.UtcNow);
        if (!UpdateRetry.KeepsExe(kept, AppInfo.Version, now)) DropKept();
        if (UpdateRetry.AtStart(kept, AppInfo.Version, now) == UpdateRetry.Step.Forget) UpdateRetry.Forget();
        for (var i = 0; i < 15 && File.Exists(OldExe); i++)
        {
            try { File.Delete(OldExe); return; }
            catch { await Task.Delay(1000); }
        }
    }
}
