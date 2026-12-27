using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SRT.Core;

/// <summary>One part of a backup, as the restore question lists it: its name and how many things it has.</summary>
public sealed record BackupPart(string Id, string Title, int Count);

/// <summary>A backup read and checked, ready to restore: what it has, what is wrong with it, and what comes back off.</summary>
public sealed class BackupPlan
{
    public DateTime? Created { get; init; }
    public string App { get; init; }
    public List<BackupPart> Parts { get; } = new();
    /// <summary>Why it can't be restored (empty: it can). The restore writes nothing then.</summary>
    public List<string> Problems { get; } = new();
    /// <summary>What the backup had on and comes back off, for you to turn on again (Open with CS2 programs, the automatic template).</summary>
    public List<string> ComesBackOff { get; } = new();
    /// <summary>Undo last restore: what the restore added where there was nothing, by name. It moves aside and isn't replaced.</summary>
    public List<string> TakenAway { get; } = new();
    public bool Ok => Problems.Count == 0 && (Parts.Count > 0 || Absent.Count > 0);
    /// <summary>The files and folders behind <see cref="TakenAway"/>, by their place in the data folder.</summary>
    internal List<string> Absent { get; } = new();
    /// <summary>Protection settings the backup has weaker than they can be: they stay as they are on this PC (<see cref="SettingsBackup.Weaker"/>).</summary>
    public List<string> KeptHere { get; } = new();
    /// <summary>
    /// Undo last restore: the config snapshots of the recovery folder past the limit one restore takes (their names). They don't come
    /// back and stay in that folder (<see cref="SnapshotsLeftIn"/>); the question says so.
    /// </summary>
    public List<string> SnapshotsLeftOut { get; } = new();
    /// <summary>The recovery folder that keeps <see cref="SnapshotsLeftOut"/> (its name in the data folder).</summary>
    public string SnapshotsLeftIn { get; set; }
    /// <summary>Undo last restore: this PC's own recovery copy, so its settings come back as they were (protection included).</summary>
    internal bool Ours { get; init; }
    /// <summary>
    /// Undo last restore with CS2 open: a protection setting the copy has covering less than now stays as it is now, as for any backup
    /// (<see cref="SettingsBackup.CoversLess"/>), so the match doesn't go on through the home connection.
    /// </summary>
    internal bool KeepsCover { get; set; }

    // What the restore writes, checked: settings as JSON to merge, the rest as the typed lists, files by their place in the data folder
    internal JsonObject Settings;
    internal Dictionary<string, object> Json { get; } = new();
    internal List<(string Name, Dictionary<CfgPart, string> Files)> Snapshots { get; } = new();
    internal Dictionary<string, byte[]> Avatars { get; } = new();
}

/// <summary>
/// A restore stopped and part of what it had moved aside couldn't go back: the message says the recovery folder that still has it
/// (<see cref="Aside"/>). The app doesn't restart then.
/// </summary>
public sealed class RestoreNotUndoneException : IOException
{
    public string Aside { get; }
    public RestoreNotUndoneException(string aside, Exception inner)
        : base(Loc.F("The restore stopped and some of what you had before couldn't be put back: it is in {0}, in the settings folder.", Path.GetFileName(aside)), inner) => Aside = aside;
}

/// <summary>
/// Backup and restore of Pickroute's own settings in one .zip: the settings (with the regions and their presets), the servers, the player
/// flags, the accounts' notes, tags and server bans, the weekly drops, the saved crosshairs, the config snapshots and the profile
/// templates with their pictures.
/// <para>Never in it: the Steam Web API key (<see cref="SettingsLeftOut"/>), Steam sign-ins (profiles/sessions), the profiles' undo
/// copies, the log, the notices, and what belongs to this PC or this connection (the home IP and its history, the data counter, the
/// adapter and its hotspot's name, the update checks, the usage stats answer). The key isn't put in encrypted with a password either: a password typed in to
/// open a file is one more thing to lose or guess, and the key is free to get again (steamcommunity.com/dev/apikey). On a restore,
/// what is left out stays as it is on this PC.</para>
/// <para>The restore reads the whole .zip first, only the files a backup has, each with a size limit, and checks each one as the app
/// reads it; one wrong file and nothing is written. What it replaces moves to a before-restore folder in SRT_Dados (nothing is
/// deleted). A backup can come from someone else: programs to open with CS2 come back off and never as admin, and the automatic
/// profile template comes back off.</para>
/// </summary>
public static class SettingsBackup
{
    public const string Kind = "pickroute-backup";
    public const int Format = 1;
    public const string Manifest = "pickroute-backup.json";
    public const string AsideFolder = "before-restore-";
    // MaxEntry, MaxRows and MaxAccounts: as much as a heavy user's files hold. A backup made with 20 000 player flags (3.7 MB), 6 000
    // servers or 1 500 accounts was made fine and then refused whole on restore ("too big"), or lost that part ("damaged").
    const long MaxEntry = 16 * 1024 * 1024, MaxTotal = 48 * 1024 * 1024, MaxAvatar = 1024 * 1024, MaxCfg = 1024 * 1024;
    public const int MaxRows = 50_000, MaxAccounts = 5_000;
    const int MaxEntries = 1000, MaxSnapshots = 200, MaxTemplates = 200;

    /// <summary>
    /// Settings that never go in a backup, and that a restore keeps as they are on this PC: the key (secret), and what is this PC's or
    /// this connection's. tests/FuncoesNovasTests.cs checks every setting whose name speaks of a key, token, secret, password, session or
    /// IP is here.
    /// </summary>
    /// <summary>
    /// What of a Discord look (and of each saved look) never comes from a backup: links (buttons, own images, the image's click link),
    /// the own application and what it shared. A link or a name on your profile is yours to put there.
    /// </summary>
    public static readonly string[] DiscordNotRestored = { "Buttons", "OwnAppId", "ShareMap", "ShareServer", "ShareScore", "LargeUrl", "SmallUrl", "LargeLink" };

    public static readonly string[] SettingsLeftOut =
    {
        "SteamApiKey", "SteamApiKeySealed",
        "LastHomeIp", "LastHomeIpFromHome", "LastHomeIpAt", "IpHistory", "LastServer", "LastServerAt",
        "EgressAdapterId", "EgressSsid", "Cs2Path", "WholePcBeforeWeak",
        "DataMonth", "DataMonthBytes", "DataWarnedMonth", "DataNearMonth",
        "LastUpdateCheck", "LastDailyCheck", "LastGithubCheck", "UpdateLatest", "UpdateLatestTest", "UpdatedToSay", "CountUpdateCheck", "FirstOpenPending",
        "StatsAccepted", "StatsNotice", "StatsOff", "StatsAskAgain", "UpdateTold", "UpdateToldByWindows",
        "LegacyCleaned", "RulesRenamed", "SystemUndone",
        // This PC's phone and its window: a backup with PhoneSeen false took the CS2 rule away while no phone was plugged in, one with
        // CleanupOnExit (and CloseAsked) took protection off when the app closed, with no question (the hotspot, EgressSsid, is above)
        "PhoneSeen", "CloseAsked", "CleanupOnExit",
        "LastBackupAt", "LastBackupFile", "LastAutoBackupAt",
        // Keys that work in every program and how this PC gets fixes: a backup someone shared could make Ctrl+V do Change IP & rejoin
        // anywhere, stop the checks for new versions and signed data, let versions install by themselves, or move you to the test
        // versions, and the question said none of it
        "HotkeySwitch", "HotkeyRejoin", "CheckUpdates", "UpdateInstall", "DataUpdates", "TestVersions",
        // Regions > Play in on this PC (its Back writes each account's max ping and the regions from before) and the pops CS2 rated
        // here: one from a backup offered a Back to someone else's values, and another PC's pops changed the plans
        "PlayIn", "Cs2RatedPops",
    };

