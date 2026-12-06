using System.Diagnostics;
using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Security.AccessControl;
using System.Text;
using Pickroute.ModuleHost.Engine;
using Pickroute.ModuleHost.Sandbox;
using Pickroute.Modules;

namespace Pickroute.ModuleHost;

/// <summary>
/// ProtoHost --check [--fd dir] [--sc dir] [--out file.md]: every proof of the prototype, one after the other, with the numbers.
/// --fd is the example module built framework-dependent, --sc self-contained single-file. Assertions print OK or FAIL; the
/// isolation table is what each box let the module do. Run it once as the person and once as admin.
/// </summary>
static class Check
{
    static readonly StringBuilder Md = new();
    static int _ok, _fail;

    static void Line(string s = "") { Console.WriteLine(s); Md.AppendLine(s); }

    static void Expect(string what, bool ok, string detail = "")
    {
        detail ??= "";
        if (ok) _ok++; else _fail++;
        Line($"- {(ok ? "OK" : "FAIL")} {what}{(detail.Length > 0 ? " (" + detail + ")" : "")}");
    }

    static string Arg(string[] args, string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }

    static string Proto => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

    public static async Task<int> Run(string[] args)
    {
        var fdSrc = Arg(args, "--fd") ?? Path.Combine(Proto, "out", "fd");
        var scSrc = Arg(args, "--sc") ?? Path.Combine(Proto, "out", "sc");
        var outFile = Arg(args, "--out");
        var admin = Native.Elevated();

        Line($"# Module engine prototype: checks");
        Line();
        Line($"- When: {DateTime.Now:yyyy-MM-dd HH:mm}");
        Line($"- Windows: {Environment.OSVersion.Version}, {Environment.ProcessorCount} logical CPUs");
        Line($"- Host: {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}, {(admin ? "elevated (admin)" : "not elevated")}");
        Line();

        Line("## Manifest, UI and lifecycle (no process)");
        Line();
        Offline();
        Line();

        var (fdDir, m) = Store.Install(fdSrc, "fd");
        var (scDir, _) = Store.Install(scSrc, "sc");
        var rec = Lifecycle.Enable(Lifecycle.Install(m, ["notify"]));
        Line($"Installed {m.Id} {m.Version}: framework-dependent {Size(fdDir)}, self-contained single-file {Size(scDir)}.");
        Line();

        Line("## Pipe");
        Line();
        await Pipes();
        Line();

        Line("## What each box lets the module do");
        Line();
        await Matrix(fdDir, scDir, m, rec, admin);
        Line();

        Line("## Start time and memory (median of 5)");
        Line();
        await Timing(fdDir, scDir, m, rec, admin);
        Line();

        Line("## Limits of the Job Object and the host API");
        Line();
        await Limits(scDir, m, rec, admin);
        Line();

        Line($"**{_ok} OK, {_fail} FAIL**");
        if (outFile is not null) File.WriteAllText(outFile, Md.ToString());
        return _fail == 0 ? 0 : 1;
    }

    static string Size(string dir) => $"{Directory.EnumerateFiles(dir).Sum(f => new FileInfo(f).Length) / 1048576.0:0.0} MB";

    // ------------------------------------------------------------ Without processes

