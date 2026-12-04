using System.IO;
using System.Windows;
using SRT.Core;

namespace SRT;

// Settings > About: "is it safe?" in one place. Each line opens something outside the app that says the same (the privacy and
// security page, the source, the attestation, the file's scan), so nobody has to take the app's word for it.
public partial class MainWindow
{
    /// <summary>The version and its channel, as the About line shows them: "Pickroute 1.1.2 · stable".</summary>
    public static string AboutVersionText(string version, bool test) =>
        $"{AppIds.ExeName.Replace(".exe", "")} {Updater.Clean(version.Split('+')[0])} · {(test ? Loc.T("test version") : Loc.T("stable"))}";

    /// <summary>A test version has a pre-release part in its number (1.2.0-beta.1); a stable one doesn't.</summary>
    public static bool IsTestBuild(string version) => Updater.Clean((version ?? "").Split('+')[0]).Contains('-');

    /// <summary>Where this copy runs from: the installed folder, or the folder it was started from.</summary>
    public static string AboutPlaceText(string exe, bool installed) =>
        string.IsNullOrEmpty(exe) ? "" : Loc.F(installed ? "Installed in {0}" : "Running from {0} (not installed)", Path.GetDirectoryName(exe));

    public const string DemoExe = @"C:\Program Files\Pickroute\Pickroute.exe";

    void ShowAbout()
    {
        // the demo (captures, the site) shows the usual install folder, never the folder of the PC it was made on
        var exe = _demo ? DemoExe : Environment.ProcessPath ?? "";
        AboutVersion.Text = AboutVersionText(AppInfo.Version, IsTestBuild(AppInfo.Version));
        AboutPlace.Text = AboutPlaceText(exe, _demo || Installer.IsInstalled(exe));
    }

    /// <summary>An About link: only the project's pages and VirusTotal, never a link that came from outside.</summary>
    public static bool AboutUrlOk(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps
        && (u.Host == "github.com" && u.AbsolutePath.StartsWith("/" + Updater.Repo, StringComparison.OrdinalIgnoreCase) || u.Host == "www.virustotal.com");

    void AboutLink_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string url || !AboutUrlOk(url)) return;
        if (OpenUrl(url) is string why) Toast(why, Tone.Warn);
    }

    /// <summary>VirusTotal's page for this exact file: its SHA-256, worked out now.</summary>
    public static string VirusTotalUrl(string sha256) => "https://www.virustotal.com/gui/file/" + sha256.ToLowerInvariant();

    async void AboutVirusTotal_Click(object sender, RoutedEventArgs e)
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return;
        string sha;
        try { sha = await Task.Run(() => Updater.Sha256Of(exe)); }
        catch (Exception ex) { Toast(Loc.F("Couldn't read this file: {0}", ex.Message), Tone.Error); return; }
        if (OpenUrl(VirusTotalUrl(sha)) is string why) Toast(why, Tone.Warn);
    }
}
