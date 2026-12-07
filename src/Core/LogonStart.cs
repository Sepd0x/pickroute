using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace SRT.Core;

/// <summary>
/// The first step of Start with Windows. The sign-in task (<see cref="Autostart"/>) runs the exe as the SYSTEM account with
/// <c>--logon-start &lt;your SID&gt;</c>, and all that start does is open the app in your Windows session, with your admin rights, and end.
/// <para>
/// Why not start the app from the task directly: a task that runs as you gets your environment, and the variables in it
/// (CORECLR_PROFILER, DOTNET_* and the like) are yours to set without admin rights. .NET reads them before any code of the app runs,
/// so a program of yours could have loaded its own DLL into the app as admin at every sign-in, with no UAC prompt. The SYSTEM
/// account's environment is one only admins can change, and the app it starts gets your environment without those variables
/// (<see cref="CleanEnv"/>).
/// </para>
/// It does nothing unless it runs as SYSTEM, takes only a Windows user's SID, starts only the exe it is itself, and never opens a
/// window, writes a file or reads a setting.
/// </summary>
public static class LogonStart
{
    /// <summary>The command line's word for this start; the Windows user's SID follows.</summary>
    public const string Arg = "--logon-start";

    public const int ExitOk = 0, ExitArgs = 2, ExitNotSystem = 3, ExitNoSession = 4, ExitNotAdmin = 5, ExitFailed = 6;

    /// <summary>How long it looks for your session (the task starts 15 s after you sign in, so it is there on the first look).</summary>
    public static readonly TimeSpan SessionWait = TimeSpan.FromSeconds(30);

    static readonly Regex UserSid = new(@"\AS-1-(5-21|12-1)(-\d{1,10}){4}\z", RegexOptions.CultureInvariant);

    /// <summary>
    /// A Windows user Start with Windows works for: a local, Microsoft or domain account (S-1-5-21-…) or a work or school one
    /// (Microsoft Entra ID, S-1-12-1-…). The one rule for the three places that take the SID: turning it on (<see cref="Autostart.TurnOn"/>),
    /// the task (<see cref="Autostart.TaskXml"/>) and this start (<see cref="SidIn"/>), so a task that would never start isn't made.
    /// </summary>
    public static bool AcceptedSid(string sid) => sid != null && UserSid.IsMatch(sid);

    public static bool Is(string[] args) => args is { Length: >= 1 } && args[0] == Arg;

    /// <summary>The Windows user's SID from the command line: exactly the word and an accepted SID (<see cref="AcceptedSid"/>). Null otherwise.</summary>
    public static string SidIn(string[] args) => args is [Arg, var sid] && AcceptedSid(sid) ? sid : null;

    /// <summary>What the task passes: the word and the SID.</summary>
    public static string ArgsFor(string sid) => Arg + " " + sid;

