using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace Pickroute.ModuleHost.Sandbox;

/// <summary>
/// The pipe between the app and one module. A new random name per start; one instance only and created first
/// (FILE_FLAG_FIRST_PIPE_INSTANCE, so nobody can squat the name); no remote clients; open to the person, SYSTEM and this one
/// module's AppContainer SID; a low integrity label so the boxed process may write to it. After the connect, the client's
/// process id must be the module the app launched, or the pipe closes.
/// </summary>
static class SecurePipe
{
    public static string NewName() => "pickroute-module-" + Guid.NewGuid().ToString("N");

    /// <summary>The SDDL for a module's pipe: SYSTEM and the person full, the module's container read and write.</summary>
    public static string Sddl(string containerSid)
    {
        var me = WindowsIdentity.GetCurrent().User!.Value;
        var dacl = $"D:P(A;;GA;;;SY)(A;;GA;;;{me})" + (containerSid is null ? "" : $"(A;;GRGW;;;{containerSid})");
        return dacl + "S:(ML;;NW;;;LW)";
    }

    /// <summary>The SDDL the network service's pipe will have (simulated here): SYSTEM and the person, no container, no low label.</summary>
    public static string ServiceSddl() => $"D:P(A;;GA;;;SY)(A;;GA;;;{WindowsIdentity.GetCurrent().User!.Value})";

    public static NamedPipeServerStream Create(string name, string sddl)
    {
        if (!Native.ConvertStringSecurityDescriptorToSecurityDescriptorW(sddl, 1, out var sd, IntPtr.Zero)) throw Native.Fail("SDDL");
        try
        {
            var sa = new Native.SECURITY_ATTRIBUTES { nLength = Marshal.SizeOf<Native.SECURITY_ATTRIBUTES>(), lpSecurityDescriptor = sd };
            var h = Native.CreateNamedPipeW(@"\\.\pipe\" + name,
                Native.PIPE_ACCESS_DUPLEX | Native.FILE_FLAG_OVERLAPPED | Native.FILE_FLAG_FIRST_PIPE_INSTANCE,
                Native.PIPE_TYPE_BYTE | Native.PIPE_READMODE_BYTE | Native.PIPE_WAIT | Native.PIPE_REJECT_REMOTE_CLIENTS,
                1, 64 * 1024, 64 * 1024, 0, ref sa);
            if (h == new IntPtr(-1)) throw Native.Fail("CreateNamedPipe");
            return new NamedPipeServerStream(PipeDirection.InOut, true, false, new SafePipeHandle(h, true));
        }
        finally { Native.LocalFree(sd); }
    }

    /// <summary>Waits for the module and checks it is the process the app started; anything else is dropped.</summary>
    public static async Task<bool> AcceptAsync(NamedPipeServerStream pipe, int expectedPid, TimeSpan wait, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(wait);
        try { await pipe.WaitForConnectionAsync(cts.Token); }
        catch (OperationCanceledException) { return false; }
        if (!Native.GetNamedPipeClientProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out var pid) || pid != expectedPid)
        {
            pipe.Disconnect();
            return false;
        }
        return true;
    }
}
