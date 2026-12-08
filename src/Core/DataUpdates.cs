using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SRT.Core;

/// <summary>The numbers a data update may set: a closed table, each with the value it came with and the least and most it may be.</summary>
public enum DataParam
{
    FlaggedAskSeconds, ServerAskSeconds, Cs2MaxPingDefault, BadLossPercent, Cs2OpenGiveUpSeconds, Cs2MenuWaitSeconds, PhoneStuckSeconds,
    IpChangeFirstWaitSeconds,
}

/// <summary>One number of <see cref="DataParam"/>: its name in params.json, the value it came with, its limits (inclusive) and what it is.</summary>
public sealed record DataParamRule(DataParam Param, string Name, int Default, int Min, int Max, string What);

/// <summary>One file a revision carries: a name from <see cref="DataUpdate.KnownFiles"/>, its SHA-256 (64 lowercase hex) and its size.</summary>
public sealed record DataFileInfo(string Name, string Sha256, long Size);

/// <summary>What manifest.json says. Every field is needed; a field it doesn't know refuses the revision.</summary>
public sealed record DataManifest(int SchemaVersion, long Revision, string MinAppVersion, string MaxAppVersion, DateTime PublishedAt, DateTime ExpiresAt,
    IReadOnlyList<DataFileInfo> Files);

/// <summary>What the files of a revision say, read and checked. Lists add to the ones the app came with (and can rename), never take away.</summary>
public sealed class DataContent
{
    public static readonly DataContent Empty = new();
    /// <summary>flags.json: parts turned off (only off, and only the closed list of <see cref="ProjectSwitch"/>).</summary>
    public IReadOnlyList<ProjectOff> Off { get; init; } = [];
    /// <summary>params.json: numbers, each within its limits.</summary>
    public IReadOnlyDictionary<DataParam, int> Params { get; init; } = new Dictionary<DataParam, int>();
    /// <summary>lists.json: country to continent, Valve's names to the app's, the city names, the partner networks, phone makers by USB ID.</summary>
    public IReadOnlyDictionary<string, string> Continents { get; init; } = new Dictionary<string, string>();
    public IReadOnlyDictionary<string, string> CountryNames { get; init; } = new Dictionary<string, string>();
    public IReadOnlyDictionary<string, string> CityNames { get; init; } = new Dictionary<string, string>();
    public IReadOnlyList<string> Providers { get; init; } = [];
    public IReadOnlyDictionary<string, string> PhoneVendors { get; init; } = new Dictionary<string, string>();

    public int ListEntries => Continents.Count + CountryNames.Count + CityNames.Count + Providers.Count + PhoneVendors.Count;
}

/// <summary>A revision that checked out: the manifest as it came (bytes and signature, kept to check again on every start), its files and what they say.</summary>
public sealed class DataRevision
{
    public DataManifest Manifest { get; init; }
    public byte[] ManifestBytes { get; init; }
    public string Signature { get; init; }
    public string KeyId { get; init; }
    public IReadOnlyDictionary<string, byte[]> Files { get; init; }
    public DataContent Content { get; init; }
    public long Revision => Manifest.Revision;
    public string ManifestSha => Convert.ToHexStringLower(SHA256.HashData(ManifestBytes));
    public bool Expired(DateTime nowUtc) => nowUtc >= Manifest.ExpiresAt;

    /// <summary>One line for the Log: the revision, when it was published, the key, and what it changes from the data the app came with.</summary>
    public string Summary(string version)
    {
        var parts = new List<string>();
        var off = Content.Off.Where(o => RemoteConfig.ForVersion(version, o.From, o.To)).Select(o => RemoteConfig.NameOf(o.What)).Distinct().ToList();
        if (off.Count > 0) parts.Add(string.Join(", ", off) + " turned off");
        var changed = Content.Params.Where(p => p.Value != DataUpdate.Rule(p.Key).Default).Select(p => $"{DataUpdate.Rule(p.Key).Name} {p.Value}").ToList();
        if (changed.Count > 0) parts.Add("settings: " + string.Join(", ", changed));
        if (Content.ListEntries > 0) parts.Add($"{Content.ListEntries} list {(Content.ListEntries == 1 ? "entry" : "entries")}");
        return $"Data revision {Revision} (published {Manifest.PublishedAt:yyyy-MM-dd}, signature verified, key {KeyId}): "
            + (parts.Count == 0 ? "nothing changes from the built-in data." : string.Join("; ", parts) + ".");
    }
}