    /// <summary>
    /// The protection settings a backup can't weaken: no phone (Mode "home"), CS2 not locked to the protected connection, Steam not
    /// through it, the app used with protection off, the phone part off. With one of these values the backup's is left out and this PC's
    /// stays (none here: the default, which protects). A backup from someone else, or an old one of yours, never turns protection down.
    /// </summary>
    public static bool Weaker(string key, JsonNode value) => key switch
    {
        "Mode" => value is JsonValue v && v.TryGetValue<string>(out var m) && m == "home",
        "LockCs2" or "SteamOnEgress" or "PartPhone" => value is JsonValue v && v.GetValueKind() == JsonValueKind.False,
        "UseWithProtectionOff" => value is JsonValue v && v.GetValueKind() == JsonValueKind.True,
        "ProtectOnStart" => value is JsonValue v && v.GetValueKind() == JsonValueKind.False,
        _ => false,
    };

    /// <summary>The settings <see cref="Weaker"/> and <see cref="CoversLess"/> look at.</summary>
    public static readonly string[] ProtectionSettings = { "Mode", "GameMode", "LockCs2", "SteamOnEgress", "PartPhone", "UseWithProtectionOff", "ProtectOnStart" };

    /// <summary>How much of the PC a mode sends through the phone: no phone, the servers in your list, the whole PC.</summary>
    public static int ModeCover(string mode) => mode switch { "home" => 0, "all" => 2, _ => 1 };

    /// <summary>
    /// The backup's value covers less than this PC's: a mode lower on <see cref="ModeCover"/> (Whole PC to servers only or to home),
    /// "Whole PC with CS2 open" (GameMode) off where it is on here, or any value <see cref="Weaker"/> calls weaker. Then this PC's stays.
    /// </summary>
    public static bool CoversLess(string key, JsonNode backup, JsonNode here)
    {
        if (Weaker(key, backup)) return true;
        static string Str(JsonNode n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        static bool True(JsonNode n) => n is JsonValue v && v.GetValueKind() == JsonValueKind.True;
        return key switch
        {
            "Mode" => here != null && ModeCover(Str(backup)) < ModeCover(Str(here)),
            "GameMode" => !True(backup) && True(here),
            _ => false,
        };
    }

    public const string SettingsFile = "settings.json", ServersFile = "servers.json", FlagsFile = "flags.json", AccountsFile = "accounts.json",
        CrosshairsFile = "configs/crosshairs.json", TemplatesFile = "profiles/templates.json", SnapshotsDir = "configs/snapshots", AvatarsDir = "profiles/avatars";
    static string DropsFile => WeeklyDrops.FileName;

    static readonly JsonSerializerOptions Opt = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    static readonly Regex SnapshotEntry = new(@"^configs/snapshots/(\d{1,3})/([a-z]+\.(?:vcfg|txt|json))$", RegexOptions.CultureInvariant);
    static readonly Regex AvatarEntry = new(@"^profiles/avatars/([A-Za-z0-9_-]{1,80}\.jpg)$", RegexOptions.CultureInvariant);

    static string Rel(string dataDir, string rel) => Path.Combine(dataDir, rel.Replace('/', Path.DirectorySeparatorChar));

    // ------------------------------------------------------------ Backup

    /// <summary>Makes the backup of <paramref name="dataDir"/> (SRT_Dados) and writes it to <paramref name="zipPath"/> by handle.</summary>
    public static List<BackupPart> Export(string dataDir, string zipPath, DateTime now) => Export(dataDir, zipPath, now, out _);

    /// <summary>As <see cref="Export(string, string, DateTime)"/>; <paramref name="snapshotsLeftOut"/>: the config snapshots past the limit a restore takes (their names).</summary>
    public static List<BackupPart> Export(string dataDir, string zipPath, DateTime now, out List<string> snapshotsLeftOut)
    {
        var bytes = Build(dataDir, now, out var parts, out snapshotsLeftOut);
        SafeFile.WriteExport(zipPath, bytes);
        return parts;
    }

    /// <summary>The most config snapshots one backup holds (a restore refuses more).</summary>
    public static int SnapshotLimit => MaxSnapshots;

    /// <summary>What a backup says when it left config snapshots out: how many, and the limit.</summary>
    public static string SnapshotsLeftOutText(int n) => Loc.F("Config snapshots left out, as a backup holds {0} at most: {1}.", MaxSnapshots, n);

    /// <summary>The Log's line for the same: how many, and the first names.</summary>
    public static string LeftOutLog(List<string> names) =>
        $"{Fmt.CountEn(names.Count, "config snapshot")} left out, as a backup holds {MaxSnapshots} at most ("
        + string.Join(", ", names.Take(5).Select(n => "\"" + n + "\"")) + (names.Count > 5 ? ", …" : "") + ").";

    /// <summary>
    /// The .zip in memory. Parts with nothing in them are left out. A backup the restore would refuse as too big (a file over 16 MiB,
    /// over 48 MiB in all, over 1000 files) isn't made: an IOException says so. <paramref name="avatarsFrom"/>: another folder with the
    /// templates' pictures, for a recovery folder (a restore never moves the pictures aside, so they are only in the data folder).
    /// </summary>
    public static byte[] Build(string dataDir, DateTime now, out List<BackupPart> parts, string avatarsFrom = null) => Build(dataDir, now, out parts, out _, avatarsFrom);

    /// <summary>
    /// As <see cref="Build(string, DateTime, out List{BackupPart}, string)"/>. <paramref name="snapshotsLeftOut"/>: the names of the config
    /// snapshots past <see cref="SnapshotLimit"/> (by folder name), which aren't in it: the caller says so, the backup isn't whole.
    /// </summary>
    public static byte[] Build(string dataDir, DateTime now, out List<BackupPart> parts, out List<string> snapshotsLeftOut, string avatarsFrom = null)
    {
        parts = new();
        var leftOut = snapshotsLeftOut = new();
        using var ms = new MemoryStream();
        // 1.2.0: each file's SHA-256 goes in the manifest (Sums), so the restore can tell a file that changed after the backup was made
        var sums = new JsonObject();
        long total = 0;
        var count = 0;
        static IOException TooBig() => new(Loc.T("This backup would be too big to restore. Remove some config snapshots or profile templates and try again."));
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string entry, byte[] data)
            {
                // The restore's own limits (ReadEntries, Inspect), so a backup made is one that restores
                if (data.Length > MaxEntry) throw new IOException(Loc.F("This backup would be too big to restore: {0} is over the limit.", entry));
                total += data.Length;
                if (total > MaxTotal || ++count > MaxEntries) throw TooBig();
                using var s = zip.CreateEntry(entry, CompressionLevel.Optimal).Open();
                s.Write(data);
                sums[entry] = Sha256(data);
            }
            void AddJson(string entry, object value) => Add(entry, new UTF8Encoding(false).GetBytes(value is JsonNode n ? n.ToJsonString(Opt) : JsonSerializer.Serialize(value, value.GetType(), Opt)));

            if (Store.PeekOrFail<JsonObject>(Rel(dataDir, SettingsFile)) is JsonObject s)
            {
                foreach (var k in SettingsLeftOut) RemoveKey(s, k);
                AddJson(SettingsFile, s);
                parts.Add(new("settings", Loc.T("Settings"), 1));
            }
            // Each text is cut to what a restore takes (Inspect): a note, label or name past it made the whole part come back "damaged"
            if (Store.PeekOrFail<List<ServerItem>>(Rel(dataDir, ServersFile)) is { } serverList && serverList.Where(x => x != null).ToList() is { Count: > 0 } servers)
            {
                foreach (var x in servers) x.Label = PlainText.Cut(x.Label, 200);
                AddJson(ServersFile, servers);
                parts.Add(new("servers", Loc.T("Servers"), servers.Count));
            }
            if (Store.PeekOrFail<List<PlayerFlag>>(Rel(dataDir, FlagsFile)) is { } flagList && flagList.Where(x => x != null && !string.IsNullOrWhiteSpace(x.Name)).ToList() is { Count: > 0 } flags)
            {
                foreach (var x in flags)
                {
                    x.Name = PlainText.Cut(x.Name, 200);
                    x.Label = PlainText.Cut(x.Label, 200);
                    x.Note = PlainText.Cut(x.Note, PlayerFlag.MaxNote);
                    foreach (var p in new[] { x.AddedOn, x.LastSeen }.Where(p => p != null)) p.Name = PlainText.Cut(p.Name, 200);
                }
                AddJson(FlagsFile, flags);
                parts.Add(new("flags", Loc.T("Player flags"), flags.Count));
            }
            if (Store.PeekOrFail<Dictionary<string, AccountMeta>>(Rel(dataDir, AccountsFile)) is { Count: > 0 } accounts)
            {
                foreach (var k in accounts.Where(kv => kv.Value == null).Select(kv => kv.Key).ToList()) accounts.Remove(k);
                foreach (var m in accounts.Values)
                {
                    ThisPcOnly(m);   // this PC's picture file and IPs; the public profile comes again
                    m.Note = PlainText.Cut(m.Note, MaxAccountNote);
                    m.Tags = PlainText.Cut(m.Tags, MaxAccountTags);
                }
                AddJson(AccountsFile, accounts);
                parts.Add(new("accounts", Loc.T("Account notes and tags"), accounts.Count));
            }
            if (Store.PeekOrFail<WeeklyDrops>(Rel(dataDir, DropsFile)) is { Accounts.Count: > 0 } drops)
            {
                AddJson(DropsFile, drops);
                parts.Add(new("drops", Loc.T("Weekly drops"), drops.Accounts.Count));
            }
            if (Store.PeekOrFail<List<SavedCrosshair>>(Rel(dataDir, CrosshairsFile)) is { Count: > 0 } xh)
            {
                foreach (var x in xh.Where(x => x != null)) x.From = null;   // the account it was taken from stays on this PC
                AddJson(CrosshairsFile, xh);
                parts.Add(new("crosshairs", Loc.T("Saved crosshairs"), xh.Count));
            }
            var snapRoot = Rel(dataDir, SnapshotsDir);
            if (Directory.Exists(snapRoot) && !Paths.IsLink(snapRoot))
            {
                var n = 0;
                foreach (var d in Directory.GetDirectories(snapRoot).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
                {
                    if (Paths.IsLink(d)) continue;
                    var meta = Store.PeekOrFail<CfgSnapshot>(Path.Combine(d, "snapshot.json"));
                    if (string.IsNullOrWhiteSpace(meta?.Name)) continue;
                    meta.Name = PlainText.Cut(meta.Name.Trim(), MaxSnapshotName).TrimEnd();
                    var files = new Dictionary<string, byte[]>();
                    foreach (var p in Enum.GetValues<CfgPart>())
                        if (ReadSmall(Path.Combine(d, Cs2Config.SnapshotFile(p)), MaxCfg) is byte[] b) files[Cs2Config.SnapshotFile(p)] = b;
                    if (files.Count == 0) continue;
                    // Past the limit a restore takes: left out, and named, never skipped without a word
                    if (n >= MaxSnapshots) { leftOut.Add(meta.Name); continue; }
                    n++;
                    AddJson($"{SnapshotsDir}/{n}/snapshot.json", new CfgSnapshot { Name = meta.Name, Created = meta.Created, Parts = meta.Parts ?? new() });
                    foreach (var (name, b) in files) Add($"{SnapshotsDir}/{n}/{name}", b);
                }
                if (n > 0) parts.Add(new("snapshots", Loc.T("Config snapshots"), n));
            }
            if (Store.PeekOrFail<List<ProfileTemplate>>(Rel(dataDir, TemplatesFile)) is { } templateList && templateList.Where(t => t != null && ProfileTemplate.GoodId(t.Id)).ToList() is { Count: > 0 } templates)
            {
                if (templates.Count > MaxTemplates) throw new IOException(TemplatesFullText());
                foreach (var t in templates)
                {
                    t.Title = PlainText.Cut(t.Title, 200);
                    t.Name = PlainText.Cut(t.Name, 200);
                    t.Summary = PlainText.Cut(t.Summary, 8000);
                }
                foreach (var t in templates.Where(t => t.Avatar != null))
                {
                    var good = AvatarEntry.IsMatch(AvatarsDir + "/" + t.Avatar);
                    var jpg = good ? ReadSmall(Rel(dataDir, AvatarsDir + "/" + t.Avatar), MaxAvatar) : null;
                    if (good && jpg == null && avatarsFrom != null) jpg = ReadSmall(Path.Combine(avatarsFrom, t.Avatar), MaxAvatar);
                    if (jpg != null && IsJpeg(jpg)) Add(AvatarsDir + "/" + t.Avatar, jpg);
                    else t.Avatar = null;
                }
                AddJson(TemplatesFile, templates);
                parts.Add(new("templates", Loc.T("Profile templates"), templates.Count));
            }
            AddJson(Manifest, new JsonObject
            {
                ["Kind"] = Kind, ["Format"] = Format, ["App"] = AppIds.Name + " " + AppInfo.Version, ["Created"] = DropReset.Utc(now),
                ["Parts"] = new JsonArray(parts.Select(p => (JsonNode)p.Id).ToArray()),
                ["Sums"] = sums,
            });
        }
        if (ms.Length > MaxTotal) throw TooBig();
        var bytes = ms.ToArray();
        // A backup made is one the restore takes: anything the cuts above missed is said now, not when the backup is needed
        // (one with nothing left once the restore drops what the app drops too, such as servers on port 0, is made as before)
        if (parts.Count > 0 && Inspect(new MemoryStream(bytes)).Problems.FirstOrDefault(p => p != EmptyText) is string problem)
            throw new IOException(Loc.F("This backup wouldn't restore, so it wasn't made: {0}", problem));
        return bytes;
    }

