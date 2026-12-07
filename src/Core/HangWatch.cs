using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace SRT.Core;

/// <summary>
/// 1.1.2: notices when the window's thread stops answering for more than 5 s (when Windows starts to say "Not responding") and writes
/// down where it was: the screen, the code running on that thread (the dispatcher operation, by its method's name) and the last button
/// pressed. It stops and kills nothing. A watch thread asks the window's thread for a tiny answer every second, at input priority (a
/// window busy with its own queue counts as stuck, as it does for the person in front of it). After 5 s with no answer, hang.json
/// goes into SRT_Dados and is updated while it lasts. When the window answers again, the note goes to the Log, crash.txt and the
/// stats' summary, and hang.json goes; if the app is closed while stuck, the next start finds it (<see cref="CrashReport.Collect"/>).
/// A PC that slept, or a watch thread itself held up for more than 3 s, starts the count again.
/// </summary>
public sealed class HangWatch
{
    /// <summary>What hang.json holds: when it got stuck, for how long so far, and where.</summary>
    public sealed class Note
    {
        public DateTime Since { get; set; }
        public int Seconds { get; set; }
        public string Screen { get; set; }
        public bool Cs2 { get; set; }
        public bool Protected { get; set; }
        public string Where { get; set; }
        public string LastClick { get; set; }
        public string App { get; set; }
        public TimeSpan Open { get; set; }
    }

    readonly Dispatcher _ui;
    readonly int _limitMs, _everyMs;
    readonly string _file;
    readonly Stopwatch _clock = Stopwatch.StartNew();
    readonly Func<long> _ms;
    readonly object _gate = new();
    long _askedAt = -1;   // when the question waiting for an answer was posted (ms on _clock), -1 = none
    Note _stuck;
    int _nextSave;
    int _answers;
    DispatcherOperation _current;
    volatile bool _stop;

    /// <summary>The app's watch (one per process).</summary>
    public static HangWatch App { get; private set; }

    /// <summary>The app's watch on the window's thread, once (MainWindow). Not in the demo.</summary>
    public static void Start(Dispatcher ui) { if (App == null) App = new HangWatch(ui); }

    /// <param name="limitMs">No answer for this long is a stuck window.</param>
    /// <param name="everyMs">How often the watch asks.</param>
    /// <param name="file">Where the note goes (hang.json in SRT_Dados by default).</param>
    /// <param name="clock">The time in ms the watch counts with (a test's clock that jumps, as after sleep); the process's own by default.</param>
    public HangWatch(Dispatcher ui, int limitMs = 5000, int everyMs = 1000, string file = null, Func<long> clock = null)
    {
        _ui = ui;
        _ms = clock ?? (() => _clock.ElapsedMilliseconds);
        _limitMs = limitMs;
        _everyMs = everyMs;
        _file = file;
        ClickHook();
        // Which operation the window's thread runs now: kept as it is (cheap), read by the watch thread only when it is stuck
        ui.Hooks.OperationStarted += (_, e) => Volatile.Write(ref _current, e.Operation);
        ui.Hooks.OperationCompleted += (_, e) => Done(e.Operation);
        ui.Hooks.OperationAborted += (_, e) => Done(e.Operation);
        new Thread(Loop) { IsBackground = true, Name = "Pickroute hang check" }.Start();
    }

    void Done(DispatcherOperation op) => Interlocked.CompareExchange(ref _current, null, op);

    /// <summary>Stops the watch thread (the tests).</summary>
    public void Stop() => _stop = true;

    // Its own thread: an error here would end the whole app, so the watch stops instead (it only ever watches)
    void Loop()
    {
        try { Watch(); }
        catch (Exception ex) { try { Log.Warn("The stuck-window check stopped: " + ex.Message); } catch { } }
    }

    void Watch()
    {
        var last = _ms();
        while (!_stop)
        {
            Thread.Sleep(_everyMs);
            if (_ui.HasShutdownStarted) return;
            var now = _ms();
            var gap = now - last;
            last = now;
            var asked = Interlocked.Read(ref _askedAt);
            // Slept, or this thread was held up itself: the wait so far says nothing about the window
            if (gap > Math.Max(3000, 3 * _everyMs)) { if (asked >= 0) Interlocked.CompareExchange(ref _askedAt, now, asked); continue; }
            if (asked < 0)
            {
                Interlocked.Exchange(ref _askedAt, now);
                try { _ui.BeginInvoke(DispatcherPriority.Input, new Action(Answer)); } catch { return; }
                continue;
            }
            if (now - asked >= _limitMs) Stuck(now - asked);
        }
    }

