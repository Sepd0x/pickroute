using System.Runtime.InteropServices;
using static Pickroute.ServiceProto.Native;

namespace Pickroute.ServiceProto;

/// <summary>Runs <see cref="PipeServer"/> as a Windows service through the service control manager, with no hosting library.</summary>
static unsafe class ServiceHost
{
    public const string Name = "PickrouteProto";

    static IntPtr _status;
    static readonly CancellationTokenSource Stop = new();
    static Task _work;

    // Kept alive for as long as the dispatcher may call them
    static readonly ServiceMainFn Main = ServiceMain;
    static readonly HandlerFn Handler = OnControl;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    delegate void ServiceMainFn(int argc, IntPtr argv);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    delegate int HandlerFn(int control, int eventType, IntPtr eventData, IntPtr context);

    /// <summary>Blocks until the service stops. False when the process wasn't started by the service control manager.</summary>
    public static bool Run()
    {
        var name = Marshal.StringToHGlobalUni(Name);
        try
        {
            var table = stackalloc SERVICE_TABLE_ENTRY[2];
            table[0] = new SERVICE_TABLE_ENTRY { lpServiceName = name, lpServiceProc = Marshal.GetFunctionPointerForDelegate(Main) };
            table[1] = default;
            return StartServiceCtrlDispatcher(table);
        }
        finally { Marshal.FreeHGlobal(name); }
    }

    static void ServiceMain(int argc, IntPtr argv)
    {
        _status = RegisterServiceCtrlHandlerEx(Name, Marshal.GetFunctionPointerForDelegate(Handler), IntPtr.Zero);
        if (_status == IntPtr.Zero) return;
        Report(SERVICE_START_PENDING, 0);
        _work = Task.Run(() => new PipeServer(PipeServer.ServiceSddl).RunAsync(Stop.Token));
        Report(SERVICE_RUNNING, SERVICE_ACCEPT_STOP | SERVICE_ACCEPT_SHUTDOWN);
        try { _work.Wait(); } catch { }
        Report(SERVICE_STOPPED, 0);
    }

    static int OnControl(int control, int eventType, IntPtr eventData, IntPtr context)
    {
        if (control is SERVICE_CONTROL_STOP or SERVICE_CONTROL_SHUTDOWN)
        {
            // The kill switch stays as it is: rules in the Firewall outlive the service (it fails closed).
            Report(SERVICE_STOP_PENDING, 0, waitHint: 5000);
            Stop.Cancel();
        }
        return 0;   // NO_ERROR, also for INTERROGATE
    }

    static void Report(int state, int accepted, int waitHint = 0)
    {
        var s = new SERVICE_STATUS { dwServiceType = SERVICE_WIN32_OWN_PROCESS, dwCurrentState = state, dwControlsAccepted = accepted, dwWaitHint = waitHint };
        SetServiceStatus(_status, ref s);
    }
}
