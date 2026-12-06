using System.Text;
using System.Text.Json;
using System.Windows;
using SRT.Core;

namespace SRT;

// Log > Save bug report: a .zip for a bug report, without the API key and the home IP
public partial class MainWindow
{
    async void DeleteLogs_Click(object sender, RoutedEventArgs e)
    {
        if (!await Ask(Loc.T("Delete log files"), Loc.T("Deletes the app's log, its older copy and the crash report from the settings folder. They hold your home IP, Steam names and servers. Save bug report won't have them afterwards."), Loc.T("Delete"))) return;
        var (n, left) = Log.DeleteFiles();
        LogClear_Click(sender, e);
        var (text, ok) = DeleteLogsResult(n, left);
        Toast(text, ok ? Tone.Ok : Tone.Error);
    }

    /// <summary>
    /// What Delete log files says: a file still there is named, never "deleted", and clicking again tries again.
    /// </summary>
    public static (string Text, bool Ok) DeleteLogsResult(int deleted, IReadOnlyCollection<string> left) =>
        left.Count > 0 ? (Loc.F("Couldn't delete {0}. Close any program that has it open, then click Delete log files again.", string.Join(", ", left)), false)
        : deleted > 0 ? (Loc.T("Log files deleted."), true)
        : (Loc.T("There were no log files."), true);

    async void ExportReport_Click(object sender, RoutedEventArgs e)
    {
        if (_demo) { Toast(Loc.T("Demo: the .zip would go to the Desktop."), true); return; }
        if (Rec.On) { Toast(Loc.T("Off in the recording build: use the normal app to save a bug report."), false); return; }
        if (_working.Contains(sender as System.Windows.Controls.Primitives.ButtonBase)) return;   // a second click made a second zip
        ShowProgress(Loc.T("Collecting info for the bug report…"));
        using var busy = Busy(sender, "Collecting…");   // 2 to 6 s, and the progress line is on Connection
        try
        {
            var (now, json, steamDir, console, hide, personal) = await ReportParts();
            var path = await Task.Run(() => Report.Export(now, json, steamDir, console, hide, personal: personal));
            Log.Ok("Bug report saved: " + path);
            Toast(Loc.F("Bug report saved: {0}. Your home IP, API key, usernames, Steam names and IDs are left out; check the zip before you post it.", path), true);
            ShellLaunch.OpenAsUser(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"/select,\"{path}\"", null);
        }
        catch (Exception ex) { Log.Error("Save bug report: " + ex.Message); Toast(Loc.F("Couldn't save the bug report: {0}", ex.Message), Tone.Error); }
        finally { HideProgress(); }
    }

    /// <summary>
    /// Log > Report a problem: a new GitHub issue in the browser, with the app and Windows versions and the mode filled in.
    /// Nothing else goes in the link (no IPs, names, servers or log), and nothing is sent until you press Submit on GitHub.
    /// </summary>
    public static string IssueUrl(string app, string windows, string mode)
    {
        static string Safe(string s) => new string((s ?? "").Where(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '+').Take(40).ToArray()) is { Length: > 0 } x ? x : "?";
        var body = "**What happened**\n\n\n**What you expected**\n\n\n**Steps to get there**\n1. \n\n"
            + $"**Setup**\n- App: {Safe(app)}\n- Windows: {Safe(windows)}\n- Mode: {Safe(mode)}\n\n"
            + "Log > Save bug report makes a .zip without your home IP, API key, usernames or Steam names. Check it, then drag it here if it helps.";
        return $"https://github.com/{Updater.Repo}/issues/new?title={Uri.EscapeDataString("Problem: ")}&body={Uri.EscapeDataString(body)}";
    }

    /// <summary>
    /// What goes in the bug report's .zip, the same for Save bug report and the form: the moment's text, the settings without the API
    /// key, the home IP and what you wrote for Discord (Report.SettingsJson), Steam's folder, CS2's console, the home IPs to hide and
    /// the personal words (without the country).
    /// </summary>
    async Task<(string Now, string Json, string SteamDir, string Console, List<string> Hide, List<string> Personal)> ReportParts()
    {
        var now = await BuildReportText();
        var json = Report.SettingsJson(_s);
        var hide = HomeIpsToHide().ToList();   // also a home IP from before a change this session (the Log's lines have it)
        var personal = PersonalWords().Where(w => w != _homeInfo?.Country && w != _egressInfo?.Country).ToList();   // the country helps a bug report
        return (now, json, Steam.InstallDir(), Cs2ConsoleLog(), hide, personal);
    }