    static void Offline()
    {
        var m = Store.Read(Path.Combine(Proto, "Example"));
        Expect("the example's module.json is valid", m.Problems().Count == 0, string.Join("; ", m.Problems()));
        Expect("a store module can't ask for the network service",
            (m with { Permissions = ["network.service"] }).Problems().Any(p => p.Contains("only for the app's own")));
        Expect("a store module can't ask for Steam accounts",
            (m with { Permissions = ["steam.accounts"] }).Problems().Any(p => p.Contains("only for the app's own")));
        Expect("a store module can't take a pickroute.* id", (m with { Id = "pickroute.idle" }).Problems().Count > 0);
        Expect("a store module has at most one page", (m with { Pages = [.. m.Pages, .. m.Pages] }).Problems().Count > 0);
        Expect("an entry outside its folder is refused", (m with { Entry = "..\\x.exe" }).Problems().Count > 0);
        Expect("an unknown permission is refused", (m with { Permissions = ["everything"] }).Problems().Count > 0);
        Expect("every builtin manifest is valid", Builtins.All.All(b => b.Problems().Count == 0),
            string.Join("; ", Builtins.All.SelectMany(b => b.Problems())));

        var ok = new UiPage("x", [new UiHeader("T"), new UiButtons([new UiButton("a", "A")]), new UiGroup("g", [new UiToggle("t", true) { Id = "t" }])]);
        Expect("a good page passes", UiCheck.Problems(ok).Count == 0, string.Join("; ", UiCheck.Problems(ok)));
        Expect("two blocks with one id are refused", UiCheck.Problems(ok with { Children = [new UiButtons([new UiButton("a", "A"), new UiButton("a", "B")])] }).Count > 0);
        Expect("groups inside groups are refused", UiCheck.Problems(ok with { Children = [new UiGroup("a", [new UiGroup("b", [])])] }).Count > 0);
        Expect("more than 400 blocks are refused", UiCheck.Problems(ok with { Children = [.. Enumerable.Range(0, 401).Select(i => new UiHeader("h"))] }).Count > 0);
        Expect("control characters are refused", UiCheck.Problems(ok with { Children = [new UiHeader("a\u0007b")] }).Count > 0);
        Expect("a toggle without an id is refused", UiCheck.Problems(ok with { Children = [new UiToggle("t", true)] }).Count > 0);
        Expect("a table row with the wrong cells is refused", UiCheck.Problems(ok with { Children = [new UiTable(["a", "b"], [["x"]])] }).Count > 0);

        var r = Lifecycle.Install(m, ["notify", "internet"]);
        Expect("install: off, in the sidebar, only permissions the manifest asks", !r.Enabled && r.InNav && r.Granted.SequenceEqual(["notify"]));
        Expect("installed and off: not in the sidebar, doesn't run", !Lifecycle.Runs(r) && !Lifecycle.InSidebar(r, m));
        r = Lifecycle.Enable(r);
        Expect("on: runs and shows", Lifecycle.Runs(r) && Lifecycle.InSidebar(r, m));
        Expect("on and hidden: runs (automations) but not in the sidebar", Lifecycle.Runs(Lifecycle.SetInNav(r, false)) && !Lifecycle.InSidebar(Lifecycle.SetInNav(r, false), m));
        var up = Lifecycle.Update(r, m with { Version = "0.2.0", Permissions = ["notify", "internet"] });
        Expect("an update that adds internet waits for a yes and doesn't run", up.Pending.SequenceEqual(["internet"]) && !Lifecycle.Runs(up));
        Expect("after the yes it runs with both", Lifecycle.Runs(Lifecycle.Accept(up)) && Lifecycle.Accept(up).Granted.Length == 2);
        var down = Lifecycle.Update(Lifecycle.Accept(up), m with { Version = "0.3.0", Permissions = [] });
        Expect("an update that drops permissions loses them at once and still runs", down.Granted.Length == 0 && Lifecycle.Runs(down));
        Expect("uninstall a store module: stop, files, data (if asked), record", Lifecycle.UninstallSteps(r, true).Length == 5 && Lifecycle.UninstallSteps(r, false).Length == 4);

        var allSame = true; var watcherSame = true;
        for (var i = 0; i < 16; i++)
        {
            var p = new Builtins.Parts((i & 1) != 0, (i & 2) != 0, (i & 4) != 0, (i & 8) != 0);
            var recs = Builtins.FromParts(p);
            allSame &= Builtins.ToParts(recs) == p;
            watcherSame &= Builtins.AccountsWatcher(recs) == (p.Accounts || p.Configs || p.Profiles);
        }
        Expect("today's 4 page switches become modules and back without a change (16 cases)", allSame);
        Expect("the Steam accounts watcher runs exactly when it runs today (16 cases)", watcherSame);
        var core = Builtins.FromParts(Builtins.Parts.All)[0];
        Expect("Regions (core) can't be turned off", Throws(() => Lifecycle.Disable(core)));
        Expect("a builtin can't be uninstalled, only turned off", Throws(() => Lifecycle.UninstallSteps(Builtins.FromParts(Builtins.Parts.All)[2], false)));
        Expect("every page of today has its module", new[] { "Regions", "Connection", "Servers", "Accounts", "Configs", "Profiles" }.All(p => Builtins.OwnerOfPage(p) is not null));
    }

