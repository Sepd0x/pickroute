using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Pickroute.ModuleHost.Sandbox;

/// <summary>
/// How a module is started. Every switch is one Windows mechanism, so the checks can try them one at a time:
/// <list type="bullet">
/// <item>ShellParent: the module's parent is Explorer, so it gets Explorer's token (the person's, not elevated) even when the app
/// runs as admin. The only way that needs no service and no password.</item>
/// <item>Container: an AppContainer with the capabilities the permissions need (none by default).</item>
/// <item>Lpac: a "less privileged" AppContainer, out of ALL APPLICATION PACKAGES (fewer folders open by default).</item>
/// <item>LowIntegrity: the person's token at low integrity, the fallback where AppContainer can't run.</item>
/// <item>NoChildren: Windows refuses any process the module tries to start.</item>
/// </list>
/// </summary>
sealed record LaunchSpec(string Exe, string Args, string WorkDir)
{
    public bool ShellParent { get; init; }
    public Container Container { get; init; }
    public string[] Capabilities { get; init; } = [];
    public bool Lpac { get; init; }
    public bool LowIntegrity { get; init; }
    public bool NoChildren { get; init; }
    public ModuleJob Job { get; init; }
    /// <summary>Null: the app's own environment. The modules get <see cref="Launcher.SmallEnvironment"/>.</summary>
    public IDictionary<string, string> Environment { get; init; }
}

sealed class Launched(int pid, SafeProcessHandle handle) : IDisposable
{
    public int Pid { get; } = pid;
    public SafeProcessHandle Handle { get; } = handle;
    public void Dispose() => Handle.Dispose();
}