/// <summary>
/// Data updates: signed data the app already knows how to read, published as plain files next to the site (site/data/v1/) and read
/// once a day. They can turn off parts of the closed list (<see cref="ProjectSwitch"/>), set the numbers of <see cref="Params"/> within
/// their limits, and add to the lists that change with Valve and Steam (countries, city names, partner networks, phone makers). They
/// can't install software, run scripts or change the Pickroute executable: there is no code, link, command, file path or key in them,
/// and nothing here reads one. Protection, the kill switch, routes and the firewall, usage stats and consent, where anything is sent,
/// commands, files and keys are never on any list, so a field naming one refuses the whole revision.
///
/// manifest.json: {"schemaVersion":1,"revision":4,"minAppVersion":"1.2.0","maxAppVersion":"1.2.99","publishedAt":"…Z","expiresAt":"…Z",
/// "files":[{"name":"flags.json","sha256":"…","size":123}]}. manifest.sig: "&lt;key id&gt;.&lt;base64 DER ECDSA P-256 / SHA-256 signature
/// over "Pickroute data\n" and the manifest's bytes&gt;". The key id is the first 16 hex of the SHA-256 of the public key, so a revision
/// signed with a key the app doesn't carry is refused as such. Each file must have exactly the size and SHA-256 the manifest says.
/// The app never takes a revision older than the newest it took (anti-rollback), nor an expired one, and falls back to the data it came
/// with whenever nothing good is kept.
/// </summary>
public static partial class DataUpdate
{
    public const int SchemaVersion = 1;
    const string Domain = "Pickroute data\n";
    public const string ManifestName = "manifest.json", SignatureName = "manifest.sig";
    /// <summary>The folder on the site, one per schema: a later schema goes in v2 and this version keeps reading v1.</summary>
    public const string BaseUrl = "https://sepd0x.github.io/pickroute/data/v1/";
    /// <summary>Every revision ever published, in the repo (tools/data-key.mjs adds a line at each).</summary>
    public const string HistoryUrl = "https://github.com/" + Updater.Repo + "/blob/main/site/data/HISTORY.md";
    /// <summary>The highest revision taken: a number past it (a slip when signing, or a stolen key) would leave no room for the next one.</summary>
    public const long MaxRevision = 1_000_000;
    public const int MaxManifest = 16 * 1024, MaxSignature = 512, MaxFile = 64 * 1024, MaxFiles = 8, MaxOff = 16, MaxList = 200, MaxReason = 200;
    /// <summary>The longest a revision may last from when it was published; past its expiresAt the app uses the data it came with.</summary>
    public static readonly TimeSpan MaxLife = TimeSpan.FromDays(120);
    /// <summary>How far ahead of this PC's clock a revision may say it was published (a clock a little behind).</summary>
    public static readonly TimeSpan Ahead = TimeSpan.FromDays(2);
    /// <summary>Once a day at most, unless Check now.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromHours(24);

    /// <summary>The only files a revision may carry.</summary>
    public static readonly IReadOnlyList<string> KnownFiles = ["flags.json", "params.json", "lists.json"];

    /// <summary>
    /// Names that are never controlled from outside. Not on any list anyway; named here so the refusal says why (and the tests and
    /// tools/data-key.mjs check each one is refused).
    /// </summary>
    public static readonly IReadOnlyList<string> Never =
    [
        "protection", "kill-switch", "killswitch", "firewall", "routes", "restore", "remove", "telemetry", "usage-stats", "stats", "consent",
        "crash-upload", "send-to", "endpoint", "url", "urls", "link", "links", "command", "commands", "script", "scripts", "file", "files",
        "path", "exe", "dll", "key", "keys", "public-key", "updates", "data-updates",
    ];

    /// <summary>The numbers a data update may set. The defaults are the app's own constants, so the data it came with is exactly as before.</summary>
    public static readonly IReadOnlyList<DataParamRule> Params =
    [
        new(DataParam.FlaggedAskSeconds, "flagged-player-ask-seconds", 5, 3, 60, "How often the server you are on is asked when \"a player I flagged joins\" is on"),
        new(DataParam.ServerAskSeconds, "server-ask-seconds", 30, 10, 300, "How often the server you are on is asked for the other server automations"),
        new(DataParam.Cs2MaxPingDefault, "cs2-max-ping-default", MaxPing.Cs2Default, 25, 350, "CS2's Max Acceptable Matchmaking Ping when its file doesn't set one"),
        new(DataParam.BadLossPercent, "bad-loss-percent", Quality.BadLossPct, 5, 60, "Packet loss (%) from which a line or a region counts as bad"),
        new(DataParam.Cs2OpenGiveUpSeconds, "cs2-open-give-up-seconds", 150, 60, 600, "How long a join waits for CS2 to open"),
        new(DataParam.Cs2MenuWaitSeconds, "cs2-menu-wait-seconds", 90, 30, 300, "How long a join waits for CS2's menu after CS2 opened"),
        new(DataParam.PhoneStuckSeconds, "phone-stuck-seconds", PhoneAsk.StuckSeconds, 30, 600, "How long Phone setup waits on one step before asking if it worked"),
        new(DataParam.IpChangeFirstWaitSeconds, "ip-change-first-wait-seconds", 50, 20, 180, "How long Change IP waits for the phone's new IP"),
    ];

    public static DataParamRule Rule(DataParam p) => Params.First(r => r.Param == p);

    /// <summary>What the key signs: <see cref="Domain"/> and the manifest's bytes as they are.</summary>
    public static byte[] SignedMessage(byte[] manifest) => [.. Encoding.UTF8.GetBytes(Domain), .. manifest];

