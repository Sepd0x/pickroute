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
    static readonly Regex SsidInLine = new(@"(?<=\(connected to )[^)\r\n]+(?=\))|(?<=hotspot "")[^""\r\n]+(?="")|(?<=connected to "")[^""\r\n]+(?="")",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>The Wi-Fi names in the app's Log lines, as (hidden).</summary>
    public static string HideSsids(string text) => HideSsids(text, "(hidden)");

    /// <summary>The same, with <paramref name="mask"/> in their place (the Log on screen uses •••).</summary>
    public static string HideSsids(string text, string mask) => SsidInLine.Replace(text ?? "", mask);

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
    /// the saved presets: your lines, button links, picture links and your own Application ID) and the folder of the last backup.
    /// The switches stay, Show CS2 on Discord too. <paramref name="s"/> itself is not touched.
    /// </summary>
    public static string SettingsJson(Settings s)
    {
        var copy = System.Text.Json.JsonSerializer.Deserialize<Settings>(System.Text.Json.JsonSerializer.Serialize(s));
        copy.ForgetApiKey();
        copy.LastHomeIp = null;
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
        var words = Rec.WordRegex(personal ?? Enumerable.Empty<string>());
        return text =>
        {
            foreach (var ip in secrets) text = Regex.Replace(text, @"(?<![\d.])" + Regex.Escape(ip) + @"(?![\d])", "home-ip");
            return Rec.ScrubIds(HideSsids(HideHomeLines(text)), words);
        };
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
        void AddTail(string name, string file, bool hideExternal = false, bool outside = false)
        {
            try
            {
                if (file == null || !File.Exists(file)) return;
                using var fs = outside ? SafeFile.OpenRead(file) : new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (fs.Length > tailBytes) fs.Seek(-tailBytes, SeekOrigin.End);
                var text = new StreamReader(fs, Encoding.UTF8).ReadToEnd();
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
            var logs = Path.Combine(steamDir, "logs");
            if (Directory.Exists(logs))
                foreach (var f in Directory.GetFiles(logs, "connection_log*.txt")) AddTail("steam/" + Path.GetFileName(f), f, true, outside: true);
        }
        AddTail("cs2/console.log", cs2Console, outside: true);
        zip.Dispose();
        return ms.ToArray();
    }
}