static class Launcher
{
    /// <summary>
    /// What a module sees of the environment: Windows' folders and its own temp folder, nothing of the app's or the person's
    /// (no USERPROFILE, no paths, no DOTNET_ variables that would load code into it).
    /// </summary>
    public static Dictionary<string, string> SmallEnvironment(string tempDir)
    {
        var e = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var k in new[] { "SystemRoot", "windir", "SystemDrive", "ProgramFiles", "ProgramFiles(x86)", "ProgramData", "NUMBER_OF_PROCESSORS", "PROCESSOR_ARCHITECTURE" })
            if (System.Environment.GetEnvironmentVariable(k) is { } v) e[k] = v;
        e["PATH"] = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.System));
        // CreateProcess points LOCALAPPDATA, TEMP and TMP of an AppContainer at the container's folder, and fails (203) without them
        if (tempDir is not null) { e["TEMP"] = tempDir; e["TMP"] = tempDir; e["LOCALAPPDATA"] = tempDir; }
        if (System.Environment.GetEnvironmentVariable("PROTO_HOSTTRACE") is { } trace)
        {
            e["COREHOST_TRACE"] = "1";
            e["COREHOST_TRACEFILE"] = Path.Combine(tempDir ?? trace, "host-trace-" + DateTime.Now.Ticks + ".txt");
        }
        e["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        return e;
    }

    /// <summary>The process that owns the desktop (Explorer), the person's own unelevated process.</summary>
    public static int ShellPid()
    {
        var w = Native.GetShellWindow();
        if (w == IntPtr.Zero) return 0;
        Native.GetWindowThreadProcessId(w, out var pid);
        return pid;
    }

    public static Launched Start(LaunchSpec s)
    {
        var frees = new List<IntPtr>();
        IntPtr Alloc(int size) { var p = Marshal.AllocHGlobal(size); frees.Add(p); return p; }
        IntPtr parent = IntPtr.Zero, token = IntPtr.Zero, list = IntPtr.Zero, env = IntPtr.Zero;
        var capSids = new List<IntPtr>();
        try
        {
            var count = (s.ShellParent ? 1 : 0) + (s.Container is not null ? 1 : 0) + (s.Lpac ? 1 : 0) + (s.Job is not null ? 1 : 0) + (s.NoChildren ? 1 : 0);
            var size = IntPtr.Zero;
            Native.InitializeProcThreadAttributeList(IntPtr.Zero, count, 0, ref size);
            list = Marshal.AllocHGlobal(size);
            if (!Native.InitializeProcThreadAttributeList(list, count, 0, ref size)) throw Native.Fail("InitializeProcThreadAttributeList");

            void Add(int attr, IntPtr value, int len)
            {
                if (!Native.UpdateProcThreadAttribute(list, 0, attr, value, len, IntPtr.Zero, IntPtr.Zero)) throw Native.Fail("UpdateProcThreadAttribute 0x" + attr.ToString("X"));
            }

            if (s.ShellParent)
            {
                var pid = ShellPid();
                if (pid == 0) throw new InvalidOperationException("no shell window (Explorer isn't running)");
                parent = Native.OpenProcess(Native.PROCESS_CREATE_PROCESS | Native.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                if (parent == IntPtr.Zero) throw Native.Fail("OpenProcess(Explorer)");
                // UAC off, or Explorer run as admin: its token is elevated and the module would be too. Refused, as the app's
                // Steam helper does (src/Core/Steam/Local/HelperLauncher.cs)
                if (Native.Elevated(parent)) throw new InvalidOperationException("Explorer itself runs as admin (UAC is off?), so a module can't start without admin");
                var p = Alloc(IntPtr.Size);
                Marshal.WriteIntPtr(p, parent);
                Add(Native.PROC_THREAD_ATTRIBUTE_PARENT_PROCESS, p, IntPtr.Size);
            }

            if (s.Container is not null)
            {
                var caps = IntPtr.Zero;
                if (s.Capabilities.Length > 0)
                {
                    var one = Marshal.SizeOf<Native.SID_AND_ATTRIBUTES>();
                    caps = Alloc(one * s.Capabilities.Length);
                    for (var i = 0; i < s.Capabilities.Length; i++)
                    {
                        if (!Native.ConvertStringSidToSidW(s.Capabilities[i], out var sid)) throw Native.Fail("ConvertStringSidToSid");
                        capSids.Add(sid);
                        Marshal.StructureToPtr(new Native.SID_AND_ATTRIBUTES { Sid = sid, Attributes = Native.SE_GROUP_ENABLED }, caps + i * one, false);
                    }
                }
                var sc = Alloc(Marshal.SizeOf<Native.SECURITY_CAPABILITIES>());
                Marshal.StructureToPtr(new Native.SECURITY_CAPABILITIES
                {
                    AppContainerSid = s.Container.Sid,
                    Capabilities = caps,
                    CapabilityCount = (uint)s.Capabilities.Length,
                }, sc, false);
                Add(Native.PROC_THREAD_ATTRIBUTE_SECURITY_CAPABILITIES, sc, Marshal.SizeOf<Native.SECURITY_CAPABILITIES>());
            }

            if (s.Lpac)
            {
                var p = Alloc(4);
                Marshal.WriteInt32(p, Native.PROCESS_CREATION_ALL_APPLICATION_PACKAGES_OPT_OUT);
                Add(Native.PROC_THREAD_ATTRIBUTE_ALL_APPLICATION_PACKAGES_POLICY, p, 4);
            }

            if (s.Job is not null)
            {
                var p = Alloc(IntPtr.Size);
                Marshal.WriteIntPtr(p, s.Job.Handle);
                Add(Native.PROC_THREAD_ATTRIBUTE_JOB_LIST, p, IntPtr.Size);
            }

            if (s.NoChildren)
            {
                var p = Alloc(4);
                Marshal.WriteInt32(p, Native.PROCESS_CREATION_CHILD_PROCESS_RESTRICTED);
                Add(Native.PROC_THREAD_ATTRIBUTE_CHILD_PROCESS_POLICY, p, 4);
            }

            // No console at all (DETACHED_PROCESS): with CREATE_NO_WINDOW Windows still starts a conhost.exe for the module, which the
            // no-child-process policy then refuses, and the module dies at start (0xC0000142)
            uint flags = Native.EXTENDED_STARTUPINFO_PRESENT | Native.DETACHED_PROCESS;
            if (s.Environment is not null)
            {
                var sb = new StringBuilder();
                foreach (var kv in s.Environment.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase)) sb.Append(kv.Key).Append('=').Append(kv.Value).Append('\0');
                sb.Append('\0');
                env = Marshal.StringToHGlobalUni(sb.ToString());
                flags |= Native.CREATE_UNICODE_ENVIRONMENT;
            }

            var si = new Native.STARTUPINFOEX { lpAttributeList = list };
            si.StartupInfo.cb = Marshal.SizeOf<Native.STARTUPINFOEX>();
            var cmd = ("\"" + s.Exe + "\" " + s.Args + "\0").ToCharArray();
            Native.PROCESS_INFORMATION pi;
            bool ok;
            if (s.LowIntegrity)
            {
                token = LowToken();
                ok = Native.CreateProcessAsUserW(token, s.Exe, cmd, IntPtr.Zero, IntPtr.Zero, false, flags, env, s.WorkDir, ref si, out pi);
            }
            else ok = Native.CreateProcessW(s.Exe, cmd, IntPtr.Zero, IntPtr.Zero, false, flags, env, s.WorkDir, ref si, out pi);
            if (!ok) throw Native.Fail("CreateProcess");
            Native.CloseHandle(pi.hThread);
            return new Launched(pi.dwProcessId, new SafeProcessHandle(pi.hProcess, true));
        }
        finally
        {
            if (list != IntPtr.Zero) { Native.DeleteProcThreadAttributeList(list); Marshal.FreeHGlobal(list); }
            foreach (var p in frees) Marshal.FreeHGlobal(p);
            foreach (var sid in capSids) Native.LocalFree(sid);
            if (env != IntPtr.Zero) Marshal.FreeHGlobal(env);
            if (parent != IntPtr.Zero) Native.CloseHandle(parent);
            if (token != IntPtr.Zero) Native.CloseHandle(token);
        }
    }

    /// <summary>This process's token, copied and set to low integrity (S-1-16-4096).</summary>
    static IntPtr LowToken()
    {
        if (!Native.OpenProcessToken(Native.GetCurrentProcess(), Native.TOKEN_DUPLICATE | Native.TOKEN_QUERY | Native.TOKEN_ADJUST_DEFAULT | Native.TOKEN_ASSIGN_PRIMARY, out var mine))
            throw Native.Fail("OpenProcessToken");
        try
        {
            if (!Native.DuplicateTokenEx(mine, Native.MAXIMUM_ALLOWED, IntPtr.Zero, 2 /* impersonation */, 1 /* primary */, out var low))
                throw Native.Fail("DuplicateTokenEx");
            if (!Native.ConvertStringSidToSidW("S-1-16-4096", out var sid)) throw Native.Fail("ConvertStringSidToSid");
            var size = Marshal.SizeOf<Native.SID_AND_ATTRIBUTES>();
            var tml = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(new Native.SID_AND_ATTRIBUTES { Sid = sid, Attributes = Native.SE_GROUP_INTEGRITY }, tml, false);
                if (!Native.SetTokenInformation(low, 25 /* TokenIntegrityLevel */, tml, size + 12 /* the label SID */)) throw Native.Fail("SetTokenInformation");
            }
            finally { Marshal.FreeHGlobal(tml); Native.LocalFree(sid); }
            return low;
        }
        finally { Native.CloseHandle(mine); }
    }
}