    /// <summary>
    /// The environment the app starts with: <paramref name="env"/> (yours, as Windows builds it at sign-in) without the variables
    /// that load code into .NET or tell it where its files are (<see cref="SRT.Program.RuntimeVars"/>, any case), and with the
    /// unpack folder set to <paramref name="unpackDir"/> (the admin-only one; null = left out, the app then moves there by itself).
    /// </summary>
    public static SortedDictionary<string, string> CleanEnv(IEnumerable<KeyValuePair<string, string>> env, string unpackDir)
    {
        var clean = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in env ?? []) if (!string.IsNullOrEmpty(k)) clean[k] = v ?? "";
        foreach (var k in SRT.Program.RuntimeVars(clean.Keys.ToList())) clean.Remove(k);
        clean.Remove(SRT.Program.ExtractBaseVar);
        if (!string.IsNullOrEmpty(unpackDir)) clean[SRT.Program.ExtractBaseVar] = unpackDir;
        return clean;
    }

    /// <summary>
    /// An environment block as Windows gives it (NAME=value, each ended by a null character, an empty one at the end) as pairs.
    /// A line without "=" is left out; Windows' own "=C:=C:\" lines keep their first "=" in the name.
    /// </summary>
    public static List<KeyValuePair<string, string>> FromBlock(string block)
    {
        var list = new List<KeyValuePair<string, string>>();
        foreach (var line in (block ?? "").Split('\0'))
        {
            if (line.Length == 0) break;
            var eq = line.IndexOf('=', 1);
            if (eq > 0) list.Add(new(line[..eq], line[(eq + 1)..]));
        }
        return list;
    }

    /// <summary>The whole start, as this process is. The exit code says how it went (the task's last result in Task Scheduler).</summary>
    public static int Run(string[] args)
    {
        bool system;
        using (var me = WindowsIdentity.GetCurrent()) system = me.IsSystem;
        return Run(args, system, Environment.ProcessPath, SRT.Program.SafeBase);
    }

    /// <param name="system">This process runs as the SYSTEM account.</param>
    /// <param name="exe">The exe to start: this one.</param>
    /// <param name="unpackBase">The admin-only folder .NET unpacks the app's files to.</param>
    public static int Run(string[] args, bool system, string exe, string unpackBase)
    {
        if (SidIn(args) is not string sid) return ExitArgs;
        // Started by anyone else (typed by hand, another program): nothing happens
        if (!system) return ExitNotSystem;
        // Only the installed copy starts with Windows; a task left pointing at a copy somewhere else starts nothing, and neither does
        // one whose exe, folder or the folder above can be changed or swapped by programs without admin rights
        if (string.IsNullOrEmpty(exe) || !File.Exists(exe) || !Autostart.Allowed(exe) || Autostart.Swappable(exe)) return ExitFailed;
        try
        {
            EnablePrivileges();
            using var user = WaitForSession(sid, SessionWait);
            if (user == null) return ExitNoSession;
            using var admin = AdminToken(user);
            if (admin == null) return ExitNotAdmin;
            // Without its admin-only unpack folder the app would start as admin unpacking where your environment says: nothing starts
            if (UnpackDir(unpackBase) is not string unpack) return ExitFailed;
            var env = CleanEnv(FromBlock(UserBlock(user)), unpack);
            Start(admin, exe, [AppIds.Args.Tray], HelperLauncher.Block(env), InteractiveDesktop).Dispose();
            return ExitOk;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return ExitFailed;
        }
    }

    /// <summary>
    /// The admin-only folder .NET unpacks the app's files to, <paramref name="unpackBase"/>, made so with the one above it
    /// (<paramref name="safeDir"/>: <see cref="Adb.SafeDir"/>; the tests put theirs). Null when either can't be: then nothing starts.
    /// </summary>
    public static string UnpackDir(string unpackBase, Action<string> safeDir = null)
    {
        safeDir ??= Adb.SafeDir;
        try
        {
            if (string.IsNullOrEmpty(unpackBase) || Path.GetDirectoryName(unpackBase) is not string above) return null;
            safeDir(above);
            safeDir(unpackBase);
            return unpackBase;
        }
        catch { return null; }
    }

    /// <summary>
    /// The sessions to look in for <c>sid</c>'s token: only the ones in use at the screen (active). A disconnected session of the same
    /// user (a remote one left open, a switched-away one) isn't where the user just signed in, so the app doesn't open there.
    /// </summary>
    public static List<int> Sessions(IEnumerable<(int Id, int State)> sessions) =>
        (sessions ?? []).Where(s => s.State == WtsActive).Select(s => s.Id).ToList();

    /// <summary>The session's token is the user's the task is for: an accepted SID (<see cref="AcceptedSid"/>), the same one.</summary>
    public static bool SameUser(string tokenSid, string sid) =>
        AcceptedSid(sid) && string.Equals(tokenSid, sid, StringComparison.OrdinalIgnoreCase);

    /// <summary>Where a window of the signed-in user goes.</summary>
    public const string InteractiveDesktop = @"winsta0\default";

    /// <summary>
    /// Starts <paramref name="exe"/> as <paramref name="token"/> with exactly the environment <paramref name="block"/> (nothing of
    /// this process's own is passed on), in the exe's folder. <paramref name="desktop"/>: null = this process's own (the tests).
    /// Returns the process started; throws with the reason when Windows refuses.
    /// </summary>
    public static HelperProcess Start(SafeAccessTokenHandle token, string exe, IReadOnlyList<string> args, string block, string desktop)
    {
        var si = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>(), lpDesktop = desktop };
        var cmd = new StringBuilder(HelperLauncher.CommandLine(exe, args));
        if (!CreateProcessAsUserW(token, exe, cmd, IntPtr.Zero, IntPtr.Zero, false, CreateUnicodeEnvironment, block, Path.GetDirectoryName(exe), ref si, out var pi))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Couldn't start the app in the Windows session");
        CloseHandle(pi.hThread);
        return new HelperProcess(new SafeProcessHandle(pi.hProcess, true), pi.dwProcessId);
    }

    /// <summary>The token of the session <paramref name="sid"/> is signed in to, looked for until <paramref name="wait"/> has passed. Null: none.</summary>
    static SafeAccessTokenHandle WaitForSession(string sid, TimeSpan wait)
    {
        var until = DateTime.UtcNow + wait;
        while (true)
        {
            if (SessionToken(sid) is { } t) return t;
            if (DateTime.UtcNow >= until) return null;
            Thread.Sleep(2000);
        }
    }

    /// <summary>The token of the active Windows session whose user is <paramref name="sid"/> (<see cref="Sessions"/>). Null: that user has none.</summary>
    static SafeAccessTokenHandle SessionToken(string sid)
    {
        if (!WTSEnumerateSessionsW(IntPtr.Zero, 0, 1, out var list, out var count)) return null;
        try
        {
            var size = Marshal.SizeOf<WTS_SESSION_INFO>();
            var sessions = Sessions(Enumerable.Range(0, count).Select(i => Marshal.PtrToStructure<WTS_SESSION_INFO>(list + i * size))
                .Select(s => (s.SessionId, s.State)).ToList());
            foreach (var session in sessions)
            {
                if (!WTSQueryUserToken(session, out var token)) continue;
                try
                {
                    using var id = new WindowsIdentity(token.DangerousGetHandle());
                    if (SameUser(id.User?.Value, sid)) return token;
                }
                catch (Exception ex) when (ex is ArgumentException or System.Security.SecurityException) { }
                token.Dispose();
            }
            return null;
        }
        finally { WTSFreeMemory(list); }
    }

    /// <summary>
    /// The user's token with admin rights: with UAC, the full token Windows keeps next to the limited one of the session; a session
    /// that is already admin (UAC off) as it is. Null for an account that isn't an administrator: the app can't run for it.
    /// </summary>
    static SafeAccessTokenHandle AdminToken(SafeAccessTokenHandle user)
    {
        var type = TokenInt(user, TokenElevationTypeClass);
        // Not the limited half of a pair: an administrator's session with UAC off has its rights already; any other account has none
        if (type != ElevationLimited) return TokenInt(user, TokenElevationClass) != 0 ? Primary(user) : null;
        var p = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            if (!GetTokenInformation(user, TokenLinkedTokenClass, p, IntPtr.Size, out _)) return null;
            using var linked = new SafeAccessTokenHandle(Marshal.ReadIntPtr(p));
            // The other half must be the admin one. (To a caller that isn't part of the system Windows gives one that only identifies:
            // the copy below fails then, and nothing starts.)
            if (TokenInt(linked, TokenElevationClass) == 0) return null;
            return Primary(linked);
        }
        finally { Marshal.FreeHGlobal(p); }
    }

    /// <summary>
    /// The rights SYSTEM has for this but Windows may leave turned off in a process: reading a session's token, starting a process
    /// with another token. Turned on here; one that can't be is found out by the call that needs it.
    /// </summary>
    static void EnablePrivileges()
    {
        using var me = WindowsIdentity.GetCurrent(TokenAccessLevels.AdjustPrivileges | TokenAccessLevels.Query);
        foreach (var name in new[] { "SeTcbPrivilege", "SeAssignPrimaryTokenPrivilege", "SeIncreaseQuotaPrivilege" })
        {
            var p = new TOKEN_PRIVILEGES { Count = 1, Attributes = PrivilegeEnabled };
            if (LookupPrivilegeValueW(null, name, out p.Luid)) AdjustTokenPrivileges(me.AccessToken, false, ref p, 0, IntPtr.Zero, IntPtr.Zero);
        }
    }

    static SafeAccessTokenHandle Primary(SafeAccessTokenHandle t)
    {
        const uint all = 0xF01FF;   // TOKEN_ALL_ACCESS
        if (!DuplicateTokenEx(t, all, IntPtr.Zero, SecurityImpersonation, TokenPrimary, out var primary))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Couldn't copy the session's rights");
        return primary;
    }

    static int TokenInt(SafeAccessTokenHandle t, int cls)
    {
        var p = Marshal.AllocHGlobal(4);
        try { return GetTokenInformation(t, cls, p, 4, out _) ? Marshal.ReadInt32(p) : 0; }
        finally { Marshal.FreeHGlobal(p); }
    }

    /// <summary>The environment Windows builds for <paramref name="user"/> at sign-in, as one block (see <see cref="FromBlock"/>).</summary>
    static string UserBlock(SafeAccessTokenHandle user)
    {
        if (!CreateEnvironmentBlock(out var env, user, false)) throw new Win32Exception(Marshal.GetLastWin32Error(), "Couldn't read the user's environment");
        try
        {
            // Two null characters end the block
            var chars = 0;
            while (Marshal.ReadInt16(env, chars * 2) != 0 || Marshal.ReadInt16(env, (chars + 1) * 2) != 0) chars++;
            return Marshal.PtrToStringUni(env, chars + 1);
        }
        finally { DestroyEnvironmentBlock(env); }
    }

    // ------------------------------------------------------------ Win32

    const int WtsActive = 0;
    const int TokenElevationTypeClass = 18, TokenLinkedTokenClass = 19, TokenElevationClass = 20;
    const int ElevationLimited = 3;
    const int SecurityImpersonation = 2, TokenPrimary = 1;
    const uint CreateUnicodeEnvironment = 0x400;

    [StructLayout(LayoutKind.Sequential)]
    struct WTS_SESSION_INFO { public int SessionId; public IntPtr WinStationName; public int State; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct STARTUPINFO
    {
        public int cb; public string lpReserved; public string lpDesktop; public string lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

    [DllImport("wtsapi32.dll", SetLastError = true)]
    static extern bool WTSEnumerateSessionsW(IntPtr server, int reserved, int version, out IntPtr sessions, out int count);
    [DllImport("wtsapi32.dll")]
    static extern void WTSFreeMemory(IntPtr memory);
    [DllImport("wtsapi32.dll", SetLastError = true)]
    static extern bool WTSQueryUserToken(int session, out SafeAccessTokenHandle token);
    [DllImport("userenv.dll", SetLastError = true)]
    static extern bool CreateEnvironmentBlock(out IntPtr env, SafeAccessTokenHandle token, bool inherit);
    [DllImport("userenv.dll", SetLastError = true)]
    static extern bool DestroyEnvironmentBlock(IntPtr env);
    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool GetTokenInformation(SafeAccessTokenHandle t, int cls, IntPtr info, int len, out int ret);
    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool DuplicateTokenEx(SafeAccessTokenHandle t, uint access, IntPtr sa, int level, int type, out SafeAccessTokenHandle primary);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CreateProcessAsUserW(SafeAccessTokenHandle token, string app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, string env, string dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr h);

    const uint PrivilegeEnabled = 0x2;

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct TOKEN_PRIVILEGES { public int Count; public long Luid; public uint Attributes; }

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool LookupPrivilegeValueW(string system, string name, out long luid);
    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool AdjustTokenPrivileges(SafeAccessTokenHandle token, bool disableAll, ref TOKEN_PRIVILEGES state, int length, IntPtr previous, IntPtr returned);
}
