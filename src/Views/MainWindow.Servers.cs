using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SRT.Core;

namespace SRT;

// Servers
public partial class MainWindow
{
    void LoadServers()
    {
        var list = _demo ? null : Store.Load<List<ServerItem>>(Paths.File(AppIds.Files.Servers), () => null);
        if (list == null && !_demo)
        {
            // Migration: the v8 list (servers.json next to the .exe) moves to SRT_Dados.
            var old = Path.Combine(Paths.AppDir, AppIds.Files.Servers);
            list = File.Exists(old) ? Store.Load<List<ServerItem>>(old, () => null) : null;
        }
        if (list == null)
        {
            // First run: the list starts empty (paste servers in Servers).
            var defaults = new List<(string Ip, int Port)>();
            AddDefaultServers(defaults);
            list = defaults.Select(d => new ServerItem { Ip = d.Ip, Port = d.Port }).ToList();
        }
        // Lists from before beta.6 could hold local addresses; they go, and the Log says so
        // Only private, carrier NAT and link-local are "local"; the rest that isn't a public IPv4, the ports out of range
        // and the repeats get their own line
        // A null entry (servers.json edited by hand, cut short) stopped the app from opening at the counts below
        list = list.Where(s => s != null).ToList();
        var bad = list.Where(s => !ValidIp(s.Ip)).ToList();
        var local = bad.Count(s => IsLocalNet(s.Ip));
        if (local > 0) Log.Warn($"Removed {Fmt.CountEn(local, "address", "addresses")} from the server list: local network addresses can't be game servers.");
        if (bad.Count > local) Log.Warn($"Removed {Fmt.CountEn(bad.Count - local, "address", "addresses")} from the server list: not a valid public IPv4 ("
            + string.Join(", ", bad.Where(s => !IsLocalNet(s.Ip)).Take(5).Select(s => s.Ip ?? "empty")) + (bad.Count - local > 5 ? "…" : "") + ").");
        var badPort = list.Count(s => ValidIp(s.Ip) && s.Port is < 1 or > 65535);
        var twice = list.Where(s => ValidIp(s.Ip) && s.Port is >= 1 and <= 65535).GroupBy(s => s.Key).Sum(g => g.Count() - 1);
        if (badPort > 0) Log.Warn($"Removed {Fmt.CountEn(badPort, "server")} from the server list: the port isn't between 1 and 65535.");
        if (twice > 0) Log.Info($"Removed {Fmt.CountEn(twice, "server")} from the server list that {(twice == 1 ? "was" : "were")} in it twice.");
        foreach (var s in ServerAddress.Kept(list))
        {
            s.PlayersText = "—"; s.PingText = "—"; s.Map = "—";
            _servers.Add(s);
        }
        // While the window is made: a full disk or a read-only servers.json said "Pickroute couldn't open"; the list stays as read
        if (!_demo) try { SaveServers(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Couldn't save servers.json (" + ex.Message + ")."); }
    }

    /// <summary>
    /// The page opens: its rows measured again for the window as it is now. Rows drawn on a wider window kept that width after the
    /// window was made narrower on another page (columns off their titles, Join out of sight) until a scroll. After the list's own
    /// passes (the panel measures its cache in the background and arranged the old width again at Loaded).
    /// </summary>
    void ServerRowsFit() => Dispatcher.BeginInvoke(() => Inside<VirtualizingStackPanel>(ServerList)?.InvalidateMeasure(), DispatcherPriority.ContextIdle);

    void ServerList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var n = ServerList.SelectedItems.Count;
        RemoveBtn.IsEnabled = n > 0;
        // The button says what it asks (with one server marked, Refresh only ever asked that one)
        ShowQueryBtn();
    }

    /// <summary>The Refresh button's words and state now: what it asks, or busy while a Refresh it started runs.</summary>
    void ShowQueryBtn()
    {
        QueryBtn.Content = RefreshLabel(ServerList.SelectedItems.Count, !string.IsNullOrEmpty(ServerSearch.Text.Trim()), _queryBusy);
        QueryBtn.IsEnabled = !_queryBusy;
    }

    public static string RefreshLabel(int selected) => RefreshLabel(selected, false);

    /// <summary>With a search, none marked asks only the servers shown (it said "Refresh all"). Busy: a Refresh is running.</summary>
    public static string RefreshLabel(int selected, bool filtered, bool busy = false) =>
        busy ? Loc.T("Refreshing…")
        : selected <= 0 ? (filtered ? Loc.T("Refresh shown") : Loc.T("Refresh all")) : selected == 1 ? Loc.T("Refresh 1") : Loc.F("Refresh {0}", selected);

    /// <summary>
    /// Refresh with no server in the list: nothing to ask, so it says how to add one (with no server the click looked like it did
    /// nothing, or blamed the phone). Null when there are servers.
    /// </summary>
    public static string RefreshNothingText(int servers) =>
        servers > 0 ? null : Loc.T("No servers to refresh yet. Paste a server's IP:port in the box above, or import a file.");

    /// <summary>
    /// Unmarking a server (there was no way back to none marked): a click on the only marked row, a click on the empty
    /// part of the list, or Escape. Ctrl+click still adds and takes away as usual; buttons in a row and double-click work as before.
    /// </summary>
    void ServerList_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.ClickCount != 1 || Keyboard.Modifiers != ModifierKeys.None) return;
        if (OnRowControl(e.OriginalSource as DependencyObject, ServerList, out var row)) return;
        if (row == null) { ServerList.UnselectAll(); return; }
        if (row.IsSelected && ServerList.SelectedItems.Count == 1 && !InPlayerList(e.OriginalSource as DependencyObject)) { ServerList.UnselectAll(); e.Handled = true; }
    }

    /// <summary>
    /// The click landed on a button, scroll bar or text box inside a row (the star, the player count, Join), not on the row itself.
    /// <paramref name="row"/> is the row it is in (null: the empty part of the list).
    /// </summary>
    static bool OnRowControl(DependencyObject d, DependencyObject list, out ListBoxItem row)
    {
        row = null;
        for (; d != null && !ReferenceEquals(d, list); d = d is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            if (d is System.Windows.Controls.Primitives.ButtonBase or System.Windows.Controls.Primitives.ScrollBar or TextBox) return true;
            if (d is ListBoxItem li) { row = li; return false; }
        }
        return false;
    }

    void ServerList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && ServerList.SelectedItems.Count > 0) { ServerList.UnselectAll(); e.Handled = true; }
    }

    void SaveServers() { if (!_demo) Store.Save(Paths.File(AppIds.Files.Servers), _servers.ToList()); }

    /// <summary>A public IPv4 a game server can have. Local network addresses (the home router, the phone, a LAN) are refused:
    /// the kill switch would block them on every adapter except the phone and route them through it, which can cut the PC's DNS.</summary>
    /// <remarks>The rule is <see cref="ServerAddress.ValidIp"/>, which a backup's restore checks with too.</remarks>
    public static bool ValidIp(string ip) => ServerAddress.ValidIp(ip);

    /// <summary>A local network address: private networks, carrier NAT and link-local (what the Log calls "local network").</summary>
    public static bool IsLocalNet(string ip) => ServerAddress.IsLocalNet(ip);

    int ParseInto(string text, out List<string> ignored, out int dupes)
    {
        ignored = new();
        var port = DefaultPortOf(DefaultPortBox.Text);
        var keys = ParseServers(text, port, _servers.Select(s => s.Key).ToHashSet(), ignored, out dupes);
        foreach (var k in keys)
        {
            var at = k.LastIndexOf(':');
            _servers.Add(new ServerItem { Ip = k[..at], Port = int.Parse(k[(at + 1)..]), PlayersText = "—", PingText = "—", Map = "—" });
        }
        return keys.Count;
    }

    /// <summary>The default port in the box: 1 to 65535, anything else 27015. Adding used 27015 for 70000 but kept and
    /// showed 70000, also after a restart; adding, saving and the box now all go by this.</summary>
    public static int DefaultPortOf(string text) => int.TryParse(text?.Trim(), out var p) && p is >= 1 and <= 65535 ? p : 27015;

    public static List<string> ParseServers(string text, int defaultPort) => ParseServers(text, defaultPort, new HashSet<string>(), new List<string>(), out _);

    /// <summary>
    /// The new "IP:port" in a pasted text, in order. <paramref name="known"/> are the ones in the list (it grows with each new one, so
    /// a repeat in the same text counts once); <paramref name="dupes"/> counts the ones already there (a text with no IPv4
    /// said "already in the list"); what isn't a public IP:port goes to <paramref name="ignored"/>.
    /// </summary>
    public static List<string> ParseServers(string text, int defaultPort, ISet<string> known, List<string> ignored, out int dupes)
    {
        var added = new List<string>();
        dupes = 0;
        foreach (Match m in ServerRegex.Matches(text ?? ""))
        {
            var ip = string.Join(".", m.Groups[1].Value.Split('.').Select(o => int.TryParse(o, out var n) ? n.ToString() : o));
            if (!ValidIp(ip)) { ignored.Add(m.Value.Trim()); continue; }
            var p = defaultPort;
            if (m.Groups["port"].Success && (!int.TryParse(m.Groups["port"].Value, out p) || p < 1 || p > 65535)) { ignored.Add(m.Value.Trim()); continue; }
            if (!known.Add($"{ip}:{p}")) { dupes++; continue; }
            added.Add($"{ip}:{p}");
        }
        return added;
    }

    /// <summary>Nothing new in the text: already in the list, not a public IP:port, or no IPv4 at all (a name or an IPv6).</summary>
    public static string NothingAdded(int dupes, int ignored) =>
        ignored > 0 ? Loc.T("No valid IP:port.") + (dupes > 0 ? Loc.F(" {0} already in the list.", dupes) : "")
        : dupes > 0 ? Loc.T("Those servers are already in the list.")
        : Loc.T("No IPv4 address found. The app needs the server's IP:port, e.g. 1.2.3.4:27015 (names and IPv6 aren't supported).");

    async Task AddFromText(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) { Toast(Loc.T("Nothing to add."), false); return; }
        var n = ParseInto(text, out var ignored, out var dupes);
        SaveServers();
        ShowLastServer();
        if (n == 0 && ignored.Count == 0)
        {
            if (dupes == 0) Log.Info("Add servers: no IPv4 address in the text (names and IPv6 aren't supported).");
            Toast(NothingAdded(dupes, 0), false);
            return;
        }
        Log.Info($"Added {Fmt.CountEn(n, "server")}." + (ignored.Count > 0 ? " Ignored (not a public IP:port): " + string.Join(", ", ignored.Take(20)) + (ignored.Count > 20 ? $" and {ignored.Count - 20} more" : "") : ""));
        Toast(n > 0 ? AddedText(n, ignored.Count, _protOn, _s.NoPhone, _last?.Egress != null) : NothingAdded(dupes, ignored.Count), n > 0);
        _s.DefaultPort = DefaultPortOf(DefaultPortBox.Text);
        DefaultPortBox.Text = _s.DefaultPort.ToString();
        SaveSettings();
        await SyncNow(force: true);
        await QueryServers(true, queue: true);   // the new ones get asked even while the 30 s refresh runs
    }

    /// <summary>
    /// What adding means now ("added and protected" also showed with protection off and in No phone, where nothing is
    /// blocked or routed): through the phone, blocked until the phone is ready, or on the home IP.
    /// </summary>
    public static string AddedText(int added, int ignored, bool protOn, bool noPhone, bool egress)
    {
        var one = added == 1;
        var now = noPhone ? (one ? Loc.T("No phone mode: it sees your home IP.") : Loc.T("No phone mode: they see your home IP."))
            : !protOn ? (one ? Loc.T("Protection is off: it sees your home IP until you turn it on.") : Loc.T("Protection is off: they see your home IP until you turn it on."))
            : egress ? (one ? Loc.T("It goes through the phone.") : Loc.T("They go through the phone."))
            : one ? Loc.T("It stays blocked until the phone is connected and checked.") : Loc.T("They stay blocked until the phone is connected and checked.");
        return Loc.F("{0} added. {1}", Fmt.Count(added, "server"), now) + (ignored > 0 ? Loc.F(" {0} ignored.", ignored) : "");
    }

    async void AddServers_Click(object sender, RoutedEventArgs e)
    {
        // An empty box: say what goes in it and put the cursor there ("Nothing to add." left people clicking Add again)
        if (AddEmptyText(BulkInput.Text) is string empty) { Toast(empty, Tone.Info); BulkInput.Focus(); return; }
        var t = BulkInput.Text; BulkInput.Clear(); await AddFromText(t);
    }

    /// <summary>What Add says with nothing in the box (null when there is something to add).</summary>
    public static string AddEmptyText(string box) => !string.IsNullOrWhiteSpace(box) ? null
        : Loc.T("Type or paste a server's IP:port in the box first, like 1.2.3.4:27015. One or many at once, then Add.");

    async void PasteServers_Click(object sender, RoutedEventArgs e)
    {
        string t = null;
        try { t = Clipboard.GetText(); } catch { }
        await AddFromText(t);
    }

    /// <summary>Where to find IPs? The same help as the empty list, for a list that isn't empty.</summary>
    async void WhereIps_Click(object sender, RoutedEventArgs e) =>
        await Ask(Loc.T("Where to find server IPs"), ServersEmptyHelp.Text, Loc.T("OK"), null);

    async void ImportServers_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = Loc.T("Lists (*.txt;*.csv;*.cfg;*.log)") + "|*.txt;*.csv;*.cfg;*.log|" + Loc.T("All (*.*)") + "|*.*", Title = Loc.T("Choose a server list") };
        if (dlg.ShowDialog(this) != true) return;
        if (await ReadListFile(dlg.FileName) is string text) await AddFromText(text);
        else Toast(Loc.T("Couldn't read that file. Choose it again with Import."), false);
    }

    /// <summary>
    /// The chosen list's text, or null when it can't be read (a file gone or locked between the dialog and the read
    /// reached the app's last-resort error handler).
    /// </summary>
    public static async Task<string> ReadListFile(string path)
    {
        try { return await File.ReadAllTextAsync(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException or NotSupportedException)
        {
            Log.Warn("Import: couldn't read the list: " + ex.Message);
            return null;
        }
    }

    void ImportStartupFile()
    {
        var f = Path.Combine(Paths.AppDir, "importar.txt");
        if (!File.Exists(f)) return;
        _ = AddFromText(File.ReadAllText(f));
        try { File.Move(f, Path.Combine(Paths.Data, $"importar_feito_{DateTime.Now:yyyyMMdd_HHmmss}.txt")); } catch { }
    }

    async void BulkInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            e.Handled = true;
            var t = BulkInput.Text; BulkInput.Clear();
            await AddFromText(t);
        }
    }

    /// <summary>A search that hides every row of a list that has some: the list says "No … matches the search." instead of going blank.</summary>
    public static bool NoMatch(string query, int total, bool anyShown) => !string.IsNullOrWhiteSpace(query) && total > 0 && !anyShown;

    void ServerSearch_Changed(object sender, TextChangedEventArgs e)
    {
        var q = ServerSearch.Text.Trim();
        _serverView.Filter = string.IsNullOrEmpty(q) ? null : o =>
        {
            var s = (ServerItem)o;
            return s.Key.Contains(q, StringComparison.OrdinalIgnoreCase) || (s.ServerName ?? "").Contains(q, StringComparison.OrdinalIgnoreCase)
                || (s.Map ?? "").Contains(q, StringComparison.OrdinalIgnoreCase) || (s.Label ?? "").Contains(q, StringComparison.OrdinalIgnoreCase);
        };
        ServerNoMatch.Visibility = NoMatch(q, _servers.Count, _serverView.Cast<object>().Any()) ? Visibility.Visible : Visibility.Collapsed;
        ShowQueryBtn();
    }

    List<ServerItem> SelectedOrAll()
    {
        var sel = ServerList.SelectedItems.Cast<ServerItem>().ToList();
        return sel.Count > 0 ? sel : _serverView.Cast<ServerItem>().ToList();
    }

    /// <summary>
    /// Why there is no protected connection, in the Guard's words (with the phone plugged in but its IP still being
    /// checked, or its Wi-Fi on, the app said "Phone disconnected"). The Guard only leaves it empty when there is no phone at all.
    /// </summary>
    public static string NoLinkWhy(GuardReport rep) => rep?.EgressProblem ?? Loc.T("The phone isn't connected.");

    /// <summary>Join stopped with protection on: the connection's reason, or this server's route when the connection is there.</summary>
    public static string JoinBlockedText(string title, GuardReport rep, string routeText) => rep?.Egress == null
        ? Loc.F("Not joining {0}. {1}", title, NoLinkWhy(rep))
        : Loc.F("Not joining {0}: its route through the phone isn't confirmed ({1}).", title, routeText);

    /// <summary>The slot wait can't ask the server now: no connection, protection turned off since, or the phone's reason.</summary>
    public static string SlotNoLinkText(string title, bool onHome, bool protOn, GuardReport rep) =>
        onHome ? Loc.F("Waiting for a slot on {0}: no connection.", title)
        : !protOn ? Loc.F("Waiting for a slot on {0}: protection is off.", title)
        : Loc.F("Waiting for a slot on {0}. {1}", title, NoLinkWhy(rep));

    async void QueryServers_Click(object sender, RoutedEventArgs e) => await QueryServers(false);

    /// <summary>The servers are asked (A2S and their ping) only while the Servers page's part is on.</summary>
    public static bool ServersAsked(Parts parts) => PartOfPage("Servers") is not AppPart part || parts.Has(part);

    /// <summary>A Refresh or new servers came in while the servers were being asked: one more round right after.</summary>
    bool _queryAgain;

    /// <summary>A Refresh clicked by hand is running: its button says so and waits (3 clicks in a second on it were common).</summary>
    bool _queryBusy;

    async Task QueryServers(bool quiet, bool queue = false)
    {
        // Servers off (the phone part) asks no server, also on the home connection, where PhoneWork doesn't
        // hold it: no A2S, no ping, and nothing queued for later
        if (_demo || !ServersAsked(_s.Parts)) return;
        if (!quiet && RefreshNothingText(_servers.Count) is string none)
        {
            Toast(none, Tone.Info);
            BulkInput.Focus();
            return;
        }
        if (_querying)
        {
            if (!quiet || queue) _queryAgain = true;
            if (!quiet) Toast(Loc.T("Already asking the servers: one moment."), Tone.Info);
            return;
        }
        // No phone mode: the game uses the home connection, so the servers are asked from there too.
        // Protection off with "Use the app with protection off": the same, on purpose.
        var egress = OnHome && _last?.Unprotected == true ? HomeAdapter : _last?.Egress;
        if (egress?.LocalIp == null)
        {
            if (!quiet) Toast(OnHome ? Loc.T("No connection to ask the servers through.")
                : !_protOn ? Loc.T("Protection is off: the servers aren't asked over your home network. Turn it on to see players and ping (or Page settings > Use the app with protection off).")
                : NoLinkWhy(_last) + Loc.T(" Servers aren't asked over your home network."), false);
            // Nothing is asked now: the last answers would read as live
            foreach (var srv in _servers) ClearLive(srv);
            return;
        }
        _querying = true;
        if (!quiet) { _queryBusy = true; ShowQueryBtn(); }
        try
        {
            var targets = quiet ? _servers.ToList() : SelectedOrAll();
            var gate = new SemaphoreSlim(8);
            var ok = 0;
            var notAsked = OnHome ? 0 : targets.Count(srv => !Routed(srv));
            await Task.WhenAll(targets.Select(async srv =>
            {
                await gate.WaitAsync();
                try { if (await QueryOne(srv, egress)) Interlocked.Increment(ref ok); }
                finally { gate.Release(); }
            }));
            if (!quiet) Toast(RespondedText(ok, targets.Count, notAsked), ok > 0);
        }
        finally
        {
            _querying = false;
            if (_queryBusy) { _queryBusy = false; ShowQueryBtn(); }
        }
        ApplyServerBans();   // the network of a ban is known by name only after the server answers
        await CheckFollowed();
        if (_queryAgain) { _queryAgain = false; await QueryServers(true); }
    }

    /// <summary>Name, map, players and ping of one server, only through the phone. False if it didn't answer (or isn't routed).</summary>
    async Task<bool> QueryOne(ServerItem srv, Adapter egress)
    {
        if (!OnHome && !Routed(srv)) { ClearLive(srv); return false; }
        try
        {
            var info = await A2S.Query(srv.Ip, srv.Port, egress.LocalIp);
            srv.ServerName = info.Name;
            srv.Map = info.Map;
            srv.PlayerCount = info.Players;
            srv.Bots = info.Bots;
            srv.MaxPlayers = info.MaxPlayers;
            srv.PlayersText = info.Bots > 0 ? Loc.F("{0}/{1} ({2} bots)", info.Players, info.MaxPlayers, info.Bots) : $"{info.Players}/{info.MaxPlayers}";
            srv.PingMs = info.PingMs;
            srv.PingText = Loc.F("{0} ms", info.PingMs);
            // Some servers answer the player list only now and then: keep the last one for 2 min instead of flipping to "hidden".
            if (info.PlayerList != null) { srv.Players = ToRows(srv, info.PlayerList); srv.PlayersAt = DateTime.Now; }
            else if (info.Players == 0 || DateTime.Now - srv.PlayersAt > TimeSpan.FromMinutes(2)) srv.Players = null;
            srv.PlayersHidden = info.Players > 0 && srv.Players == null;
            srv.Answered = true;
            srv.AnsweredAt = DateTime.Now;
            Log.Again("servers-query|");
            return true;
        }
        catch (Exception ex)
        {
            if (!A2S.NoAnswer(ex)) Log.WarnOnce("servers-query|" + ex.GetType().Name, $"Servers: asking a server failed ({ex.GetType().Name}: {ex.Message}), so it shows no ping or players.");
            ClearLive(srv);
            srv.Answered = false;
            return false;
        }
    }

    /// <summary>With protection on, a server is only asked once Windows sends it through the phone.</summary>
    bool Routed(ServerItem srv) => _last?.RouteOk.TryGetValue(srv.Ip, out var routed) == true && routed;

    /// <summary>
    /// A row without an answer now (not asked, or no answer): no map, players, bar or ping from an older answer. The name stays,
    /// it is still that server ("12/20" and "35 ms" stayed for good after protection was turned off).
    /// </summary>
    public static void ClearLive(ServerItem srv)
    {
        srv.PingMs = -1;
        srv.PingText = "—";
        srv.PlayersText = "—";
        srv.Map = "—";
        srv.Players = null;
        srv.PlayersHidden = false;
        srv.PlayerCount = 0;
        srv.Bots = 0;
        srv.MaxPlayers = 0;
        srv.Answered = null;
    }

    /// <summary>
    /// The server has no slot for you: the players without the bots fill it (the server drops a bot to let a player in).
    /// The count on screen still shows the bots.
    /// </summary>
    public static bool IsFull(int players, int bots, int max) => max > 0 && players - bots >= max;

    /// <summary>The Refresh toast: servers not asked (no route through the phone yet) aren't counted as not answering.</summary>
    public static string RespondedText(int ok, int total, int notAsked) =>
        Loc.F("{0} of {1} responded", ok, Fmt.Count(total, "server")) + (notAsked > 0 ? Loc.F(" ({0} not asked: not routed through the phone yet).", notAsked) : ".");

    void AutoQuery_Click(object sender, RoutedEventArgs e) { _s.AutoQuery = AutoQueryBox.IsChecked == true; SaveSettings(); }

    void CopyServers_Click(object sender, RoutedEventArgs e)
    {
        var list = SelectedOrAll();
        if (list.Count == 0) return;
        Copy(sender, string.Join("\r\n", list.Select(s => s.Key)), Loc.F("{0} copied.", Fmt.Count(list.Count, "server")));
    }

    async void RemoveServers_Click(object sender, RoutedEventArgs e)
    {
        var sel = ServerList.SelectedItems.Cast<ServerItem>().ToList();
        if (sel.Count == 0) { Toast(Loc.T("Select the servers to remove first."), false); return; }
        foreach (var s in sel) _servers.Remove(s);
        SaveServers();
        var still = _servers.Select(s => s.Ip).ToHashSet();
        var gone = sel.Select(s => s.Ip).Where(ip => !still.Contains(ip)).Distinct().ToList();
        // The kill switch stops covering these IPs only after their routes are gone (no leak window for the ones that stay).
        if (!_demo && gone.Count > 0) await _guard.RemoveIps(gone, _s);
        Log.Info($"Removed {Fmt.CountEn(sel.Count, "server")}.");
        UpdateQuickInfo();   // the last server may be gone: no "+ rejoin" then
        await SyncNow(force: true);
        UpdateStatusUi();
    }

    void SrvCopyConnect_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ServerItem s) return;
        try { Clipboard.SetText("connect " + s.Key); Toast(Loc.F("Copied: connect {0}", s.Key), true); } catch { Toast(Loc.T("Couldn't copy. Try again."), false); }
    }

    void SrvFav_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ServerItem s) return;
        s.Favorite = !s.Favorite;
        _serverView.Refresh();
        SaveServers();
    }

    async void SrvConnect_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ServerItem s) await Join(s);
    }

    async void ServerList_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        // The double click reaches the list even when a button in the row took both clicks (the star, the player count
        // or the row's Join also joined the server)
        if (OnRowControl(e.OriginalSource as DependencyObject, ServerList, out _) || InPlayerList(e.OriginalSource as DependencyObject)) return;
        if ((e.OriginalSource as FrameworkElement)?.DataContext is ServerItem s) await Join(s);
    }

    /// <summary>Join from a button, the list, a notice or a free slot: with the command feedback.</summary>
    Task Join(ServerItem s, bool fromSlotWait = false, bool full = false, bool freshSteam = false) =>
        RunCommand(Loc.T("Join"), Loc.F("joining {0}…", s.Title), () => Connect(s, fromSlotWait, full: full, freshSteam: freshSteam));

    /// <summary>Join when Explorer couldn't open the steam:// link: what to do (the link itself, with the server's IP, stays in the Log).</summary>
    public const string JoinSteamErrorText = "Couldn't open Steam to join. Open Steam, then press Join again.";

    /// <summary>
    /// How the join reaches CS2. steam://connect makes Steam ask the server first: one that shows full stays in Steam's own
    /// "Game Info" window and never reaches CS2 (Join anyway did nothing). A server that shows full goes as a launch option of
    /// CS2 instead (+connect), which the open CS2 takes straight away. Sent from the same place, after the same checks.
    /// </summary>
    public static string ConnectUrl(string key, bool full) =>
        full ? $"steam://rungame/730/76561202255233023/+connect%20{key}" : $"steam://connect/{key}";

    /// <summary>The words after a Join anyway: what to do if Steam still kept the join, with the console command copied.</summary>
    public static string JoinAnywayTip(string title, bool copied, bool protectionOff) =>
        Loc.F("If Steam shows a \"Game Info\" window for {0} instead, close it and type the connect command in CS2's console (the ~ key).", title)
        + (copied ? Loc.T(" It is copied: paste it there.") : "")
        + (protectionOff ? Loc.T(" Protection is off: turn it on first, or the server sees your home IP.") : "");

    /// <summary>After a Join anyway: copies "connect ip:port" and says what to do if Steam still kept the join.</summary>
    void JoinAnywayHelp(ServerItem s)
    {
        var copied = false;
        try { Clipboard.SetText(Cs2ConsoleConnect(s.Key)); copied = true; } catch { }
        Toast(JoinAnywayTip(s.Title, copied, ProtectionChanged(OnHome, _protOn, _distrust)), Tone.Info);
    }

    /// <summary>The console command that joins a server: what Join anyway copies.</summary>
    public static string Cs2ConsoleConnect(string key) => $"connect {key}";

    /// <summary>Right before the connect: protection that was on for the checks is off now, or the phone's IP isn't trusted any more.
    /// On the home connection on purpose (No phone, Use the app with protection off) there is nothing to lose.</summary>
    public static bool ProtectionChanged(bool onHome, bool protOn, bool distrust) => !onHome && (!protOn || distrust);

    /// <summary>The Log line when a join stops at "Protection is off" without a yes: not joined, and CS2 not opened for it.</summary>
    public static string ProtectionOffNoJoin(string server, bool cs2Running) =>
        $"Not joining {server}: protection is off and wasn't turned on" + (cs2Running ? "." : ", so CS2 wasn't opened.");

    /// <summary>
    /// Joins through the phone after all the checks. True when CS2 was sent to the server (or a slot wait started).
    /// <paramref name="freshSteam"/>: Steam is restarted for this join (Restart Steam and rejoin), so what the restart settles isn't asked.
    /// </summary>
    async Task<bool> Connect(ServerItem s, bool fromSlotWait = false, bool openWith = true, bool full = false, bool freshSteam = false)
    {
        Step(Loc.F("joining {0}…", s.Title));
        _wanted ??= AskedNow(s);
        // A slot someone else took in these seconds: steam://connect would leave the join in Steam's own "Game Info" window, waiting there
        // where the app can't cancel it. Straight to CS2, the server answers at once
        if (fromSlotWait && !full) full = _wanted.Straight = true;
        if (!_demo)
        {
            // No phone mode: you chose the home connection, so there is no protection to wait for.
            // Protection off: joining would show the server your home IP. One question turns it on and goes on with the join.
            // With "Use the app with protection off" on, you chose that: the join goes ahead on the home connection.
            if (!_protOn && !OnHome)
            {
                if (!await Ask(Loc.T("Protection is off"), Loc.F("{0} would see your home IP. Turn protection on and join through the phone?", s.Title), Loc.T("Turn on and join")))
                {
                    // Said in the Log too: after a Next account the question was the only word of why CS2 never opened
                    Log.Info(ProtectionOffNoJoin(s.Key, Steam.Cs2Running));
                    return false;
                }
                bool on;
                using (CancelOnly()) on = await TurnProtectionOn(ask: false);
                if (!on || CommandCancelled) return false;
            }
            if (!await OrCancelled(SyncNow(force: true))) return false;
            if (!OnHome && (_distrust || _cDiff.Ok == false)) { Toast(Loc.T("Not joining: the phone IP is the same as your home IP."), false); return false; }
            var fullOk = _last?.Egress != null && _last.EffectiveMode == "all" && _last.FullModeOk;
            if (!OnHome && s.Protected != true && !fullOk)
            {
                Toast(JoinBlockedText(s.Title, _last, s.RouteText), false);
                return false;
            }
            // The two known causes of the "No Steam logon" kick: Steam in offline mode, or Steam on a different network than CS2.
            if (Steam.WantsOffline(Steam.InUseSteamId()) && !await Ask(Loc.T("Steam is in offline mode"),
                    Loc.T("In offline mode Steam does not confirm your account, and the server kicks you with \"No Steam logon\" after a few minutes.") + "\n\n" +
                    Loc.T("Turn off \"Offline mode\" in Accounts and log in to the account again."), Loc.T("Join anyway")))
                return false;
            if (ActiveAccount() is AccountItem acc && acc.BanFor(s.Key, s.ServerName, s.Network) is { } ban && !await Ask(Loc.F("{0} was banned here", acc.Name),
                    (ban.Key == s.Key ? Loc.F("{0} banned {1}", s.Title, acc.Name) : Loc.F("{0}, in the same community as {1}, banned {2}", ban.Value?.Name ?? ban.Key, s.Title, acc.Name))
                    + Loc.F(" on {0}. Communities usually share their ban list, and if the ban is on the account, a new IP won't help.", Fmt.When(ban.Value?.At)) + "\n\n" + BanJoinTip(_s.HotkeySwitch, OnHome),
                    Loc.T("Join anyway")))
                return false;
            // beta.13: the IP the server would see was banned there (any account): never joined with it, protection on or off
            if (IpBanOn(s) is { } ib && !await LeaveBannedIp(s, ib)) return false;
            if (!freshSteam && !await WaitAfterCrash(s)) return false;
            var showsFull = false;
            if (!fromSlotWait && (OnHome ? HomeAdapter : _last?.Egress) is Adapter eg)
            {
                var asking = QueryOne(s, eg);
                if (!await OrCancelled(asking)) return false;
                showsFull = await asking && IsFull(s.PlayerCount, s.Bots, s.MaxPlayers);
            }
            if (showsFull)
            {
                if (await Ask(Loc.T("Server is full"), FullText(s.Title, s.PlayersText), Loc.T("Wait for a slot"), Loc.T("Join anyway"))) { StartSlotWait(s, freshSteam); return true; }
                if (!_dialogCancelClicked) return false;   // Escape: neither
                Log.Info($"{s.Key} shows full ({Loc.En(s.PlayersText)}): joining anyway, as asked.");
                full = true;
            }
            // The restart was the click itself: after the checks that keep the home IP hidden, no question about Steam's session or network.
            // Only one, when CS2 is on a server by now: the restart closes it
            if (freshSteam) return !CommandCancelled && await SteamRestartAllowed(s) && await RestartSteamAndConnect(s, openWith, full);
            if (!SteamReady && !await WaitSteamReady(60) && !await Ask(Loc.T("Steam has no session yet"),
                    Loc.T("Steam has not reconnected to Valve yet (for example, after you changed the IP). If you join now, the server kicks you with \"No Steam logon\" after a few minutes."),
                    Loc.T("Join anyway")))
                return false;
            var steamStep = SteamNetworkStep(_s.SteamOnEgress, _last?.SteamOnEgress, _autoJoining,
                nothingToCut: _autoJoining && _last?.SteamOnEgress == false && SteamRestartCutsNothingNow());
            if (steamStep == SteamNetwork.Restart)
            {
                if (CommandCancelled) return false;
                Log.Info($"Automation join: Steam is connected through the home network and nothing runs in it, so it restarts through the phone before joining {s.Key}.");
                return await RestartSteamAndConnect(s, openWith, full);
            }
            if (steamStep == SteamNetwork.JoinAnyway)
                Log.Info($"Automation join: Steam is connected through the home network, not the phone. Joining {s.Key} anyway ("
                    + (Steam.Cs2Running ? "Restart Steam would close CS2" : "a Steam restart would cut a game, Idle or Achievements, or stop at Steam's login screen") + "); restart Steam before your next match.");
            if (steamStep == SteamNetwork.Ask)
            {
                if (await Ask(Loc.T("Steam is on another network"),
                        Loc.T("CS2 goes through the phone, but Steam is connected through your home network. When Steam reconnects, the server kicks you with \"No Steam logon\".") + "\n\n" +
                        Loc.F("Restart Steam through the phone and join {0}?", s.Title) + (Steam.Cs2Running ? Loc.T(" CS2 closes and opens again.") : ""),
                        Loc.T("Restart and join"), Loc.T("Join anyway")))
                    return await RestartSteamAndConnect(s, openWith, full);
                if (!_dialogCancelClicked) return false;   // X or Escape: neither, so no join
            }
            if (CommandCancelled) return false;
        }
        if (_demo) { Toast(Loc.F("Demo: joining {0}.", s.Title), true); MarkLast(s); return true; }
        try
        {
            if (!Steam.Cs2Running && Steam.Exe is string steam && File.Exists(steam))
            {
                // With CS2 closed, a connect sent at launch gets lost while the main menu loads: open CS2, wait for the menu, then connect.
                await StopCs2IdleBeforeLaunch();
                if (!StillWanted(s)) return false;
                _wanted.OpensCs2 = true;
                if (openWith) OpenWithCs2();
                var log = Cs2ConsoleLog();
                var menu = new ConsoleTail();
                menu.StartAt(log);
                ConfigsBeforeCs2();
                _cs2MenuSeen = false;   // this CS2 hasn't got to its menu yet, whatever the last one did
                Steam.Launch(Cs2Launch.SteamArgs);
                JoinStarted(s);
                return await ConnectWhenMenuReady(s, log, menu, full);
            }
            // The waits above (after a crash up to 5 min, Steam up to 60 s) leave time to turn protection off; the
            // join with CS2 closed checks again before it connects, this one too
            if (ProtectionChanged(OnHome, _protOn, _distrust))
            {
                Log.Warn($"Not joining {s.Key}: protection changed while the join was waiting.");
                Toast(Loc.F("Not joining {0}: protection changed while the join was waiting.", s.Title), false);
                return false;
            }
            // CS2 open but still loading (opened by hand or by Steam a moment ago): the connect would get lost before its menu, as with
            // CS2 closed, and "CS2 opens: join…" said Joined with CS2 left in the menu. It waits for the menu first.
            // (the Cs2Opened automations run as the process appears, before the console tick has read CS2's start; a CS2 known to
            // write no console log has no menu to wait for)
            if (_cs2Flags != false && WaitForMenu(Steam.Cs2Running, _cs2MenuSeen, _cs2StartedAt ?? Cs2Launch.StartedAt(), DateTime.Now) && Cs2ConsoleLog() is string loading)
            {
                var menu = new ConsoleTail();
                menu.StartAt(loading);
                Log.Info($"CS2 is still loading: joining {s.Key} once its menu is ready.");
                JoinStarted(s);
                return await ConnectWhenMenuReady(s, loading, menu, full, alreadyOpen: true);
            }
            if (!StillWanted(s)) return false;
            if (AutoJoinPullsOut(s)) return false;
            NoteJoinSent(s);
            Steam.OpenUrl(ConnectUrl(s.Key, full));
            JoinStarted(s);
            if (full && !_wanted.Straight) JoinAnywayHelp(s);
            return true;
        }
        // the steam:// address and Explorer's words go to the Log only: on screen (and in a recording) just what to do
        catch (Exception ex) { Log.Error("Join: " + Loc.En(ex.Message)); Toast(Loc.T(JoinSteamErrorText), Tone.Error); return false; }
    }

    /// <summary>
    /// Join on an IP that was banned on <paramref name="s"/>: says so and offers the fix (Change IP, or protection on when the server
    /// would see the home IP). True only once the IP the server sees is no longer that one.
    /// </summary>
    async Task<bool> LeaveBannedIp(ServerItem s, (string Account, string Key, ServerBan Ban) ib)
    {
        var text = IpBanText(s.Title, ShownIp(ib.Ban.Ip), ib.Account, ib.Ban.At, PingedOnHome, _s.NoPhone);
        Log.Warn($"Not joining {s.Key}: the IP the server would see was banned on {ib.Key} on {ib.Ban.At:g} ({ib.Account}).");
        if (_s.NoPhone) { Toast(text, Tone.Error); return false; }
        if (PingedOnHome)
        {
            if (!await Ask(Loc.T("This IP was banned here"), text, Loc.T("Turn on protection"), Loc.T("Cancel"))) return false;
            bool on;
            using (CancelOnly()) on = await TurnProtectionOn(ask: false);
            if (!on || CommandCancelled) return false;
            await RefreshPublicIps();
        }
        else
        {
            if (!SwitchChangesIp && !IphoneByHand) { Toast(text, Tone.Error); return false; }
            if (!await Ask(Loc.T("This IP was banned here"), text, Loc.T("Change IP"), Loc.T("Cancel"))) return false;
            if (!await ChangeIp(confirm: false)) return false;
        }
        if (IpBanOn(s) is not null) { Toast(Loc.F("The IP is still one {0} banned. Not joining.", s.Title), Tone.Error); return false; }
        return true;
    }

    void JoinStarted(ServerItem s)
    {
        Diag.Write("join", new { server = s.Key, name = s.Title, isProtected = s.Protected, mode = _last?.EffectiveMode, steamOnEgress = _last?.SteamOnEgress, steamIps = _last?.Steam.LocalIps });
        Log.Ok(JoinLogText(s.Key, _s.NoPhone, OnHome, _last != null && HomeIsPhone(_last)));
        Toast(Loc.F("Opening {0} in Steam…", s.Title), true);
        _appJoin.Joined(s.Key, DateTime.UtcNow);   // Discord's "where" when console.log can't say (MainWindow.Extras.cs, PresenceNow)
        MarkLast(s);
        // You went to another server (or into this one) while waiting for a slot: the wait ends, or a slot freeing up later
        // joined the server you were waiting for and took you out of the game you were in
        if (SlotWaitEnds(_slotServer?.Key, s.Key) is string waited)
        {
            Log.Info(waited == s.Key ? $"Stopped waiting for a slot on {waited}: joined it." : $"Stopped waiting for a slot on {waited}: you joined {s.Key}.");
            StopSlotWait();
        }
    }

    /// <summary>The server whose slot wait a join ends: any join does (the one waited for, or another you chose instead). Null with no wait.</summary>
    public static string SlotWaitEnds(string waiting, string joined) => waiting != null && joined != null ? waiting : null;

    /// <summary>The Log line of a join: which connection it went on (with no other network the "home" one is the phone).</summary>
    public static string JoinLogText(string key, bool noPhone, bool onHome, bool homeIsPhone)
    {
        if (!noPhone && !onHome) return $"Joining {key} through the phone.";
        var why = noPhone ? "no phone mode" : "protection is off";
        return homeIsPhone ? $"Joining {key} on the phone's connection ({why}, and the PC has no other network)." : $"Joining {key} on your home connection ({why}).";
    }

    /// <summary>The adapter Windows uses for the rest of the PC is the phone's (the PC has no other network). Also read by RestOfPc.</summary>
    public static bool HomeIsPhone(GuardReport rep) =>
        rep.PcDefaultIsEgress || rep.Adapters.FirstOrDefault(a => a.Index == rep.PcDefaultIndex)?.IsPhone == true
        || (rep.PhoneIndex >= 0 && rep.PcDefaultIndex == rep.PhoneIndex);

    public enum Cs2OpenStep { Wait, SteamAsks, GiveUp, Join }

    /// <summary>
    /// A join with CS2 open waits for its menu first while it is still loading: its console hasn't shown the menu or a server since it
    /// started, and it started less than the menu's wait ago (one that has run longer, or whose start Windows won't say, joins at once,
    /// as before: a console log that is off would otherwise hold every join).
    /// </summary>
    public static bool WaitForMenu(bool cs2Running, bool menuSeen, DateTime? cs2StartedAt, DateTime now) =>
        cs2Running && !menuSeen && cs2StartedAt is DateTime at && now >= at && now - at < TimeSpan.FromSeconds(DataNow.Value(DataParam.Cs2MenuWaitSeconds));

    /// <summary>Seconds without cs2.exe before the app says Steam may be asking something (Cloud Conflict, an update, a EULA).</summary>
    public const int Cs2SteamAsksAfter = 20;
    /// <summary>Seconds without cs2.exe before the join gives up. Room to answer Steam's question first.</summary>
    public const int Cs2OpenGiveUp = 150;
    /// <summary>Seconds for the main menu once cs2.exe runs, however late it opened.</summary>
    public const int Cs2MenuWait = 90;

    /// <summary>CS2 was open during that wait and has been gone this many seconds: you closed it, so opening it again doesn't join.</summary>
    public const int Cs2GoneAfter = 5;

    /// <summary>
    /// What the wait after opening CS2 does at second <paramref name="sec"/> (Steam's "Cloud Conflict" kept CS2 from
    /// opening, and Next account showed "Opening CS2…" for 2 min with no word of why). Steam's question shows inside
    /// Steam's own window, so the app can't see it: after 20 s without CS2 it says Steam may be asking, once, and never answers
    /// for you. Once CS2 runs, its menu gets 90 s from then.
    /// </summary>
    public static Cs2OpenStep Cs2OpenNext(int sec, int? cs2SeenAt, bool menuReady) =>
        menuReady ? Cs2OpenStep.Join
        : cs2SeenAt is int seen ? (sec - seen >= DataNow.Value(DataParam.Cs2MenuWaitSeconds) ? Cs2OpenStep.Join : Cs2OpenStep.Wait)
        : sec >= DataNow.Value(DataParam.Cs2OpenGiveUpSeconds) ? Cs2OpenStep.GiveUp
        : sec == Cs2SteamAsksAfter ? Cs2OpenStep.SteamAsks
        : Cs2OpenStep.Wait;

    /// <summary>The words when CS2 hasn't opened after 20 s: Steam is likely waiting for an answer only you can give.</summary>
    public static string Cs2NotOpenText(string server) =>
        Loc.F("CS2 hasn't opened yet. Steam may be waiting for you: a Cloud Conflict (Cloud Save or Local Save), an update or an agreement. Answer it in Steam and the app joins {0} when CS2 opens. Cancel at the top stops the join.", server);

    /// <summary>After opening CS2: waits for its main menu (the console shows the menu's "loopback" map), then joins.</summary>
    /// <param name="alreadyOpen">CS2 was already open and loading (<see cref="WaitForMenu"/>): the app's own console reading may see the
    /// menu first, between two of this wait's reads.</param>
    async Task<bool> ConnectWhenMenuReady(ServerItem s, string log, ConsoleTail menu, bool full = false, bool alreadyOpen = false)
    {
        ShowProgress(Loc.F("Opening CS2. It joins {0} when the main menu is ready. Cancel at the top stops the join…", s.Title));
        using var wait = CommandWait();
        try
        {
            var ready = false;
            int? seen = null;
            var gone = 0;
            for (var sec = 1; ; sec++)
            {
                await Task.Delay(1000);
                if (CommandCancelled) return false;
                if (Steam.Cs2Running)
                {
                    if (seen == null && sec > Cs2SteamAsksAfter) ShowProgress(Loc.F("Opening CS2. It joins {0} when the main menu is ready. Cancel at the top stops the join…", s.Title));
                    seen ??= sec;
                    gone = 0;
                    // cs2.exe wasn't found before it opened (the join then waited the whole 2 min): the running CS2 says where it is
                    if (log == null && (log = Cs2ConsoleLog()) != null) menu.StartAt(log);
                    if (log != null) ready = menu.ReadNew(log).Any(Cs2Console.IsMenu);   // a new console.log (-conclearlog) is read from its start
                    ready |= alreadyOpen && _cs2MenuSeen;
                }
                else if (seen != null && ++gone >= Cs2GoneAfter) break;   // said below, as a CS2 that closed before its menu
                var step = Cs2OpenNext(sec, seen, ready);
                if (step == Cs2OpenStep.Join) break;
                if (step == Cs2OpenStep.GiveUp)
                {
                    Log.Warn($"CS2 didn't open in {DataNow.Value(DataParam.Cs2OpenGiveUpSeconds)} s, so {s.Key} wasn't joined.");
                    Toast(Loc.F("CS2 didn't open, so {0} wasn't joined. If Steam asked you something, answer it there and join again.", s.Title), false);
                    return false;
                }
                if (step == Cs2OpenStep.SteamAsks)
                {
                    Log.Warn($"CS2 hasn't opened {Cs2SteamAsksAfter} s after Steam was asked to open it: Steam may be waiting for an answer (Cloud Conflict, an update, an agreement).");
                    var text = Cs2NotOpenText(s.Title);
                    ShowProgress(text);
                    Sound(Tones.Kind.Ask);
                    Toast(text, Tone.Warn, Loc.T("Show Steam"), () => { try { Steam.OpenUrl("steam://open/main"); } catch (Exception ex) { Log.Warn("Show Steam: " + ex.Message); } return Task.CompletedTask; });
                }
            }
            if (ready) await Task.Delay(2000);
            // Cancel and protection are read again after the last wait, right before the join is sent
            // (a Cancel in those 2 s still joined).
            if (CommandCancelled) return false;
            if (!Steam.Cs2Running) { Log.Warn($"CS2 closed before its menu, so {s.Key} wasn't joined."); Toast(Loc.F("CS2 didn't open, so {0} wasn't joined.", s.Title), false); return false; }
            if (!OnHome && (!_protOn || _distrust)) { Log.Warn($"Not joining {s.Key}: protection changed while CS2 was opening."); Toast(Loc.F("Not joining {0}: protection changed while CS2 was opening.", s.Title), false); return false; }
            if (!StillWanted(s)) return false;
            if (AutoJoinPullsOut(s)) return false;
            NoteJoinSent(s);
            Steam.OpenUrl(ConnectUrl(s.Key, full));
            Log.Info($"CS2 menu {(ready ? "ready" : $"not seen {DataNow.Value(DataParam.Cs2MenuWaitSeconds)} s after CS2 opened")}: joining {s.Key}.");
            if (full && !_wanted.Straight) JoinAnywayHelp(s);
            return true;
        }
        catch (Exception ex) { Log.Error("Join after opening CS2: " + ex.Message); return false; }
        finally { HideProgress(); }
    }

    // ------------------------------------------------------------ Full server: wait for a slot

    ServerItem _slotServer;
    readonly System.Windows.Threading.DispatcherTimer _slotTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    bool _slotChecking;
    /// <summary>The wait started from Restart Steam and rejoin: the join it ends in restarts Steam first too.</summary>
    bool _slotFreshSteam;

    void StartSlotWait(ServerItem s, bool freshSteam = false)
    {
        _slotServer = s;
        _slotFreshSteam = freshSteam;
        _slotStartedOn = Steam.Cs2Running ? _consoleServer : null;
        _slotStartedOnValve = Steam.Cs2Running && _kicks.OnValve;
        _slotWanted = new(s.Key, Cs2PlaceNow(), OnHome) { ByItself = true };
        _slotOnlyTells = null;
        _slotStartedInMatch = _match.InMatch;
        SlotAutoBox.IsChecked = true;
        SlotJoinBtn.Visibility = Visibility.Collapsed;
        SlotText.Text = Loc.F("Waiting for a slot on {0} ({1}).", s.Title, s.PlayersText);
        SlotBar.Visibility = Visibility.Visible;
        Log.Info($"Waiting for a free slot on {s.Key} ({Loc.En(s.PlayersText)}).");
        _slotTimer.Tick -= SlotTick;
        _slotTimer.Tick += SlotTick;
        // The timer keeps the context it starts in: a wait chosen in an automation's join would stay "an automation's" for good
        using (ExecutionContext.IsFlowSuppressed() ? default(IDisposable) : ExecutionContext.SuppressFlow()) _slotTimer.Start();
    }

    /// <summary>
    /// The list's count is what the server shows: many keep spectator or reserved slots it doesn't count (the "full" server a console
    /// connect still got into). Join anyway asks the server itself; a real "full" comes back from CS2's console and the app
    /// tries again every 15 s (RetryFull). CS2 has no command to ask for a spectator slot: with the teams full the server puts you there.
    /// </summary>
    public static string FullText(string title, string players) =>
        Loc.F("{0} shows as full ({1}). Many servers keep spectator or reserved slots the list doesn't count: Join anyway asks the server itself, and if the teams are full you come in as a spectator (pick a team when a slot frees up).", title, players)
        + "\n\n" + Loc.T("Or wait for a slot: the app checks every 5 s and joins (or tells you) when one opens.");

    /// <summary>
    /// A free slot (or the retry on a full server) only joins by itself when nothing else runs and no question is open (else
    /// the join was refused as "still busy" and the wait was gone, or it took over a waiting command and closed your question).
    /// </summary>
    public static bool SlotAutoJoins(bool autoOn, bool busy, bool dialogOpen) => autoOn && !busy && !dialogOpen;

    /// <summary>
    /// A free slot found while a command runs (no question open): the wait goes on and joins at the next check once the command ends.
    /// A question stays yours to answer: then the app tells you and stops, as before.
    /// </summary>
    public static bool SlotKeepsWaiting(bool autoOn, bool busy, bool dialogOpen) => autoOn && busy && !dialogOpen;

    /// <summary>A command, an IP change, an account switch or a rejoin is running: a new command would be refused or take over.</summary>
    bool CommandBusy => _command != null || IpChanging || _switching || _rejoining;

    /// <summary>
    /// Change IP is running, or still checking the new IP after its steps (the guided iPhone change too): a second change or an
    /// automation started then made the first one's new IP "not confirmed".
    /// </summary>
    bool IpChanging => _changingIp || _ipChangeQuiet;

    void StopSlotWait()
    {
        _slotTimer.Stop();
        _slotServer = null;
        _slotWanted = null;
        SlotBar.Visibility = Visibility.Collapsed;
    }

    /// <summary>
    /// A wait for a slot on <paramref name="slot"/> ends once CS2 is somewhere else than where the wait started
    /// (<paramref name="startedOn"/>, the server CS2 was on then, null in the menu or closed): a Valve match (a free slot would pull you
    /// out of it: an abandon and its cooldown), another community server you went to (out of that game), or the one waited for (you are
    /// in). The menu doesn't end it, nor the server you were already playing on while you waited. As the retry on a full server
    /// (FullRetryStops). A wait started in a Valve match (<paramref name="startedOnValve"/>, still that match: SlotStillOnStartValve)
    /// goes on there, as you asked for it from that game.
    /// </summary>
    public static bool SlotWaitStops(string slot, string startedOn, string consoleServer, bool onValve, bool startedOnValve = false) =>
        slot != null && (onValve && !startedOnValve || consoleServer != null && consoleServer != startedOn);

    /// <summary>
    /// The wait started in a Valve match and CS2 is still in it. Once CS2 leaves it (the menu, or closed), a Valve game after that is
    /// another one, and ends the wait.
    /// </summary>
    public static bool SlotStillOnStartValve(bool startedOnValve, bool cs2Running, bool onValve) => startedOnValve && cs2Running && onValve;

    /// <summary>The server CS2 was on when the wait for a slot started (null: the menu, or CS2 closed).</summary>
    string _slotStartedOn;
    /// <summary>The wait for a slot started in a Valve match, and CS2 hasn't left it since.</summary>
    bool _slotStartedOnValve;

    bool SlotWaitStopsNow(ServerItem s)
    {
        _slotStartedOnValve = SlotStillOnStartValve(_slotStartedOnValve, Steam.Cs2Running, _kicks.OnValve);
        return Steam.Cs2Running && SlotWaitStops(s?.Key, _slotStartedOn, _consoleServer, _kicks.OnValve, _slotStartedOnValve);
    }

    /// <summary>The wait ended because CS2 went to a server by itself: the Log and a toast say where, and nothing joins.</summary>
    void EndSlotWaitElsewhere(string slot)
    {
        var where = _kicks.OnValve ? "a Valve server" : _consoleServer;
        Log.Info(_consoleServer == slot ? $"Stopped waiting for a slot on {slot}: CS2 joined it." : $"Stopped waiting for a slot on {slot}: CS2 joined {where}, so a free slot won't take you out of it.");
        StopSlotWait();
        if (_consoleServer != slot) Toast(Loc.F("Stopped waiting for a slot on {0}: CS2 is in another game now.", ListServer(slot)?.Title ?? slot), Tone.Info);
    }

    async void SlotTick(object sender, EventArgs e) => await SlotCheck();

    async Task SlotCheck()
    {
        var s = _slotServer;
        if (s == null || _slotChecking || JoinsStop) return;
        if (!ServersAsked(_s.Parts)) return;   // Servers off asks no server, as QueryServers
        if (!_servers.Contains(s)) { StopSlotWait(); return; }
        // CS2 went to a game by itself meanwhile (the console is read every tick; this catches one read before the wait's own check)
        if (SlotWaitStopsNow(s)) { EndSlotWaitElsewhere(s.Key); return; }
        // On the home connection on purpose (No phone, or protection off with the option) the slot is checked from there, as Connect does
        if ((OnHome ? HomeAdapter : _last?.Egress) is not Adapter eg) { SlotText.Text = SlotNoLinkText(s.Title, OnHome, _protOn, _last); return; }
        _slotChecking = true;
        try
        {
            if (!await QueryOne(s, eg) || s.MaxPlayers == 0) return;
            // Cancel (or another wait) while the server was being asked: this answer no longer belongs to a wait, so nothing joins
            if (!ReferenceEquals(_slotServer, s)) return;
            // read again after the server's answer, before a free slot joins or sounds
            if (SlotWaitStopsNow(s)) { EndSlotWaitElsewhere(s.Key); return; }
            if (IsFull(s.PlayerCount, s.Bots, s.MaxPlayers)) { SlotText.Text = Loc.F("Waiting for a slot on {0} ({1}).", s.Title, s.PlayersText); return; }
            if (JoinsStop) return;
            var tells = SlotOnlyTells();
            if (tells != null) Log.Info($"The slot on {s.Key} isn't joined by itself: {tells}.");
            var auto = SlotAutoBox.IsChecked == true && tells == null;
            // A command running (a join elsewhere, Change IP, a rejoin) ends by itself: the wait goes on and the next check joins,
            // instead of giving up for good 5 s after the kick's rejoin had started it
            if (SlotKeepsWaiting(auto, CommandBusy, Dialog.Visibility == Visibility.Visible))
            {
                SlotText.Text = Loc.F("A slot is free on {0} ({1}). Joining once the app is free…", s.Title, s.PlayersText);
                return;
            }
            NeedsYou(Tones.Kind.Notice);
            if (SlotAutoJoins(auto, CommandBusy, Dialog.Visibility == Visibility.Visible))
            {
                Joins.End(JoinOver.OtherJoin);   // an automation waiting too doesn't join again on top
                var wanted = new JoinIntent(s.Key, _slotWanted.From, _slotWanted.Home) { ByItself = true };
                StopSlotWait();
                Log.Ok($"A slot opened on {s.Key} ({Loc.En(s.PlayersText)}): joining.");
                _wantedNext = wanted;
                await Join(s, fromSlotWait: true, freshSteam: _slotFreshSteam);
                _wantedNext = null;
                return;
            }
            _slotTimer.Stop();
            SlotText.Text = Loc.F("A slot is free on {0} ({1}).", s.Title, s.PlayersText);
            SlotJoinBtn.Visibility = Visibility.Visible;
            Log.Ok($"A slot opened on {s.Key} ({Loc.En(s.PlayersText)})." + (auto ? " Not joined by itself: another command or a question was open." : ""));
            Toast(auto ? Loc.F("A slot is free on {0}. The app was busy, so it didn't join by itself: join from Servers.", s.Title) : Loc.F("A slot is free on {0}. Join from Servers.", s.Title), Tone.Info);
        }
        finally { _slotChecking = false; }
    }

    async void SlotJoin_Click(object sender, RoutedEventArgs e)
    {
        var s = _slotServer;
        StopSlotWait();
        if (s != null) await Join(s, freshSteam: _slotFreshSteam);
    }

    void SlotCancel_Click(object sender, RoutedEventArgs e)
    {
        CancelJoins(bar: true);
    }

    /// <summary>What Restart Steam opens Steam with: CS2 too, but not once the app is closing (nothing would protect CS2 then).</summary>
    public static string RestartArgs(bool closing, bool silent) => closing ? (silent ? "-silent" : "") : Cs2Launch.SteamRestartArgs(silent);

    async Task<bool> RestartSteamAndConnect(ServerItem s, bool openWith = true, bool full = false)
    {
        // Dota 2 or Deadlock close with Steam: asked first (the restart after Next account asks nothing else), never by an automation
        if (!await OtherGamesMayClose("Restart Steam")) return false;
        // Before CS2 closes: the restart would take you out of a match you went to meanwhile, or open CS2 again after you closed it
        if (!StillWanted(s)) return false;
        // Steam is closed from here until it opens again: closing the app waits for that (FinishSwitchThenClose)
        if (SteamStepBegins("Restart Steam") is not { } held) return false;
        ShowProgress(OnHome ? Loc.T("Restarting Steam…") : Loc.T("Restarting Steam through the phone…"));
        using var cancel = CancelOnly();   // Steam and CS2 open again all the same; only the join doesn't come after them
        try
        {
            if (_wanted != null) _wanted.OpensCs2 = true;
            await _cs2.Close("the Steam restart");
            // Valve routes already go through the phone: the new Steam connects that way, then CS2 opens and joins from its menu.
            var log = Cs2ConsoleLog();
            var menu = new ConsoleTail();
            menu.StartAt(log);
            ConfigsBeforeCs2();
            try { await Steam.Restart(() => RestartArgs(AppClosing, _s.SteamSilent), WhileSteamClosed); }
            finally { SteamStepEnds(held); }
            // Steam opened while the app closes: no CS2 and no join
            if (AppClosing) { Log.Info("Restart Steam: Steam opened again; CS2 wasn't opened, the app is closing."); return false; }
            if (CommandCancelled) { Log.Info($"Restart Steam: Steam opened again; {s.Key} isn't joined, it was cancelled."); return false; }
            if (openWith) OpenWithCs2();
            Diag.Write("steam-restarted", new { server = s.Key });
            Log.Ok($"Steam restarted{(OnHome ? "" : " through the phone")}; CS2 opens and joins {s.Key}.");
            Toast(Loc.F("Steam is restarting. CS2 opens and joins {0}.", s.Title), true);
            MarkLast(s);
            HideProgress();
            return await ConnectWhenMenuReady(s, log, menu, full);
        }
        catch (Exception ex) { Log.Error("Restart Steam: " + ex.Message); Toast(ex.Message, Tone.Error); return false; }
        finally { SteamStepEnds(held); HideProgress(); }
    }

    /// <summary>Saves the server as the last one (in the app and in the logged-in account) and highlights it in the list.</summary>
    void MarkLast(ServerItem s)
    {
        _s.LastServer = s.Key;
        _s.LastServerAt = DateTime.Now;
        SaveSettings();
        ShowLastServer();
        var activeId = _demo ? null : Steam.InUseSteamId();
        var acc = _accounts.FirstOrDefault(a => a.SteamId == activeId) ?? _accounts.FirstOrDefault(a => a.Active);
        if (acc != null)
        {
            acc.Meta.LastServer = s.Key;
            acc.Meta.LastServerName = s.ServerName ?? s.Label;
            acc.Meta.LastServerAt = _s.LastServerAt;
            acc.RefreshAll();
            SaveAccounts();
        }
    }

    void ShowLastServer()
    {
        // Old versions only stored the last server per account: use the most recent across all accounts.
        if (_s.LastServer == null && _accounts.Select(a => a.Meta).Where(m => m.LastServer != null).MaxBy(m => m.LastServerAt) is AccountMeta m)
        {
            _s.LastServer = m.LastServer;
            _s.LastServerAt = m.LastServerAt;
        }
        foreach (var x in _servers)
        {
            x.IsLast = x.Key == _s.LastServer;
            x.LastAt = x.IsLast ? _s.LastServerAt : null;
        }
        ApplyServerBans();
        _serverView.Refresh();
        UpdateRejoinBtn();
        UpdateQuickInfo();   // Next account says "+ rejoin" only with a last server to go back to
    }
}