    /// <summary>The first 16 hex of the SHA-256 of a public key (base64 SubjectPublicKeyInfo).</summary>
    public static string KeyId(string spki)
    {
        try { return Convert.ToHexStringLower(SHA256.HashData(Convert.FromBase64String(spki)))[..16]; }
        catch (FormatException) { return null; }
    }

    /// <summary>The keys this build checks with: <see cref="PublicKeys"/>; a development build may add one from SRT_DATA_KEY (a local test).</summary>
    public static IReadOnlyList<string> KeysInUse =>
#if DEBUG || PRIVADO
        Environment.GetEnvironmentVariable("SRT_DATA_KEY") is { Length: > 0 } k ? [.. PublicKeys, k] : PublicKeys;
#else
        PublicKeys;
#endif

    /// <summary>The folder this build reads: the site's in a release build; a development build also a local one (SRT_DATA_URL).</summary>
    public static string BaseInUse =>
#if DEBUG || PRIVADO
        Environment.GetEnvironmentVariable("SRT_DATA_URL") is { Length: > 0 } local ? local : BaseUrl;
#else
        BaseUrl;
#endif

    static readonly Regex KeyIdRx = new("^[0-9a-f]{16}$", RegexOptions.CultureInvariant);
    static readonly Regex ShaRx = new("^[0-9a-f]{64}$", RegexOptions.CultureInvariant);
    static readonly Regex NameRx = new(@"^[\p{L}\p{N}][\p{L}\p{N} .,'()&-]{0,59}$", RegexOptions.CultureInvariant);
    static readonly Regex VidRx = new("^[0-9A-F]{4}$", RegexOptions.CultureInvariant);

    // ------------------------------------------------------------ Checking

