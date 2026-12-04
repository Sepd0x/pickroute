using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Pickroute.ServiceProto;

/// <summary>The app's side of the pipe: opens it with only the rights it needs, lets the service identify it but not act as it, and checks it reached the real service.</summary>
public static class Client
{
    const uint FILE_READ_DATA = 0x1, FILE_WRITE_DATA = 0x2, FILE_READ_ATTRIBUTES = 0x80, FILE_WRITE_ATTRIBUTES = 0x100, SYNCHRONIZE = 0x100000;
    public const uint Access = FILE_READ_DATA | FILE_WRITE_DATA | FILE_READ_ATTRIBUTES | FILE_WRITE_ATTRIBUTES | SYNCHRONIZE;
    const uint OPEN_EXISTING = 3, SECURITY_SQOS_PRESENT = 0x00100000, SECURITY_IDENTIFICATION = 0x00010000;

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern SafePipeHandle CreateFile(string name, uint access, uint share, IntPtr sa, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", EntryPoint = "WaitNamedPipeW", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool WaitNamedPipe(string name, uint timeoutMs);

    /// <summary>
    /// Connects to <paramref name="name"/>. <paramref name="expectedServerPid"/>: the process that must be on the other end (the
    /// service's, from the service control manager); a pipe held by any other process is refused before anything is sent.
    /// </summary>
    public static NamedPipeClientStream Connect(string name, uint expectedServerPid, uint access = Access)
    {
        SafePipeHandle h = null;
        for (var attempt = 0; ; attempt++)
        {
            h = CreateFile(@"\\.\pipe\" + name, access, 0, IntPtr.Zero, OPEN_EXISTING, SECURITY_SQOS_PRESENT | SECURITY_IDENTIFICATION, IntPtr.Zero);
            if (!h.IsInvalid) break;
            var err = Marshal.GetLastWin32Error();
            h.Dispose();
            // Every instance busy for a moment (the server makes the next one right after a connection): wait for one, a few times
            if (err != 231 /* ERROR_PIPE_BUSY */ || attempt >= 5) throw new System.ComponentModel.Win32Exception(err);
            WaitNamedPipe(@"\\.\pipe\" + name, 2000);
        }
        if (!Native.GetNamedPipeServerProcessId(h, out var pid) || pid != expectedServerPid)
        {
            h.Dispose();
            throw new UnauthorizedAccessException($"the pipe is held by process {pid}, not by the service ({expectedServerPid})");
        }
        var pipe = new NamedPipeClientStream(PipeDirection.InOut, isAsync: false, isConnected: true, h);
        pipe.ReadMode = PipeTransmissionMode.Message;
        return pipe;
    }

    public static string Ask(NamedPipeClientStream pipe, string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        pipe.Write(bytes, 0, bytes.Length);
        pipe.Flush();
        return PipeServer.ReadMessage(pipe, CancellationToken.None).GetAwaiter().GetResult();
    }
}
