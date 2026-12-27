using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace SRT.Core;

/// <summary>
/// "Save bug report" (Log page): a .zip with what a bug report needs. The Steam Web API key and the home IP are
/// left out, and Steam's own logs have the external address covered, so the zip can be posted after a look.
/// </summary>
public static class Report
{
    public const long TailBytes = 5 * 1024 * 1024;
    static readonly Regex ExternalAddr = new(@"external address = '[^']*'", RegexOptions.Compiled);

    // The app's own Log lines that name a Wi-Fi network: "(connected to X)", hotspot "X", connected to "X" (a
    // network no longer in use isn't among the words hidden at export, and a home SSID is enough to find the home on public maps)
    static readonly Regex SsidInLine = new(@"(?<=\(connected to )[^\r\n]+(?=\))|(?<=hotspot "")[^""\r\n]+(?="")|(?<=connected to "")[^""\r\n]+(?="")",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // The app's own Log lines that name an account or a player: a name you no longer have (a flag taken off, an account gone from
    // Steam, a player who changed name) isn't among the words hidden at export
    static readonly Regex NameInLine = new(
        @"(?<=Switched to )[^\r\n]+?(?= \(CS2 opening\)\.\r?$|\. CS2 wasn't opened: |\.\r?$)" +
        @"|(?<=Steam is now logged in to )[^\r\n]+(?=\.)" +
        @"|(?<=Followed player )[^\r\n]+?(?= is on )" +
        @"|(?<=Flagged player )[^\r\n]+?(?= is now called )|(?<= is now called )[^\r\n]+(?=\.)" +
        @"|(?<=Flag removed from )[^\r\n]+(?=\.)" +
        // Accounts: a switch stopped or tried again, the bans and errors of Refresh, a log in from a hotkey, the tray or an automation,
        // the main account of Config sync, a cooldown or a ban marked on an account, the account a rejoin leaves (the name is the login
        // when the account has no Steam name)
        @"|(?<=Account switch to )[^\r\n]+?(?= stopped: )" +
        @"|(?<=Steam came up on another account instead of )[^\r\n]+?(?=: trying once more\.)" +
        @"|(?<=\] )[^\r\n]+?(?=: \d+ VAC, \d+ game bans?\.\r?$)" +
        @"|(?<=Couldn't refresh )[^\r\n]+?(?='s profile: )" +
        @"|(?<=: )[^\r\n]+?(?= is already the account in use\.)" +
        @"|(?<=\blog in to )[^\r\n]+?(?=, rejoin |\.\r?$)" +
        @"|(?<=Config sync: from the main account \()[^\r\n]+(?=\)\.)" +
        @"|(?<=CS2 says )[^\r\n]+?(?= has a competitive cooldown\.)" +
        @"|(?<= is marked on )[^\r\n]+(?=\.\r?$)" +
        @"|(?<=\] )[^\r\n]+?(?= marked as banned on )" +
        @"|(?<=: )[^\r\n]+?(?= is banned on [^\r\n]*, so the rejoin also switches account\.)" +
        // Profiles: signed in and out, a look copied, a new account the template skipped; and the player Auto-join follows
        @"|(?<=Profiles: signed in to )[^\r\n]+(?=\.\r?$)" +
        @"|(?<=Profiles: signed out of )[^\r\n]+?(?= \(sign-in deleted\)\.)" +
        @"|(?<=Profiles: copied )[^\r\n]+?(?='s look)" +
        @"|(?<=Profiles: )[^\r\n]+?(?= is new; the auto template was skipped\.)" +
        @"|(?<=Auto-join: following )[^\r\n]+(?= to \S+\.\r?$)" +
        // Config sync: an account with the same config or not changed, a copy that waits for CS2, the accounts a copy went from and to
        // (up to 5 named, "and N more" stays), the main account, an undo that left some, a backup restored, a snapshot saved from one
        @"|(?<=Config \([^)\r\n]*\): )[^\r\n]+?(?= already has the same config\.| not changed: )" +
        @"|(?<=Config \([^)\r\n]*\): CS2 is open, so the copy to )[^\r\n]+?(?= waits until it closes\.)" +
        @"|(?<=Config \([^)\r\n]*\): copied [^\r\n]*? from )(?!snapshot |crosshair )[^\r\n]+?(?= to [^\r\n]*\. Backups? saved\.\r?$)" +
        @"|(?<=Config \([^)\r\n]*\): copied [^\r\n]*? to \d+ accounts \()[^\r\n]+?(?=(?: and \d+ more)?\)\. Backups saved\.\r?$)" +
        @"|(?<=Config \([^)\r\n]*\): copied [^\r\n]*? to )(?!\d+ accounts \()[^\r\n]+?(?=\. Backup saved\.\r?$)" +
        // ... and a copy that was cut short: the accounts it left half done, or that changed after it
        @"|(?<=Config \([^)\r\n]*\): nothing was copied\. A copy to )[^\r\n]+?(?=(?: and \d+ more)?, (?:your main account|the account used before), was cut short)" +
        @"|(?<=Config \([^)\r\n]*\): nothing was copied\. )(?!A copy to )[^\r\n]+?(?=(?: and \d+ more)? changed in CS2 after a copy to (?:it|them) was cut short\.)" +
        @"|(?<=Config \([^)\r\n]*\): a copy to )[^\r\n]+?(?= had been cut short, )" +
        @"|(?<=Config sync: the main account is now )[^\r\n]+(?=\.\r?$)" +
        @"|(?<=Config undo: )[^\r\n]+?(?= stayed as they were\.)" +
        @"|(?<=Config: restored the backup of )[^\r\n]+(?= from [^\r\n]+\.\r?$)" +
        @"|(?<=Config: saved snapshot ""[^""\r\n]*"" from )[^\r\n]+(?=\.\r?$)" +
        // CS2 launch options for an account new on this PC
        @"|(?<=CS2 launch options: )[^\r\n]+?(?= is new on this PC[;.])",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.Multiline);

    /// <summary>The account and player names in the app's own Log lines, as (hidden).</summary>
    public static string HideNames(string text) => NameInLine.Replace(text ?? "", "(hidden)");

    /// <summary>The Wi-Fi names in the app's Log lines, as (hidden).</summary>
    public static string HideSsids(string text) => HideSsids(text, "(hidden)");

    /// <summary>The same, with <paramref name="mask"/> in their place (the Log on screen uses •••).</summary>
    public static string HideSsids(string text, string mask) => SsidInLine.Replace(text ?? "", mask);

    /// <summary>The Wi-Fi part of an adapter's line in now.txt: whether it is on a network, never the network's name.</summary>
    public static string WifiOf(string ssid) => " · Wi-Fi " + (string.IsNullOrEmpty(ssid) ? "-" : "(hidden)");

    /// <summary>
    /// Global IPv6 addresses (2000::/3) as global-ipv6: one can be your home connection's (the home IPs hidden above are IPv4 only).
    /// Link-local, loopback and the like stay, a bug report may need them.
    /// </summary>
    public static string HideGlobalV6(string text) => Rec.GlobalV6(text ?? "", "global-ipv6");

    // Before 1.0.0 the Log wrote "The phone connection IP (x) is the same as your home IP" and
    // "The phone's IP (x) is the same as your home IP" with x whole. That x was the home IP then; after the provider changes it, it is
    // no longer among the IPs hidden at export, so every IPv4 address on a line that says it is the home IP is hidden too.
    static readonly Regex HomeIpLine = new(@"^.*\bsame as your home IP\b.*$", RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.Multiline | RegexOptions.IgnoreCase);
    static readonly Regex Ipv4 = new(@"(?<![\d.])\d{1,3}(?:\.\d{1,3}){3}(?![\d])", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>The IPv4 addresses on Log lines that say they are the home IP, as home-ip (any of them, not only the IPs known now).</summary>
    public static string HideHomeLines(string text) => HomeIpLine.Replace(text ?? "", m => Ipv4.Replace(m.Value, "home-ip"));

    /// <summary>
    /// Creates the zip on the Desktop (or in SRT_Dados if there's no Desktop) and returns its path.
    /// <paramref name="settingsJson"/> already comes without the key and the home IP; every IP in <paramref name="hide"/> becomes "home-ip".
    /// <paramref name="fallbackDir"/>: where it goes when that folder goes through a link or junction (SRT_Dados when null).
    /// </summary>
    public static string Export(string now, string settingsJson, string steamDir, string cs2Console, IEnumerable<string> hide, string outDir = null,
        IEnumerable<string> personal = null, string fallbackDir = null)
    {
        var desk = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var dir = outDir ?? (!string.IsNullOrEmpty(desk) && Directory.Exists(desk) ? desk : Paths.Data);
        var path = Path.Combine(dir, $"{AppIds.Name}-diagnostics-{DateTime.Now:yyyyMMdd-HHmmss}.zip");
        var bytes = Build(now, settingsJson, steamDir, cs2Console, hide, personal);
        // As the other exports (SafeFile.WriteExport): a folder that goes through a link or junction is refused, never written through.
        // Refused on the Desktop, the zip goes to the app's own data folder, as when there is no Desktop.
        var other = fallbackDir ?? Paths.Data;
        try { SafeFile.WriteExport(path, bytes); }
        catch (IOException ex) when (ex.Message == SafeFile.ExportLinked && !SafeFile.Same(Path.GetFullPath(dir), other))
        {
            path = Path.Combine(other, Path.GetFileName(path));
            SafeFile.WriteExport(path, bytes);
        }
        return path;
    }

    /// <summary>
    /// The settings as the zip has them: a copy without the Steam Web API key, the home IP, what you wrote for Discord (the look and
    /// the saved presets: your lines, button links, picture links and your own Application ID), the folder of the last backup and
    /// the phone's hotspot name (with an accent the JSON writes it escaped, and the hidden words never matched it).
    /// The switches stay, Show CS2 on Discord too. <paramref name="s"/> itself is not touched.
    /// </summary>
    public static string SettingsJson(Settings s)
    {
        var copy = System.Text.Json.JsonSerializer.Deserialize<Settings>(System.Text.Json.JsonSerializer.Serialize(s));
        copy.ForgetApiKey();
        copy.LastHomeIp = null;
        copy.EgressSsid = null;
        copy.DiscordLook = new DiscordLook();
        copy.DiscordProfiles = new List<DiscordProfile>();
        copy.LastBackupFile = null;
        return System.Text.Json.JsonSerializer.Serialize(copy, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>
    /// The name of the Windows user's folder (C:\Users\name), which stays the old name after the account is renamed: paths in the
    /// Log have it, and the user's name of today doesn't cover it. Null when there is none.
    /// </summary>
    public static string ProfileFolderName(string profile = null)
    {
        try
        {
            var p = (profile ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))?.TrimEnd('\\', '/');
            if (string.IsNullOrEmpty(p) || p.EndsWith(':')) return null;
            return Path.GetFileName(p) is { Length: > 0 } name ? name : null;
        }
        catch (ArgumentException) { return null; }
    }

    /// <summary>
    /// A text as the zip has it: every IP in <paramref name="hide"/> as home-ip, the Wi-Fi names and the home IP lines hidden, and
    /// logins, Steam names, players, SSIDs, SteamIDs, e-mails and the Windows user as (hidden). The form (Core/Feedback.cs) cleans
    /// what you type the same way.
    /// </summary>
    public static string Clean(string text, IEnumerable<string> hide, IEnumerable<string> personal) =>
        Cleaner(hide, personal)(text ?? "");

    static Func<string, string> Cleaner(IEnumerable<string> hide, IEnumerable<string> personal)
    {
        var secrets = (hide ?? Enumerable.Empty<string>()).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct().ToList();
        // Logins, Steam names, players, SSIDs, SteamIDs, e-mails and the Windows user become "(hidden)": the zip says what broke, not who you are.
        // and, as the crash report does (CrashReport.Clean), this PC's and its network's names and the profile folder's own name
        var words = Rec.WordRegex((personal ?? Enumerable.Empty<string>()).Concat(PlaceWords()));
        return text =>
        {
            foreach (var ip in secrets) text = Regex.Replace(text, @"(?<![\d.])" + Regex.Escape(ip) + @"(?![\d])", "home-ip");
            return Rec.ScrubIds(Places.Replace(HideGlobalV6(HideNames(HideSsids(HideHomeLines(text)))), "(hidden)"), words);
        };
    }

    /// <summary>
    /// What points to the person or the place, as the crash report hides it (CrashReport.Extra): a company's OneDrive folder name, the
    /// Windows user in a file:/// path, a network share's server, a Windows account SID, a user name and password in a URL, and a
    /// PC's or server's name on a home or company network. One change for the zip: a share's two backslashes (four, escaped in
    /// settings.json) come at the start of a line or after a space, a quote or "=", so the folders of settings.json's escaped paths,
    /// which have two backslashes between them, stay.
    /// </summary>
    static readonly Regex Places = new(
        @"(?<=OneDrive - )[^\\/\r\n""']+" +
        @"|(?<=[/]Users/)[^/""'\r\n]+" +
        @"|(?<=(?:^|[\s""'=])(?:\\\\){1,2})(?![?.]\\)[^\\/\s""']+" +
        @"|S-1-5-21(?:-\d+){3,4}" +
        @"|(?<=://)[^/\s:@]+:[^/\s@]+(?=@)" +
        @"|(?<![\w.-])[\w-]+(?:\.[\w-]+)*\.(?:local|lan|home|internal|localdomain|corp)(?![\w.-])",
        RegexOptions.CultureInvariant | RegexOptions.Multiline);

    /// <summary>This PC's name, its Windows and network domains and the profile folder's own name (3 letters or more).</summary>
    static IEnumerable<string> PlaceWords()
    {
        string Try(Func<string> f) { try { return f(); } catch { return null; } }
        return new[] { Try(() => Environment.UserName), Try(() => Environment.MachineName), Try(() => Environment.UserDomainName),
            CrashReport.ProfileFolderName(), CrashReport.DnsDomain() }.Where(w => w is { Length: >= 3 });
    }

    /// <summary>
    /// The zip's bytes, built in memory: what Save bug report writes and what the form sends. <paramref name="tailBytes"/>: the most of
    /// each log taken, from its end (the form takes less, so the zip fits what the server keeps).
    /// </summary>
    public static byte[] Build(string now, string settingsJson, string steamDir, string cs2Console, IEnumerable<string> hide,
        IEnumerable<string> personal = null, long tailBytes = TailBytes)
    {
        var clean = Cleaner(hide, personal);

        // Built in memory and written by handle (SafeFile): the Desktop is a folder other programs can change.
        using var ms = new MemoryStream();
        var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true);
        void AddText(string name, string text)
        {
            using var w = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
            w.Write(clean(text));
        }
        // Steam's and CS2's logs are in folders other programs can change: read only as themselves, never through a link
        // (a file only admins can read must not end up in a zip on your Desktop).
        void AddTail(string name, string file, bool hideExternal = false, bool outside = false, Func<string, string> only = null, string realDir = null)
        {
            try
            {
                if (file == null || !File.Exists(file)) return;
                using var fs = outside ? SafeFile.OpenRead(file, realDir) : new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (fs.Length > tailBytes) fs.Seek(-tailBytes, SeekOrigin.End);
                var text = new StreamReader(fs, Encoding.UTF8).ReadToEnd();
                if (only != null) text = only(text);
                AddText(name, hideExternal ? ExternalAddr.Replace(text, "external address = '(hidden)'") : text);
            }
            catch (Exception ex) { AddText(name + ".error.txt", ex.Message); }
        }

        AddText("now.txt", now ?? "");
        AddText(AppIds.Files.Settings, settingsJson ?? "");
        AddTail("app/registo.log", Paths.File("registo.log"));
        AddTail("app/registo.log.old", Paths.File("registo.log.old"));
        AddTail("app/crash.txt", Paths.File("crash.txt"));
        AddTail("app/" + AppIds.Files.Servers, Paths.File(AppIds.Files.Servers));
        AddTail("app/" + AppIds.Files.Owned, Paths.File(AppIds.Files.Owned));
        if (steamDir != null)
        {
            // Steam's logs folder is one a user can change: made a link or junction, it would bring another folder's files into the zip
            var logs = Path.Combine(steamDir, "logs");
            if (Paths.IsLink(logs)) AddText("steam/logs-left-out.txt", "Steam's logs folder is a link or junction: its files were left out.");
            else if (Directory.Exists(logs))
            {
                // Each file is read only while logs is still the Steam folder's own: made a junction after the check above, it is refused
                var real = SteamLogsReal(steamDir);
                if (real == null) AddText("steam/logs-left-out.txt", "Steam's folder couldn't be opened to check its logs folder: its files were left out.");
                else foreach (var f in SteamLogs(logs)) AddTail("steam/" + Path.GetFileName(f), f, true, outside: true, realDir: real);
            }
        }
        AddTail("cs2/console.log", cs2Console, outside: true, only: ConsoleNetworkOnly);
        zip.Dispose();
        return ms.ToArray();
    }

    /// <summary>
    /// Where Steam's logs folder really is when it is the Steam folder's own: the Steam folder resolved (it may be on another drive
    /// through a link, set up by an admin), then logs. Null when the Steam folder can't be opened.
    /// </summary>
    public static string SteamLogsReal(string steamDir)
    {
        try
        {
            using var h = SafeFile.OpenDir(steamDir);
            return SafeFile.FinalPath(h) is string real ? Path.Combine(real, "logs") : null;
        }
        catch (IOException) { return null; }
    }

    /// <summary>The most of Steam's connection logs a zip takes: Steam keeps a few, a folder with hundreds is not Steam's doing.</summary>
    public const int MaxSteamLogs = 8;

    /// <summary>Steam's connection logs in <paramref name="logs"/>: the <see cref="MaxSteamLogs"/> written last, by name.</summary>
    static IEnumerable<string> SteamLogs(string logs) =>
        Directory.GetFiles(logs, "connection_log*.txt").Select(f => (f, t: Try(() => File.GetLastWriteTimeUtc(f))))
            .OrderByDescending(x => x.t).Take(MaxSteamLogs).Select(x => x.f).OrderBy(f => f, StringComparer.OrdinalIgnoreCase);

    static DateTime Try(Func<DateTime> f) { try { return f(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return DateTime.MinValue; } }

    // CS2's own network lines: the time, then one of the engine's network channels. Chat ("[ALL] Bob: ..."), plugins, players joining
    // a server and the local server's lines about its players never start like this.
    static readonly Regex ConsoleNetworkLine = new(@"^\s*(?:\d{2}/\d{2}\s+\d{2}:\d{2}:\d{2}\s+)?\[(?:Client|Networking|NetSteamConn|SteamNetSockets)\]\s",
        RegexOptions.CultureInvariant);

    /// <summary>A line of CS2's own network channels (not chat, a plugin or the local server's lines about its players).</summary>
    public static bool IsNetworkLine(string line) => ConsoleNetworkLine.IsMatch(line ?? "");

    // CS2's ping table to Valve's regions, written with no channel: "SDR ping location: fra=69+6,sto=/91+6", "Measured RTT to 31 POPs.
    // mm_dedicated_search_maxping=65", one line per region ("  sto: 91ms via fra (front=69ms, back=22ms)"), the max ping's cut and
    // "Confirmed best official datacenter ping: 70 ms". Each whole line has only region codes and numbers, so no name or chat fits.
    static readonly Regex ConsolePingLine = new(
        @"^\s*(?:\d{2}/\d{2}\s+\d{2}:\d{2}:\d{2}\s+)?(?:SDR ping location: [a-z0-9=+/,]*"
        + @"|Measured RTT to \d+ POPs\.(?:\s+mm_dedicated_search_maxping=\d+)?"
        + @"|[a-z0-9]{2,8}: \d+ms via (?:direct route|[a-z0-9]{2,8} \(front=\d+ms, back=\d+ms\))"
        + @"|-- below this line ping exceeds mm_dedicated_search_maxping --"
        + @"|Confirmed best official datacenter ping: \d+ ms)\s*$",
        RegexOptions.CultureInvariant);

    /// <summary>A line of CS2's ping table to Valve's regions: a report of a match in a blocked region needs it to say how CS2 got there.</summary>
    public static bool IsPingLine(string line) => ConsolePingLine.IsMatch(line ?? "");

    /// <summary>
    /// What the Log keeps of a console disconnect line it samples: the line when it is one of CS2's network lines, else only that one
    /// came. A plugin's "Bob (STEAM_…) disconnected from Portugal" has other players' names, countries and IPs, and the Log goes in reports.
    /// </summary>
    public static string ConsoleSample(string line, int max) =>
        IsNetworkLine(line) ? (line.Length <= max ? line : line[..max] + "…") : "a disconnect line that isn't CS2's own (text left out)";

    /// <summary>
    /// CS2's console.log as the zip has it: only the engine's network lines (connecting, leaving, why, the network summary) and its
    /// ping table to Valve's regions, which a bug report needs. Chat and the names of other players, which can be anywhere else in it,
    /// stay out; the first line says how many lines were left out.
    /// </summary>
    public static string ConsoleNetworkOnly(string text)
    {
        var lines = (text ?? "").Replace("\r\n", "\n").Split('\n');
        var kept = lines.Where(l => ConsoleNetworkLine.IsMatch(l) || ConsolePingLine.IsMatch(l)).ToList();
        var left = lines.Count(l => l.Trim().Length > 0) - kept.Count;
        return $"(Only CS2's network lines are kept here: {left} other lines left out, chat and players' names among them.)\n"
            + string.Join("\n", kept) + (kept.Count > 0 ? "\n" : "");
    }
}
