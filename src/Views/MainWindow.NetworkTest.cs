using System.Diagnostics;
using System.Net.Http;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using SRT.Core;

namespace SRT;

// Network test: the one-button diagnosis (Core/Network/Diagnosis.cs) on a page of its own. The answer first (Good, Playable with
// issues, Broken) with the connection tested and what changed since the run before; What to do, numbered, each with where it goes;
// the evidence in one line; the runs before (network-tests.json, the last 20, no IPs and no network names). On the right, phone
// against home under load (Core/Network/Bufferbloat.cs, only when asked: up to 16 MB on the phone, 48 MB at home) and Steam (Core/Network/SteamStatus.cs).
// It reads the Connection page's Checks instead of measuring them again, so the two never disagree. Always in the sidebar: names,
// relays and Steam don't need the phone, so it shows with Connection and Servers off too.
public partial class MainWindow
{
    NetworkHistory _ntHistory;
    /// <summary>This session's last run with the text of its lines (a run read back from the file has only their keys).</summary>
    IReadOnlyList<DiagItem> _ntItems;
    NetRun _ntItemsRun;
    /// <summary>The phone as the run saw it ("Pixel 8 · o2 · 5G"), in memory only: a carrier is a network's name.</summary>
    string _ntPhone;
    bool _ntRunning, _ntLoading, _ntShowAll;
    /// <summary>What the diagnosis checks now, after "Running…" under the title.</summary>
    string _ntStep;

    string NtFile => Paths.File(NetworkHistory.FileName);
    NetworkHistory NtHistory => _ntHistory ??= _demo ? new NetworkHistory() : NetworkHistory.Load(NtFile);
    /// <summary>The page's now: AppClock, which the demo stops at one moment.</summary>
    static DateTime NtNow => AppClock.Now;

    public sealed class NtTodoRow
    {
        public string N { get; init; }
        public string What { get; init; }
        public string How { get; init; }
        public string Go { get; init; }
        public string GoText { get; init; }
        public bool Primary { get; init; }
        public bool Help { get; init; }
        public bool HasHow => !string.IsNullOrEmpty(How);
        public bool HasPill => GoText != null && !Primary;
        public bool HasPrimary => GoText != null && Primary;
        public bool HasHelp => GoText == null && Help;
        public string HelpTip => How;
    }

    public sealed class NtLineRow
    {
        public Brush Brush { get; init; }
        public string Title { get; init; }
        public string Detail { get; init; }
    }

    public sealed class NtRunRow
    {
        public string When { get; init; }
        public Brush Brush { get; init; }
        public string Word { get; init; }
        public string Why { get; init; }
    }

    public sealed class NtSteamLine
    {
        public string Name { get; init; }
        public Brush Brush { get; init; }
        public string Text { get; init; }
        public Brush TextBrush { get; init; }
    }

    static Brush NtBrush(DiagLevel l) => l switch { DiagLevel.Bad => Ui.Bad, DiagLevel.Warn => Ui.Warn, DiagLevel.Ok => Ui.Good, _ => Ui.Faint };
    static Brush NtBrush(NetVerdict v) => v switch { NetVerdict.Good => Ui.Good, NetVerdict.Issues => Ui.Warn, _ => Ui.Bad };
    static Brush NtMark(string mark) => mark switch { "good" => Ui.Good, "warn" => Ui.Warn, "bad" => Ui.Bad, _ => Ui.Faint };

    /// <summary>A Go of What to do: the button's word. Phone setup is the page's blue only when nothing answers (Run again steps back).</summary>
    public static (string Text, bool Primary) NtGoText(string go, bool noInternet) => go switch
    {
        "regions" => (Loc.T("Open Regions"), false),
        "phone" => (Loc.T("Phone setup"), noInternet),
        _ => (null, false),
    };

    void ShowNetworkTest() => DrawNetworkTest();

