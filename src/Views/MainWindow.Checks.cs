using System.ComponentModel;
using System.Windows;
using SRT.Core;

namespace SRT;

// The Checks panel shows only what needs you, with Show all; and a VPN app that is on gets its own row
public partial class MainWindow
{
    CheckItem _cVpn;
    bool _checksRefreshing;

    void HookChecksView()
    {
        foreach (var c in _checks) c.PropertyChanged += CheckChanged;
        _checks.CollectionChanged += (_, e) =>
        {
            if (e.NewItems != null) foreach (CheckItem c in e.NewItems) { c.PropertyChanged += CheckChanged; MaskCheck(c); }
            RefreshChecksView();
        };
        RefreshChecksView();
    }

    void CheckChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(CheckItem.Ok) or nameof(CheckItem.Waiting)) RefreshChecksView();
        if (e.PropertyName == nameof(CheckItem.Detail) && sender is CheckItem c) MaskCheck(c);
    }

    /// <summary>Hide usernames: the Phone connection row's local IP and the hotspot's name show as •••, in Show all too.</summary>
    void MaskCheck(CheckItem c)
    {
        var shown = HideLogins ? ChecksView.Hidden(c.FullDetail, true, NetworkNames()) : null;
        c.Masked = shown == c.FullDetail ? null : shown;
    }

    /// <summary>After Hide usernames changes.</summary>
    void MaskChecks() { if (_checks != null) foreach (var c in _checks) MaskCheck(c); }

    /// <summary>The network names the app knows now: the hotspot it is locked to, the Wi-Fi adapters' and the phone's Wi-Fi.</summary>
    IEnumerable<string> NetworkNames()
    {
        yield return _s?.EgressSsid;
        if (_last?.Adapters != null) foreach (var a in _last.Adapters) yield return a.Ssid;
        yield return _last?.Egress?.Ssid;
        yield return _phone?.WifiSsid;
    }

    /// <summary>Hides the rows that are fine (unless Show all), and says in one line how many need you.</summary>
    void RefreshChecksView()
    {
        if (_checksRefreshing || ChecksSummary == null) return;
        _checksRefreshing = true;
        try
        {
            var all = _s?.ChecksShowAll == true;
            foreach (var c in _checks) c.Shown = ChecksView.Shows(c.Attention, all);
            // an IP change in progress (the Status title says which step): the phone drops on purpose, so neither "All good" nor amber
            var changing = _changingTitle != null;
            var red = _checks.Count(c => c.Ok == false && !c.Waiting);
            ChecksSummary.Text = ChecksView.Summary(_checks.Count, _checks.Count(c => c.Ok == true && !c.Waiting), _checks.Count(c => c.Attention), _protOn || _s?.NoPhone == true, changing, red);
            // the mark before the line: the colour of the first row that needs you (red before amber), green when
            // nothing does, grey while protection is off or an IP change runs
            var need = _checks.Where(c => c.Attention).Select(c => c.Brush).ToList();
            ChecksMark.Brush = changing && red == 0 ? Ui.Faint
                : need.FirstOrDefault(b => StatusMark.KindOf(b) == StatusMark.Kind.Bad) ?? need.FirstOrDefault()
                ?? (_protOn || _s?.NoPhone == true ? Ui.Good : Ui.Faint);
            ChecksToggle.Content = ChecksView.Toggle(all);
            ChecksToggle.ToolTip = ChecksView.ToggleTip(all);
        }
        finally { _checksRefreshing = false; }
    }

    void ChecksToggle_Click(object sender, RoutedEventArgs e)
    {
        _s.ChecksShowAll = !_s.ChecksShowAll;
        SaveSettings();
        RefreshChecksView();
    }

    /// <summary>Log > What the app changed: read now from the Firewall and the app's own list of routes. Copy gives the undo command.</summary>
    async void AppChanges_Click(object sender, RoutedEventArgs e)
    {
        if (_working.Contains(sender as System.Windows.Controls.Primitives.ButtonBase)) return;
        using var busy = Busy(sender, "Reading…");   // the Firewall and the startup task take up to 3 s before the list opens
        List<Firewall.RuleInfo> rules;
        (List<string> Routes, int MetricIf) owned;
        if (_demo)
        {
            // The demo has no rules of its own: the ones protection makes for the demo servers
            var ips = string.Join(",", _servers.Select(s => s.Ip).Distinct());
            rules = new() { new(Firewall.RuleName, ips), new(Firewall.Cs2RuleName, "*"), new(Firewall.EchoRuleName, "198.51.100.200") };
            owned = (_servers.Select(s => s.Ip).Distinct().Select(ip => $"{ip}/32|21|192.168.42.129").ToList(), -1);
        }
        else
        {
            rules = await Task.Run(Firewall.Describe);
            try { owned = _guard.Owned(); } catch { owned = (new(), -1); }
        }
        var adapters = _last?.Adapters ?? new();
        // The rest of what stays on the PC (the scheduled task and ProgramData were not mentioned)
        var other = new List<string> { Loc.F("App folder: {0} (the phone tool and the app's unpacked files, only admins can change it).", Uninstall.Root) };
        if (!_demo && Autostart.Allowed(Environment.ProcessPath ?? "") && await Autostart.IsOn(Environment.ProcessPath) == true)
            other.Add(Loc.F("Start with Windows: the scheduled task \"{0}\".", Autostart.TaskName));
        var text = AppChanges.Text(rules, owned.Routes, owned.MetricIf, i => adapters.FirstOrDefault(a => a.Index == i)?.Name ?? (_demo && i == 21 ? Loc.T("Phone (USB)") : null),
            Environment.ProcessPath ?? AppIds.ExeName, other);
        busy.Dispose();   // the list is open: the button is itself again behind it
        if (!await Ask(Loc.T("What the app changed"), text, Loc.T("Copy undo command"), Loc.T("Close"))) return;
        try { Clipboard.SetText(AppChanges.RestoreCommand(Environment.ProcessPath ?? AppIds.ExeName)); Toast(Loc.T("Undo command copied."), true); }
        catch { Toast(Loc.T("Couldn't copy. Try again."), false); }
    }

    /// <summary>
    /// A VPN that carries the PC's traffic adds the row "VPN app" (amber), and it goes away when the VPN is off. The app wasn't tested with
    /// every VPN and its kill switch, so the row only asks to turn it off while you play.
    /// </summary>
    void UpdateVpnCheck(GuardReport rep)
    {
        var name = ChecksView.VpnOn(rep.Adapters, rep.PcDefaultIndex);
        if (name == null)
        {
            if (_cVpn != null) { _checks.Remove(_cVpn); _cVpn = null; RefreshChecksView(); }
            return;
        }
        if (_cVpn == null)
        {
            _cVpn = new CheckItem { Title = Loc.T("VPN app"), Waiting = true };
            _checks.Add(_cVpn);
            Log.Warn($"A VPN app is on ({name}). Turn it off while you play: the app wasn't tested with it.");
        }
        _cVpn.Detail = ChecksView.VpnDetail(name);
        _cVpn.Help = ChecksView.VpnHelpFor(rep.Unprotected);   // each report: protection can be turned on or off while the VPN stays
    }

    /// <summary>A Checks row's own button (Kicks and bans: Close and reopen CS2).</summary>
    async void CheckAction_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not CheckItem { Action: { } run }) return;
        try { await run(); }
        catch (Exception ex) { Log.Warn("Checks: " + Loc.En(ex.Message)); Toast(ex.Message, Tone.Error); }
    }

    CheckItem _cKicks;

    /// <summary>
    /// The row "Kicks and bans" while CS2 is open: seen (CS2 writes its console log) or not seen, amber, with Close and reopen CS2.
    /// Amber and not red: it's not a leak (the leak test and the stats only count red rows), but it asks something of you.
    /// None: CS2 is closed, or it is too soon to say. The setting being off changes nothing here: the row says what CS2 does now.
    /// </summary>
    public static KicksSeen KicksState(bool cs2Running, bool? flags, bool logGrowing, bool notWriting) =>
        !cs2Running ? KicksSeen.None
        : flags == false || (flags == null && notWriting) ? KicksSeen.NotSeen
        : flags == true || logGrowing ? KicksSeen.Seen
        : KicksSeen.None;

    public static string KicksDetail(KicksSeen s) => s == KicksSeen.Seen ? Loc.T("Seen: CS2 writes its console log.")
        : Loc.T("Not seen: CS2 was opened without its console log. Accounts new to Steam get it when Steam closes.");

    /// <summary>Every tick with CS2's console watch: the row comes, changes and goes with CS2.</summary>
    void UpdateKicksCheck() => ShowKicksCheck(KicksState(Steam.Cs2Running, _cs2Flags, _cs2LogOk, _condebugHinted && _cs2Flags != true));

    void ShowKicksCheck(KicksSeen s)
    {
        if (s == KicksSeen.None)
        {
            if (_cKicks != null) { _checks.Remove(_cKicks); _cKicks = null; RefreshChecksView(); }
            return;
        }
        if (_cKicks == null)
        {
            _cKicks = new CheckItem
            {
                Title = Loc.T("Kicks and bans"),
                Help = Loc.T("The app reads CS2's console log to see kicks and bans on community servers. CS2 only writes it when it is opened with -condebug, which the app adds to every account's launch options."),
            };
            _checks.Add(_cKicks);
        }
        _cKicks.Ok = s == KicksSeen.Seen ? true : null;
        _cKicks.Waiting = s == KicksSeen.NotSeen;
        _cKicks.Detail = KicksDetail(s);
        _cKicks.ActionText = s == KicksSeen.NotSeen ? Loc.T("Close and reopen CS2") : null;
        _cKicks.Action = s == KicksSeen.NotSeen ? ReopenCs2WithConsole : null;
    }
}

/// <summary>What the Kicks and bans row says (None: no row).</summary>
public enum KicksSeen { None, Seen, NotSeen }