    // On the watch thread: the first time, the note; then again at 15 s, 30 s, 1 min, 2 min, 5 min and every 5 min, so the next start
    // knows about how long it lasted if the app was closed while stuck
    void Stuck(long waitedMs)
    {
        var secs = (int)(waitedMs / 1000);
        Note save = null;
        lock (_gate)
        {
            if (_stuck == null)
            {
                var c = CrashReport.Now;
                _stuck = new Note
                {
                    Since = DateTime.Now.AddMilliseconds(-waitedMs), Seconds = secs, Screen = c?.Screen, Cs2 = c?.Cs2 ?? false, Protected = c?.Protected ?? false,
                    Where = Describe(Volatile.Read(ref _current)), LastClick = LastClickText(), App = AppInfo.Version, Open = CrashReport.OpenFor,
                };
                _nextSave = 15;
                save = _stuck;
            }
            else if (secs >= _nextSave)
            {
                _stuck.Seconds = secs;
                _nextSave = _nextSave switch { < 30 => 30, < 60 => 60, < 120 => 120, < 300 => 300, _ => _nextSave + 300 };
                save = _stuck;
            }
        }
        if (save != null) SaveNote(save, _file);
    }

    // On the window's thread: it answered
    void Answer()
    {
        var waited = _ms() - Interlocked.Read(ref _askedAt);
        if (_answers++ % 10 == 0) CrashReport.Refresh();   // the window's state for a crash report, every 10 s or so
        Note stuck;
        lock (_gate) { stuck = _stuck; _stuck = null; }
        Interlocked.Exchange(ref _askedAt, -1);
        if (stuck == null) return;
        stuck.Seconds = (int)(waited / 1000);
        Recovered(stuck);
        ForgetNote(_file);
    }

    /// <summary>Last seen: the screen and the code running, as the stats' place ("connection|MainWindow.Refresh").</summary>
    public static string Place(Note n) => (n?.Screen ?? "none") + "|" + (string.IsNullOrEmpty(n?.Where) ? "unknown" : n.Where.Split(' ')[0]);

    /// <summary>The stats' band of a stuck window: 5s (5 to 14), 15s (15 to 59) or 60s (a minute or more).</summary>
    public static string Band(int seconds) => seconds < 15 ? "5s" : seconds < 60 ? "15s" : "60s";

    /// <summary>The window answers again: one line in the Log, the note in crash.txt, the summary in the stats.</summary>
    public static void Recovered(Note n)
    {
        var line = $"The window didn't respond for {n.Seconds} s (screen: {n.Screen ?? "none"}; running: {n.Where ?? "unknown"}"
            + (n.LastClick != null ? $"; last button: {n.LastClick}" : "") + ").";
        Log.Warn(line);
        Crash.Note(line);
        Telemetry.Summary("Hang_" + Band(n.Seconds), Place(n));
    }

    static string NoteFile(string file) => file ?? Paths.File(AppIds.Files.HangPending);

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static void SaveNote(Note n, string file = null)
    {
        try { File.WriteAllText(Paths.NoLink(NoteFile(file)), JsonSerializer.Serialize(n, Json), new UTF8Encoding(false)); } catch { }
    }

    public static Note LoadNote(string file = null)
    {
        try { var f = NoteFile(file); return File.Exists(f) ? JsonSerializer.Deserialize<Note>(File.ReadAllText(f)) : null; } catch { return null; }
    }

    public static void ForgetNote(string file = null)
    {
        try { File.Delete(Paths.NoLink(NoteFile(file))); } catch { }
    }

    // ---------------------------------------------------------------- the last button pressed

    static readonly Stopwatch ClickClock = Stopwatch.StartNew();
    static string _click;
    static long _clickAt;
    static int _hooked;

