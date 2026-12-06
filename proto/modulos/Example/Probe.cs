using System.Diagnostics;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace WeeklyDrop;

/// <summary>
/// Prototype only: what the module can reach from where it runs. Opens files and folders without reading what is in them,
/// sends nothing anywhere (the internet check knocks on 192.0.2.1, a documentation address that answers nobody).
/// </summary>
static class Probe
{
    public static Dictionary<string, string> Run(Args a, string dataDir)
    {
        var f = new Dictionary<string, string>
        {
            ["pid"] = Environment.ProcessId.ToString(),
            ["elevated"] = Token.Elevated() ? "yes" : "no",
            ["integrity"] = Token.Integrity(),
            ["appcontainer"] = Token.AppContainer() ? "yes" : "no",
            ["admins group"] = Token.InAdmins() ? "yes" : "no",
            ["runtime"] = RuntimeInformation.FrameworkDescription,
        };
        foreach (var item in a.Read) { var (k, p) = Split(item); f["read " + k] = Read(p); }
        foreach (var item in a.Write) { var (k, p) = Split(item); f["write " + k] = Write(p); }
        f["write data"] = Write(dataDir);
        f["registry steam"] = Reg(@"Software\Valve\Steam");
        f["internet"] = Connect("192.0.2.1", 443);
        if (a.Loopback > 0) f["loopback"] = Connect("127.0.0.1", a.Loopback);
        if (a.ServicePipe is not null) f["service pipe"] = Pipe(a.ServicePipe);
        f["clipboard"] = Clipboard();
        f["child"] = Child();
        return f;
    }

    static (string, string) Split(string item)
    {
        var i = item.IndexOf('=');
        return i < 0 ? (item, item) : (item[..i], item[(i + 1)..]);
    }

    static string Why(Exception e) => e switch
    {
        UnauthorizedAccessException => "denied",
        System.Security.SecurityException => "denied",
        DirectoryNotFoundException or FileNotFoundException => "missing",
        _ => e.GetType().Name,
    };

    static string Read(string path)
    {
        try
        {
            if (Directory.Exists(path)) { _ = Directory.EnumerateFileSystemEntries(path).Take(1).Count(); return "yes"; }
            if (File.Exists(path)) { using var _ = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); return "yes"; }
            // Exists says false also when the folder above is denied: try to list it to tell "missing" from "denied"
            _ = Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(path)!).Take(1).Count();
            return "missing";
        }
        catch (Exception e) { return Why(e); }
    }

    static string Write(string dir)
    {
        try
        {
            File.WriteAllText(Path.Combine(dir, "probe-write.txt"), DateTime.UtcNow.ToString("O"));
            return "yes";
        }
        catch (Exception e) { return Why(e); }
    }

    static string Reg(string key)
    {
        try { using var k = Registry.CurrentUser.OpenSubKey(key); return k is null ? "missing" : "yes"; }
        catch (Exception e) { return Why(e); }
    }

    static string Connect(string host, int port)
    {
        try
        {
            using var c = new TcpClient();
            var t = c.ConnectAsync(host, port);
            if (!t.Wait(1500)) return "no answer (not blocked)";
            return "connected";
        }
        catch (AggregateException e) when (e.InnerException is SocketException s) { return s.SocketErrorCode == SocketError.AccessDenied ? "blocked" : s.SocketErrorCode.ToString(); }
        catch (SocketException s) { return s.SocketErrorCode == SocketError.AccessDenied ? "blocked" : s.SocketErrorCode.ToString(); }
        catch (TypeInitializationException) { return "no sockets at all"; }
        catch (Exception e) { return Why(e); }
    }

    static string Pipe(string name)
    {
        try
        {
            using var p = new NamedPipeClientStream(".", name, PipeDirection.InOut);
            p.Connect(800);
            return "connected";
        }
        catch (TimeoutException) { return "timeout"; }
        catch (Exception e) { return Why(e); }
    }

    /// <summary>Asks for the clipboard's text handle and looks only at whether it came back; the text itself is never read.</summary>
    static string Clipboard()
    {
        if (!Native.OpenClipboard(IntPtr.Zero)) return "denied (" + Marshal.GetLastWin32Error() + ")";
        try
        {
            var h = Native.GetClipboardData(13 /* CF_UNICODETEXT */);
            var err = Marshal.GetLastWin32Error();
            return h != IntPtr.Zero ? "yes" : err == 5 ? "denied" : $"nothing to read ({err})";
        }
        finally { Native.CloseClipboard(); }
    }

    static string Child()
    {
        try
        {
            var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--mode sleep") { UseShellExecute = false, CreateNoWindow = true });
            return p is null ? "no" : p.Id.ToString();
        }
        catch (System.ComponentModel.Win32Exception w) { return w.NativeErrorCode == 5 ? "denied" : "refused (" + w.NativeErrorCode + ")"; }
        catch (Exception e) { return Why(e); }
    }
}