    /// <summary>The restore's limits for typed text and counts, which the places you type them in keep to as well.</summary>
    public const int MaxAccountNote = 4000, MaxAccountTags = 500, MaxSnapshotName = 80, MaxFlagText = 200;
    public static int TemplateLimit => MaxTemplates;
    static string EmptyText => Loc.T("The backup is empty.");
    public static string TemplatesFullText() => Loc.F("You have {0} profile templates, the most a backup holds. Delete some to add more.", MaxTemplates);

    /// <summary>
    /// Settings that came from outside this PC's admin-only data (a backup, the folder an install copies from): protection never comes
    /// down (a weaker value is left out: this PC's or the default stays, <see cref="Weaker"/>), the programs to open with CS2 come back
    /// off and never as admin, the automatic profile template is off, and updates installing by themselves aren't chosen. Every key in any case: the settings are read without case.
    /// Returns which protection settings were left out, how many programs were turned off, and whether the template was.
    /// </summary>
    public static (List<string> Kept, int OpenWith, bool Template, int Automations) Tame(JsonObject s)
    {
        var kept = new List<string>();
        foreach (var kv in s.ToList())
            if (ProtectionSettings.FirstOrDefault(k => k.Equals(kv.Key, StringComparison.OrdinalIgnoreCase)) is string pk && Weaker(pk, kv.Value))
            {
                s.Remove(kv.Key);
                kept.Add(pk);
            }
        var openWith = 0;
        if (s.FirstOrDefault(kv => kv.Key.Equals("OpenWithCs2", StringComparison.OrdinalIgnoreCase)).Value is JsonArray ow && ow.Count > 0)
        {
            openWith = ow.Count;
            // A program on another computer (\\server\share\x.exe) doesn't come at all: off, it would still be one click from running
            foreach (var item in ow.OfType<JsonObject>().ToList())
                if (item.FirstOrDefault(kv => kv.Key.Equals("Path", StringComparison.OrdinalIgnoreCase)).Value is JsonValue pv
                    && pv.TryGetValue<string>(out var exe) && ShellLaunch.IsNetworkPath(exe)) ow.Remove(item);
            foreach (var item in ow.OfType<JsonObject>())
            {
                RemoveKey(item, "Enabled");
                RemoveKey(item, "AsAdmin");
                item["Enabled"] = false;
                item["AsAdmin"] = false;
            }
        }
        var template = s.Any(kv => kv.Key.Equals("ProfileAutoTemplateId", StringComparison.OrdinalIgnoreCase) && kv.Value != null);
        RemoveKey(s, "ProfileAutoTemplateId");
        // A Play in from outside would offer a Back that writes its values as admin (the backup's restore keeps this PC's: SettingsLeftOut)
        RemoveKey(s, "PlayIn");
        RemoveKey(s, "Cs2RatedPops");
        // Updates installing by themselves is each person's own yes, on this PC: brought by a file, it would be a yes nobody gave. The app asks
        RemoveKey(s, "UpdateInstall");
        // The versions already said to this person: a made-up one would keep the notice of a new version quiet
        RemoveKey(s, "UpdateTold");
        RemoveKey(s, "UpdateToldByWindows");
        return (kept, openWith, template, AutomationsOff(s));
    }