    /// <summary>
    /// Checks the manifest and its signature: size, a key this build carries, the signature, every field (and none more), the schema,
    /// this version within min..max, and (with <paramref name="checkDates"/>) not expired, not too long, not published in the future.
    /// Null, with the reason in <paramref name="why"/>, when anything is wrong.
    /// </summary>
    public static DataManifest CheckManifest(byte[] manifest, string signature, IReadOnlyList<string> keys, string appVersion, DateTime nowUtc, out string why, out string keyId, bool checkDates = true)
    {
        why = null;
        keyId = null;
        if (manifest == null || manifest.Length == 0) { why = "no manifest"; return null; }
        if (manifest.Length > MaxManifest) { why = "the manifest is too big"; return null; }
        signature = signature?.Trim();
        if (string.IsNullOrEmpty(signature) || signature.Length > MaxSignature) { why = "no signature"; return null; }
        if (keys == null || keys.Count == 0 || keys.All(string.IsNullOrWhiteSpace)) { why = "this build has no key for data updates"; return null; }
        var dot = signature.IndexOf('.');
        if (dot <= 0 || signature.IndexOf('.', dot + 1) >= 0) { why = "the signature isn't one the app reads"; return null; }
        keyId = signature[..dot];
        if (!KeyIdRx.IsMatch(keyId)) { why = "the signature isn't one the app reads"; return null; }
        var id = keyId;
        var key = keys.FirstOrDefault(k => KeyId(k) == id);
        if (key == null) { why = $"signed with a key this version doesn't know ({keyId})"; return null; }
        try
        {
            var sig = Convert.FromBase64String(signature[(dot + 1)..]);
            using var ec = ECDsa.Create();
            ec.ImportSubjectPublicKeyInfo(Convert.FromBase64String(key), out _);
            if (!ec.VerifyData(SignedMessage(manifest), sig, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence)) { why = "the signature isn't the project's"; return null; }
        }
        catch (Exception) { why = "the signature isn't the project's"; return null; }

        DataManifest m;
        try { m = ParseManifest(manifest); }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or FormatException or InvalidOperationException or ArgumentException)
        {
            why = "manifest not understood (" + ex.Message + ")";
            return null;
        }
        if (m.SchemaVersion != SchemaVersion) { why = $"schema {m.SchemaVersion} isn't one this version reads"; return null; }
        if (Updater.Compare(appVersion, m.MinAppVersion) < 0 || Updater.Compare(appVersion, m.MaxAppVersion) > 0)
        {
            why = $"revision {m.Revision} is for versions {m.MinAppVersion} to {m.MaxAppVersion}";
            return null;
        }
        if (!checkDates) return m;
        if (nowUtc >= m.ExpiresAt) { why = $"revision {m.Revision} has expired"; return null; }
        if (m.ExpiresAt - m.PublishedAt > MaxLife) { why = $"revision {m.Revision} lasts longer than {MaxLife.TotalDays:0} days"; return null; }
        if (m.PublishedAt > nowUtc + Ahead) { why = $"revision {m.Revision} was published in the future"; return null; }
        return m;
    }

    /// <summary>
    /// Checks the files against the manifest (each there, exactly its size and SHA-256, nothing it doesn't list) and reads them. Null,
    /// with the reason, when one doesn't match or says something the app doesn't take.
    /// </summary>
    public static DataContent CheckFiles(DataManifest m, IReadOnlyDictionary<string, byte[]> files, out string why)
    {
        why = null;
        foreach (var f in m.Files)
        {
            if (files == null || !files.TryGetValue(f.Name, out var bytes) || bytes == null) { why = f.Name + " is missing"; return null; }
            if (bytes.LongLength != f.Size) { why = $"{f.Name} isn't the size the manifest says"; return null; }
            if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != f.Sha256) { why = $"{f.Name} doesn't match its SHA-256"; return null; }
        }
        if (files != null && files.Keys.FirstOrDefault(k => m.Files.All(f => f.Name != k)) is string extra) { why = extra + " isn't in the manifest"; return null; }
        try
        {
            byte[] Of(string name) => m.Files.Any(f => f.Name == name) ? files[name] : null;
            var (off, pars, lists) = (Of("flags.json"), Of("params.json"), Of("lists.json"));
            var flags = off == null ? [] : ParseFlags(off);
            var values = pars == null ? new Dictionary<DataParam, int>() : ParseParams(pars);
            return lists == null ? new DataContent { Off = flags, Params = values } : ParseLists(lists, flags, values);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or FormatException or InvalidOperationException or ArgumentException)
        {
            why = ex.Message;
            return null;
        }
    }

    /// <summary>The manifest, its signature and its files at once (the copy kept on disk, the tests).</summary>
    public static DataRevision Check(byte[] manifest, string signature, IReadOnlyDictionary<string, byte[]> files, IReadOnlyList<string> keys, string appVersion,
        DateTime nowUtc, out string why, bool checkDates = true)
    {
        var m = CheckManifest(manifest, signature, keys, appVersion, nowUtc, out why, out var keyId, checkDates);
        if (m == null) return null;
        var content = CheckFiles(m, files, out why);
        if (content == null) return null;
        return new DataRevision { Manifest = m, ManifestBytes = manifest, Signature = signature.Trim(), KeyId = keyId, Files = files ?? new Dictionary<string, byte[]>(), Content = content };
    }

    // ------------------------------------------------------------ Reading the JSON (strict: every field known, every value its kind)

    static JsonElement Root(byte[] json, string what)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 });
        var root = doc.RootElement.Clone();
        if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException(what + " isn't an object");
        return root;
    }

    /// <summary>Throws on a field that isn't one of <paramref name="known"/>: one the app never lets data control says so.</summary>
    static void OnlyKnown(JsonElement e, string where, params string[] known)
    {
        foreach (var p in e.EnumerateObject())
        {
            if (known.Contains(p.Name)) continue;
            if (Never.Contains(p.Name.ToLowerInvariant())) throw new InvalidDataException($"{where}: {p.Name} is never controlled from outside");
            throw new InvalidDataException($"{where}: unknown field {p.Name}");
        }
    }

    static string Text(JsonElement e, string name, string where)
    {
        if (!e.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.String) throw new InvalidDataException($"{where}: {name} isn't text");
        return v.GetString();
    }

    static DateTime Utc(JsonElement e, string name)
    {
        var t = Text(e, name, "manifest");
        return DateTime.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) && t.EndsWith('Z') ? d
            : throw new InvalidDataException(name + " isn't a UTC date");
    }

    static DataManifest ParseManifest(byte[] json)
    {
        var root = Root(json, "the manifest");
        OnlyKnown(root, "manifest", "schemaVersion", "revision", "minAppVersion", "maxAppVersion", "publishedAt", "expiresAt", "files");
        if (!root.TryGetProperty("schemaVersion", out var sv) || sv.ValueKind != JsonValueKind.Number || !sv.TryGetInt32(out var schema)) throw new InvalidDataException("no schemaVersion");
        if (!root.TryGetProperty("revision", out var rv) || rv.ValueKind != JsonValueKind.Number || !rv.TryGetInt64(out var revision) || revision < 1) throw new InvalidDataException("no revision");
        if (revision > MaxRevision) throw new InvalidDataException($"revision {revision} is past {MaxRevision}");
        var min = Text(root, "minAppVersion", "manifest");
        var max = Text(root, "maxAppVersion", "manifest");
        if (!Updater.IsValid(min) || !Updater.IsValid(max) || Updater.Compare(min, max) > 0) throw new InvalidDataException("minAppVersion or maxAppVersion isn't a version");
        var published = Utc(root, "publishedAt");
        var expires = Utc(root, "expiresAt");
        if (expires <= published) throw new InvalidDataException("expiresAt isn't after publishedAt");
        if (!root.TryGetProperty("files", out var fs) || fs.ValueKind != JsonValueKind.Array) throw new InvalidDataException("files isn't a list");
        if (fs.GetArrayLength() > MaxFiles) throw new InvalidDataException("more than " + MaxFiles + " files");
        var files = new List<DataFileInfo>();
        foreach (var f in fs.EnumerateArray())
        {
            if (f.ValueKind != JsonValueKind.Object) throw new InvalidDataException("a file isn't an object");
            OnlyKnown(f, "manifest file", "name", "sha256", "size");
            var name = Text(f, "name", "manifest file");
            if (!KnownFiles.Contains(name)) throw new InvalidDataException($"{name} isn't a file the app reads");
            var sha = Text(f, "sha256", name);
            if (!ShaRx.IsMatch(sha)) throw new InvalidDataException(name + ": sha256 isn't 64 lowercase hex");
            if (!f.TryGetProperty("size", out var sz) || sz.ValueKind != JsonValueKind.Number || !sz.TryGetInt64(out var size) || size < 0 || size > MaxFile)
                throw new InvalidDataException($"{name}: size isn't from 0 to {MaxFile}");
            if (files.Any(x => x.Name == name)) throw new InvalidDataException(name + " is listed twice");
            files.Add(new DataFileInfo(name, sha, size));
        }
        return new DataManifest(schema, revision, Updater.Clean(min), Updater.Clean(max), published, expires, files);
    }

    /// <summary>flags.json: {"off":[{"what":"automations","reason":{"en":"…"},"from":"1.2.0","to":"1.2.1"}]}. A part not on the list refuses it.</summary>
    static IReadOnlyList<ProjectOff> ParseFlags(byte[] json)
    {
        var root = Root(json, "flags.json");
        OnlyKnown(root, "flags.json", "off");
        if (!root.TryGetProperty("off", out var a) || a.ValueKind != JsonValueKind.Array) throw new InvalidDataException("flags.json: off isn't a list");
        if (a.GetArrayLength() > MaxOff) throw new InvalidDataException("flags.json: more than " + MaxOff);
        var list = new List<ProjectOff>();
        foreach (var o in a.EnumerateArray())
        {
            if (o.ValueKind != JsonValueKind.Object) throw new InvalidDataException("flags.json: an entry isn't an object");
            OnlyKnown(o, "flags.json", "what", "reason", "from", "to");
            var what = Text(o, "what", "flags.json");
            if (Never.Contains(what.ToLowerInvariant())) throw new InvalidDataException($"flags.json: {what} is never controlled from outside");
            if (!RemoteConfig.Names.TryGetValue(what, out var sw)) throw new InvalidDataException($"flags.json: no part called {what}");
            var reason = RemoteConfig.Texts(o, "reason", MaxReason) ?? throw new InvalidDataException("flags.json: " + what + " has no reason");
            var (from, to) = RemoteConfig.Range(o);
            list.Add(new ProjectOff(sw, reason, from, to));
        }
        return list;
    }

    /// <summary>params.json: {"server-ask-seconds":30,…}. A name not in <see cref="Params"/>, a value that isn't a whole number or is outside its limits refuses it.</summary>
    static Dictionary<DataParam, int> ParseParams(byte[] json)
    {
        var root = Root(json, "params.json");
        var values = new Dictionary<DataParam, int>();
        foreach (var p in root.EnumerateObject())
        {
            var rule = Params.FirstOrDefault(r => r.Name == p.Name);
            if (rule == null)
                throw new InvalidDataException(Never.Contains(p.Name.ToLowerInvariant()) ? $"params.json: {p.Name} is never controlled from outside" : $"params.json: unknown field {p.Name}");
            if (p.Value.ValueKind != JsonValueKind.Number || !p.Value.TryGetInt32(out var v)) throw new InvalidDataException($"params.json: {p.Name} isn't a whole number");
            if (v < rule.Min || v > rule.Max) throw new InvalidDataException($"params.json: {p.Name} is {v}, outside {rule.Min} to {rule.Max}");
            values[rule.Param] = v;
        }
        return values;
    }

    /// <summary>
    /// lists.json: {"continents":{"Kenya":"Africa"},"countryNames":{"England":"United Kingdom"},"cityNames":{"Tokyo Koto City":"Tokyo"},
    /// "providers":["Datapacket"],"phoneVendors":{"2A70":"OnePlus"}}. Each a plain name (letters, digits, spaces and . , ' ( ) &amp; -, up to
    /// 60), a continent of the app's seven, a USB vendor ID of four hex digits; at most <see cref="MaxList"/> in each.
    /// </summary>
    static DataContent ParseLists(byte[] json, IReadOnlyList<ProjectOff> off, Dictionary<DataParam, int> values)
    {
        var root = Root(json, "lists.json");
        OnlyKnown(root, "lists.json", "continents", "countryNames", "cityNames", "providers", "phoneVendors");
        Dictionary<string, string> Map(string name, Func<string, bool> keyOk, Func<string, bool> valueOk)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!root.TryGetProperty(name, out var o)) return d;
            if (o.ValueKind != JsonValueKind.Object) throw new InvalidDataException($"lists.json: {name} isn't an object");
            foreach (var p in o.EnumerateObject())
            {
                if (d.Count >= MaxList) throw new InvalidDataException($"lists.json: {name} has more than {MaxList}");
                if (!keyOk(p.Name)) throw new InvalidDataException($"lists.json: {name} has a name it can't take ({p.Name})");
                if (p.Value.ValueKind != JsonValueKind.String || !valueOk(p.Value.GetString())) throw new InvalidDataException($"lists.json: {name}.{p.Name} isn't one it can take");
                d[p.Name] = p.Value.GetString();
            }
            return d;
        }
        bool Name(string s) => s != null && NameRx.IsMatch(s);
        var providers = new List<string>();
        if (root.TryGetProperty("providers", out var pr))
        {
            if (pr.ValueKind != JsonValueKind.Array || pr.GetArrayLength() > MaxList) throw new InvalidDataException("lists.json: providers isn't a list of up to " + MaxList);
            foreach (var x in pr.EnumerateArray())
                providers.Add(x.ValueKind == JsonValueKind.String && Name(x.GetString()) ? x.GetString() : throw new InvalidDataException("lists.json: providers has a name it can't take"));
        }
        return new DataContent
        {
            Off = off, Params = values, Providers = providers,
            Continents = Map("continents", Name, c => Regions.ContinentOrder.Contains(c)),
            CountryNames = Map("countryNames", Name, Name),
            CityNames = Map("cityNames", Name, Name),
            PhoneVendors = Map("phoneVendors", v => VidRx.IsMatch(v), Name),
        };
    }

    // ------------------------------------------------------------ From the site

    /// <summary>What came from the site: the manifest, its signature and its files, as bytes, not yet checked together.</summary>
    public sealed record Fetched(byte[] Manifest, string Signature, IReadOnlyDictionary<string, byte[]> Files);

    /// <summary>
    /// Reads a revision from <paramref name="baseUrl"/> (https only): the manifest and its signature, checked first, then only the files
    /// it lists, each no bigger than it says. GETs with only the app's constant User-Agent: no cookies, no redirect, nothing about this
    /// copy. Null when nothing is published (no manifest there). Throws when the site doesn't answer or the manifest is refused
    /// (<see cref="Refused"/>, with why).
    /// </summary>
    public static async Task<Fetched> Fetch(string baseUrl, IReadOnlyList<string> keys, string appVersion, DateTime nowUtc, HttpMessageHandler handler = null, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var root) || (root.Scheme != Uri.UriSchemeHttps && !root.IsLoopback) || !baseUrl.EndsWith('/'))
            throw new ArgumentException("data updates come only from an https:// folder");
        using var http = new HttpClient(handler ?? new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false }, handler == null) { Timeout = TimeSpan.FromSeconds(20) };
        var manifest = await Get(http, new Uri(root, ManifestName), MaxManifest, ct);
        if (manifest == null) return null;
        var sigBytes = await Get(http, new Uri(root, SignatureName), MaxSignature, ct) ?? throw new Refused("the manifest has no signature");
        var signature = Encoding.ASCII.GetString(sigBytes).Trim();
        var m = CheckManifest(manifest, signature, keys, appVersion, nowUtc, out var why, out _) ?? throw new Refused(why);
        var files = new Dictionary<string, byte[]>();
        foreach (var f in m.Files)
            files[f.Name] = await Get(http, new Uri(root, f.Name), f.Size, ct) ?? throw new Refused(f.Name + " is missing");
        return new Fetched(manifest, signature, files);
    }

    /// <summary>A revision the site has but the app doesn't take: said in the Log and under Data updates, nothing changes.</summary>
    public sealed class Refused(string why) : Exception(why);

    static async Task<byte[]> Get(HttpClient http, Uri url, long limit, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.UserAgent.ParseAdd(AppIds.UserAgent);
        using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        if (resp.StatusCode != System.Net.HttpStatusCode.OK) throw new HttpRequestException($"the site said {(int)resp.StatusCode}");
        if (resp.Content.Headers.ContentLength > limit) throw new Refused(url.Segments[^1] + " is too big");
        using var src = await resp.Content.ReadAsStreamAsync(ct);
        using var ms = new MemoryStream();
        try { await Updater.CopyWithIdle(src, ms, TimeSpan.FromSeconds(20), limit, null, ct); }
        catch (InvalidDataException) { throw new Refused(url.Segments[^1] + " is too big"); }
        return ms.ToArray();
    }
}

