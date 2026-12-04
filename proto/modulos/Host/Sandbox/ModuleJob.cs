using System.Runtime.InteropServices;

namespace Pickroute.ModuleHost.Sandbox;

/// <summary>The limits a module runs under. The defaults are the app's; a manifest can't raise them.</summary>
sealed record JobLimits(long MemoryMb = 256, int CpuPercent = 25, int MaxProcesses = 4, bool UiLimits = true)
{
    public static readonly JobLimits Default = new();
}

/// <summary>What the Job Object counted.</summary>
readonly record struct JobStats(TimeSpan Cpu, long PeakMemory, int Active, int Total);

/// <summary>
/// The Job Object around one module and everything it starts: a memory cap for the whole tree, a hard CPU cap, a cap on the
/// number of processes, no clipboard, no desktop switching, no handles to other windows, and kill on close: when the app closes
/// the job's handle (or the app dies, which closes it too), every process in it ends.
/// </summary>
sealed class ModuleJob : IDisposable
{
    public IntPtr Handle { get; private set; }

    ModuleJob(IntPtr h) { Handle = h; }

    public static ModuleJob Create(JobLimits l)
    {
        var h = Native.CreateJobObjectW(IntPtr.Zero, null);
        if (h == IntPtr.Zero) throw Native.Fail("CreateJobObject");
        var job = new ModuleJob(h);
        try
        {
            var ext = new Native.JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
            ext.BasicLimitInformation.LimitFlags = Native.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE | Native.JOB_OBJECT_LIMIT_DIE_ON_UNHANDLED_EXCEPTION
                | Native.JOB_OBJECT_LIMIT_JOB_MEMORY | Native.JOB_OBJECT_LIMIT_ACTIVE_PROCESS;
            ext.BasicLimitInformation.ActiveProcessLimit = (uint)l.MaxProcesses;
            ext.JobMemoryLimit = (UIntPtr)(ulong)(l.MemoryMb << 20);
            Set(h, Native.JobObjectExtendedLimitInformation, ext);
            if (l.CpuPercent is > 0 and < 100)
                Set(h, Native.JobObjectCpuRateControlInformation, new Native.JOBOBJECT_CPU_RATE_CONTROL_INFORMATION
                {
                    ControlFlags = Native.JOB_OBJECT_CPU_RATE_CONTROL_ENABLE | Native.JOB_OBJECT_CPU_RATE_CONTROL_HARD_CAP,
                    CpuRate = (uint)(l.CpuPercent * 100),
                });
            if (l.UiLimits)
                Set(h, Native.JobObjectBasicUIRestrictions, new Native.JOBOBJECT_BASIC_UI_RESTRICTIONS { UIRestrictionsClass = Native.JOB_OBJECT_UILIMIT_ALL });
            return job;
        }
        catch { job.Dispose(); throw; }
    }

    static void Set<T>(IntPtr h, int cls, T value) where T : struct
    {
        var size = Marshal.SizeOf<T>();
        var p = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(value, p, false);
            if (!Native.SetInformationJobObject(h, cls, p, size)) throw Native.Fail("SetInformationJobObject " + cls);
        }
        finally { Marshal.FreeHGlobal(p); }
    }

    static T Get<T>(IntPtr h, int cls) where T : struct
    {
        var size = Marshal.SizeOf<T>();
        var p = Marshal.AllocHGlobal(size);
        try
        {
            if (!Native.QueryInformationJobObject(h, cls, p, size, out _)) throw Native.Fail("QueryInformationJobObject " + cls);
            return Marshal.PtrToStructure<T>(p);
        }
        finally { Marshal.FreeHGlobal(p); }
    }

    public JobStats Stats()
    {
        var acc = Get<Native.JOBOBJECT_BASIC_ACCOUNTING_INFORMATION>(Handle, Native.JobObjectBasicAccountingInformation);
        var ext = Get<Native.JOBOBJECT_EXTENDED_LIMIT_INFORMATION>(Handle, Native.JobObjectExtendedLimitInformation);
        return new JobStats(TimeSpan.FromTicks(acc.TotalUserTime + acc.TotalKernelTime), (long)(ulong)ext.PeakJobMemoryUsed,
            (int)acc.ActiveProcesses, (int)acc.TotalProcesses);
    }

    /// <summary>The processes in the job now.</summary>
    public int[] Pids()
    {
        const int max = 64;
        var size = 8 + IntPtr.Size * max;
        var p = Marshal.AllocHGlobal(size);
        try
        {
            if (!Native.QueryInformationJobObject(Handle, Native.JobObjectBasicProcessIdList, p, size, out _)) return [];
            var n = Marshal.ReadInt32(p, 4);
            return [.. Enumerable.Range(0, Math.Min(n, max)).Select(i => (int)Marshal.ReadIntPtr(p, 8 + i * IntPtr.Size))];
        }
        finally { Marshal.FreeHGlobal(p); }
    }

    /// <summary>Ends every process in the job now.</summary>
    public void Kill() => Native.TerminateJobObject(Handle, 1);

    /// <summary>Closing the last handle ends every process in the job (kill on close).</summary>
    public void Dispose()
    {
        if (Handle != IntPtr.Zero) { Native.CloseHandle(Handle); Handle = IntPtr.Zero; }
    }
}