    /// <summary>The form's Use GitHub instead: a new GitHub issue in the browser, as Report a problem did before the form.</summary>
    async void FeedbackGithub_Click(object sender, RoutedEventArgs e)
    {
        if (!await Ask(Loc.T("Report a problem"), Loc.T("Opens a new issue on GitHub in your browser, with the app and Windows versions filled in. Nothing is sent until you "
                + "press Submit there (a GitHub account is needed).") + "\n\n" + Loc.T("To attach the log, use Save bug report first and check the .zip."), Loc.T("Open GitHub"))) return;
        if (_demo) { Toast(Loc.T("Demo: GitHub would open."), true); return; }
        // a browser that didn't open copied the link: said, as Get key and the About links do
        if (OpenUrl(IssueUrl(AppInfo.Version.Split('+')[0], Environment.OSVersion.Version.ToString(), _s.Mode)) is string why) Toast(why, Tone.Warn);
    }

    /// <summary>The moment of the export: version, Windows, adapters, the app's routes and rules, the last check and the paths.</summary>
    async Task<string> BuildReportText()
    {
        var sb = new StringBuilder();
        var rep = _last;
        sb.AppendLine($"Pickroute {AppInfo.Version} · {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"Windows: {System.Runtime.InteropServices.RuntimeInformation.OSDescription} ({Environment.OSVersion.Version}) · {System.Globalization.CultureInfo.CurrentUICulture.Name}");
        sb.AppendLine($"Options: mode={_s.Mode} game={_s.GameMode} cs2Locked={_s.LockCs2} steamOnEgress={_s.SteamOnEgress} pcOffPhone={_s.KeepPcOffPhone} offline={_s.SteamOffline} method={_s.ChangeMethod}");
        sb.AppendLine($"Steam: {Steam.InstallDir() ?? "not found"} · open={Steam.IsRunning} · CS2: {_s.Cs2Path ?? "not found"} · open={Steam.Cs2Running}");
        sb.AppendLine($"Phone: {_phone?.Summary ?? "none"} · ADB: {_adb ?? "not found"} · Phone public IP: {_egressPublic ?? "not measured"}");
        sb.AppendLine();
        sb.AppendLine("== Checks");
        foreach (var c in _checks) sb.AppendLine($"{(c.Ok == true ? "OK " : c.Ok == false ? "BAD" : " - ")} {c.Title}: {c.FullDetail}");
        if (rep != null)
        {
            sb.AppendLine();
            sb.AppendLine("== Last protection check");
            sb.AppendLine($"mode={rep.EffectiveMode} egress={rep.Egress?.Name} ({rep.Egress?.LocalIp}) candidate={rep.Candidate?.Name} ({rep.Candidate?.LocalIp}) problem={rep.EgressProblem} distrust={rep.DistrustReason}");
            sb.AppendLine($"firewall={rep.FirewallProblem ?? "on"} killSwitch={rep.KillSwitchOk} cs2={rep.Cs2LockOk} routes={rep.RouteOk.Values.Count(v => v)}/{rep.RouteOk.Count} steamRoutes={rep.SteamRoutesOk} steamOnEgress={rep.SteamOnEgress}");
            sb.AppendLine($"wholePc={rep.FullModeOk} (routes={rep.FullRoutesOk} dns={rep.DnsOk} ipv6={rep.Ipv6Ok}) pcDefault={rep.PcDefaultName} homeNetwork={rep.HasHome} error={rep.Error}");
        }
        var ips = _servers.Select(s => s.Ip).Append(Net.EchoIp).ToHashSet();
        var (adapters, routes, rules) = await Task.Run(async () =>
        {
            var adapters = Net.Scan();
            var routes = await Net.ListRoutes();
            return (adapters, routes, rules: Firewall.Remaining());
        });
        sb.AppendLine();
        sb.AppendLine("== Adapters");
        // Whether it is on a Wi-Fi network, never its name (Report.WifiOf): a network scanned now may be one the hidden words don't know
        foreach (var a in adapters) sb.AppendLine($"[{a.Index}] {a.Kind} · {a.Name} · {a.Description} · up={a.Up} · {a.LocalIp} gw {a.Gateway}{(a.IsWifi ? Report.WifiOf(a.Ssid) : "")}");
        sb.AppendLine();
        sb.AppendLine("== The app's routes");
        foreach (var r in routes ?? new())
            if ((r.Prefix.EndsWith("/32", StringComparison.Ordinal) && ips.Contains(r.Prefix[..^3])) || Guard.SplitPrefixes.Contains(r.Prefix) || Net.ValvePrefixes.Contains(r.Prefix))
                sb.AppendLine($"{r.Prefix} if {r.Index} via {r.NextHop}");
        sb.AppendLine();
        sb.AppendLine("== The app's Firewall rules");
        if (rules.Error != null) sb.AppendLine(rules.ErrorText);
        foreach (var n in rules) sb.AppendLine(n);
        return sb.ToString();
    }
}