    void DrawNetworkTest()
    {
        if (NtSummary == null) return;
        var h = NtHistory;
        var last = h.Runs.FirstOrDefault();
        var now = NtNow;
        var parts = _ntRunning ? new List<string> { Loc.T("Running…"), _ntStep }.Where(s => s != null).ToList() : NetworkTest.SummaryParts(last, now);
        NtSummary.Inlines.Clear();
        for (var i = 0; i < parts.Count; i++)
        {
            if (i > 0) NtSummary.Inlines.Add(new Run("  ·  ") { Foreground = Ui.Faint });
            NtSummary.Inlines.Add(new Run(parts[i]));
        }
        NtEmpty.Visibility = Shown(last == null);
        NtContent.Visibility = NtHeadRight.Visibility = Shown(last != null);
        NtEmptyRunBtn.IsEnabled = NtRunBtn.IsEnabled = NtCanRun(_ntRunning, _ntLoading);
        NtEmptyRunBtn.Content = Loc.T(_ntRunning ? "Running…" : "Run test");
        NtRunBtn.Content = Loc.T(_ntRunning ? "Running…" : "Run again");
        if (last == null) return;

        var items = _ntItemsRun == last ? _ntItems : null;
        // The answer
        var brush = NtBrush(last.Verdict);
        NtVerdictMark.Brush = brush;
        NtVerdictTitle.Text = NetworkTest.Title(last);
        NtVerdictTitle.Foreground = brush;
        NtVerdictLine.Text = NetworkTest.Line(last, items);
        NtCounts.Text = NetworkTest.Counts(last);
        NtChanged.Text = NetworkTest.Changed(last, h.Runs.Skip(1).FirstOrDefault(), now);
        NtChanged.Visibility = Shown(NtChanged.Text.Length > 0);
        // Run again steps back when Phone setup is the way out
        NtRunBtn.Style = (Style)FindResource(last.NoInternet ? "Pill" : "PrimaryFill");

        // What to do
        var todo = NetworkTest.TodoOf(last, items);
        NtTodoList.ItemsSource = todo.Select((t, i) =>
        {
            var (go, primary) = NtGoText(t.Go, last.NoInternet);
            return new NtTodoRow { N = (i + 1).ToString(), What = t.What, How = t.How, Go = t.Go, GoText = go, Primary = primary, Help = t.Help };
        }).ToList();
        NtNothingToDo.Visibility = Shown(todo.Count == 0);

        // Evidence: what is fine, in one line; Show all N opens every line of this session's run
        var fine = NetworkTest.Evidence(last, items != null ? _ntPhone : null);
        NtEvidenceText.Text = fine;
        // with nothing answering, what is fine says nothing: the zone goes
        NtEvidenceZone.Visibility = Shown(!last.NoInternet && (fine.Length > 0 || items != null));
        NtEvidenceLine.Visibility = Shown(fine.Length > 0 && !_ntShowAll);
        NtShowAllBtn.Visibility = Shown(items != null);
        NtShowAllBtn.Content = _ntShowAll ? Loc.T("Show less") : Loc.F("Show all {0}", items?.Count ?? 0);
        NtEvidenceAll.Visibility = Shown(_ntShowAll && items != null);
        var hide = HideLogins;
        var networks = hide ? NetworkNames().ToList() : null;
        NtEvidenceAll.ItemsSource = items?.Select(i => new NtLineRow { Brush = NtBrush(i.Level), Title = i.Title, Detail = NtLineDetail(i, hide, networks) }).ToList();

        // Earlier runs
        NtRunsList.ItemsSource = h.Runs.Select(r => new NtRunRow
        {
            When = NetworkTest.When(r.Utc.ToLocalTime(), now), Brush = NtBrush(r.Verdict), Word = NetworkTest.VerdictWord(r.Verdict),
            Why = NetworkTest.Reason(r) is { Length: > 0 } why ? " · " + why : "",
        }).ToList();

        // Phone against home: not tested while nothing answers
        NtLoadTable.Visibility = Shown(!last.NoInternet);
        NtLoadNo.Visibility = Shown(last.NoInternet);
        NtLoadBtn.IsEnabled = !last.NoInternet && NtCanRun(_ntRunning, _ntLoading);
        NtLoadBtn.Content = Loc.T(_ntLoading ? "Testing…" : "Test under load");
        NtPhoneRest.Text = NetworkTest.Ms(h.Phone?.IdleMs, false);
        NtHomeRest.Text = NetworkTest.Ms(h.Home?.IdleMs, false);
        NtPhoneDown.Text = NetworkTest.Ms(h.Phone?.DownMs, true);
        NtHomeDown.Text = NetworkTest.Ms(h.Home?.DownMs, true);
        NtPhoneUp.Text = NetworkTest.Ms(h.Phone?.UpMs, true);
        NtHomeUp.Text = NetworkTest.Ms(h.Home?.UpMs, true);
        NtPhoneGrade.Text = NetworkTest.Grade(h.Phone);
        NtHomeGrade.Text = NetworkTest.Grade(h.Home);
        NtPhoneGrade.Foreground = NtGradeBrush(h.Phone);
        NtHomeGrade.Foreground = NtGradeBrush(h.Home);
        NtPhoneSpeed.Text = NetworkTest.Speed(h.Phone);
        NtHomeSpeed.Text = NetworkTest.Speed(h.Home);
        NtLoadNote.Text = last.NoInternet
            ? (h.Phone is NetLoad p && p.Grade != BloatGrade.Unknown ? Loc.F("Last phone test {0}: grade {1}.", NetworkTest.When(p.Utc.ToLocalTime(), now), Bufferbloat.GradeText(p.Grade)) : "")
            : NetworkTest.LoadNote(h.Phone, h.Home, now);
        NtLoadNote.Visibility = Shown(NtLoadNote.Text.Length > 0);
        // the conclusion first, the details 6 px under it; while the test under load runs, the conclusion's line says what it is
        // measuring (NtShowLive), in the text's colour
        NtLoadAdvice.Text = last.NoInternet ? "" : NetworkTest.LoadAdvice(h.Phone, h.Home);
        NtLoadAdvice.ClearValue(System.Windows.Controls.TextBlock.ForegroundProperty);
        NtLoadAdvice.Visibility = Shown(NtLoadAdvice.Text.Length > 0);
        if (_ntLive != null) NtShowLive();
        NtLoadNote.Margin = new Thickness(0, NtLoadAdvice.Visibility == Visibility.Visible ? 6 : 8, 0, 0);

        // Steam
        NtSteamList.ItemsSource = NetworkTest.SteamRows(last).Select(r => new NtSteamLine
        {
            Name = r.Name, Brush = NtMark(r.Mark), Text = r.Text, TextBrush = r.Mark == "none" ? Ui.Muted : NtMark(r.Mark),
        }).ToList();
        NtSteamNote.Text = NetworkTest.SteamNote(last, now);
    }