    /// <summary>
    /// Automations come off and without your yes: a file someone else wrote could otherwise bring "Change IP &amp; rejoin" on and
    /// agreed, and the next kick would cut the connection and switch accounts with no question on this PC. The count that were on.
    /// </summary>
    public static int AutomationsOff(JsonObject s)
    {
        if (s.FirstOrDefault(kv => kv.Key.Equals("Automations", StringComparison.OrdinalIgnoreCase)).Value is not JsonArray list) return 0;
        var on = 0;
        foreach (var item in list.OfType<JsonObject>())
        {
            if (item.Any(kv => kv.Key.Equals("On", StringComparison.OrdinalIgnoreCase) && kv.Value is JsonValue v && v.GetValueKind() == JsonValueKind.True)) on++;
            RemoveKey(item, "On");
            RemoveKey(item, "Agreed");
            item["On"] = false;
            item["Agreed"] = false;
        }
        return on;
    }

    /// <summary>
    /// The settings.json an install copies from the old folder (one programs without admin rights can change): <see cref="Tame"/>d, and
    /// the answer to the usage stats asked again. One that doesn't read as settings (or has a name twice) is put aside as
    /// settings.json.broken-outside and the app starts from the defaults. Nothing happens when there is no file.
    /// </summary>
    public static void TameFile(string settingsPath)
    {
        if (!File.Exists(settingsPath)) return;
        if (TryJson(File.ReadAllBytes(settingsPath), out JsonObject s) && Store.TryParse<Settings>(s.ToJsonString(), out _))
        {
            Tame(s);
            var answered = Store.TryParse<Settings>(s.ToJsonString(), out var had) && had.StatsAccepted;
            RemoveKey(s, "StatsAccepted");
            RemoveKey(s, "StatsNotice");
            RemoveKey(s, "StatsAskAgain");
            // A copy that had answered is asked again, but it isn't a first start (no new install counted, What's new still shown)
            if (answered) s["StatsAskAgain"] = true;
            // Plain write: the install's copy is in its own new folder (admin only), and the installing copy writes nothing through Store
            File.WriteAllText(settingsPath, s.ToJsonString(Opt), new UTF8Encoding(false));
            return;
        }
        File.Move(settingsPath, settingsPath + AppIds.Files.BrokenMark + "outside", true);
    }

    /// <summary>
    /// What an account's notes keep that is this PC's or this connection's: the picture file, the public profile (it comes again), the
    /// last server joined and the public IP each server saw at a ban. Out of a backup, and out of an older backup when it is restored.
    /// </summary>
    static void ThisPcOnly(AccountMeta m)
    {
        m.AvatarPath = null;
        m.Profile = null;
        m.LastServer = null;
        m.LastServerName = null;
        m.LastServerAt = null;
        foreach (var b in (m.ServerBans ?? new()).Values.Where(b => b != null)) b.Ip = null;
    }

    static void RemoveKey(JsonObject o, string key)
    {
        foreach (var k in o.Select(kv => kv.Key).Where(k => k.Equals(key, StringComparison.OrdinalIgnoreCase)).ToList()) o.Remove(k);
    }

    /// <summary>
    /// A file of the data folder, not a link and not over <paramref name="max"/> bytes; null otherwise. One that is there and can't be
    /// read (locked for more than about 2 s, no access) stops the backup: left out, the backup would still look whole.
    /// </summary>
    static byte[] ReadSmall(string path, long max)
    {
        for (var i = 0; ; i++)
        {
            try
            {
                if (!File.Exists(path) || Paths.IsLink(path)) return null;
                var fi = new FileInfo(path);
                return fi.Length > max ? null : File.ReadAllBytes(path);
            }
            catch (IOException) when (i < 20) { Thread.Sleep(100); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new IOException(Loc.F("Couldn't read {0}. Close any program that has it open and try again.", Path.GetFileName(path)), ex);
            }
        }
    }

    static bool IsJpeg(byte[] b) => b.Length > 4 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF;

    // ------------------------------------------------------------ Read and check

    /// <summary>Reads and checks a backup file (by handle: it is usually in Downloads or on the Desktop). Writes nothing.</summary>
    public static BackupPlan Inspect(string zipPath)
    {
        try
        {
            using var fs = SafeFile.OpenRead(zipPath);
            if (fs.Length > MaxTotal) return Refused(Loc.T("That file is too big for a Pickroute backup."));
            using var ms = new MemoryStream();
            fs.CopyTo(ms);
            ms.Position = 0;
            return Inspect(ms);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Refused(Loc.F("Couldn't read the file ({0}).", ex.Message)); }
    }

    static BackupPlan Refused(string why) { var p = new BackupPlan(); p.Problems.Add(why); return p; }