/// <summary>
/// The copy the app keeps, in a folder only admins can change (%ProgramData%\Pickroute\data-updates): the revision in force, checked
/// again on every start, and the newest revision ever taken, so an older one can never come back (not even after Reset). Written whole
/// to a new file and then swapped in, so a power cut leaves the old one or the new one, never half. With no folder (a copy that can't
/// make one) it works in memory only.
/// </summary>
public sealed class DataStore
{
    public enum Outcome { Applied, Waiting, Same, Refused }
    public sealed record Result(Outcome Outcome, string Why, string Line);

    public const string FolderName = "data-updates";
    const string CurrentFile = "current.json", StateFile = "state.json";

    sealed class Saved
    {
        public string Manifest { get; set; }
        public string Signature { get; set; }
        public Dictionary<string, string> Files { get; set; } = [];
    }

    sealed class State
    {
        public long Floor { get; set; }
        public string FloorSha { get; set; }
        /// <summary>The revision put aside by Reset to built-in data: the daily check doesn't take it again (Check now can).</summary>
        public string ResetSha { get; set; }
        public DateTime? LastCheck { get; set; }
        public string LastResult { get; set; }
    }

    readonly object _lock = new();
    readonly string _dir;
    readonly IReadOnlyList<string> _keys;
    readonly string _version;
    State _state = new();