    static bool Throws(Action a) { try { a(); return false; } catch (InvalidOperationException) { return true; } }

    // ------------------------------------------------------------ Pipe

    static async Task Pipes()
    {
        var name = SecurePipe.NewName();
        using (var pipe = SecurePipe.Create(name, SecurePipe.Sddl(null)))
        {
            var squat = false;
            try { using var second = SecurePipe.Create(name, SecurePipe.Sddl(null)); } catch (System.ComponentModel.Win32Exception) { squat = true; }
            Expect("a second pipe with the same name can't be made (no squatting)", squat);

            var accept = SecurePipe.AcceptAsync(pipe, expectedPid: 4, TimeSpan.FromSeconds(3), default);
            using var me = new NamedPipeClientStream(".", name, PipeDirection.InOut);
            await me.ConnectAsync(2000);
            Expect("a process other than the one launched is dropped", !await accept);
        }
    }

    // ------------------------------------------------------------ Isolation matrix

    sealed class ProbeEnv : IDisposable
    {
        public TcpListener Loopback = new(IPAddress.Loopback, 0);
        public NamedPipeServerStream Service;
        public string ServiceName = "pickroute-proto-service-" + Guid.NewGuid().ToString("N");
        public int ServiceHits;
        public string Open, Denied, Closed, Other;
        readonly CancellationTokenSource _cts = new();

