using System.Diagnostics;

namespace SRT.Core;

/// <summary>
/// Opening and closing CS2 from the app. Static: what CS2 is started with, where its console.log is, whether it runs. One instance
/// (the main window's) remembers when the app itself closed CS2 and why, so that exit is never taken for a crash and the Configs
/// page doesn't copy a config CS2 never saved.
/// </summary>
public sealed class Cs2Launch
{
    /// <summary>cs2.exe's process name.</summary>
    public const string ProcessName = "cs2";
    public const string AppId = "730";

    /// <summary>CS2 writes console.log (cleared at each start) only with these: kicks and bans are read from it.
    /// Also what the app adds to CS2's launch options in Steam (<see cref="Cs2LaunchOptions"/>).</summary>
    public static readonly IReadOnlyList<string> ConsoleFlags = new[] { "-condebug", "-conclearlog" };

    /// <summary>Steam's arguments to open CS2 with its console log: "-applaunch 730 -condebug -conclearlog".</summary>
    public static readonly string SteamArgs = "-applaunch " + AppId + " " + string.Join(" ", ConsoleFlags);

    /// <summary>The same, for a Steam that starts again (-silent first when Steam opens minimised).</summary>
    public static string SteamRestartArgs(bool silent) => (silent ? "-silent " : "") + SteamArgs;

    /// <summary>How long after the app closed CS2 its exit still counts as the app's.</summary>
    public static readonly TimeSpan ClosedWindow = TimeSpan.FromSeconds(60);

    /// <summary>The cs2.exe processes in this Windows session (another user's CS2 is never watched or closed).</summary>
    public static Process[] Processes() => SessionProcesses.Named(ProcessName);

    /// <summary>cs2.exe runs in this Windows session (inside SessionProcesses.Reuse() it shares the moment's one look).</summary>
    public static bool Running => SessionProcesses.Any(ProcessName);