    /// <summary>The revision taken and kept (it may have expired since: <see cref="Active"/>), or null: the data the app came with.</summary>
    public DataRevision Current { get; private set; }
    /// <summary>A revision checked and taken while you were in a match: it applies when the match ends.</summary>
    public DataRevision Pending { get; private set; }
    /// <summary>The newest revision ever taken: an older one is refused.</summary>
    public long Floor => _state.Floor;
    public DateTime? LastCheck => _state.LastCheck;
    public string LastResult => _state.LastResult;
    /// <summary>Why the copy on disk wasn't used at start (null: it was, or there was none).</summary>
    public string LoadNote { get; private set; }

    public static string DefaultDir => Path.Combine(AppIds.ProgramDataDir, FolderName);

    /// <param name="dir">The admin-only folder, or null to keep it in memory only.</param>
    public DataStore(string dir, IReadOnlyList<string> keys, string version, DateTime nowUtc)
    {
        _dir = dir;
        _keys = keys;
        _version = version;
        if (dir == null) return;
        _state = Read<State>(StateFile) ?? new State();
        if (Read<Saved>(CurrentFile) is not { } saved) return;
        try
        {
            var files = (saved.Files ?? []).ToDictionary(p => p.Key, p => Convert.FromBase64String(p.Value ?? ""));
            var rev = DataUpdate.Check(Convert.FromBase64String(saved.Manifest ?? ""), saved.Signature, files, keys, version, nowUtc, out var why);
            if (rev == null) { LoadNote = why; return; }
            if (rev.Revision < _state.Floor) { LoadNote = $"revision {rev.Revision} is older than {_state.Floor}"; return; }
            Current = rev;
            if (rev.Revision > _state.Floor) { _state.Floor = rev.Revision; _state.FloorSha = rev.ManifestSha; }
        }
        catch (FormatException) { LoadNote = "the copy on disk isn't one the app wrote"; }
    }