    /// <summary>A line of Show all: what was found and what to do. With Hide usernames, the local IP and the hotspot's name as ••• (as in Checks).</summary>
    public static string NtLineDetail(DiagItem i, bool hide, IEnumerable<string> networks) =>
        ChecksView.Hidden(string.Join(" ", new[] { i.Detail, i.Fix }.Where(s => !string.IsNullOrEmpty(s))), hide, networks);

    /// <summary>A grade's colour: A+ and A good, B and C to watch, D and F bad.</summary>
    static Brush NtGradeBrush(NetLoad l) => l?.Grade switch
    {
        BloatGrade.APlus or BloatGrade.A => Ui.Good,
        BloatGrade.B or BloatGrade.C => Ui.Warn,
        BloatGrade.D or BloatGrade.F => Ui.Bad,
        _ => Ui.Faint,
    };

    void NtSave()
    {
        if (_demo) return;
        try { NtHistory.Save(NtFile); }
        catch (Exception ex) { Log.WarnOnce("network-tests-save", "Couldn't save the Network test's history (" + ex.Message + ")."); }
    }

    /// <summary>The connection a run goes through: the phone (USB cable or its hotspot), else the home network, else none.</summary>
    string NtVia()
    {
        var egress = _s.Parts.Phone && !_s.NoPhone ? _last?.Egress : null;
        if (egress != null) return PhoneLink.IsHotspot(_s.EgressSsid, egress.IsWifi) ? "hotspot" : "usb";
        return HomeAdapter != null ? "home" : "none";
    }