    /// <param name="ours">This PC's own recovery copy (Undo last restore, from the admin-only data folder): checked the same, but the
    /// settings come back as they were, with no defence against someone else's file (<see cref="Tame"/>, Discord's links).</param>
    public static BackupPlan Inspect(Stream zipStream, bool ours = false)
    {
        Dictionary<string, byte[]> entries;
        try { entries = ReadEntries(zipStream, out var why); if (why != null) return Refused(why); }
        catch (InvalidDataException) { return Refused(Loc.T("This isn't a Pickroute backup.")); }

        if (!entries.TryGetValue(Manifest, out var mf) || !TryJson(mf, out JsonObject manifest)
            || manifest["Kind"] is not JsonValue kindValue || !kindValue.TryGetValue<string>(out var kind) || kind != Kind)
            return Refused(Loc.T("This isn't a Pickroute backup."));
        int format;
        try { format = manifest["Format"]?.GetValue<int>() ?? 0; } catch (Exception ex) when (ex is FormatException or InvalidOperationException) { format = 0; }
        if (format > Format) return Refused(Loc.T("This backup was made by a newer version of Pickroute: update the app first."));
        if (format < 1) return Refused(Loc.T("This isn't a Pickroute backup."));
        DateTime? created = null;
        try { created = manifest["Created"]?.GetValue<DateTime>(); } catch (Exception ex) when (ex is FormatException or InvalidOperationException) { }
        string app = null;
        try { app = manifest["App"]?.GetValue<string>(); } catch (Exception ex) when (ex is FormatException or InvalidOperationException) { }
        var plan = new BackupPlan { Created = created, App = NoticeCenter.Clean(app) is string a && a.Length <= 60 ? a : null, Ours = ours };

        void Damaged(string name) => plan.Problems.Add(Loc.F("{0} in the backup is damaged.", name));

        // Every file must be one a backup has
        foreach (var name in entries.Keys)
            if (!(name is Manifest or SettingsFile or ServersFile or FlagsFile or AccountsFile or CrosshairsFile or TemplatesFile || name == DropsFile
                  || SnapshotEntry.IsMatch(name) || AvatarEntry.IsMatch(name)))
                plan.Problems.Add(Loc.F("The backup has a file a backup never has: {0}.", NoticeCenter.Clean(name)));
        if (plan.Problems.Count > 0) return plan;
        if (SumsProblem(manifest, entries) is string bad) { plan.Problems.Add(bad); return plan; }

        if (entries.TryGetValue(SettingsFile, out var sb))
        {
            JsonObject s = null;
            if (TryJson(sb, out s)) foreach (var k in SettingsLeftOut) RemoveKey(s, k);   // before anything reads it: a key in it is never opened
            var valid = s != null && Store.TryParse<Settings>(s.ToJsonString(), out _);
            // Your own copy from before a restore: what you had on (the automations you agreed to, No phone, Discord's buttons) comes back on
            if (valid && ours)
            {
                plan.Settings = s;
                plan.Parts.Add(new("settings", Loc.T("Settings"), 1));
            }
            else if (valid)
            {
                var (kept, openWith, template, automations) = Tame(s);
                plan.KeptHere.AddRange(kept);
                // ProtectOnStart off is in almost every backup (it starts off): kept without a line of its own
                if (plan.KeptHere.Any(k => k != "ProtectOnStart")) plan.ComesBackOff.Add(Loc.T("Protection settings: they stay as they are on this PC"));
                if (openWith > 0) plan.ComesBackOff.Add(Loc.F("Programs to open with CS2 ({0}): off, and none as admin", openWith));
                if (template) plan.ComesBackOff.Add(Loc.T("Apply a template to new accounts: off"));
                if (automations > 0) plan.ComesBackOff.Add(Loc.F("Automations ({0}): off, turn them on again here", automations));
                // Discord would show someone else's lines on your profile: it comes back off. Their links, their application and what they
                // shared don't come at all (a link or a name on your profile is yours to put there)
                if (s.Any(kv => kv.Key.Equals("DiscordPresence", StringComparison.OrdinalIgnoreCase) && kv.Value is JsonValue v && v.GetValueKind() == JsonValueKind.True))
                {
                    RemoveKey(s, "DiscordPresence");
                    plan.ComesBackOff.Add(Loc.T("Show CS2 on Discord: off"));
                }
                // The same for each saved look: their image links come no more than their buttons
                var looks = new List<JsonObject>();
                if (s.FirstOrDefault(kv => kv.Key.Equals("DiscordLook", StringComparison.OrdinalIgnoreCase)).Value is JsonObject look) looks.Add(look);
                if (s.FirstOrDefault(kv => kv.Key.Equals("DiscordProfiles", StringComparison.OrdinalIgnoreCase)).Value is JsonArray profiles)
                    looks.AddRange(profiles.OfType<JsonObject>().Select(p => p.FirstOrDefault(kv => kv.Key.Equals("Look", StringComparison.OrdinalIgnoreCase)).Value).OfType<JsonObject>());
                var had = false;
                foreach (var l in looks)
                {
                    had |= DiscordNotRestored.Any(k => l.Any(kv => kv.Key.Equals(k, StringComparison.OrdinalIgnoreCase)
                        && kv.Value is not null && !(kv.Value is JsonValue jv && jv.GetValueKind() is JsonValueKind.False) && !(kv.Value is JsonArray { Count: 0 })));
                    foreach (var k in DiscordNotRestored) RemoveKey(l, k);
                }
                if (had) plan.ComesBackOff.Add(Loc.T("Discord's buttons, image links, own Application ID and shared map and server: not restored"));
                plan.Settings = s;
                plan.Parts.Add(new("settings", Loc.T("Settings"), 1));
            }
            else Damaged(SettingsFile);
        }
        Typed<List<ServerItem>>(ServersFile, "servers", Loc.T("Servers"), l => l.Count <= MaxRows && l.All(x => x != null && Text(x.Ip, 255, false) && x.Port is >= 0 and <= 65535 && Text(x.Label, 200)), l => l.Count);
        // Only the servers the list keeps when the app opens (ServerAddress.Kept): the question counted ones the new copy then dropped
        // (port 0, a local address, twice), and a list with none left replaced yours with an empty one
        if (plan.Json.TryGetValue(ServersFile, out var sv) && sv is List<ServerItem> all)
        {
            var kept = ServerAddress.Kept(all);
            var at = plan.Parts.FindIndex(p => p.Id == "servers");
            if (kept.Count > 0) { plan.Json[ServersFile] = kept; plan.Parts[at] = new("servers", Loc.T("Servers"), kept.Count); }
            else { plan.Json.Remove(ServersFile); plan.Parts.RemoveAt(at); }
        }
        Typed<List<PlayerFlag>>(FlagsFile, "flags", Loc.T("Player flags"), l => l.Count <= MaxRows && l.All(x => x != null && Text(x.Name, MaxFlagText, false) && Text(x.Label, MaxFlagText) && (x.SteamId == null || SteamIds.IsId64(x.SteamId))
            && Text(x.Note, PlayerFlag.MaxNote) && FlagPlaceOk(x.AddedOn) && FlagPlaceOk(x.LastSeen)), l => l.Count);
        Typed<Dictionary<string, AccountMeta>>(AccountsFile, "accounts", Loc.T("Account notes and tags"), d => d.Count <= MaxAccounts && d.All(kv => SteamIds.IsId64(kv.Key) && kv.Value != null && Text(kv.Value.Note, MaxAccountNote) && Text(kv.Value.Tags, MaxAccountTags)), d =>
        {
            foreach (var m in d.Values) ThisPcOnly(m);
            return d.Count;
        });
        Typed<WeeklyDrops>(DropsFile, "drops", Loc.T("Weekly drops"), w => w.Accounts != null && w.Accounts.Count <= WeeklyDrops.MaxAccounts && w.Accounts.All(kv => SteamIds.IsId64(kv.Key) && kv.Value != null), w => w.Accounts.Count);
        // A name from someone else's backup loses the marks that turn text around or hide it (one name shown, another kept), and a
        // name with nothing left once they are gone is damaged
        Typed<List<SavedCrosshair>>(CrosshairsFile, "crosshairs", Loc.T("Saved crosshairs"), l => l.Count <= CrosshairLibrary.MaxItems && l.All(x => x != null && Text(PlainText.Strip(x.Name)?.Trim(), CrosshairLibrary.MaxName, false) && CrosshairCode.TryDecode(x.Code, out _)), l =>
        {
            foreach (var x in l) { x.From = null; x.Name = PlainText.Strip(x.Name).Trim(); }
            return l.Count;
        });
        Typed<List<ProfileTemplate>>(TemplatesFile, "templates", Loc.T("Profile templates"), l => l.Count <= MaxTemplates && l.All(t => t != null && ProfileTemplate.GoodId(t.Id) && Text(t.Title, 200) && Text(t.Name, 200) && Text(t.Summary, 8000)
            && (t.Avatar == null || AvatarEntry.IsMatch(AvatarsDir + "/" + t.Avatar) && entries.ContainsKey(AvatarsDir + "/" + t.Avatar))), l => l.Count);

        // Snapshots: a numbered folder each, with its name in snapshot.json and at least one config file that reads as one
        foreach (var g in entries.Keys.Select(k => SnapshotEntry.Match(k)).Where(m => m.Success).GroupBy(m => m.Groups[1].Value))
        {
            var files = g.ToDictionary(m => m.Groups[2].Value, m => entries[m.Value]);
            if (!files.TryGetValue("snapshot.json", out var metaBytes) || !TryJson(metaBytes, out JsonObject _) || !Store.TryParse<CfgSnapshot>(Encoding.UTF8.GetString(metaBytes), out var meta)
                || string.IsNullOrWhiteSpace(meta.Name) || meta.Name.Length > MaxSnapshotName)
            { Damaged($"{SnapshotsDir}/{g.Key}"); continue; }
            var set = new Dictionary<CfgPart, string>();
            foreach (var (name, b) in files.Where(f => f.Key != "snapshot.json"))
            {
                var part = Enum.GetValues<CfgPart>().Cast<CfgPart?>().FirstOrDefault(p => Cs2Config.SnapshotFile(p.Value) == name);
                if (part == null || b.Length > MaxCfg) { Damaged($"{SnapshotsDir}/{g.Key}/{name}"); continue; }
                var text = Encoding.UTF8.GetString(b);
                try { if (Vcfg.Parse(text).Items.Count == 0) { Damaged($"{SnapshotsDir}/{g.Key}/{name}"); continue; } }
                catch (Exception ex) when (ex is InvalidDataException or FormatException or InvalidOperationException) { Damaged($"{SnapshotsDir}/{g.Key}/{name}"); continue; }
                set[part.Value] = text;
            }
            if (set.Count == 0) { Damaged($"{SnapshotsDir}/{g.Key}"); continue; }
            plan.Snapshots.Add((NoticeCenter.Clean(meta.Name), set));
        }
        if (plan.Snapshots.Count > MaxSnapshots) plan.Problems.Add(Loc.F("{0} in the backup is too big.", SnapshotsDir));
        if (plan.Snapshots.Count > 0) plan.Parts.Add(new("snapshots", Loc.T("Config snapshots"), plan.Snapshots.Count));

        // Pictures: only the templates' own, each a JPEG under the limit
        foreach (var (name, b) in entries.Where(e => AvatarEntry.IsMatch(e.Key)))
        {
            if (b.Length > MaxAvatar || !IsJpeg(b)) { Damaged(name); continue; }
            plan.Avatars[AvatarEntry.Match(name).Groups[1].Value] = b;
        }

        if (plan.Problems.Count == 0 && plan.Parts.Count == 0) plan.Problems.Add(EmptyText);
        return plan;

        void Typed<T>(string file, string id, string title, Func<T, bool> good, Func<T, int> count) where T : class
        {
            if (!entries.TryGetValue(file, out var b)) return;
            if (!TryJson(b, out JsonNode _) || !Store.TryParse<T>(Encoding.UTF8.GetString(b), out var v) || !good(v)) { Damaged(file); return; }
            plan.Parts.Add(new(id, title, count(v)));
            plan.Json[file] = v;
        }
    }