    /// <summary>The revision in force now: the kept one when it hasn't expired, else null (the data the app came with).</summary>
    public DataRevision Active(DateTime nowUtc) => Current is { } c && !c.Expired(nowUtc) ? c : null;

    /// <summary>
    /// A revision from the site. Refused when it doesn't check out or is older than the newest taken (or the same number with other
    /// content); the same as in force does nothing; in a match it waits (<see cref="Pending"/>); else it is applied and kept.
    /// </summary>
    public Result Offer(DataUpdate.Fetched f, DateTime nowUtc, bool inMatch, bool byHand = true)
    {
        var rev = DataUpdate.Check(f.Manifest, f.Signature, f.Files, _keys, _version, nowUtc, out var why);
        if (rev == null) return new(Outcome.Refused, why, null);
        lock (_lock)
        {
            if (rev.Revision < _state.Floor) return new(Outcome.Refused, $"revision {rev.Revision} is older than {_state.Floor}", null);
            if (rev.Revision == _state.Floor && _state.FloorSha != null && rev.ManifestSha != _state.FloorSha)
                return new(Outcome.Refused, $"revision {rev.Revision} came again with other content", null);
            if (Current is { } c && c.Revision == rev.Revision && !c.Expired(nowUtc)) { Pending = null; return new(Outcome.Same, null, null); }
            if (Current == null && !byHand && _state.ResetSha != null && rev.ManifestSha == _state.ResetSha) return new(Outcome.Same, null, null);
            if (inMatch)
            {
                Pending = rev;
                return new(Outcome.Waiting, null, $"Data revision {rev.Revision} checked: it applies after this match.");
            }
            return Apply(rev);
        }
    }

    /// <summary>A revision that waited for the match: applied now, when out of a match and still newer than the one in force.</summary>
    public Result ApplyPending(DateTime nowUtc, bool inMatch)
    {
        lock (_lock)
        {
            if (Pending is not { } p || inMatch) return null;
            Pending = null;
            if (p.Expired(nowUtc) || p.Revision < _state.Floor) return null;
            return Apply(p);
        }
    }

