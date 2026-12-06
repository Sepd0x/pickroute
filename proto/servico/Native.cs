using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Pickroute.ServiceProto;

/// <summary>The Win32 calls the prototype needs: the pipe, the caller's token, the service control manager and IP Helper.</summary>
static unsafe partial class Native
{
    // ------------------------------------------------------------ Pipe

    public const uint PIPE_ACCESS_DUPLEX = 0x00000003;
    public const uint FILE_FLAG_FIRST_PIPE_INSTANCE = 0x00080000;
    public const uint FILE_FLAG_OVERLAPPED = 0x40000000;
    public const uint PIPE_TYPE_MESSAGE = 0x00000004;
    public const uint PIPE_READMODE_MESSAGE = 0x00000002;
    public const uint PIPE_WAIT = 0x00000000;
    public const uint PIPE_REJECT_REMOTE_CLIENTS = 0x00000008;

    [StructLayout(LayoutKind.Sequential)]
    public struct SECURITY_ATTRIBUTES
    {
        public int nLength;
        public IntPtr lpSecurityDescriptor;
        public int bInheritHandle;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateNamedPipeW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial SafePipeHandle CreateNamedPipe(string name, uint openMode, uint pipeMode, uint maxInstances, uint outBuffer, uint inBuffer,
        uint defaultTimeout, ref SECURITY_ATTRIBUTES sa);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint pid);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint pid);

    [LibraryImport("advapi32.dll", EntryPoint = "ConvertStringSecurityDescriptorToSecurityDescriptorW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ConvertSddl(string sddl, uint revision, out IntPtr sd, IntPtr size);

    [LibraryImport("kernel32.dll")]
    public static partial IntPtr LocalFree(IntPtr mem);

    // ------------------------------------------------------------ Tokens

    public const int TokenIntegrityLevel = 25;
    public const int TokenIsAppContainer = 29;

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetTokenInformation(IntPtr token, int infoClass, void* info, uint length, out uint returned);

    [LibraryImport("advapi32.dll")]
    public static partial IntPtr GetSidSubAuthorityCount(IntPtr sid);

    [LibraryImport("advapi32.dll")]
    public static partial IntPtr GetSidSubAuthority(IntPtr sid, uint index);

    /// <summary>The token's mandatory level (0x1000 low, 0x2000 medium, 0x3000 high, 0x4000 system), or -1 when it can't be read.</summary>
    public static int IntegrityRid(IntPtr token)
    {
        GetTokenInformation(token, TokenIntegrityLevel, null, 0, out var need);
        if (need == 0 || need > 4096) return -1;
        var buf = stackalloc byte[(int)need];
        if (!GetTokenInformation(token, TokenIntegrityLevel, buf, need, out _)) return -1;
        var sid = *(IntPtr*)buf;   // TOKEN_MANDATORY_LABEL.Label.Sid
        var count = *(byte*)GetSidSubAuthorityCount(sid);
        return count == 0 ? -1 : *(int*)GetSidSubAuthority(sid, (uint)(count - 1));
    }

    /// <summary>True when the token belongs to an AppContainer; null when it can't be read.</summary>
    public static bool? IsAppContainer(IntPtr token)
    {
        uint value = 0;
        return GetTokenInformation(token, TokenIsAppContainer, &value, sizeof(uint), out _) ? value != 0 : null;
    }

    // ------------------------------------------------------------ Service control manager

    public const int SERVICE_WIN32_OWN_PROCESS = 0x10;
    public const int SERVICE_RUNNING = 4, SERVICE_STOP_PENDING = 3, SERVICE_STOPPED = 1, SERVICE_START_PENDING = 2;
    public const int SERVICE_ACCEPT_STOP = 1, SERVICE_ACCEPT_SHUTDOWN = 4;
    public const int SERVICE_CONTROL_STOP = 1, SERVICE_CONTROL_SHUTDOWN = 5, SERVICE_CONTROL_INTERROGATE = 4;

    [StructLayout(LayoutKind.Sequential)]
    public struct SERVICE_STATUS
    {
        public int dwServiceType, dwCurrentState, dwControlsAccepted, dwWin32ExitCode, dwServiceSpecificExitCode, dwCheckPoint, dwWaitHint;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SERVICE_TABLE_ENTRY
    {
        public IntPtr lpServiceName;
        public IntPtr lpServiceProc;
    }

    [LibraryImport("advapi32.dll", EntryPoint = "StartServiceCtrlDispatcherW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool StartServiceCtrlDispatcher(SERVICE_TABLE_ENTRY* table);

    [LibraryImport("advapi32.dll", EntryPoint = "RegisterServiceCtrlHandlerExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial IntPtr RegisterServiceCtrlHandlerEx(string name, IntPtr handler, IntPtr context);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetServiceStatus(IntPtr handle, ref SERVICE_STATUS status);

    [LibraryImport("advapi32.dll", EntryPoint = "OpenSCManagerW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial IntPtr OpenSCManager(string machine, string db, uint access);

    [LibraryImport("advapi32.dll", EntryPoint = "OpenServiceW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial IntPtr OpenService(IntPtr scm, string name, uint access);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool QueryServiceStatusEx(IntPtr service, int level, void* buffer, uint size, out uint needed);

    [LibraryImport("advapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CloseServiceHandle(IntPtr handle);

    /// <summary>The process id of a running service, or 0 (not installed, not running, or not readable).</summary>
    public static uint ServicePid(string name)
    {
        var scm = OpenSCManager(null, null, 0x0001 /* SC_MANAGER_CONNECT */);
        if (scm == IntPtr.Zero) return 0;
        try
        {
            var svc = OpenService(scm, name, 0x0004 /* SERVICE_QUERY_STATUS */);
            if (svc == IntPtr.Zero) return 0;
            try
            {
                var buf = stackalloc int[9];   // SERVICE_STATUS_PROCESS
                return QueryServiceStatusEx(svc, 0, buf, 36, out _) && buf[1] == SERVICE_RUNNING ? (uint)buf[7] : 0;
            }
            finally { CloseServiceHandle(svc); }
        }
        finally { CloseServiceHandle(scm); }
    }

    // ------------------------------------------------------------ IP Helper (routes and interfaces, no netsh or PowerShell)

    [StructLayout(LayoutKind.Sequential, Size = 28)]
    public struct SOCKADDR_INET
    {
        public ushort si_family;
        public ushort sin_port;
        public uint sin_addr;   // network byte order
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct IP_ADDRESS_PREFIX
    {
        public SOCKADDR_INET Prefix;
        public byte PrefixLength;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MIB_IPFORWARD_ROW2
    {
        public ulong InterfaceLuid;
        public uint InterfaceIndex;
        public IP_ADDRESS_PREFIX DestinationPrefix;
        public SOCKADDR_INET NextHop;
        public byte SitePrefixLength;
        public uint ValidLifetime, PreferredLifetime, Metric;
        public int Protocol;
        public byte Loopback, AutoconfigureAddress, Publish, Immortal;
        public uint Age;
        public int Origin;
    }

    [LibraryImport("iphlpapi.dll")]
    public static partial void InitializeIpForwardEntry(ref MIB_IPFORWARD_ROW2 row);

    [LibraryImport("iphlpapi.dll")]
    public static partial int CreateIpForwardEntry2(ref MIB_IPFORWARD_ROW2 row);

    [LibraryImport("iphlpapi.dll")]
    public static partial int DeleteIpForwardEntry2(ref MIB_IPFORWARD_ROW2 row);

    [LibraryImport("iphlpapi.dll")]
    public static partial int GetIpForwardEntry2(ref MIB_IPFORWARD_ROW2 row);

    /// <summary>MIB_IPINTERFACE_ROW: kept as raw bytes, only read and written back unchanged to see whether a write is allowed.</summary>
    [StructLayout(LayoutKind.Sequential, Size = 168)]
    public struct MIB_IPINTERFACE_ROW
    {
        public ushort Family;
        public ulong InterfaceLuid;
        public uint InterfaceIndex;
    }

    [LibraryImport("iphlpapi.dll")]
    public static partial void InitializeIpInterfaceEntry(ref MIB_IPINTERFACE_ROW row);

    [LibraryImport("iphlpapi.dll")]
    public static partial int GetIpInterfaceEntry(ref MIB_IPINTERFACE_ROW row);

    [LibraryImport("iphlpapi.dll")]
    public static partial int SetIpInterfaceEntry(ref MIB_IPINTERFACE_ROW row);
}
