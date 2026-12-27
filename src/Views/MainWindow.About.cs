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

    // ------------------------------------------------------------ Check this file

    bool _fileChecking;

    /// <summary>The colour of a result: Good for the official file, Bad for a different one, Muted when nothing could be compared.</summary>
    public static string FileCheckBrush(FileCheckResult r) => r switch
    {
        FileCheckResult.Official => "Good",
        FileCheckResult.Different => "Bad",
        _ => "Muted",
    };

    /// <summary>
    /// Check this file: this exe's SHA-256 against the signed hash of the release with the same version on GitHub (FileCheck). The
    /// line under the button says what came out; nothing is sent but the two small downloads from github.com.
    /// </summary>
    void AboutCheckFile_Click(object sender, RoutedEventArgs e) => CheckThisFile(AboutCheckFileBtn, AboutFileResult);

    /// <summary>
    /// The check behind both Check this file buttons (About, and the first start's How Pickroute works page): one at a time, its
    /// button greyed while it runs, the answer in the line under it.
    /// </summary>
    async void CheckThisFile(System.Windows.Controls.Button button, System.Windows.Controls.TextBlock result, FrameworkElement releaseLink = null)
    {
        if (_fileChecking) return;
        // The file at the app's name is already the next version: compared with this one's release it would look like a fake
        if (_opensNext != null) { ShowFileCheck(result, _opensNext, "Muted"); return; }
        _fileChecking = true;
        button.IsEnabled = false;
        ShowFileCheck(result, Loc.T("Checking…"), "Muted");
        result.ToolTip = null;
        if (releaseLink != null) releaseLink.Visibility = Visibility.Collapsed;
        try
        {
            FileCheckResult r;
            string sha = null;
            if (_demo) r = FileCheckResult.Official;   // the demo (captures, the site) shows the answer of a real release
            else
            {
                var exe = Environment.ProcessPath;
                if (string.IsNullOrEmpty(exe)) { result.Visibility = Visibility.Collapsed; return; }
                try { sha = await Task.Run(() => Updater.Sha256Of(exe)); }
                catch (Exception ex) { ShowFileCheck(result, Loc.F("Couldn't read this file: {0}", ex.Message), "Bad"); return; }
                r = await FileCheck.Run(sha, AppInfo.Version);
            }
            ShowFileCheck(result, FileCheck.Text(r, AppInfo.Version), FileCheckBrush(r));
            // the technical detail stays one hover away: the fingerprint that was compared
            if (sha != null) result.ToolTip = "SHA-256: " + sha.ToLowerInvariant();
            // and the release it was compared with, to check by hand on GitHub (only when there is one)
            if (releaseLink != null && ReleaseLinkShows(r))
            {
                releaseLink.Tag = FileCheck.ReleaseUrl(AppInfo.Version);
                releaseLink.Visibility = Visibility.Visible;
            }
            Log.Info("Check this file: " + r + " (" + Updater.Clean(AppInfo.Version) + ").");
        }
        finally { _fileChecking = false; button.IsEnabled = true; }
    }

    /// <summary>After Check this file, the release on GitHub is offered only when there was one to compare with.</summary>
    public static bool ReleaseLinkShows(FileCheckResult r) => r is FileCheckResult.Official or FileCheckResult.Different;

    void ShowFileCheck(System.Windows.Controls.TextBlock result, string text, string brush)
    {
        result.Text = text;
        result.Foreground = (System.Windows.Media.Brush)result.FindResource(brush);
        result.Visibility = Visibility.Visible;
    }

    // ------------------------------------------------------------ Undo system changes

    /// <summary>The question of Undo system changes: what goes, what protection does (with it on), what stays.</summary>
    public static string UndoSystemText(bool protOn) =>
        Loc.T("Goes: the app's firewall rules (the regions you blocked too), its routes, the phone adapter's priority and the Start with Windows task.")
        + (protOn ? "\n\n" + Loc.T("Protection turns off now: CS2 and your servers use your home connection, so servers can see your home IP.") : "")
        + "\n\n" + Loc.T("Stays: your accounts, servers, settings and logs. The app stays open and puts nothing back by itself, also at the next start. Turn on protection brings it back.");

    bool _undoing;

    /// <summary>
    /// Undo system changes: --restore without closing the app. After the question on the page: protection off as Connection does it,
    /// every region allowed again, then every rule and route the app owns goes (the regions' too), the startup task goes and Turn on
    /// protection when the app starts is off. Nothing comes back by itself (Settings.SystemUndone) until protection is turned on.
    /// </summary>
    async void UndoSystem_Click(object sender, RoutedEventArgs e)
    {
        if (_undoing) return;
        if (!await Ask(Loc.T("Undo system changes?"), UndoSystemText(_protOn), Loc.T("Undo system changes"), danger: true)) return;
        if (_demo) { Toast(Loc.T("Demo: system changes undone."), true); return; }
        _undoing = true;
        using var busy = Busy(sender, "Undoing…");   // 3 to 10 s of rules, routes and the startup task
        try
        {
            _s.SystemUndone = true;
            _s.ProtectOnStart = false;
            ProtectOnStartBox.IsChecked = false;
            // the regions are allowed in the settings first, so nothing puts their rule back (the hourly check, the next start)
            foreach (var state in _regionGames.Where(g => g.Settings.BlockedRegions.Count > 0))
            {
                state.Picks++;
                state.Settings.BlockedRegions = new();
                state.Settings.RegionsKeep = null;
                state.RuleOn = false;
            }
            SaveSettings();
            await TurnProtectionOff(ask: false);
            _bannedIpSig = "?";
            string left;
            await _regionGate.WaitAsync();
            try { left = await _guard.RestoreAll(_servers.Select(s => s.Ip).Distinct().ToList(), keepRegions: false); }
            finally { _regionGate.Release(); }
            _bannedIpBlocked = 0;
            string task;
            try { task = await Autostart.TurnOff(); } catch (Exception ex) { task = ex.Message; }
            await ShowAutostart();
            ShowRegionsStatus();
            Log.Warn("Undo system changes: the app's rules, routes and startup task are gone" + (left == null ? "" : " except: " + left)
                + (task == null ? "." : "; the startup task: " + task) + " Nothing comes back until protection is turned on.");
            if (left == null && task == null) Toast(Loc.T("System changes undone. Turn on protection brings the app's rules back."), true);
            else Toast(Loc.F("Couldn't remove: {0}. Restart the PC to clear the routes, or run the app with --restore.", left ?? task), Tone.Error);
        }
        finally { _undoing = false; }
    }

    async void AboutVirusTotal_Click(object sender, RoutedEventArgs e)
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return;
        string sha;
        Starting(4000);   // the 60 MB file is read first, then the browser takes its time
        try { sha = await Task.Run(() => Updater.Sha256Of(exe)); }
        catch (Exception ex) { Toast(Loc.F("Couldn't read this file: {0}", ex.Message), Tone.Error); return; }
        if (OpenUrl(VirusTotalUrl(sha)) is string why) Toast(why, Tone.Warn);
    }
}
