using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;

namespace SRT.Core;

/// <summary>
/// Who listens on adb's port (127.0.0.1:5037). Any program running as you can listen there before the app's adb does and answer
/// whatever it likes; the app runs as admin and trusts some answers for protection (the phone's USB tethering address marks an
/// adapter as the phone's). Those answers count only when the listener is the app's own adb or an adb signed by Google.
/// </summary>
public static class AdbPort
{
    public const int Port = 5037;

    /// <summary>The full path of the program listening on 127.0.0.1:5037 (or 0.0.0.0:5037), null when none or it can't be read.</summary>
    public static string Owner()
    {
        var pid = ListenerPid(Port);
        if (pid is not int id) return null;
        try
        {
            using var p = Process.GetProcessById(id);
            return p.MainModule?.FileName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { return null; }
    }

    /// <summary>
    /// The listener's answers can be trusted: it is <paramref name="ownAdb"/> (the app's copy in its admin-only folder), or an adb.exe
    /// signed by Google (Android Studio's, which the app's adb shares when it is the same version). Nobody listening: not trusted.
    /// </summary>
    public static bool Trusted(string owner, string ownAdb, Func<string, bool> googleSigned = null)
    {
        if (string.IsNullOrEmpty(owner)) return false;
        if (ownAdb != null && Shortcuts.SameFile(owner, ownAdb)) return true;
        return string.Equals(Path.GetFileName(owner), "adb.exe", StringComparison.OrdinalIgnoreCase) && (googleSigned ?? Adb.IsGoogleSigned)(owner);
    }

    static int? ListenerPid(int port)
    {
        int size = 0;
        _ = GetExtendedTcpTable(IntPtr.Zero, ref size, false, 2 /* AF_INET */, 3 /* TCP_TABLE_OWNER_PID_LISTENER */, 0);
        if (size <= 0) return null;
        var buf = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedTcpTable(buf, ref size, false, 2, 3, 0) != 0) return null;
            var n = Marshal.ReadInt32(buf);
            var rowSize = Marshal.SizeOf<Row>();
            for (var i = 0; i < n; i++)
            {
                var row = Marshal.PtrToStructure<Row>(buf + 4 + i * rowSize);
                var local = (ushort)IPAddress.NetworkToHostOrder((short)(row.LocalPort & 0xFFFF));
                if (local != port) continue;
                if (row.LocalAddr is 0 or 0x0100007F) return (int)row.OwningPid;   // 0.0.0.0 or 127.0.0.1
            }
            return null;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Row
    {
        public uint State, LocalAddr, LocalPort, RemoteAddr, RemotePort, OwningPid;
    }

    [DllImport("iphlpapi.dll", SetLastError = true)]
    static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool sort, int af, int tableClass, uint reserved);
}