    /// <summary>
    /// CS2's window is the one in front (you are in game): a question or an offer then stays behind it, with the taskbar button
    /// flashing, instead of pulling the app over the game.
    /// </summary>
    public static bool InFront()
    {
        try
        {
            var h = GetForegroundWindow();
            if (h == IntPtr.Zero || GetWindowThreadProcessId(h, out var pid) == 0 || pid == 0) return false;
            using var p = Process.GetProcessById((int)pid);
            return string.Equals(p.ProcessName, ProcessName, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }   // the process went between the two calls
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern IntPtr GetForegroundWindow();

    /// <summary>When the running CS2 started (null: not running, or Windows won't say).</summary>
    public static DateTime? StartedAt()
    {
        DateTime? t = null;
        foreach (var p in Processes())
        {
            try { t ??= p.StartTime; } catch { }
            finally { p.Dispose(); }
        }
        return t;
    }

    /// <summary>
    /// The running CS2 was started with -condebug: true or false from its command line, null when CS2 isn't running or Windows
    /// won't say. Steam puts the account's launch options there, and -applaunch adds its own, so this is known as soon as CS2
    /// starts, without waiting to see whether console.log grows.
    /// </summary>
    public static bool? WritesConsole()
    {
        bool? any = null;
        foreach (var p in Processes())
            using (p)
                if (CommandLineOf(p.Id) is string cmd) any = (any ?? false) | WritesConsole(cmd);
        return any;
    }

    /// <summary>-condebug is one of the words of <paramref name="commandLine"/> (any case).</summary>
    public static bool WritesConsole(string commandLine) =>
        (commandLine ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Any(w => w.Trim('"').Equals(ConsoleFlags[0], StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// A process's command line, asked of Windows with the least access there is (PROCESS_QUERY_LIMITED_INFORMATION, what Task
    /// Manager uses): nothing in CS2's memory is read and no other right is asked for.
    /// </summary>
    static string CommandLineOf(int pid)
    {
        using var h = OpenProcess(QueryLimited, false, pid);
        if (h.IsInvalid) return null;
        var size = 4096;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var buf = System.Runtime.InteropServices.Marshal.AllocHGlobal(size);
            try
            {
                var status = NtQueryInformationProcess(h, ProcessCommandLineInformation, buf, size, out var need);
                if (status == StatusInfoLengthMismatch && need > size && need < 1 << 20) { size = need; continue; }
                if (status != 0) return null;
                // A UNICODE_STRING: its length in bytes, then a pointer to the text (in this same buffer)
                var len = (ushort)System.Runtime.InteropServices.Marshal.ReadInt16(buf);
                var text = System.Runtime.InteropServices.Marshal.ReadIntPtr(buf, IntPtr.Size);
                return text == IntPtr.Zero ? "" : System.Runtime.InteropServices.Marshal.PtrToStringUni(text, len / 2);
            }
            finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(buf); }
        }
        return null;
    }

    const uint QueryLimited = 0x1000;
    const int ProcessCommandLineInformation = 60;
    const int StatusInfoLengthMismatch = unchecked((int)0xC0000004);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    static extern Microsoft.Win32.SafeHandles.SafeProcessHandle OpenProcess(uint access, bool inherit, int pid);

    [System.Runtime.InteropServices.DllImport("ntdll.dll")]
    static extern int NtQueryInformationProcess(Microsoft.Win32.SafeHandles.SafeProcessHandle h, int infoClass, IntPtr info, int length, out int returned);

    /// <summary>
    /// The ids of the processes that have a game window now (<see cref="Cs2Exits.IsGameWindow"/>): one look at the top-level windows,
    /// their class and owner only (nothing is read from inside any process).
    /// </summary>
    public static HashSet<int> GameWindowPids()
    {
        var pids = new HashSet<int>();
        var cls = new System.Text.StringBuilder(256);
        EnumWindows((h, _) =>
        {
            cls.Clear();
            GetClassName(h, cls, cls.Capacity);
            if (Cs2Exits.IsGameWindow(cls.ToString(), IsWindowVisible(h), GetWindow(h, GwOwner) != IntPtr.Zero)
                && GetWindowThreadProcessId(h, out var pid) != 0) pids.Add((int)pid);
            return true;
        }, IntPtr.Zero);
        return pids;
    }

    const uint GwOwner = 4;
    delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder name, int max);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr hwnd);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    /// <summary>For the tests: this process's own command line, read the same way.</summary>
    public static string CommandLineOfThisProcess() => CommandLineOf(Environment.ProcessId);

    /// <summary>CS2's console.log next to <paramref name="cs2Exe"/> (the saved cs2.exe, or the one found: <see cref="Steam.FindCs2"/>). Null if CS2 isn't found.</summary>
    public static string ConsoleLog(string cs2Exe) => Cs2Console.LogPath(cs2Exe);

    readonly Func<DateTime> _now;
    readonly Action _kill;
    readonly Func<bool> _running;
    DateTime _closedAt = DateTime.MinValue;
    string _closedWhy;

    /// <param name="now">For the 60 s window (a wait, so the PC's clock, not <see cref="AppClock"/>). The tests pass their own.</param>
    /// <param name="kill">Kills CS2; the tests pass their own so no real CS2 is touched.</param>
    public Cs2Launch(Func<DateTime> now = null, Action kill = null, Func<bool> running = null)
    {
        _now = now ?? (() => DateTime.Now);
        _kill = kill ?? KillAll;
        _running = running ?? (() => Running);
    }

    /// <summary>
    /// Something the app does is about to close CS2 (Steam closing takes it along): the exit that follows is not a crash.
    /// <paramref name="reason"/> finishes "CS2 closed by …" in the Log ("the account switch").
    /// </summary>
    public void Closing(string reason)
    {
        _closedAt = _now();
        _closedWhy = reason;
    }

    /// <summary>Closes CS2 (stamped first, so the exit is never taken for a crash) and waits up to 3 s for it to go.</summary>
    public async Task Close(string reason)
    {
        Closing(reason);
        _kill();
        for (var i = 0; i < 20 && _running(); i++) await Task.Delay(150);
    }

    /// <summary>The app closed CS2 less than a minute ago.</summary>
    public bool ClosedByAppRecently => _now() - _closedAt < ClosedWindow;

    /// <summary>Why the app closed CS2 last ("the account switch"), while <see cref="ClosedByAppRecently"/>; null otherwise.</summary>
    public string ClosedReason => ClosedByAppRecently ? _closedWhy : null;

    static void KillAll()
    {
        foreach (var p in Processes())
            using (p)
                try { p.Kill(true); } catch { }
    }
}