    /// <summary>
    /// Windows sends Steam's Web API through another adapter than the phone's (<paramref name="phoneIndex"/>): the Steam check of a run
    /// through the phone came from home. False when it goes through the phone or the name doesn't resolve (nothing to tell).
    /// </summary>
    static bool NtSteamOffPhone(int phoneIndex)
    {
        try
        {
            var ip = System.Net.Dns.GetHostAddresses(new Uri(SteamStatus.ServerInfoUrl).Host, System.Net.Sockets.AddressFamily.InterNetwork).FirstOrDefault();
            var via = ip == null || Diagnosis.LocalOnly(new[] { ip }) ? -1 : Net.BestInterface(ip.ToString());
            return via >= 0 && via != phoneIndex;
        }
        catch (Exception) { return false; }
    }

    /// <summary>A Checks row's key: the telemetry's names (egress, routes…), vpn for the VPN app's row.</summary>
    string NtCheckKey(CheckItem c) => c == _cVpn ? "vpn" : Telemetry.CheckKeys.TryGetValue(Loc.En(c.Title) ?? "", out var k) ? k : "check";

    /// <summary>
    /// The CS2 regions' ping (the Regions page's own, measured again when older than 2 minutes): the allowed ones (-1 no answer), the
    /// closest one that is turned off, and every one measured.
    /// </summary>
    async Task<(Dictionary<string, int> Allowed, string CloserCity, int CloserMs, Dictionary<string, int> All)> NtRelayPings()
    {
        var st = _cs2Regions;
        if (st?.Infos == null) return (new(), null, -1, new());
        if (st.Pinging) await st.PingDone;
        else if (!st.Rows.Any(r => r.PingMs != -2) || (DateTime.Now - st.PingedAt).TotalMinutes >= 2) await PingRegions(quiet: true, st);
        var measured = st.Rows.Where(r => r.PingMs != -2).ToList();
        var closer = measured.Where(r => !r.Allowed && r.PingMs >= 0).OrderBy(r => r.PingMs).FirstOrDefault();
        return (measured.Where(r => r.Allowed).ToDictionary(r => r.Id, r => r.PingMs), closer?.City, closer?.PingMs ?? -1, measured.ToDictionary(r => r.Id, r => r.PingMs));
    }

    /// <summary>
    /// CS2's Max Acceptable Matchmaking Ping against the CS2 regions you turned off (the Regions page's advice, its own pings, CS2's last
    /// ping table and the max ping CS2 has now), as a line of the diagnosis.
    /// </summary>
    DiagItem NtMaxPingLine()
    {
        var rows = _cs2Regions?.Rows?.ToList() ?? new();
        var (table, current) = Cs2PingNow();
        var regions = rows.Select(r => new RegionPing(r.City, r.Info.Codes, r.Allowed, r.PingMs)).ToList();
        return Diagnosis.MaxPingLine(MaxPing.Range(regions, table), current, rows.Count(r => !r.Allowed));
    }

    async void NtRun_Click(object sender, RoutedEventArgs e) => await RunNetworkTest();

    /// <summary>
    /// One test at a time: the diagnosis and the test under load never run together. A diagnosis during the test under load would ping
    /// the relays with the app's own load on the line and save that run, and the load's numbers would land between two runs.
    /// </summary>
    public static bool NtCanRun(bool running, bool loading) => !running && !loading;

