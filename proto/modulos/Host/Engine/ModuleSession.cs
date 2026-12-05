using System.Diagnostics;
using System.IO.Pipes;
using Pickroute.ModuleHost.Sandbox;
using Pickroute.Modules;

namespace Pickroute.ModuleHost.Engine;

/// <summary>How to box one start. The app uses <see cref="Store"/>; the checks try the others one by one.</summary>
sealed record BoxOptions(string Label)
{
    public bool ShellParent { get; init; }
    public bool AppContainer { get; init; }
    public bool Lpac { get; init; }
    public bool LowIntegrity { get; init; }
    public bool NoChildren { get; init; }
    public JobLimits Job { get; init; }
    /// <summary>Checks only: the app's whole environment instead of the small one.</summary>
    public bool FullEnvironment { get; init; }

    /// <summary>A module from the store: AppContainer in a Job Object, no child processes, the default limits.</summary>
    public static BoxOptions Store(bool appIsAdmin) => new("store")
    {
        ShellParent = appIsAdmin, AppContainer = true, NoChildren = true, Job = JobLimits.Default,
    };
}

/// <summary>
/// One running module, from the app's side: launched boxed, connected over its own pipe, checked (the process the app
/// started, the module the manifest names), then messages both ways. Everything the module asks goes through
/// <see cref="HostApi"/>; nothing here can reach the network service.
/// </summary>
sealed class ModuleSession : IAsyncDisposable
{
    public ModuleManifest Manifest { get; }
    public ModuleRecord Record { get; }
    public BoxOptions Box { get; }
    public int Pid => _proc?.Pid ?? 0;
    public ModuleJob Job { get; private set; }
    public string DataDir { get; private set; }
    /// <summary>From CreateProcess to the module's Hello.</summary>
    public TimeSpan StartTime { get; private set; }
    public UiPage Page { get; private set; }
    public IReadOnlyList<string> PageProblems { get; private set; } = [];
    public Dictionary<string, string> Facts { get; private set; }

    public event Action<ModuleSession> PageChanged;
    public event Action<ModuleSession, string> Logged;
    public event Action<ModuleSession, string, string> Fired;
    public event Action<ModuleSession, string> Notified;
    public event Action<ModuleSession> Ended;

    Container _container;
    Launched _proc;
    NamedPipeServerStream _pipe;
    MsgStream _s;
    readonly TaskCompletionSource<Dictionary<string, string>> _facts = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly Dictionary<int, TaskCompletionSource<ActionDone>> _actions = [];
    int _nextAction;
    DateTime _lastNotify = DateTime.MinValue;

    ModuleSession(ModuleManifest m, ModuleRecord r, BoxOptions box) { Manifest = m; Record = r; Box = box; }

    /// <summary>Starts the module from its install folder. Throws with the reason when any check fails; nothing is left running.</summary>
    public static async Task<ModuleSession> StartAsync(string installDir, ModuleManifest m, ModuleRecord r, BoxOptions box, string extraArgs = "",
        CancellationToken ct = default)
    {
        if (m.Kind != ModuleKind.Isolated) throw new InvalidOperationException("builtin modules run inside the app");
        if (!Lifecycle.Runs(r)) throw new InvalidOperationException($"{m.Id} is off or waits for the person to accept new permissions");
        var s = new ModuleSession(m, r, box);
        try { await s.Launch(installDir, extraArgs, ct); return s; }
        catch { await s.DisposeAsync(); throw; }
    }

