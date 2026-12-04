using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Pickroute.ServiceProto;

// Modes of the one exe:
//   --service                 run by the service control manager
//   --console                 the same server in this console (Ctrl+C stops it)
//   --client <op> [json]      one request to the installed service, e.g. --client probe
//   --squat                   tries to take the service's pipe name as this user (must be refused)
//   --probe                   what this account may change (Firewall, routes, adapter settings), undone at once
//   --selftest                the pipe's checks without admin and without installing anything
//   --low-connect <pipe> <pid> (internal) tries the pipe from a low-integrity child

var mode = args.Length > 0 ? args[0] : "--selftest";
switch (mode)
{
    case "--service":
        return ServiceHost.Run() ? 0 : 1;
    case "--console":
    {
        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
        await new PipeServer(PipeServer.ServiceSddl).RunAsync(stop.Token);
        return 0;
    }
    case "--client":
    {
        var pid = Native.ServicePid(ServiceHost.Name);
        if (pid == 0) { Console.WriteLine("the service is not running"); return 2; }
        var req = args.Length > 2 ? JsonNode.Parse(args[2]) as JsonObject ?? new JsonObject() : new JsonObject();
        req["v"] = PipeServer.Protocol;
        req["op"] = args.Length > 1 ? args[1] : "hello";
        using var pipe = Client.Connect(PipeServer.PipeName, pid);
        Console.WriteLine(Client.Ask(pipe, req.ToJsonString()));
        return 0;
    }
    case "--squat":
        if (Native.ServicePid(ServiceHost.Name) == 0) { Console.WriteLine("the service is not running: start it first, then try to take its pipe"); return 2; }
        foreach (var first in new[] { true, false })
        {
            try { using var h = PipeServer.CreateInstance(PipeServer.PipeName, "D:(A;;GA;;;WD)", first); Console.WriteLine($"squat first={first}: TAKEN (bad)"); }
            catch (Win32Exception ex) { Console.WriteLine($"squat first={first}: refused, error {ex.NativeErrorCode} ({ex.Message})"); }
        }
        return 0;
    case "--probe":
        Console.WriteLine(Probe.Run().ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        return 0;
    case "--low-connect":
        try
        {
            using var pipe = Client.Connect(args[1], uint.Parse(args[2]));
            var answer = Client.Ask(pipe, "{\"v\":1,\"op\":\"hello\"}");
            return answer != null && answer.Contains("\"refused\"") ? 3 : 0;
        }
        catch (Win32Exception ex) { return ex.NativeErrorCode; }
        catch (IOException) { return 4; }
    case "--selftest":
        return await SelfTest.Run();
    default:
        Console.WriteLine("unknown mode");
        return 1;
}

static class SelfTest
{
    static int _fails;

    static void Check(string name, bool ok, string detail = "")
    {
        if (!ok) _fails++;
        Console.WriteLine($"{(ok ? "OK  " : "FAIL")} {name} {detail}");
    }

    public static async Task<int> Run()
    {
        var name = "PickrouteProto-test-" + Environment.ProcessId;
        var journal = Path.Combine(Path.GetTempPath(), "PickrouteProto", $"journal-test-{Environment.ProcessId}.json");
        using var stop = new CancellationTokenSource();
        var server = new PipeServer(PipeServer.ServiceSddl, name, new Intents(journal));
        var run = Task.Run(() => server.RunAsync(stop.Token));
        await Task.Delay(300);

        var taken = false;
        try { using var h = PipeServer.CreateInstance(name, PipeServer.ServiceSddl, first: true); taken = true; }
        catch (Win32Exception) { }
        Check("a second 'first instance' of the name is refused (no squatting on the service's name)", !taken);

        string Ask(string json)
        {
            using var pipe = Client.Connect(name, (uint)Environment.ProcessId);
            return Client.Ask(pipe, json);
        }

        var hello = Ask("{\"v\":1,\"op\":\"hello\"}");
        Check("hello answers with the protocol and the caller's role from its token", hello.Contains("\"ok\":true") && hello.Contains("\"role\":\"Operator\""), hello);

        var wrongServer = false;
        try { using var p = Client.Connect(name, 4); } catch (UnauthorizedAccessException) { wrongServer = true; }
        Check("the client refuses a pipe held by a process that isn't the service", wrongServer);

        Check("not JSON: refused", Ask("hello").Contains("bad-request"));
        Check("another protocol version: refused", Ask("{\"v\":2,\"op\":\"hello\"}").Contains("\"protocol\""));
        Check("an intent that doesn't exist: refused", Ask("{\"v\":1,\"op\":\"run\",\"cmd\":\"netsh\"}").Contains("unknown-op"));
        Check("a server on loopback: refused", Ask("{\"v\":1,\"op\":\"killswitch.set\",\"servers\":[\"127.0.0.1\"],\"allowLocalIp\":\"x\"}").Contains("\"invalid\""));
        Check("an allowed local IP that isn't this PC's: refused", Ask("{\"v\":1,\"op\":\"killswitch.set\",\"servers\":[\"192.0.2.10\"],\"allowLocalIp\":\"203.0.113.9\"}").Contains("not an address of this PC"));
        Check("a route on an adapter that doesn't exist: refused", Ask("{\"v\":1,\"op\":\"route.server\",\"ip\":\"192.0.2.10\",\"ifIndex\":999999}").Contains("\"invalid\""));
        Check("a route with the caller's own gateway: there is no such field, the adapter's gateway is used", !typeof(Intents).GetMethods().Any(m => m.GetParameters().Any(p => p.Name == "gateway")));

        var big = "{\"v\":1,\"op\":\"hello\",\"pad\":\"" + new string('x', PipeServer.MaxMessage) + "\"}";
        string bigAnswer;
        try { bigAnswer = Ask(big); } catch (IOException) { bigAnswer = null; }
        Check("a message over 64 KB closes the connection, nothing is parsed", bigAnswer == null);

        var local = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(u => u.Address)
            .FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !System.Net.IPAddress.IsLoopback(a))?.ToString();
        if (local != null)
        {
            var set = Ask("{\"v\":1,\"op\":\"killswitch.set\",\"servers\":[\"192.0.2.10\"],\"allowLocalIp\":\"" + local + "\"}");
            var admin = new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent()).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            Check("a valid kill switch passes the checks and reaches the Firewall (" + (admin ? "written as admin" : "denied without admin") + ")",
                admin ? set.Contains("\"ok\":true") : set.Contains("E_ACCESSDENIED") || set.Contains("Access is denied"), set);
            var restore = Ask("{\"v\":1,\"op\":\"restore\"}");
            Check("restore after it: the journal's entry is undone or forgotten, never left", restore.Contains("\"ok\":true") && !restore.Contains("\"Leave\""), restore);
        }

        var low = LowChild.Run($"--low-connect {name} {Environment.ProcessId}");
        Check("a low-integrity process can't open the pipe (access denied at open)", low == 5, "exit " + low);

        var probe = Probe.Run();
        Console.WriteLine("     probe as " + probe.ToJsonString());

        stop.Cancel();
        try { await run; } catch { }
        Console.WriteLine(_fails == 0 ? "ALL OK" : $"{_fails} FAILED");
        return _fails == 0 ? 0 : 1;
    }
}

