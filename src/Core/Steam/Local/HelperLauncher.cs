using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace SRT.Core;

/// <summary>A started helper: its process, held by handle until it is disposed.</summary>
public sealed class HelperProcess : IDisposable
{
    readonly SafeProcessHandle _h;
    public int Pid { get; }
    public HelperProcess(SafeProcessHandle h, int pid) { _h = h; Pid = pid; }

    public bool Exited => _h.IsClosed || HelperLauncher.WaitForSingleObject(_h, 0) == 0;

    /// <summary>Waits up to <paramref name="ms"/> for the process to end; true when it has.</summary>
    public bool WaitExit(int ms) => _h.IsClosed || HelperLauncher.WaitForSingleObject(_h, (uint)Math.Max(0, ms)) == 0;

    public int? ExitCode => !Exited || !HelperLauncher.GetExitCodeProcess(_h, out var c) ? null : (int)c;

    public void Kill() { if (!_h.IsClosed) HelperLauncher.TerminateProcess(_h, 1); }

    public void Dispose() => _h.Dispose();
}

/// <summary>Starts a helper. The app's one (<see cref="HelperLauncher"/>) and, in the tests, the same with the test runner as the exe.</summary>
public interface IHelperStarter
{
    /// <summary>Starts the exe with these arguments, never as admin, inside the app's job. Throws with the reason when it can't.</summary>
    HelperProcess Start(IReadOnlyList<string> args);
}

/// <summary>
/// Starts the Steam helpers as you without admin, each inside a Job Object of its own that the app holds: when the app closes or
/// crashes, Windows closes the jobs and ends every helper with them. One job per helper, never one for all: started as admin, the
/// helper comes from Windows' Secondary Logon already in a job of its own, a new one each time. A job the app puts such a process
/// in nests under that one for good, so a second helper in the same job is refused (error 5) and only the first would ever run.
/// <list type="bullet">
/// <item>App without admin (the Debug build, the tests): CreateProcess as it is.</item>
/// <item>App as admin: the token of the desktop shell (Explorer), the same rights "Open with CS2" gives a program, through
/// CreateProcessWithTokenW. A shell token that is itself elevated (UAC off, or Explorer run as admin) is refused: the helper
/// never runs as admin. The exe's manifest asks for admin, so the helper's environment carries __COMPAT_LAYER=RunAsInvoker
/// (Windows' own switch to start it as the caller instead) and the folder the admin copy unpacked its files to.</item>
/// </list>
/// Each process is created suspended, put in the job, then let run: it never runs a moment outside the job.
/// </summary>
public sealed class HelperLauncher : IHelperStarter, IDisposable
{
    readonly string _exe;
    readonly Func<bool> _elevated;
    readonly Action<SafeProcessHandle> _created;
    readonly List<SafeFileHandle> _jobs = new();
    readonly object _lock = new();

    /// <param name="exe">The exe to start: the app's own (Environment.ProcessPath), or the test runner.</param>
    /// <param name="elevated">Whether this process is admin (tests pass false).</param>
    /// <param name="created">Tests only: runs on each new process while it is still suspended, before it goes in the app's job
    /// (to do what Windows' Secondary Logon does to a process started as admin: put it in a job of its own first).</param>
    public HelperLauncher(string exe, Func<bool> elevated = null, Action<SafeProcessHandle> created = null)
    {
        _exe = exe;
        _elevated = elevated ?? (() => Adb.Elevated);
        _created = created;
    }

    /// <summary>The environment a helper gets: this one without the variables that load code into .NET, plus <paramref name="extra"/>.</summary>
    public static SortedDictionary<string, string> EnvFor(System.Collections.IDictionary current, IDictionary<string, string> extra)
    {
        var env = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (System.Collections.DictionaryEntry e in current) env[(string)e.Key] = (string)e.Value;
        foreach (var k in SRT.Program.RuntimeVars(env.Keys.ToList())) env.Remove(k);
        env.Remove("SteamAppId");   // the helper sets its own
        foreach (var (k, v) in extra) env[k] = v;
        return env;
    }