        public ProbeEnv()
        {
            Loopback.Start();
            Service = SecurePipe.Create(ServiceName, SecurePipe.ServiceSddl());
            _ = Task.Run(async () =>
            {
                while (!_cts.IsCancellationRequested)
                {
                    try { await Service.WaitForConnectionAsync(_cts.Token); ServiceHits++; Service.Disconnect(); }
                    catch { return; }
                }
            });
            // Like Program Files: the root lets every package read, and the folders under it inherit that
            var root = Path.Combine(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Store.Root))!, "probe");
            Directory.CreateDirectory(root);
            Container.Grant(root, Container.AllPackages, FileSystemRights.ReadAndExecute);
            Container.Grant(root, Container.AllRestrictedPackages, FileSystemRights.ReadAndExecute);
            Open = Path.Combine(root, "open");
            Denied = Path.Combine(root, "deny");
            Closed = Path.Combine(root, "closed");
            foreach (var d in new[] { Open, Denied, Closed })
            {
                Directory.CreateDirectory(d);
                File.WriteAllText(Path.Combine(d, "file.txt"), "probe");
            }
            Container.DenyPackages(Denied);
            Container.ClosePackages(Closed);
            using var other = Container.Ensure("example.other-module");
            Other = Path.Combine(other.Folder, "secret.txt");
            File.WriteAllText(Other, "another module's data");
        }

        public string Args()
        {
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var read = string.Join("|",
                "documents=" + Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "localappdata=" + Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "steam folder=" + Path.Combine(pf86, "Steam"),
                "steam loginusers.vdf=" + Path.Combine(pf86, "Steam", "config", "loginusers.vdf"),
                "app data (SRT_Dados)=" + Path.Combine(pf, "CS2 IP Changer", "SRT_Dados"),
                "folder open to packages=" + Path.Combine(Open, "file.txt"),
                "same with a deny for packages=" + Path.Combine(Denied, "file.txt"),
                "same with the packages removed=" + Path.Combine(Closed, "file.txt"),
                "another module's data=" + Other);
            var write = string.Join("|", "user temp=" + Path.GetTempPath().TrimEnd('\\'), "documents=" + Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            return $"--mode probe --read \"{read}\" --write \"{write}\" --loopback {((IPEndPoint)Loopback.LocalEndpoint).Port} --service-pipe {ServiceName}";
        }

        public void Dispose() { _cts.Cancel(); Loopback.Stop(); Service.Dispose(); }
    }

    static async Task Matrix(string fdDir, string scDir, ModuleManifest m, ModuleRecord rec, bool admin)
    {
        using var env = new ProbeEnv();
        var job = JobLimits.Default;
        var boxes = new List<(BoxOptions Box, string Dir, string Build)>
        {
            (new BoxOptions("no box"), fdDir, "fd"),
            (new BoxOptions("Explorer as parent") { ShellParent = true }, fdDir, "fd"),
            (new BoxOptions("low integrity + job") { LowIntegrity = true, Job = job }, fdDir, "fd"),
            (new BoxOptions("AppContainer + job") { AppContainer = true, Job = job }, fdDir, "fd"),
            (new BoxOptions("AppContainer + job") { AppContainer = true, Job = job }, scDir, "sc"),
            (new BoxOptions("LPAC + job") { AppContainer = true, Lpac = true, Job = job }, fdDir, "fd"),
            (new BoxOptions("LPAC + job") { AppContainer = true, Lpac = true, Job = job }, scDir, "sc"),
            (BoxOptions.Store(appIsAdmin: true) with { Label = "store: Explorer parent + AppContainer + job + no children" }, scDir, "sc"),
        };
        var rows = new List<(string Name, Dictionary<string, string> Facts, string Error)>();
        foreach (var (box, dir, build) in boxes)
        {
            var name = $"{box.Label} ({build})";
            try
            {
                await using var s = await ModuleSession.StartAsync(dir, m, rec, box, env.Args());
                var f = await s.WaitFactsAsync(TimeSpan.FromSeconds(15)) ?? throw new TimeoutException("no facts");
                var child = int.TryParse(f.GetValueOrDefault("child"), out var c) ? c : 0;
                await s.StopAsync(TimeSpan.FromMilliseconds(500));
                await s.DisposeAsync();
                if (child > 0)
                {
                    await Task.Delay(300);
                    f["child after stop"] = Alive(child) ? "still running" : "ended";
                    if (box.Job is null && Alive(child)) { try { Process.GetProcessById(child).Kill(); } catch { } }
                }
                rows.Add((name, f, null));
            }
            catch (Exception ex) { rows.Add((name, null, ex.GetType().Name + ": " + ex.Message)); }
        }
        Line($"Service pipe (DACL: SYSTEM and the person, like the network service's) was opened {env.ServiceHits} time(s).");
        Line();
        var keys = rows.Where(r => r.Facts is not null).SelectMany(r => r.Facts.Keys).Distinct().Where(k => k is not "pid" and not "runtime").ToList();
        Line("| | " + string.Join(" | ", rows.Select(r => r.Name)) + " |");
        Line("|---|" + string.Join("", rows.Select(_ => "---|")));
        foreach (var k in keys)
            Line($"| {k} | " + string.Join(" | ", rows.Select(r => r.Facts?.GetValueOrDefault(k) ?? (r.Error is null ? "" : "-"))) + " |");
        foreach (var r in rows.Where(r => r.Error is not null)) Line($"- {r.Name} didn't start: {r.Error}");
        Line();

        var acs = rows.Where(r => r.Name.Contains("AppContainer") && r.Facts is not null).ToList();
        Expect("the module runs in an AppContainer (fd and sc)", acs.Count >= 2 && acs.All(r => r.Facts["appcontainer"] == "yes"), string.Join(", ", acs.Select(r => r.Name)));
        Expect("the boxed module is never elevated", rows.Where(r => r.Name != "no box (fd)" && r.Facts is not null).All(r => r.Facts["elevated"] == "no"));
        if (admin)
        {
            var plain = rows.First(r => r.Name == "no box (fd)").Facts;
            Expect("from an admin app, a plain start IS elevated (why the box is needed)", plain?["elevated"] == "yes");
            var store = rows.Last().Facts;
            Expect("from an admin app, the store box is not elevated and not in Administrators", store?["elevated"] == "no" && store?["admins group"] == "no");
        }
        foreach (var r in acs)
        {
            var f = r.Facts;
            Expect($"{r.Name}: no Documents, no LocalAppData, no other module's data",
                f["read documents"] == "denied" && f["read localappdata"] == "denied" && f["read another module's data"] == "denied");
            Expect($"{r.Name}: no internet and no loopback without the permission", f["internet"] == "blocked" && f["loopback"] != "connected", $"{f["internet"]}, {f["loopback"]}");
            Expect($"{r.Name}: can't open the service's pipe", f["service pipe"] == "denied", f["service pipe"]);
            Expect($"{r.Name}: writes only its own data folder", f["write data"] == "yes" && f["write user temp"] == "denied" && f["write documents"] == "denied");
            Expect($"{r.Name}: removing the package entries closes a folder Windows opened to packages",
                f["read same with the packages removed"] == "denied" && f["read folder open to packages"] == "yes",
                $"open {f["read folder open to packages"]}, with a deny {f["read same with a deny for packages"]}, removed {f["read same with the packages removed"]}");
            Expect($"{r.Name}: no clipboard (job UI limits)", f["clipboard"] == "denied");
        }
        var store2 = rows.Last().Facts;
        Expect("store box: the module can't start any process (ERROR_CHILD_PROCESS_BLOCKED)", store2?["child"] == "refused (367)", store2?.GetValueOrDefault("child"));
        Expect("with a job, a child the module started ends with it", rows.Where(r => r.Facts?.ContainsKey("child after stop") == true && r.Name.Contains("job"))
            .All(r => r.Facts["child after stop"] == "ended"));
    }

    static bool Alive(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return !p.HasExited; }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
    }

    // ------------------------------------------------------------ Timing and memory

    static async Task Timing(string fdDir, string scDir, ModuleManifest m, ModuleRecord rec, bool admin)
    {
        var cases = new (string Name, BoxOptions Box, string Dir)[]
        {
            ("no box, fd", new BoxOptions("no box"), fdDir),
            ("AppContainer + job, fd", new BoxOptions("ac") { AppContainer = true, Job = JobLimits.Default }, fdDir),
            ("AppContainer + job, sc", new BoxOptions("ac") { AppContainer = true, Job = JobLimits.Default }, scDir),
            ("store box, sc", BoxOptions.Store(admin), scDir),
        };
        Line("| | to hello (ms) | to first page (ms) | working set (MB) | private (MB) | job peak (MB) |");
        Line("|---|---|---|---|---|---|");
        foreach (var (name, box, dir) in cases)
        {
            var hello = new List<double>(); var page = new List<double>(); var ws = new List<double>(); var priv = new List<double>(); var peak = new List<double>();
            for (var i = 0; i < 6; i++)
            {
                var sw = Stopwatch.StartNew();
                await using var s = await ModuleSession.StartAsync(dir, m, rec, box);
                var first = new TaskCompletionSource();
                s.PageChanged += _ => first.TrySetResult();
                if (s.Page is null) await Task.WhenAny(first.Task, Task.Delay(10000));
                var toPage = sw.Elapsed.TotalMilliseconds;
                await Task.Delay(1500);
                var (w, p) = s.Memory();
                var jp = s.Job?.Stats().PeakMemory ?? 0;
                await s.StopAsync(TimeSpan.FromMilliseconds(500));
                if (i == 0) continue; // the first start warms the disk cache
                hello.Add(s.StartTime.TotalMilliseconds); page.Add(toPage); ws.Add(w / 1048576.0); priv.Add(p / 1048576.0); peak.Add(jp / 1048576.0);
            }
            Line($"| {name} | {Med(hello):0} | {Med(page):0} | {Med(ws):0.0} | {Med(priv):0.0} | {(Med(peak) > 0 ? Med(peak).ToString("0.0") : "-")} |");
        }
        Line();
        // Three at once, the way the app would run Idle, Achievements and Crosshairs
        var sessions = new List<ModuleSession>();
        try
        {
            for (var i = 0; i < 3; i++) sessions.Add(await ModuleSession.StartAsync(scDir, m, rec, BoxOptions.Store(admin)));
            await Task.Delay(2000);
            var total = sessions.Sum(s => s.Memory().Private) / 1048576.0;
            var totalWs = sessions.Sum(s => s.Memory().WorkingSet) / 1048576.0;
            Line($"Three store-boxed modules at once: {totalWs:0} MB working set, {total:0} MB private in all.");
        }
        finally { foreach (var s in sessions) { await s.StopAsync(TimeSpan.FromMilliseconds(500)); await s.DisposeAsync(); } }
    }

    static double Med(List<double> v) { if (v.Count == 0) return 0; v.Sort(); return v[v.Count / 2]; }

    // ------------------------------------------------------------ Limits

    static async Task Limits(string scDir, ModuleManifest m, ModuleRecord rec, bool admin)
    {
        var box = BoxOptions.Store(admin);

        await using (var s = await ModuleSession.StartAsync(scDir, m, rec, box with { Job = JobLimits.Default with { MemoryMb = 128 } }, "--mode alloc:400"))
        {
            var f = await s.WaitFactsAsync(TimeSpan.FromSeconds(20));
            var peak = s.Job.Stats().PeakMemory / 1048576.0;
            Expect("memory cap 128 MB: the module asking 400 MB gets refused", f is not null && f["result"] == "OutOfMemory" && int.Parse(f["got MB"]) < 128,
                f is null ? "no answer" : $"got {f["got MB"]} MB, job peak {peak:0} MB");
            await s.StopAsync(TimeSpan.FromMilliseconds(300));
        }

        await using (var s = await ModuleSession.StartAsync(scDir, m, rec, box with { Job = JobLimits.Default with { CpuPercent = 10 } }, "--mode burn:3000"))
        {
            var f = await s.WaitFactsAsync(TimeSpan.FromSeconds(20));
            // .NET inside the job sees only the cores the cap leaves it (10 % of 20 = 2), so the share is counted here, on the PC's cores
            var share = f is null ? 100 : 100 * double.Parse(f["cpu ms"]) / (double.Parse(f["wall ms"]) * Environment.ProcessorCount);
            Expect("CPU cap 10 %: a module spinning every core it sees for 3 s gets about 10 % of the PC", share <= 13,
                $"{f?["cpu ms"]} ms of CPU in {f?["wall ms"]} ms; the module saw {f?["cores"]} of {Environment.ProcessorCount} cores; {share:0.0} % of the PC");
            await s.StopAsync(TimeSpan.FromMilliseconds(300));
        }

        // The app dies: kill on close ends the module and its child without any cleanup code running
        var orphan = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"--orphan \"{scDir}\"") { RedirectStandardOutput = true, UseShellExecute = false })!;
        var line = await orphan.StandardOutput.ReadLineAsync();
        await orphan.WaitForExitAsync();
        await Task.Delay(500);
        var pids = (line ?? "").Replace("pids:", "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray();
        Expect("the app killed hard: the module and its child end with it", pids.Length == 2 && pids.All(p => !Alive(p)), line ?? "no pids");

        await using (var s = await ModuleSession.StartAsync(scDir, m, rec, box, "--mode calls"))
        {
            var fired = new List<string>(); var logs = new List<string>(); var notes = new List<string>();
            s.Fired += (_, t, _) => { lock (fired) fired.Add(t); };
            s.Logged += (_, l) => { lock (logs) logs.Add(l); };
            s.Notified += (_, n) => { lock (notes) notes.Add(n); };
            var f = await s.WaitFactsAsync(TimeSpan.FromSeconds(10));
            await Task.Delay(300);
            Expect("host.info answers", f?["host.info"].StartsWith("ok") == true);
            Expect("notify.show works with the permission, and once per 10 s", f?["notify.show"] == "ok" && f["notify.show again"].StartsWith("refused") && notes.Count == 1);
            Expect("cs2.state is refused without its permission", f?["cs2.state"] == "refused: needs the \"cs2.state\" permission", f?["cs2.state"]);
            Expect("network and accounts methods don't exist for modules", f?["network.routes"].StartsWith("refused: no method") == true && f["steam.accounts"].StartsWith("refused: no method"));
            Expect("a trigger from its manifest reaches the automations, another is ignored", fired.SequenceEqual(["reset"]) && logs.Any(l => l.Contains("not-in-manifest")));
            await s.StopAsync(TimeSpan.FromMilliseconds(300));
        }

        await using (var s = await ModuleSession.StartAsync(scDir, m, rec, box))
        {
            var first = new TaskCompletionSource();
            s.PageChanged += _ => first.TrySetResult();
            if (s.Page is null) await Task.WhenAny(first.Task, Task.Delay(10000));
            Expect("the example's page passes the host's checks", s.Page is not null && s.PageProblems.Count == 0, string.Join("; ", s.PageProblems));
            var kinds = s.Page?.Children.SelectMany(n => n is UiGroup g ? g.Children.Prepend(n) : [n]).Select(n => n.GetType().Name).Distinct().Count() ?? 0;
            Expect("the page uses the blocks: header, status, buttons, group, toggle, field, list, table", kinds >= 8, kinds + " kinds");
            var done = await s.RunActionAsync("mark-claimed");
            Expect("an automation runs the module's action", done.Ok, done.Error ?? "");
            var bad = await s.RunActionAsync("delete-everything");
            Expect("an action not in its manifest never reaches the module", !bad.Ok);
            await s.SendAsync(new UiEvent("undo", UiKinds.Click));
            await s.StopAsync(TimeSpan.FromMilliseconds(300));
        }
    }

    /// <summary>--try parent,ac,lpac,low,job,nochild fd|sc [mode]: one start with those switches, for looking at one box alone.</summary>
    public static async Task<int> Try(string flags, string build, string mode)
    {
        var f = flags.Split(',');
        var box = new BoxOptions(flags)
        {
            ShellParent = f.Contains("parent"), AppContainer = f.Contains("ac"), Lpac = f.Contains("lpac"), LowIntegrity = f.Contains("low"),
            NoChildren = f.Contains("nochild"), Job = f.Contains("job") ? JobLimits.Default : null, FullEnvironment = f.Contains("fullenv"),
        };
        var (dir, m) = Store.Install(Path.Combine(Proto, "out", build), build);
        var rec = Lifecycle.Enable(Lifecycle.Install(m, ["notify"]));
        try
        {
            await using var s = await ModuleSession.StartAsync(dir, m, rec, box, mode.Length > 0 ? "--mode " + mode : "--mode probe");
            var facts = await s.WaitFactsAsync(TimeSpan.FromSeconds(10));
            Console.WriteLine($"started in {s.StartTime.TotalMilliseconds:0} ms");
            foreach (var kv in facts ?? []) Console.WriteLine($"  {kv.Key}: {kv.Value}");
            await s.StopAsync(TimeSpan.FromMilliseconds(500));
            return 0;
        }
        catch (Exception ex) { Console.WriteLine("failed: " + ex.Message); return 1; }
    }

    /// <summary>--orphan: starts a boxed module that starts a child, prints both pids and kills itself with no cleanup.</summary>
    public static async Task<int> Orphan(string dir)
    {
        var m = Store.Read(dir);
        var rec = Lifecycle.Enable(Lifecycle.Install(m, ["notify"]));
        var s = await ModuleSession.StartAsync(dir, m, rec, new BoxOptions("orphan") { AppContainer = true, ShellParent = Native.Elevated(), Job = JobLimits.Default }, "--mode probe");
        var f = await s.WaitFactsAsync(TimeSpan.FromSeconds(15));
        Console.WriteLine($"pids:{s.Pid},{f?.GetValueOrDefault("child")}");
        Console.Out.Flush();
        Process.GetCurrentProcess().Kill();
        return 0;
    }
}