/// <summary>Starts this exe again with this user's token lowered to low integrity (as a sandboxed browser runs), no admin needed.</summary>
static class LowChild
{
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool DuplicateTokenEx(IntPtr token, uint access, IntPtr sa, int level, int type, out IntPtr dup);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool ConvertStringSidToSid(string sid, out IntPtr psid);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool SetTokenInformation(IntPtr token, int cls, ref TOKEN_MANDATORY_LABEL info, int len);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CreateProcessAsUser(IntPtr token, string app, System.Text.StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr h, out int code);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr h);

    [StructLayout(LayoutKind.Sequential)] struct TOKEN_MANDATORY_LABEL { public IntPtr Sid; public uint Attributes; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct STARTUPINFO
    {
        public int cb; public string lpReserved, lpDesktop, lpTitle; public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }
    [StructLayout(LayoutKind.Sequential)] struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

    public static int Run(string arguments)
    {
        const uint TOKEN_ALL = 0xF01FF;
        if (!OpenProcessToken(GetCurrentProcess(), TOKEN_ALL, out var mine)) return -1;
        try
        {
            if (!DuplicateTokenEx(mine, TOKEN_ALL, IntPtr.Zero, 2 /* SecurityImpersonation */, 1 /* TokenPrimary */, out var dup)) return -2;
            try
            {
                ConvertStringSidToSid("S-1-16-4096", out var lowSid);
                var label = new TOKEN_MANDATORY_LABEL { Sid = lowSid, Attributes = 0x20 /* SE_GROUP_INTEGRITY */ };
                var ok = SetTokenInformation(dup, 25 /* TokenIntegrityLevel */, ref label, Marshal.SizeOf<TOKEN_MANDATORY_LABEL>() + 12);
                LocalFree(lowSid);
                if (!ok) return -3;
                var si = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>() };
                var cmd = new System.Text.StringBuilder($"\"{Environment.ProcessPath}\" {arguments}");
                if (!CreateProcessAsUser(dup, Environment.ProcessPath, cmd, IntPtr.Zero, IntPtr.Zero, false, 0x08000000 /* CREATE_NO_WINDOW */, IntPtr.Zero, AppContext.BaseDirectory, ref si, out var pi)) return -4;
                WaitForSingleObject(pi.hProcess, 30000);
                GetExitCodeProcess(pi.hProcess, out var code);
                CloseHandle(pi.hThread);
                CloseHandle(pi.hProcess);
                return code;
            }
            finally { CloseHandle(dup); }
        }
        finally { CloseHandle(mine); }
    }
}