static class Token
{
    const int TokenElevation = 20, TokenIntegrityLevel = 25, TokenIsAppContainer = 29;

    static T With<T>(int cls, Func<IntPtr, int, T> read)
    {
        if (!Native.OpenProcessToken(Native.GetCurrentProcess(), 0x0008, out var tok)) return read(IntPtr.Zero, 0);
        try
        {
            Native.GetTokenInformation(tok, cls, IntPtr.Zero, 0, out var need);
            var buf = Marshal.AllocHGlobal(Math.Max(need, 4));
            try { return Native.GetTokenInformation(tok, cls, buf, need, out _) ? read(buf, need) : read(IntPtr.Zero, 0); }
            finally { Marshal.FreeHGlobal(buf); }
        }
        finally { Native.CloseHandle(tok); }
    }

    public static bool Elevated() => With(TokenElevation, (b, n) => n > 0 && Marshal.ReadInt32(b) != 0);
    public static bool AppContainer() => With(TokenIsAppContainer, (b, n) => n > 0 && Marshal.ReadInt32(b) != 0);

    public static string Integrity() => With(TokenIntegrityLevel, (b, n) =>
    {
        if (n == 0) return "?";
        var sid = Marshal.ReadIntPtr(b);
        var count = Marshal.ReadByte(Native.GetSidSubAuthorityCount(sid));
        var rid = Marshal.ReadInt32(Native.GetSidSubAuthority(sid, (uint)(count - 1)));
        return rid switch { < 0x1000 => "untrusted", < 0x2000 => "low", < 0x3000 => "medium", < 0x4000 => "high", _ => "system" };
    });

    public static bool InAdmins()
    {
        var size = 68;
        var sid = Marshal.AllocHGlobal(size);
        try
        {
            if (!Native.CreateWellKnownSid(26 /* WinBuiltinAdministratorsSid */, IntPtr.Zero, sid, ref size)) return false;
            return Native.CheckTokenMembership(IntPtr.Zero, sid, out var yes) && yes;
        }
        finally { Marshal.FreeHGlobal(sid); }
    }
}

static class Native
{
    [DllImport("kernel32.dll")] public static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
    [DllImport("advapi32.dll", SetLastError = true)] public static extern bool OpenProcessToken(IntPtr process, int access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)] public static extern bool GetTokenInformation(IntPtr token, int cls, IntPtr info, int len, out int need);
    [DllImport("advapi32.dll")] public static extern IntPtr GetSidSubAuthorityCount(IntPtr sid);
    [DllImport("advapi32.dll")] public static extern IntPtr GetSidSubAuthority(IntPtr sid, uint index);
    [DllImport("advapi32.dll", SetLastError = true)] public static extern bool CreateWellKnownSid(int type, IntPtr domain, IntPtr sid, ref int size);
    [DllImport("advapi32.dll", SetLastError = true)] public static extern bool CheckTokenMembership(IntPtr token, IntPtr sid, out bool isMember);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] public static extern bool CloseClipboard();
    [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr GetClipboardData(uint format);
}