    Result Apply(DataRevision rev)
    {
        Current = rev;
        Pending = null;
        if (rev.Revision > _state.Floor || _state.FloorSha == null) { _state.Floor = rev.Revision; _state.FloorSha = rev.ManifestSha; }
        try
        {
            Write(CurrentFile, new Saved
            {
                Manifest = Convert.ToBase64String(rev.ManifestBytes), Signature = rev.Signature,
                Files = rev.Files.ToDictionary(p => p.Key, p => Convert.ToBase64String(p.Value)),
            });
            Write(StateFile, _state);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.WarnOnce("data-save", "Couldn't keep the data update on disk (" + ex.Message + "): it lasts until the app closes."); }
        return new(Outcome.Applied, null, rev.Summary(_version) + " Applied.");
    }

    /// <summary>Reset to built-in data: the revision in force goes, the app uses the data it came with. The newest number stays, so an older one can't come back.</summary>
    public void Reset()
    {
        lock (_lock)
        {
            if (Current is { } was) _state.ResetSha = was.ManifestSha;
            Current = null;
            Pending = null;
            if (_dir == null) return;
            try
            {
                var file = Path.Combine(_dir, CurrentFile);
                if (Paths.IsLink(file)) throw new IOException(file + " is a link");
                if (File.Exists(file)) File.Delete(file);
                Write(StateFile, _state);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.WarnOnce("data-reset", "Couldn't remove the kept data update (" + ex.Message + ")."); }
        }
    }

    /// <summary>A check ended: when, and what it found (shown under Data updates).</summary>
    public void Checked(DateTime nowUtc, string result)
    {
        lock (_lock)
        {
            _state.LastCheck = nowUtc;
            _state.LastResult = result;
            try { Write(StateFile, _state); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.WarnOnce("data-state", "Couldn't save when data updates were checked (" + ex.Message + ")."); }
        }
    }

    /// <summary>A check is due: never done, more than <see cref="DataUpdate.Every"/> ago, or dated in the future (a clock put back).</summary>
    public static bool Due(DateTime? last, DateTime nowUtc) => last is not DateTime t || nowUtc - t >= DataUpdate.Every || nowUtc < t;

    static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    T Read<T>(string name) where T : class
    {
        try
        {
            var path = Path.Combine(_dir, name);
            if (!File.Exists(path) || Paths.IsLink(path)) return null;
            return JsonSerializer.Deserialize<T>(File.ReadAllBytes(path), Json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    /// <summary>The whole file written next to it, flushed, then moved over it in one step.</summary>
    void Write<T>(string name, T value)
    {
        if (_dir == null) return;
        if (Paths.IsLink(_dir)) throw new IOException(_dir + " is a link");
        var path = Path.Combine(_dir, name);
        var tmp = path + ".new";
        if (Paths.IsLink(path) || Paths.IsLink(tmp)) throw new IOException(path + " is a link");
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(fs, value, Json);
            fs.Flush(true);
        }
        File.Move(tmp, path, overwrite: true);
    }
}

/// <summary>
/// The data in use now, for the rest of the app: a data update's when one is in force, else the data the app came with. Set only by the
/// window, and never while you are in a match (a revision that comes then waits), so nothing that touches the connection changes under it.
/// </summary>
public static class DataNow
{
    static volatile DataRevision _rev;
    static readonly ConcurrentDictionary<string, object> Merged = new();

    public static DataRevision Revision => _rev;

    public static void Use(DataRevision rev)
    {
        _rev = rev;
        Merged.Clear();
    }

    /// <summary>A number of <see cref="DataUpdate.Params"/>: the data update's, else the value the app came with.</summary>
    public static int Value(DataParam p) => _rev?.Content.Params.TryGetValue(p, out var v) == true ? v : DataUpdate.Rule(p).Default;

    public static TimeSpan Seconds(DataParam p) => TimeSpan.FromSeconds(Value(p));

    /// <summary>The entry of the data update that turns <paramref name="s"/> off for this version, or null.</summary>
    public static ProjectOff Off(ProjectSwitch s, string version) =>
        _rev?.Content.Off.FirstOrDefault(o => o.What == s && RemoteConfig.ForVersion(version, o.From, o.To));

    /// <summary>A built-in table with the data update's entries on top (added, or renamed); the same table when none is in force.</summary>
    public static IReadOnlyDictionary<string, string> Merge(string name, Dictionary<string, string> builtIn, Func<DataContent, IReadOnlyDictionary<string, string>> pick)
    {
        if (_rev is not { } r) return builtIn;
        var extra = pick(r.Content);
        if (extra.Count == 0) return builtIn;
        return (IReadOnlyDictionary<string, string>)Merged.GetOrAdd(name, _ =>
        {
            var d = new Dictionary<string, string>(builtIn, builtIn.Comparer);
            foreach (var p in extra) d[p.Key] = p.Value;
            return d;
        });
    }

    /// <summary>The partner networks: the built-in ones and the data update's, each with the space that follows it in Valve's names.</summary>
    public static IReadOnlyList<string> Providers(string[] builtIn) =>
        _rev is { Content.Providers.Count: > 0 } r
            ? (IReadOnlyList<string>)Merged.GetOrAdd("providers", _ => builtIn.Concat(r.Content.Providers.Select(p => p.TrimEnd() + " ")).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
            : builtIn;
}
