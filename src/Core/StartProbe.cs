using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace SRT.Core;

/// <summary>
/// Asks Windows whether it lets an exe start, without running any of it: the process is created suspended and ended at once, so no
/// code of its runs and no window shows. Smart App Control answers when the process is created, so the answer is the one a real start gets.
/// Update asks this before it renames anything: once the running exe is renamed, a single-file app can't load the parts of itself it
/// had not loaded yet, and a refusal after the rename left the open app failing at whatever it did next.
/// </summary>
public static class StartProbe
{
    /// <summary>What the probe asks of Windows; the tests put their own.</summary>
    /// <param name="Create">Creates the exe's process suspended: its handles, or the Windows error code when it was refused.</param>
    /// <param name="End">Ends the process and waits for it to be gone. False when it couldn't.</param>
    /// <param name="Close">Closes a handle.</param>
    public sealed record Native(Func<string, (IntPtr Process, IntPtr Thread, int Error)> Create, Func<IntPtr, bool> End, Action<IntPtr> Close);

    public static readonly Native Real = new(CreateSuspended, EndNow, h => CloseHandle(h));

    /// <summary>
    /// 0 when Windows lets <paramref name="exe"/> start, otherwise its error code. The process it made is always ended and its handles
    /// closed, whatever happens in between.
    /// </summary>
    public static int Ask(string exe, Native native = null)
    {
        native ??= Real;
        var (process, thread, error) = native.Create(exe);
        if (process == IntPtr.Zero) return error != 0 ? error : 31;   // ERROR_GEN_FAILURE: refused, and Windows didn't say why
        try
        {
            if (!native.End(process)) Log.Warn("Update: the test start of the new version couldn't be ended. It stays paused and does nothing.");
        }
        finally
        {
            try { if (thread != IntPtr.Zero) native.Close(thread); }
            finally { native.Close(process); }
        }
        return 0;
    }

    /// <summary>The command line: only the exe's path in quotes (a path can't have quotes in it, so none can end it early).</summary>
    public static string CommandLine(string exe) =>
        exe.Contains('"') ? throw new ArgumentException("a path with quotes") : "\"" + exe + "\"";

    static (IntPtr, IntPtr, int) CreateSuspended(string exe)
    {
        var si = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>() };
        // The exe goes in lpApplicationName, so Windows never searches for it. No handle of this process (it runs as admin) is inherited
        return CreateProcessW(exe, new StringBuilder(CommandLine(exe)), IntPtr.Zero, IntPtr.Zero, false, CreateSuspendedFlag | CreateNoWindow, IntPtr.Zero,
            Path.GetDirectoryName(exe), ref si, out var pi)
            ? (pi.hProcess, pi.hThread, 0)
            : (IntPtr.Zero, IntPtr.Zero, Marshal.GetLastWin32Error());
    }

    static bool EndNow(IntPtr process)
    {
        if (!TerminateProcess(process, 0)) return false;
        return WaitForSingleObject(process, 5000) == 0;   // gone, so its file can be renamed
    }

    const uint CreateSuspendedFlag = 0x4, CreateNoWindow = 0x08000000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct STARTUPINFO
    {
        public int cb; public string lpReserved; public string lpDesktop; public string lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CreateProcessW(string app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool TerminateProcess(IntPtr process, uint code);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CloseHandle(IntPtr h);
}