    /// <summary>Where a flag was flagged or last seen: none, or a plain IPv4:port with a name of up to 200 characters.</summary>
    internal static bool FlagPlaceOk(FlagPlace p) => p == null || PlayerMatch.ServerKey(p.Server) == p.Server && p.Server != null && Text(p.Name, 200);

    /// <summary>Null, or a string under <paramref name="max"/> characters (and not empty when <paramref name="allowEmpty"/> is false). Share codes check with it too.</summary>
    internal static bool Text(string s, int max, bool allowEmpty = true) => s == null ? allowEmpty : s.Length <= max && (allowEmpty || s.Trim().Length > 0);

    /// <summary>JSON from bytes, at most 32 deep, or false. Share codes (<see cref="ShareCode"/>) read with it too.</summary>
    internal static bool TryJson<T>(byte[] b, out T node) where T : JsonNode
    {
        node = null;
        try
        {
            var text = Encoding.UTF8.GetString(b).TrimStart('﻿');
            var options = new JsonDocumentOptions { MaxDepth = 32 };
            // A name twice in one object, in any case ("Enabled" and "enabled"): the typed reading takes the last, the checks the first.
            // Refused here, as damaged, never left to throw later.
            using (var doc = JsonDocument.Parse(text, options)) if (!NoTwins(doc.RootElement)) return false;
            node = JsonNode.Parse(text, documentOptions: options) as T;
            return node != null;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException) { return false; }
    }

