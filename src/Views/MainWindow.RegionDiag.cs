using System.Windows;
using SRT.Core;

namespace SRT;

// Plan V (28 Nov.): Regions > Copy diagnostics. The page's state as text for a bug report, in English (the reader may not know the
// app's language): the app version, the game, Windows Firewall, whether the rule checks out (the same read as the 30-second check,
// Firewall.Verify), the regions allowed by Valve's codes, the age of Valve's list, the last measurement and its connection, and the
// page's last error. Never an IP, an account, a preset's name or a path with the Windows user name: the text goes through the same
// masks as Log > Save bug report (Rec.Scrub with PersonalWords) and the user folders become %USERPROFILE%.
public partial class MainWindow
{
    async void RegionsDiag_Click(object sender, RoutedEventArgs e)
    {
        var state = _regionGame;
        if (state == null) return;
        string rule;
        if (_demo) rule = "demo, not read";
        else if (!state.RuleOn) rule = state.Settings.BlockedRegions.Count == 0 ? "none (every region allowed)" : "not in place";
        else
        {
            var r = state.Infos == null ? null : Regions.Rule(state.Infos, state.Settings.BlockedRegions.ToList(), RegionGameExe(state), state.Game);
            rule = r == null ? "not in place" : await Task.Run(() => { try { return Firewall.Verify(r) ? "in place, checks out" : "in place, does not check out"; } catch (Exception ex) { return "couldn't be read (" + ex.Message + ")"; } });
        }
        var pinged = AnyMeasured(state);   // D9: a round with no answer is a measurement too
        var test = TestIsNewest(state);
        var text = RegionsDiagnostics(new RegionDiag(
            Updater.Clean(AppInfo.Version), $"{state.Game.Name} ({state.Game.AppId})", _last?.FirewallProblem, rule,
            state.Rows.Where(x => x.Allowed).SelectMany(x => x.Info.Codes.Take(1)).ToList(), state.Rows.Count,
            _sdr?.Revision ?? 0, _sdr?.FetchedAt, _sdr?.FromCache == true,
            !pinged ? null : test ? "test" : "ping", test ? state.TestedAt : state.PingedAt, state.PingedHome, state.HomeIsPhone,
            PingsStale(pinged, state.PingedHome, PingedOnHome), state.Error), PersonalWords().ToList(), DateTime.Now);
        try { Clipboard.SetText(text); Toast(Loc.T("Diagnostics copied. No IPs, accounts, preset names or user folders in them."), true); }
        catch { Toast(Loc.T("Couldn't copy. Try again."), false); }
        Log.Info("Regions: diagnostics copied.");
    }

    /// <summary>What Copy diagnostics reads from the page. <see cref="Kind"/>: "test", "ping" or null (nothing measured).</summary>
    public sealed record RegionDiag(string App, string Game, string FirewallProblem, string Rule, IReadOnlyList<string> Allowed, int Total,
        long Revision, DateTime? ListAt, bool ListSaved, string Kind, DateTime MeasuredAt, bool Home, bool HomeIsPhone, bool Stale, string Error);

    /// <summary>The text Copy diagnostics puts on the clipboard, masked (<paramref name="personal"/>: the window's personal words).</summary>
    public static string RegionsDiagnostics(RegionDiag d, IEnumerable<string> personal, DateTime now)
    {
        string ago(DateTime? t) => t is DateTime x && x != default ? $"{Math.Max(0, (int)(now - x).TotalMinutes)} min ago" : "unknown";
        var path = d.HomeIsPhone ? "on the phone's connection (the PC has no other network)" : d.Home ? "without the phone" : "through the phone";
        var lines = new List<string>
        {
            $"Pickroute {d.App}, Regions diagnostics",
            $"Game: {d.Game}",
            $"Windows Firewall: {(d.FirewallProblem == null ? "on" : "problem: " + d.FirewallProblem)}",
            $"Region rule: {d.Rule}",
            $"Allowed: {d.Allowed.Count} of {d.Total}" + (d.Allowed.Count > 0 && d.Allowed.Count < d.Total ? $" ({string.Join(", ", d.Allowed)})" : ""),
            $"Valve's list: revision {d.Revision}, {(d.ListSaved ? "saved copy from " : "read ")}{ago(d.ListAt)}",
            "Last measurement: " + (d.Kind == null ? "none" : $"{(d.Kind == "test" ? "Test the connection (ICMP)" : "ping")}, {ago(d.MeasuredAt)}, {path}{(d.Stale ? ", old: the connection changed since" : "")}"),
            $"Last error on the page: {d.Error ?? "none"}",
        };
        return DiagClean(string.Join(Environment.NewLine, lines), personal);
    }

    /// <summary>The masks of Save bug report and the recording build (IPs, IDs, personal words), and the user folders: TEMP, the profile, any C:\Users\name.</summary>
    public static string DiagClean(string text, IEnumerable<string> personal)
    {
        var temp = Path.GetTempPath().TrimEnd('\\');
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (temp.Length > 0) text = text.Replace(temp, "%TEMP%", StringComparison.OrdinalIgnoreCase);
        if (profile.Length > 0) text = text.Replace(profile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        // a user folder's name can have spaces ("Exemplo Apelido"): everything up to the next backslash goes (audit 28 Nov., D11)
        text = System.Text.RegularExpressions.Regex.Replace(text, @"\b([A-Z]:\\Users\\)[^\\""'\r\n]+", "$1(user)", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        return Rec.Scrub(text, personal);
    }
}