    static void ClickHook()
    {
        if (Interlocked.Exchange(ref _hooked, 1) == 1) return;
        EventManager.RegisterClassHandler(typeof(ButtonBase), ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
        {
            if (!ReferenceEquals(s, e.Source) || s is not ButtonBase b) return;
            var name = Telemetry.ClickHandler(b) ?? (string.IsNullOrEmpty(b.Name) ? null : b.Name);
            if (name == null) return;
            Volatile.Write(ref _click, name);
            Interlocked.Exchange(ref _clickAt, ClickClock.ElapsedMilliseconds);
        }), true);
    }

    static string LastClickText()
    {
        var c = Volatile.Read(ref _click);
        return c == null ? null : $"{c} ({(ClickClock.ElapsedMilliseconds - Interlocked.Read(ref _clickAt)) / 1000} s before it got stuck)";
    }

    // ---------------------------------------------------------------- where it was

    static readonly FieldInfo MethodField = typeof(DispatcherOperation).GetField("_method", BindingFlags.NonPublic | BindingFlags.Instance);
    static readonly FieldInfo ArgsField = typeof(DispatcherOperation).GetField("_args", BindingFlags.NonPublic | BindingFlags.Instance);
    static readonly FieldInfo TickField = typeof(DispatcherTimer).GetField("Tick", BindingFlags.NonPublic | BindingFlags.Instance);

    /// <summary>The app's own method behind a dispatcher operation ("MainWindow.Refresh_Click"), or the framework's when there is none; null when idle.</summary>
    public static string Describe(DispatcherOperation op)
    {
        if (op == null) return null;
        try { return Describe(MethodField?.GetValue(op) as Delegate, ArgsField?.GetValue(op)); } catch { return null; }
    }

    /// <summary>
    /// The app's own method behind a delegate: itself, the delegate it was given (an await's continuation, a posted callback), the
    /// Tick handler of a DispatcherTimer, or the async method an await resumes. Otherwise the framework method's own name.
    /// </summary>
    public static string Describe(Delegate d, object args = null, int depth = 0)
    {
        if (d == null || depth > 4) return null;
        if (Own(d.Method) is string own) return own;
        if (args is Delegate a && Describe(a, null, depth + 1) is string fromArgs && IsOwn(fromArgs)) return fromArgs;
        if (d.Target is Delegate t && Describe(t, null, depth + 1) is string fromTarget && IsOwn(fromTarget)) return fromTarget;
        if (d.Target is DispatcherTimer timer && TickField?.GetValue(timer) is Delegate tick)
            foreach (var h in tick.GetInvocationList())
                if (Describe(h, null, depth + 1) is string fromTick && IsOwn(fromTick)) return fromTick + " (timer)";
        if ((AsyncMethod(d.Target) ?? AsyncMethod(args)) is string async) return async;
        return $"{d.Method.DeclaringType?.Name}.{d.Method.Name} [framework]";
    }

    static bool IsOwn(string name) => !name.Contains(" [framework]");

    static string Own(MethodInfo m)
    {
        var type = m?.DeclaringType;
        if (type == null) return null;
        var outer = type;
        while (outer.DeclaringType != null && outer.Name.StartsWith('<')) outer = outer.DeclaringType;   // lambdas (<>c, <>c__DisplayClass) and async methods
        if (outer.Namespace?.StartsWith("SRT", StringComparison.Ordinal) != true) return null;
        if (type.Name.StartsWith('<') && m.Name == "MoveNext") return $"{outer.Name}.{Inner(type.Name)} (async)";
        return $"{outer.Name}.{(m.Name.StartsWith('<') ? Inner(m.Name) + " (lambda)" : m.Name)}";
    }

    /// <summary>The async method an await resumes: the compiler's state machine type is the box's generic argument, nested in its class.</summary>
    static string AsyncMethod(object o)
    {
        var t = o?.GetType();
        if (t == null) return null;
        foreach (var g in t.IsGenericType ? t.GetGenericArguments() : Type.EmptyTypes)
            if (g.Name.StartsWith('<') && g.DeclaringType?.Namespace?.StartsWith("SRT", StringComparison.Ordinal) == true)
                return $"{g.DeclaringType.Name}.{Inner(g.Name)} (after an await)";
        if (o is Delegate d) return AsyncMethod(d.Target);
        return null;
    }

    static string Inner(string n)
    {
        int a = n.IndexOf('<'), b = n.IndexOf('>');
        return a >= 0 && b > a + 1 ? n[(a + 1)..b] : n;
    }
}