    /// <summary>No object anywhere in <paramref name="e"/> has a name twice, without case.</summary>
    static bool NoTwins(JsonElement e)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in e.EnumerateObject())
                    if (!names.Add(p.Name) || !NoTwins(p.Value)) return false;
                return true;
            case JsonValueKind.Array:
                foreach (var x in e.EnumerateArray()) if (!NoTwins(x)) return false;
                return true;
            default:
                return true;
        }
    }

    /// <summary>
    /// Every file of the .zip, each read up to its limit whatever the .zip says its size is. A name twice, a folder trick ("..", a drive,
    /// a backslash), too many files or too many bytes: <paramref name="why"/> says so and nothing is kept.
    /// </summary>
    /// <summary>A file's SHA-256, in lower-case hex.</summary>
    public static string Sha256(byte[] data) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data)).ToLowerInvariant();

    /// <summary>
    /// 1.2.0. The manifest's checksums (Sums), when it has them: every file but the manifest is listed, each listed file is there, and
    /// each one's SHA-256 matches. A backup from before 1.2.0 has none and is read as before. Null when all is well, else why not.
    /// </summary>
    public static string SumsProblem(JsonObject manifest, IReadOnlyDictionary<string, byte[]> entries)
    {
        if (manifest["Sums"] is null) return null;
        if (manifest["Sums"] is not JsonObject sums) return Loc.T("The backup's list of checksums is damaged.");
        foreach (var (name, data) in entries)
        {
            if (name == Manifest) continue;
            if (sums[name] is not JsonValue v || !v.TryGetValue<string>(out var want)) return Loc.F("{0} in the backup has no checksum: it was added after the backup was made.", NoticeCenter.Clean(name));
            if (!string.Equals(want, Sha256(data), StringComparison.OrdinalIgnoreCase)) return Loc.F("{0} in the backup doesn't match its checksum: it changed after the backup was made.", NoticeCenter.Clean(name));
        }
        foreach (var kv in sums)
            if (!entries.ContainsKey(kv.Key)) return Loc.F("{0} is missing from the backup.", NoticeCenter.Clean(kv.Key));
        return null;
    }

    static Dictionary<string, byte[]> ReadEntries(Stream zipStream, out string why)
    {
        why = null;
        var all = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        using var zip = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: true);
        if (zip.Entries.Count > MaxEntries) { why = Loc.T("That file is too big for a Pickroute backup."); return null; }
        long total = 0;
        foreach (var e in zip.Entries)
        {
            var name = e.FullName;
            if (name.EndsWith('/')) continue;   // a folder entry
            if (name.Contains('\\') || name.Contains("..") || name.StartsWith('/') || name.Contains(':') || name.Any(char.IsControl))
            { why = Loc.F("The backup has a file a backup never has: {0}.", NoticeCenter.Clean(name)); return null; }
            if (all.ContainsKey(name)) { why = Loc.F("{0} is in the backup twice.", name); return null; }
            var limit = Math.Min(MaxEntry, MaxTotal - total);
            using var s = e.Open();
            var buf = new MemoryStream();
            var chunk = new byte[81920];
            int n;
            while ((n = s.Read(chunk, 0, chunk.Length)) > 0)
            {
                buf.Write(chunk, 0, n);
                if (buf.Length > limit) { why = Loc.F("{0} in the backup is too big.", name); return null; }
            }
            total += buf.Length;
            all[name] = buf.ToArray();
        }
        return all;
    }

    // ------------------------------------------------------------ Restore

    /// <summary>
    /// Writes a checked backup into <paramref name="dataDir"/>. Each part replaces what is there; what it replaces moves first to
    /// SRT_Dados\before-restore-date (returned). Parts not in the backup stay as they are. If a write fails, what was written goes and what
    /// moved comes back. The app must restart right after (the window still holds the old settings and would save them over).
    /// </summary>
    public static string Restore(BackupPlan plan, string dataDir, DateTime now)
    {
        if (plan == null || !plan.Ok) throw new InvalidOperationException("the backup didn't pass its checks");
        var aside = Path.Combine(dataDir, AsideFolder + Paths.Stamp(now, "yyyyMMdd-HHmmss"));
        for (var i = 2; Directory.Exists(aside); i++) aside = Path.Combine(dataDir, $"{AsideFolder}{Paths.Stamp(now, "yyyyMMdd-HHmmss")}-{i}");
        var moved = new List<(string From, string To)>();
        var written = new List<string>();

        // A folder the restore makes, with each parent it makes on the way, goes too if the restore stops: left there, a snapshots
        // folder made again kept the one moved aside from coming back
        void MakeDir(string dir)
        {
            var made = new List<string>();
            for (var d = dir; d != null && !Directory.Exists(d); d = Path.GetDirectoryName(d)) made.Add(d);
            Directory.CreateDirectory(dir);
            for (var i = made.Count - 1; i >= 0; i--) written.Add(made[i]);
        }

        // What the restore writes where there was nothing: listed in the recovery folder, so Undo last restore takes it away again
        var added = new List<string>();

        void MoveAside(string rel, bool writes = true)
        {
            var from = Rel(dataDir, rel);
            if (!File.Exists(from) && !Directory.Exists(from)) { if (writes) added.Add(rel); return; }
            if (Paths.IsLink(from)) throw new IOException(rel + " is a link, so nothing is written through it.");
            var to = Rel(aside, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            if (Directory.Exists(from)) Directory.Move(from, to); else File.Move(from, to);
            moved.Add((from, to));
        }

        var held = Store.HeldSaves;
        try
        {
            // 1. What each part replaces goes aside (and the settings this PC keeps are read before)
            JsonObject current = plan.Settings != null ? Store.PeekOrFail<JsonObject>(Rel(dataDir, SettingsFile)) : null;
            if (plan.Settings != null) MoveAside(SettingsFile);
            foreach (var rel in plan.Json.Keys) MoveAside(rel);
            if (plan.Snapshots.Count > 0) MoveAside(SnapshotsDir);
            foreach (var rel in plan.Absent) MoveAside(rel, writes: false);

            // 2. The settings: the backup's, with what this PC keeps (the key, the home IP, …) from the ones before
            if (plan.Settings != null)
            {
                var s = (JsonObject)plan.Settings.DeepClone();
                // A protection setting the backup doesn't have stays as it is here too: missing, it would come back as the default
                // (ProtectOnStart off), which can be weaker than this PC's
                var missing = ProtectionSettings.Where(p => !s.Any(kv => kv.Key.Equals(p, StringComparison.OrdinalIgnoreCase)));
                // One that covers less than here (Whole PC in the backup as servers only, CS2's whole PC off) stays as it is here
                JsonNode Of(JsonObject o, string k) => o?.FirstOrDefault(kv => kv.Key.Equals(k, StringComparison.OrdinalIgnoreCase)).Value;
                // Not for Undo last restore: your own copy puts back what you had, No phone and the phone part off included (with CS2
                // closed; with it open, the match stays protected)
                var less = ProtectionSettings.Where(p => (!plan.Ours || plan.KeepsCover) && current != null && CoversLess(p, Of(s, p), Of(current, p)));
                foreach (var k in SettingsLeftOut.Concat(plan.KeptHere).Concat(missing).Concat(less).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
                    if (current?.FirstOrDefault(kv => kv.Key.Equals(k, StringComparison.OrdinalIgnoreCase)) is { Key: not null } kv)
                        s[kv.Key] = kv.Value?.DeepClone();
                var path = Paths.NoLink(Rel(dataDir, SettingsFile), dataDir);
                written.Add(path);
                Store.Save(path, s);
            }
            foreach (var (rel, value) in plan.Json)
            {
                var path = Paths.NoLink(Rel(dataDir, rel), dataDir);
                MakeDir(Path.GetDirectoryName(path)!);
                written.Add(path);
                Store.Save(path, value);
            }
            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, files) in plan.Snapshots)
            {
                var folder = FolderName(name, taken);
                var dir = Paths.NoLink(Path.Combine(Rel(dataDir, SnapshotsDir), folder), dataDir);
                MakeDir(dir);
                foreach (var (part, text) in files) SafeFile.Write(Path.Combine(dir, Cs2Config.SnapshotFile(part)), new UTF8Encoding(false).GetBytes(Cs2Config.Crlf(text)));
                Store.Save(Path.Combine(dir, "snapshot.json"), new CfgSnapshot { Name = name, Created = now, From = "backup", Parts = files.Keys.Select(p => p.ToString()).ToList() });
            }
            if (plan.Avatars.Count > 0)
            {
                var avatars = Paths.NoLink(Rel(dataDir, AvatarsDir), dataDir);
                MakeDir(avatars);
                foreach (var (name, jpg) in plan.Avatars)
                {
                    var path = Path.Combine(avatars, name);
                    if (File.Exists(path)) continue;   // a picture is named by its template and the time: the same name is the same picture
                    written.Add(path);
                    SafeFile.Write(path, jpg);
                }
            }
            if (added.Count > 0)
            {
                MakeDir(aside);
                var list = Path.Combine(aside, AddedFile);
                written.Add(list);
                Store.Save(list, added);
            }
            // A file that couldn't be opened when the app started is never written over (Store.Save skips it without a word):
            // the restore would say done with that file gone, so it is undone instead
            if (Store.HeldSaves != held) throw new IOException("a settings file couldn't be opened when the app started, so it can't be written now. Restart the app and restore again.");
            return Directory.Exists(aside) ? aside : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // Put it back as it was: the files and folders written go, the ones moved come back, each one checked
            foreach (var w in Enumerable.Reverse(written))
                try { if (Directory.Exists(w)) Directory.Delete(w, true); else if (File.Exists(w)) File.Delete(w); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            var notBack = PutBack(moved);
            if (notBack.Count > 0)
            {
                Log.Error($"Restore stopped ({ex.Message}) and {string.Join(", ", notBack.Select(Path.GetFileName))} couldn't be put back: they are in {Path.GetFileName(aside)}.");
                throw new RestoreNotUndoneException(aside, ex);
            }
            // Only empty folders are left there: an empty recovery copy would be offered as Undo last restore
            try { if (Directory.Exists(aside) && !Directory.EnumerateFiles(aside, "*", SearchOption.AllDirectories).Any()) Directory.Delete(aside, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            Log.Warn("Restore stopped and nothing changed: " + ex.Message);
            throw;
        }
    }

    /// <summary>
    /// What a restore moved aside goes back where it was, newest first. An empty folder in the way (made after the move) goes first.
    /// Each one is checked after: back in its place and no longer aside. Returns the places that didn't get theirs back.
    /// </summary>
    public static List<string> PutBack(IEnumerable<(string From, string To)> moved)
    {
        var notBack = new List<string>();
        foreach (var (from, to) in moved.Reverse())
        {
            try
            {
                if (Directory.Exists(to))
                {
                    if (Directory.Exists(from) && !Directory.EnumerateFileSystemEntries(from).Any()) Directory.Delete(from);
                    Directory.Move(to, from);
                }
                else File.Move(to, from, true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            if (!(File.Exists(from) || Directory.Exists(from)) || File.Exists(to) || Directory.Exists(to)) notBack.Add(from);
        }
        return notBack;
    }

    /// <summary>The list, in a recovery folder, of what that restore added where there was nothing (places in the data folder).</summary>
    public const string AddedFile = "restore-added.json";

    /// <summary>
    /// Undo last restore: the recovery folder <paramref name="asideName"/> of <paramref name="dataDir"/> read and checked as a backup,
    /// plus what that restore added where there was nothing (<see cref="AddedFile"/>), which moves aside again so it is as before. The
    /// profile templates keep their pictures. <paramref name="cs2Open"/>: CS2 is open, so protection settings that would cover less
    /// than now stay as they are (<see cref="BackupPlan.KeepsCover"/>), and the question says so.
    /// </summary>
    public static BackupPlan UndoPlan(string dataDir, string asideName, DateTime now, bool cs2Open = false)
    {
        var aside = Path.Combine(dataDir, asideName);
        // The templates' pictures stay in the data folder through a restore: read from there, the templates come back with them
        var bytes = Build(aside, now, out var parts, out var leftOut, avatarsFrom: Rel(dataDir, AvatarsDir));
        var plan = parts.Count > 0 ? Inspect(new MemoryStream(bytes), ours: true) : new BackupPlan { Ours = true };
        // With CS2 open, No phone, Game only for Whole PC, CS2 not locked or Steam not through the phone would move the match to the home
        // connection: those stay as they are now, as for any backup, and the question lists them the same way
        if (cs2Open && plan.Settings != null)
        {
            plan.KeepsCover = true;
            static JsonNode Of(JsonObject o, string k) => o?.FirstOrDefault(kv => kv.Key.Equals(k, StringComparison.OrdinalIgnoreCase)).Value;
            var current = Store.PeekOrFail<JsonObject>(Rel(dataDir, SettingsFile));
            plan.KeptHere.AddRange(ProtectionSettings.Where(p => current != null && CoversLess(p, Of(plan.Settings, p), Of(current, p))));
            if (plan.KeptHere.Any(k => k != "ProtectOnStart")) plan.ComesBackOff.Add(Loc.T("Protection settings: they stay as they are on this PC"));
        }
        // Past the limit a restore takes, some snapshots don't come back: they stay in the recovery folder, and the question says so
        if (leftOut.Count > 0)
        {
            plan.SnapshotsLeftOut.AddRange(leftOut);
            plan.SnapshotsLeftIn = asideName;
        }
        // A list that was there and empty (servers.json with "[]") isn't in a backup, so the restored one stayed: it comes back empty.
        // A snapshots folder with none in it the same way: the restored snapshots move aside.
        void WasEmpty<T>(string rel, string id, Func<T, int> count) where T : class
        {
            if (plan.Json.ContainsKey(rel) || !File.Exists(Rel(aside, rel)) || Store.PeekOrFail<T>(Rel(aside, rel)) is not T v || count(v) != 0) return;
            plan.Json[rel] = v;
            plan.Parts.Add(new(id, PartTitle(rel), 0));
        }
        WasEmpty<List<ServerItem>>(ServersFile, "servers", l => l.Count);
        WasEmpty<List<PlayerFlag>>(FlagsFile, "flags", l => l.Count);
        WasEmpty<Dictionary<string, AccountMeta>>(AccountsFile, "accounts", d => d.Count);
        WasEmpty<WeeklyDrops>(DropsFile, "drops", w => w.Accounts?.Count ?? 0);
        WasEmpty<List<SavedCrosshair>>(CrosshairsFile, "crosshairs", l => l.Count);
        WasEmpty<List<ProfileTemplate>>(TemplatesFile, "templates", l => l.Count);
        if (plan.Snapshots.Count == 0 && Directory.Exists(Rel(aside, SnapshotsDir)) && Directory.Exists(Rel(dataDir, SnapshotsDir)))
        {
            plan.Absent.Add(SnapshotsDir);
            plan.TakenAway.Add(PartTitle(SnapshotsDir));
        }
        foreach (var rel in (Store.PeekOrFail<List<string>>(Path.Combine(aside, AddedFile)) ?? new()).Distinct())
        {
            if (PartTitle(rel) is not string title || plan.Json.ContainsKey(rel) || rel == SettingsFile && plan.Settings != null
                || rel == SnapshotsDir && plan.Snapshots.Count > 0 || plan.Absent.Contains(rel) || !File.Exists(Rel(dataDir, rel)) && !Directory.Exists(Rel(dataDir, rel))) continue;
            plan.Absent.Add(rel);
            plan.TakenAway.Add(title);
        }
        if (plan.Parts.Count == 0 && plan.Absent.Count == 0 && plan.Problems.Count == 0) plan.Problems.Add(EmptyText);
        return plan;
    }

    /// <summary>A part's name by its place in the data folder; null for any other place.</summary>
    static string PartTitle(string rel) => rel switch
    {
        SettingsFile => Loc.T("Settings"),
        ServersFile => Loc.T("Servers"),
        FlagsFile => Loc.T("Player flags"),
        AccountsFile => Loc.T("Account notes and tags"),
        CrosshairsFile => Loc.T("Saved crosshairs"),
        TemplatesFile => Loc.T("Profile templates"),
        SnapshotsDir => Loc.T("Config snapshots"),
        _ when rel == DropsFile => Loc.T("Weekly drops"),
        _ => null,
    };

    /// <summary>A snapshot's folder: its name with only letters, digits, space, - _ . (as the Configs page makes them), not taken yet.</summary>
    static string FolderName(string name, HashSet<string> taken)
    {
        var n = new string((name ?? "").Trim().Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.' ? c : '_').ToArray()).Trim(' ', '.');
        if (n.Length > 36) n = n[..36].TrimEnd(' ', '.');
        if (n.Length == 0 || IsDeviceName(n)) n = "Snapshot";
        var f = n;
        for (var i = 2; !taken.Add(f); i++) f = $"{n}-{i}";
        return f;
    }

    static bool IsDeviceName(string n) => Regex.IsMatch(n.Split('.')[0].Trim(), @"^(CON|PRN|AUX|NUL|COM\d|LPT\d)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The file name offered when saving, with the time so two backups of a day don't take each other's name: "Pickroute-backup-2026-12-04_1432.zip".</summary>
    // ------------------------------------------------------------ Automatic backups (1.2.0)

    /// <summary>The folder in SRT_Dados the automatic backups go to.</summary>
    public const string AutoFolder = "backups";
    /// <summary>How many automatic backups are kept: the oldest go when there are more.</summary>
    public const int AutoKeep = 5;
    public static readonly TimeSpan AutoEvery = TimeSpan.FromDays(7);
    static readonly Regex AutoFile = new(@"^Pickroute-auto-\d{4}-\d{2}-\d{2}_\d{4}\.zip$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>
    /// An automatic backup is due: the switch is on and the last one is a week old, or there is none, or its time is in the future
    /// (the clock went back).
    /// </summary>
    public static bool AutoDue(bool on, DateTime? last, DateTime now) => on && (last is not DateTime l || now - l >= AutoEvery || l > now.AddDays(1));

    /// <summary>An automatic backup's file name: Pickroute-auto-2026-12-05_1432.zip (sorts by time).</summary>
    public static string AutoName(DateTime now) => $"{AppIds.Name}-auto-{Paths.Stamp(now, "yyyy-MM-dd_HHmm")}.zip";

    /// <summary>
    /// Makes an automatic backup in <paramref name="dataDir"/>\backups, then keeps only the newest <see cref="AutoKeep"/>. Returns its
    /// path. Refuses a backups folder that is a link (it would write somewhere else).
    /// </summary>
    public static string AutoBackup(string dataDir, DateTime now)
    {
        var dir = Path.Combine(dataDir, AutoFolder);
        if (Paths.IsLink(dir)) throw new IOException("The backups folder is a link.");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, AutoName(now));
        Export(dataDir, path, now, out var leftOut);
        if (leftOut.Count > 0) Log.WarnOnce("auto-backup-snapshots", "Automatic backup: " + LeftOutLog(leftOut));
        AutoPrune(dir, AutoKeep, path);
        return path;
    }

    /// <summary>
    /// The automatic backups of <paramref name="dir"/> past the newest <paramref name="keep"/> are deleted (only files named as one,
    /// never a link or anything else in the folder), never <paramref name="justMade"/>, the one written right before. Returns the names deleted.
    /// </summary>
    public static List<string> AutoPrune(string dir, int keep, string justMade = null)
    {
        var gone = new List<string>();
        if (!Directory.Exists(dir) || Paths.IsLink(dir)) return gone;
        var autos = Paths.NewestFirst(Directory.GetFiles(dir).Where(f => AutoFile.IsMatch(Path.GetFileName(f)) && !Paths.IsLink(f)), justMade: justMade);
        foreach (var f in autos.Skip(Math.Max(0, keep)))
            try { File.Delete(f); gone.Add(Path.GetFileName(f)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return gone;
    }

    public static string SuggestedName(DateTime now) => $"{AppIds.Name}-backup-{Paths.Stamp(now, "yyyy-MM-dd_HHmm")}.zip";
}