    async Task Launch(string installDir, string extraArgs, CancellationToken ct)
    {
        if (Box.AppContainer)
        {
            _container = Container.Ensure(Manifest.Id);
            _container.GrantRead(installDir);
            DataDir = _container.Folder;
        }
        else
        {
            // Without a container: the low integrity fallback can only write under LocalLow
            var root = Box.LowIntegrity
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow")
                : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            DataDir = Path.Combine(root, "PickrouteProto", "data", Manifest.Id);
            Directory.CreateDirectory(DataDir);
        }
        var temp = Path.Combine(DataDir, "Temp");
        Directory.CreateDirectory(temp);

        var name = SecurePipe.NewName();
        _pipe = SecurePipe.Create(name, SecurePipe.Sddl(_container?.SidString));
        if (Box.Job is not null) Job = ModuleJob.Create(Box.Job);

        var exe = Path.Combine(installDir, Manifest.Entry!);
        var sw = Stopwatch.StartNew();
        _proc = Launcher.Start(new LaunchSpec(exe, $"--pipe {name} {extraArgs}".Trim(), installDir)
        {
            ShellParent = Box.ShellParent,
            Container = _container,
            Capabilities = Box.AppContainer ? Permissions.CapabilitySids(Record.Granted) : [],
            Lpac = Box.Lpac,
            LowIntegrity = Box.LowIntegrity,
            NoChildren = Box.NoChildren,
            Job = Job,
            Environment = Box.FullEnvironment ? null : Launcher.SmallEnvironment(temp),
        });

        if (!await SecurePipe.AcceptAsync(_pipe, _proc.Pid, TimeSpan.FromSeconds(15), ct))
            throw new InvalidOperationException(ExitedEarly() ?? "the module didn't connect in 15 s, or another process did");
        _s = new MsgStream(_pipe);
        using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            cts.CancelAfter(TimeSpan.FromSeconds(5));
            var hello = await _s.ReadAsync(cts.Token) as Hello ?? throw new InvalidDataException("the module didn't start with hello");
            if (hello.Module != Manifest.Id) throw new InvalidDataException($"the module says it is {hello.Module}, the manifest says {Manifest.Id}");
            if (hello.Api < Protocol.MinApi || hello.Api > Protocol.Api) throw new InvalidDataException($"API {hello.Api} not supported");
        }
        StartTime = sw.Elapsed;
        await _s.SendAsync(new Welcome(Protocol.Api, Record.Granted, "en", DataDir), ct);
        _ = Task.Run(Loop);
    }

    string ExitedEarly() =>
        Native.GetExitCodeProcess(_proc.Handle.DangerousGetHandle(), out var code) && code != 259 /* STILL_ACTIVE */
            ? $"the module ended at once (exit 0x{code:X8})"
            : null;

    async Task Loop()
    {
        try
        {
            while (await _s.ReadAsync() is { } m)
            {
                switch (m)
                {
                    case SetUi u:
                        var problems = UiCheck.Problems(u.Page);
                        PageProblems = problems;
                        if (problems.Count == 0) Page = u.Page;
                        PageChanged?.Invoke(this);
                        break;
                    case Call c: await _s.SendAsync(HostApi.Handle(this, c)); break;
                    case Fire f:
                        if (Manifest.Triggers.Any(t => t.Id == f.Trigger)) Fired?.Invoke(this, f.Trigger, f.Data);
                        else Logged?.Invoke(this, $"ignored trigger \"{f.Trigger}\" (not in its manifest)");
                        break;
                    case ActionDone d:
                        TaskCompletionSource<ActionDone> t;
                        lock (_actions) { _actions.Remove(d.Id, out t); }
                        t?.TrySetResult(d);
                        break;
                    case LogLine l: Logged?.Invoke(this, $"[{l.Level}] {Cut(l.Text, 300)}"); break;
                    case Facts f: Facts = f.Items; _facts.TrySetResult(f.Items); break;
                    default: Logged?.Invoke(this, $"ignored {m.GetType().Name} from the module"); break;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException or ObjectDisposedException)
        {
            Logged?.Invoke(this, "pipe closed: " + ex.Message);
        }
        _facts.TrySetResult(null);
        Ended?.Invoke(this);
    }

    static string Cut(string s, int n) => s.Length > n ? s[..n] + "..." : s;

    public Task SendAsync(UiEvent e) => _s.SendAsync(e);

    public async Task<Dictionary<string, string>> WaitFactsAsync(TimeSpan wait)
    {
        var t = await Task.WhenAny(_facts.Task, Task.Delay(wait));
        return t == _facts.Task ? _facts.Task.Result : null;
    }

    /// <summary>Runs one of the module's actions for an automation; only ids from its manifest.</summary>
    public async Task<ActionDone> RunActionAsync(string action, string arg = null, TimeSpan? wait = null)
    {
        if (Manifest.Actions.All(a => a.Id != action)) return new ActionDone(0, false, $"{Manifest.Id} has no action \"{action}\"");
        var tcs = new TaskCompletionSource<ActionDone>(TaskCreationOptions.RunContinuationsAsynchronously);
        int id;
        lock (_actions) { id = ++_nextAction; _actions[id] = tcs; }
        await _s.SendAsync(new RunAction(id, action, arg));
        var done = await Task.WhenAny(tcs.Task, Task.Delay(wait ?? TimeSpan.FromSeconds(10)));
        return done == tcs.Task ? tcs.Task.Result : new ActionDone(id, false, "no answer in time");
    }

    /// <summary>A notification, at most one every 10 s per module, at most 200 characters.</summary>
    internal bool Notify(string text)
    {
        if (DateTime.UtcNow - _lastNotify < TimeSpan.FromSeconds(10)) return false;
        _lastNotify = DateTime.UtcNow;
        Notified?.Invoke(this, Cut(text ?? "", 200));
        return true;
    }

    public (long WorkingSet, long Private) Memory()
    {
        try
        {
            using var p = Process.GetProcessById(Pid);
            return (p.WorkingSet64, p.PrivateMemorySize64);
        }
        catch (ArgumentException) { return (0, 0); }
    }

    /// <summary>Asks the module to stop, then ends the whole Job Object after <paramref name="grace"/>.</summary>
    public async Task StopAsync(TimeSpan? grace = null)
    {
        try { if (_s is not null) await _s.SendAsync(new Stop()); } catch (IOException) { } catch (ObjectDisposedException) { }
        if (_proc is not null)
        {
            try
            {
                using var p = Process.GetProcessById(_proc.Pid);
                using var cts = new CancellationTokenSource(grace ?? TimeSpan.FromSeconds(3));
                await p.WaitForExitAsync(cts.Token);
            }
            catch (ArgumentException) { }
            catch (OperationCanceledException) { }
        }
        Job?.Kill();
    }

    public async ValueTask DisposeAsync()
    {
        Job?.Dispose();   // kill on close: nothing of the module outlives its session
        Job = null;
        if (_s is not null) await _s.DisposeAsync();
        else _pipe?.Dispose();
        _proc?.Dispose();
        _container?.Dispose();
    }
}