    async Task RunNetworkTest()
    {
        if (!NtCanRun(_ntRunning, _ntLoading)) return;
        if (_demo) { Toast(Loc.T("The demo doesn't test the network."), false); return; }
        _ntRunning = true;
        var phoneOn = _s.Parts.Phone && !_s.NoPhone;
        // what it checks now, after "Running…", and the start and end sounds of the app's commands
        _ntStep = phoneOn ? Loc.T("the phone and its checks") : Loc.T("names, Steam and the Valve relays");
        Sound(Tones.Kind.Start);
        DrawNetworkTest();
        var clock = Stopwatch.StartNew();
        var ok = false;
        try
        {
            var items = new List<DiagItem>();
            if (phoneOn)
            {
                try { items.Add(Diagnosis.Phone(await ReadSetupState(), false)); }
                catch (Exception ex) { Log.Warn("Network test: the phone setup couldn't be read (" + ex.Message + ")."); }
                items.AddRange(Diagnosis.FromChecks(_checks.Select(c => new DiagCheckRow(NtCheckKey(c), c.Title, c.Ok, c.Waiting, c.Chosen, c.FullDetail)).ToList(), items.Count > 0));
            }
            // Names, the relays and Steam at once
            _ntStep = Loc.T("names, Steam and the Valve relays");
            DrawNetworkTest();
            var key = _s.SteamApiKey;
            var hasKey = !string.IsNullOrWhiteSpace(key);
            // Steam's answers are read whole: at most 4 MB each
            // No redirects: one of these requests carries your Steam Web API key, which only Steam's own address may get
            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }, true) { Timeout = TimeSpan.FromSeconds(6), MaxResponseContentBufferSize = 4 * 1024 * 1024 };
            http.DefaultRequestHeaders.UserAgent.ParseAdd(AppIds.UserAgent);
            var dnsTask = Task.WhenAll(Diagnosis.DnsHosts.Select(h => Diagnosis.Resolve(h)));
            var webTask = SteamStatus.ProbeWeb(http);
            var cs2Task = SteamStatus.FetchCs2(http, key);
            var pings = await NtRelayPings();
            var dns = await dnsTask;
            var web = await webTask;
            var cs2 = await cs2Task;
            items.Add(Diagnosis.Dns(dns));
            var relays = Diagnosis.Relays(pings.Allowed);
            if (relays.Level == DiagLevel.Warn && pings.Allowed.Values.Where(v => v >= 0).DefaultIfEmpty(-1).Min() is int best && best >= 0)
                relays = relays with { Detail = NetworkTest.CloserHint(relays.Detail, pings.CloserCity, pings.CloserMs, best) };
            items.Add(relays);
            items.Add(NtMaxPingLine());
            var drops = SteamStatus.RecentDrops(_steamLog.Drops, DateTime.Now);
            var noInternet = NetworkTest.NoInternet(dns, pings.All, web);
            var steam = SteamStatus.Verdict(web, NetworkTest.Internet(dns, pings.All.Values), cs2, drops, NetworkTest.LocalBlock(dns));
            var steamLine = Diagnosis.Steam(steam, drops, hasKey);
            items.Add(phoneOn && _last?.Egress is Adapter egress && await Task.Run(() => NtSteamOffPhone(egress.Index)) ? Diagnosis.CheckedAtHome(steamLine) : steamLine);
            var ordered = Diagnosis.Order(items);
            var answered = dns.Where(p => p.Answered).Select(p => p.Ms).ToList();
            var run = NetworkTest.RunOf(ordered, noInternet, steam, cs2?.Matchmaking ?? ServiceLevel.Unknown, hasKey, drops, NtVia(), _protOn, AppClock.UtcNow,
                (int)Math.Round(clock.Elapsed.TotalSeconds), answered.Count > 0 ? answered.Max() : null,
                pings.Allowed.Values.Where(v => v >= 0).Select(v => (int?)v).DefaultIfEmpty(null).Min());
            Telemetry.CountDiagnosis(ordered);
            Telemetry.CountSteamStatus(steam);
            NtHistory.Add(run);
            NtSave();
            _ntItems = ordered;
            _ntItemsRun = run;
            _ntPhone = _phone?.Ready == true ? string.Join(" · ", new[] { _phone.Model, _phone.Carrier, _phone.NetType }.Where(s => !string.IsNullOrWhiteSpace(s))) : null;
            _ntShowAll = false;
            Log.Info($"Network test: {run.Verdict} ({run.Lines.Count(l => l.Level == DiagLevel.Bad)} to fix, {run.Lines.Count(l => l.Level == DiagLevel.Warn)} to watch"
                + (run.NoInternet ? ", nothing answers" : "") + $"), {run.Seconds} s.");
            ok = true;
        }
        catch (Exception ex)
        {
            Log.Warn("Network test stopped: " + ex.Message);
            Toast(Loc.T("The test stopped. Try again."), false);
        }
        finally
        {
            _ntRunning = false;
            _ntStep = null;
            Sound(ok ? Tones.Kind.Done : Tones.Kind.Failed);
            DrawNetworkTest();
            // Run diagnosis of the empty page is gone and Run again was off while it ran: the keyboard goes to Run again
            FocusIfLost(PageNetworkTest, NtRunBtn, NtEmptyRunBtn);
        }
    }

    /// <summary>Connection > Checks > Run diagnosis: opens the Network test page (it runs only when you press Run), with the keyboard on its run button.</summary>
    void RunDiagnosis_Click(object sender, RoutedEventArgs e)
    {
        if (NavNetworkTest is { } nav) nav.IsChecked = true;
        FocusLater(NtEmptyRunBtn, NtRunBtn);
    }

    /// <summary>
    /// Phone against home: the ping at rest and under load, through the phone (up to 16 MB) and at home (up to 48 MB). Only when asked;
    /// the line under the table says what it measures while it runs, and the end says each grade and what it means for CS2.
    /// </summary>
    async void NtLoad_Click(object sender, RoutedEventArgs e)
    {
        if (!NtCanRun(_ntRunning, _ntLoading)) return;
        if (_demo) { Toast(Loc.T("The demo doesn't test the network."), false); return; }
        var st = _cs2Regions;
        var relay = Bufferbloat.PickRelay(st?.Infos, st == null ? null : MeasuredPings(st));
        if (relay == null) { Toast(Loc.T("No Valve relay answered the ping. Run the test again first."), false); return; }
        var vias = new List<(string Via, Adapter Adapter)>();
        var egress = _s.Parts.Phone && !_s.NoPhone ? _last?.Egress : null;
        if (egress?.LocalIp != null) vias.Add(("phone", egress));
        if (HomeAdapter is Adapter home && home.LocalIp != null && home.Index != (egress?.Index ?? -1)) vias.Add(("home", home));
        if (vias.Count == 0) { Toast(Loc.T("No connection to test."), false); return; }
        _ntLoading = true;
        _ntLive = new NtLive();
        DrawNetworkTest();
        var results = new List<BloatResult>();
        var live = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        live.Tick += (_, _) => NtShowLive();
        try
        {
            // the activity pill, the start and end sounds, and no Change IP or account switch in the middle of the load
            await RunCommand(Loc.T("Test under load"), Loc.T("ping at rest"), async () =>
            {
                live.Start();
                foreach (var (via, a) in vias)
                {
                    var budget = BloatBudget.For(via == "phone");
                    using var http = Net.ClientThrough(a, 20);
                    var local = a.LocalIp;
                    var l = _ntLive;
                    l.Begin(via);
                    NtShowLive();
                    var r = await Bufferbloat.Run(via, () => l.Echo(Regions.PingFrom(relay, local)), SpeedLoad.Download(http, budget.Streams, l.MovedDown),
                        SpeedLoad.Upload(http, budget.Streams, l.MovedUp), budget, CancellationToken.None, l);
                    results.Add(r);
                    Telemetry.CountBufferbloat(via == "phone", r);
                    NtHistory.AddLoad(NetLoad.From(r, AppClock.UtcNow, _protOn, st?.Infos?.FirstOrDefault(x => x.RelayIps.Contains(relay))?.Id));
                    Log.Info($"Network test under load ({via}): grade {Bufferbloat.GradeText(r.Grade)}" + (r.Error != null ? $" ({r.Error})" : "")
                        + $", {r.BytesUsed / 1_000_000} MB, {r.DownMbps?.ToString() ?? "?"}/{r.UpMbps?.ToString() ?? "?"} Mbit/s"
                        + $", {r.Down?.Replies.Count ?? 0}/{r.Up?.Replies.Count ?? 0} pings under load" + (r.Short ? ", short" : "") + ".");
                    // the table fills as each connection ends
                    DrawNetworkTest();
                    if (r.Error == "limited") break;
                }
                NtSave();
                return results.Any(r => r.Error == null);
            });
        }
        finally
        {
            live.Stop();
            _ntLoading = false;
            _ntLive = null;
            DrawNetworkTest();
            FocusIfLost(PageNetworkTest, NtLoadBtn, NtRunBtn);
        }
        // the end in words, each connection's grade and what it means for CS2 (the note under the table keeps it)
        if (results.Count > 0)
            Toast(string.Join(" ", results.Select(Bufferbloat.Summary)), results.All(r => r.Error == null) ? (results.Any(r => r.Grade >= BloatGrade.C) ? Tone.Warn : Tone.Ok) : Tone.Warn);
    }

    /// <summary>What the test under load is doing now, read by a timer for the line under the table and the activity pill.</summary>
    sealed class NtLive : IProgress<string>
    {
        public string Via;
        volatile string _step = "idle";
        long _down, _up;
        int _last = -2, _idleSum, _idleCount;
        public string Step => _step;
        public void Begin(string via) { Via = via; _step = "idle"; Interlocked.Exchange(ref _down, 0); Interlocked.Exchange(ref _up, 0); _last = -2; _idleSum = _idleCount = 0; }
        /// <summary>Bufferbloat.Run's step (idle, down, up), taken at once on its own thread: the timer reads it.</summary>
        public void Report(string step) { _step = step; Volatile.Write(ref _last, -2); }
        public void MovedDown(int n) => Interlocked.Add(ref _down, n);
        public void MovedUp(int n) => Interlocked.Add(ref _up, n);
        public long Bytes => _step == "up" ? Interlocked.Read(ref _up) : _step == "down" ? Interlocked.Read(ref _down) : 0;
        public int Echo(int ms)
        {
            Volatile.Write(ref _last, ms);
            if (_step == "idle" && ms >= 0) { Interlocked.Add(ref _idleSum, ms); Interlocked.Increment(ref _idleCount); }
            return ms;
        }
        public int Last => Volatile.Read(ref _last);
        public int? IdleMs => Volatile.Read(ref _idleCount) is int c and > 0 ? Volatile.Read(ref _idleSum) / c : null;
    }
    NtLive _ntLive;

    /// <summary>
    /// The live line while the test under load runs: "Home network · downloading 12.4 of 32 MB · ping 49 ms (+31 ms)". At rest, before
    /// any data moves, it says what the connection's test will use at most. In the activity pill too.
    /// </summary>
    public static string NtLiveText(string via, string step, long bytes, int lastMs, int? idleMs)
    {
        var phone = via == "phone";
        var budget = BloatBudget.For(phone);
        var who = phone ? Loc.T("Phone") : Loc.T("Home network");
        var mb = (bytes / 1_000_000.0).ToString("0.0", Loc.Culture);
        var ping = lastMs >= 0 ? (step == "idle" || idleMs is not int rest ? Loc.F("ping {0} ms", lastMs) : Loc.F("ping {0} ms ({1})", lastMs, Loc.F("+{0} ms", Math.Max(0, lastMs - rest))))
            : lastMs == -1 ? Loc.T("a ping was lost") : null;
        var what = step switch
        {
            "down" => Loc.F("downloading {0} of {1} MB", mb, budget.DownBytes / 1_000_000),
            "up" => Loc.F("uploading {0} of {1} MB", mb, budget.UpBytes / 1_000_000),
            _ => Loc.T("ping at rest"),
        };
        var cost = step is "down" or "up" ? null
            : phone ? Loc.F("will use up to {0} MB of mobile data", budget.MaxMegabytes) : Loc.F("will use up to {0} MB", budget.MaxMegabytes);
        return string.Join(" · ", new[] { who, what, ping, cost }.Where(s => s != null));
    }

    /// <summary>The button while the test under load runs: which connection it is testing.</summary>
    public static string NtTestingText(string via) => via == "phone" ? Loc.T("Testing phone…") : via == "home" ? Loc.T("Testing home…") : Loc.T("Testing…");

    void NtShowLive()
    {
        if (_ntLive is not { Via: not null } l) return;
        var text = NtLiveText(l.Via, l.Step, l.Bytes, l.Last, l.IdleMs);
        NtLoadAdvice.Text = text;
        NtLoadAdvice.Visibility = Visibility.Visible;
        NtLoadAdvice.Foreground = Ui.Text;
        NtLoadBtn.Content = NtTestingText(l.Via);
        Step(text);
    }

    void NtCopy_Click(object sender, RoutedEventArgs e)
    {
        var last = NtHistory.Runs.FirstOrDefault();
        if (last == null) return;
        var items = _ntItemsRun == last ? _ntItems
            : last.Lines.Select(l => new DiagItem(l.Key, NetworkTest.TitleOf(l.Key), l.Level, "", "")).ToList();
        var text = string.Join(Environment.NewLine, new[]
        {
            $"Pickroute {Updater.Clean(AppInfo.Version)}, " + Loc.T("Network test") + " " + NetworkTest.When(last.Utc.ToLocalTime(), NtNow),
            NetworkTest.Title(last), NetworkTest.Line(last, items), Diagnosis.Text(items),
        });
        text = DiagClean(text, PersonalWords().ToList());
        try { Clipboard.SetText(text); Toast(Loc.T("Result copied. No IPs in it."), true); }
        catch { Toast(Loc.T("Couldn't copy. Try again."), false); }
    }

    void NtGo_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not NtTodoRow r) return;
        if (r.Go == "regions") NavRegions.IsChecked = true;
        else if (r.Go == "phone") PhoneHelp_Click(sender, e);
    }

    async void NtHelp_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is NtTodoRow r) await Ask(r.What, r.How, Loc.T("Close"), null);
    }

    void NtShowAll_Click(object sender, RoutedEventArgs e)
    {
        _ntShowAll = !_ntShowAll;
        DrawNetworkTest();
    }

    void NtOpenLog_Click(object sender, RoutedEventArgs e) => NavLog.IsChecked = true;

    async void NtWhat_Click(object sender, RoutedEventArgs e)
    {
        if (await Ask(Loc.T("What it checks"), Loc.T(WhatItChecks), Loc.T("Run test"), Loc.T("Close"))) await RunNetworkTest();
    }

    public const string WhatItChecks = "The phone and its setup, the Connection page's Checks (the route, Windows Firewall, the block if the phone drops, mobile data, the signal), " +
        "whether Steam's addresses load (DNS), whether the Valve relays of the regions you allow answer, and Steam: Valve's side, CS2 matchmaking (with a Steam Web API key) " +
        "and the drops of Steam on this PC. Each run is kept here (the last 20, without IPs or network names).";
}