    /// <summary>A Unicode environment block: NAME=value\0 ... \0, sorted as CreateProcess wants it.</summary>
    public static string Block(IDictionary<string, string> env)
    {
        var b = new StringBuilder();
        foreach (var (k, v) in env.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
            if (!string.IsNullOrEmpty(k) && !k.Contains('=') && !k.Contains('\0') && !(v ?? "").Contains('\0')) b.Append(k).Append('=').Append(v).Append('\0');
        return b.Append('\0').ToString();
    }

    /// <summary>One argument quoted the way CommandLineToArgvW reads it back.</summary>
    public static string Quote(string a)
    {
        if (a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return a;
        var b = new StringBuilder("\"");
        for (var i = 0; i < a.Length; i++)
        {
            var slashes = 0;
            while (i < a.Length && a[i] == '\\') { slashes++; i++; }
            if (i == a.Length) { b.Append('\\', slashes * 2); break; }
            if (a[i] == '"') b.Append('\\', slashes * 2 + 1).Append('"');
            else b.Append('\\', slashes).Append(a[i]);
        }
        return b.Append('"').ToString();
    }

    public static string CommandLine(string exe, IEnumerable<string> args) => string.Join(" ", new[] { Quote(exe) }.Concat(args.Select(Quote)));

    /// <summary>A new job for one helper: everything in it ends when its last handle (the app's) closes.</summary>
    static SafeFileHandle NewJob()
    {
        var job = CreateJobObjectW(IntPtr.Zero, null);
        if (job.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error(), "Couldn't create the helpers' job");
        var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
        info.Basic.LimitFlags = KillOnJobClose | DieOnUnhandledException;
        var size = Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>();
        var p = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(info, p, false);
            if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, p, (uint)size))
            {
                var err = Marshal.GetLastWin32Error();
                job.Dispose();
                throw new Win32Exception(err, "Couldn't set up the helpers' job");
            }
        }
        finally { Marshal.FreeHGlobal(p); }
        return job;
    }

    /// <summary>How many processes are still in <paramref name="job"/> (0 also when it can't be read: the job is closed then).</summary>
    static uint Active(SafeFileHandle job)
    {
        var size = Marshal.SizeOf<JOBOBJECT_BASIC_ACCOUNTING_INFORMATION>();
        var p = Marshal.AllocHGlobal(size);
        try { return QueryInformationJobObject(job, JobObjectBasicAccountingInformation, p, (uint)size, IntPtr.Zero) ? Marshal.PtrToStructure<JOBOBJECT_BASIC_ACCOUNTING_INFORMATION>(p).ActiveProcesses : 0; }
        finally { Marshal.FreeHGlobal(p); }
    }

    /// <summary>The jobs the app holds, one per helper still running (those of helpers that left close at the next start).</summary>
    public int OpenJobs { get { lock (_lock) return _jobs.Count; } }

    /// <summary>
    /// Of <see cref="OpenJobs"/>, those with no process left: the next start closes them. Windows can count a helper that already
    /// ended in its job for a moment longer, so the tests wait on this, not only on the process.
    /// </summary>
    public int EmptyJobs { get { lock (_lock) return _jobs.Count(j => Active(j) == 0); } }

    public HelperProcess Start(IReadOnlyList<string> args)
    {
        if (!File.Exists(_exe)) throw new FileNotFoundException("The app's exe isn't there", _exe);
        lock (_lock)
            foreach (var old in _jobs.Where(j => Active(j) == 0).ToList()) { old.Dispose(); _jobs.Remove(old); }
        var job = NewJob();
        try
        {
            var proc = Start(args, job);
            lock (_lock) _jobs.Add(job);
            return proc;
        }
        catch { job.Dispose(); throw; }
    }

    HelperProcess Start(IReadOnlyList<string> args, SafeFileHandle job)
    {
        var extra = new Dictionary<string, string> { ["__COMPAT_LAYER"] = "RunAsInvoker" };
        var elevated = _elevated();
        if (elevated && System.Environment.GetEnvironmentVariable("DOTNET_BUNDLE_EXTRACT_BASE_DIR") is string unpacked && unpacked.Length > 0)
            extra["DOTNET_BUNDLE_EXTRACT_BASE_DIR"] = unpacked;
        var block = Block(EnvFor(System.Environment.GetEnvironmentVariables(), extra));
        var cmd = new StringBuilder(CommandLine(_exe, args));
        var si = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>() };
        PROCESS_INFORMATION pi;
        var dir = Path.GetDirectoryName(_exe);
        const uint flags = CreateSuspended | CreateUnicodeEnvironment;
        if (!elevated)
        {
            if (!CreateProcessW(_exe, cmd, IntPtr.Zero, IntPtr.Zero, false, flags | CreateNoWindow, block, dir, ref si, out pi))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Couldn't start the Steam helper");
        }
        else
        {
            using var token = ShellToken();
            if (!CreateProcessWithTokenW(token, 0, _exe, cmd, flags, block, dir, ref si, out pi))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Couldn't start the Steam helper as you without admin");
        }
        var proc = new SafeProcessHandle(pi.hProcess, true);
        using var thread = new SafeProcessHandle(pi.hThread, true);   // a thread handle, closed the same way
        _created?.Invoke(proc);
        if (!AssignProcessToJobObject(job, proc))
        {
            var err = Marshal.GetLastWin32Error();
            TerminateProcess(proc, 1);
            proc.Dispose();
            throw new Win32Exception(err, "Couldn't keep the Steam helper under the app's control, so it was stopped");
        }
        if (ResumeThread(thread) == uint.MaxValue)
        {
            var err = Marshal.GetLastWin32Error();
            TerminateProcess(proc, 1);
            proc.Dispose();
            throw new Win32Exception(err, "Couldn't start the Steam helper");
        }
        return new HelperProcess(proc, pi.dwProcessId);
    }

    /// <summary>
    /// A primary token copied from the desktop shell's process (the one that owns the desktop window): this user, without admin.
    /// Throws when there is no shell or its token is elevated.
    /// </summary>
    static SafeAccessTokenHandle ShellToken()
    {
        var shell = GetShellWindow();
        if (shell == IntPtr.Zero) throw new InvalidOperationException("Explorer's desktop isn't running, so the Steam helper can't start without admin.");
        GetWindowThreadProcessId(shell, out var pid);
        using var p = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (p.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error(), "Couldn't open Explorer's process");
        if (!OpenProcessToken(p, TokenDuplicate | TokenQuery, out var t)) throw new Win32Exception(Marshal.GetLastWin32Error(), "Couldn't read Explorer's rights");
        using (t)
        {
            if (Elevated(t)) throw new InvalidOperationException("Explorer itself runs as admin (UAC is off?), so the Steam helper can't start without admin.");
            const uint want = TokenQuery | TokenDuplicate | TokenAssignPrimary | TokenAdjustDefault | TokenAdjustSessionId;
            if (!DuplicateTokenEx(t, want, IntPtr.Zero, SecurityImpersonation, TokenPrimary, out var primary))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Couldn't copy Explorer's rights");
            return primary;
        }
    }

    static bool Elevated(SafeAccessTokenHandle t)
    {
        var p = Marshal.AllocHGlobal(4);
        try { return !GetTokenInformation(t, TokenElevationClass, p, 4, out _) || Marshal.ReadInt32(p) != 0; }   // unreadable counts as elevated
        finally { Marshal.FreeHGlobal(p); }
    }

    /// <summary>Ends every helper at once (the app closing does the same by closing the jobs).</summary>
    public void KillAll()
    {
        lock (_lock) foreach (var j in _jobs) if (j is { IsInvalid: false, IsClosed: false }) TerminateJobObject(j, 1);
    }

    public void Dispose()
    {
        lock (_lock) { foreach (var j in _jobs) j.Dispose(); _jobs.Clear(); }
    }

    // ------------------------------------------------------------ Win32

    const uint CreateSuspended = 0x4, CreateUnicodeEnvironment = 0x400, CreateNoWindow = 0x08000000;
    const uint KillOnJobClose = 0x2000, DieOnUnhandledException = 0x400;
    const int JobObjectExtendedLimitInformation = 9, JobObjectBasicAccountingInformation = 1;
    const uint ProcessQueryLimitedInformation = 0x1000;
    const uint TokenAssignPrimary = 0x1, TokenDuplicate = 0x2, TokenQuery = 0x8, TokenAdjustDefault = 0x80, TokenAdjustSessionId = 0x100;
    const int SecurityImpersonation = 2, TokenPrimary = 1, TokenElevationClass = 20;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct STARTUPINFO
    {
        public int cb; public string lpReserved; public string lpDesktop; public string lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

    [StructLayout(LayoutKind.Sequential)]
    struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit; public uint LimitFlags; public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit; public UIntPtr Affinity; public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct IO_COUNTERS { public ulong a, b, c, d, e, f; }

    [StructLayout(LayoutKind.Sequential)]
    struct JOBOBJECT_BASIC_ACCOUNTING_INFORMATION
    {
        public long TotalUserTime, TotalKernelTime, ThisPeriodTotalUserTime, ThisPeriodTotalKernelTime;
        public uint TotalPageFaultCount, TotalProcesses, ActiveProcesses, TotalTerminatedProcesses;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION Basic; public IO_COUNTERS Io;
        public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern SafeFileHandle CreateJobObjectW(IntPtr sa, string name);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetInformationJobObject(SafeFileHandle job, int cls, IntPtr info, uint size);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool QueryInformationJobObject(SafeFileHandle job, int cls, IntPtr info, uint size, IntPtr ret);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool TerminateJobObject(SafeFileHandle job, uint code);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CreateProcessW(string app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, string env, string dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CreateProcessWithTokenW(SafeAccessTokenHandle token, uint logonFlags, string app, StringBuilder cmd, uint flags, string env, string dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern uint ResumeThread(SafeProcessHandle thread);
    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool TerminateProcess(SafeProcessHandle process, uint code);
    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern uint WaitForSingleObject(SafeProcessHandle h, uint ms);
    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool GetExitCodeProcess(SafeProcessHandle h, out uint code);
    [DllImport("user32.dll")]
    static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern SafeProcessHandle OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool OpenProcessToken(SafeProcessHandle p, uint access, out SafeAccessTokenHandle token);
    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool DuplicateTokenEx(SafeAccessTokenHandle t, uint access, IntPtr sa, int level, int type, out SafeAccessTokenHandle primary);
    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool GetTokenInformation(SafeAccessTokenHandle t, int cls, IntPtr info, int len, out int ret);
}
