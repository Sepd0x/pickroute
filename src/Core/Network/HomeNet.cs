using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace SRT.Core;

/// <summary>
/// Whether the app may use the PC's internet for something nobody asked for right now: the PC's own connection, not the phone's mobile
/// data, and one Windows doesn't count as limited. Anything Windows or the app isn't sure of is a no.
/// </summary>
public static class HomeNet
{
    /// <summary>NLM_CONNECTION_COST_UNRESTRICTED alone. Any other bit (a fixed or per-MB plan, near or over its limit, roaming) or 0
    /// (Windows doesn't know) isn't.</summary>
    public const uint Unrestricted = 1;

    /// <summary>
    /// <paramref name="best"/>: the adapter Windows picks now for the internet (<see cref="Net.BestInterface"/>);
    /// <paramref name="cost"/>: what <see cref="Cost"/> says now. <paramref name="rep"/> is the app's last check: when it knows another
    /// adapter than the one Windows picks now, the network has just changed and nothing is sure.
    /// </summary>
    public static bool Ok(GuardReport rep, int best, uint? cost)
    {
        if (cost != Unrestricted || rep?.Adapters == null || best <= 0 || best != rep.PcDefaultIndex) return false;
        if (rep.PcDefaultIsEgress || best == rep.PhoneIndex) return false;
        if (rep.Adapters.FirstOrDefault(a => a.Index == best) is not { IsPhone: false } via) return false;
        // Inside a VPN there is no telling which adapter it goes out by: with a phone connected, it can be the phone
        return !via.IsVpn || rep.PhoneIndex <= 0 && !rep.Adapters.Any(a => a.IsPhone && a.Up);
    }

    /// <summary>What Windows says the PC's connection costs (NLM_CONNECTION_COST); null when it can't be asked. Not on the window's thread.</summary>
    public static uint? Cost()
    {
        object o = null;
        try
        {
            o = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B")));   // NetworkListManager
            return o is INetworkCostManager m && m.GetCost(out var cost, IntPtr.Zero) == 0 ? cost : null;
        }
        catch { return null; }
        finally { if (o != null) Marshal.ReleaseComObject(o); }
    }

    /// <summary><see cref="Ok"/> with what Windows says now, asked off the caller's thread; the app's last check is read after, back on it.</summary>
    public static async Task<bool> Now(Func<GuardReport> rep)
    {
        var (best, cost) = await Task.Run(() => (Net.BestInterface(Net.PcProbeIp), Cost()));
        return Ok(rep(), best, cost);
    }

    /// <summary>IPv4 only, the one <see cref="Ok"/> looks at: the phone can be the only one with IPv6, and then Windows would use it.</summary>
    public static HttpMessageHandler Handler() => new SocketsHttpHandler
    {
        ConnectCallback = async (c, ct) =>
        {
            var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try { await s.ConnectAsync(c.DnsEndPoint, ct); return new NetworkStream(s, true); }
            catch { s.Dispose(); throw; }
        },
    };

    /// <summary>How the app asks (<see cref="Now"/>) and goes out (<see cref="Handler"/>): the tests put a GitHub of their own here.</summary>
    public static Func<Func<GuardReport>, Task<bool>> Ask { get; set; } = Now;
    public static Func<HttpMessageHandler> Way { get; set; } = Handler;

    /// <summary>
    /// Runs <paramref name="run"/> only while <paramref name="may"/> says yes: asked before, every <paramref name="every"/> meanwhile, and
    /// once more at the end. A no, or a question that fails, stops it with an <see cref="OperationCanceledException"/>.
    /// </summary>
    public static async Task<T> While<T>(Func<Task<bool>> may, TimeSpan every, Func<CancellationToken, Task<T>> run)
    {
        async Task<bool> May() { try { return await may(); } catch { return false; } }
        if (!await May()) throw new OperationCanceledException("not now");
        using var stop = new CancellationTokenSource();
        var job = run(stop.Token);
        while (await Task.WhenAny(job, Task.Delay(every)) != job)
            if (!await May()) { stop.Cancel(); break; }
        var done = await job;
        return !stop.IsCancellationRequested && await May() ? done : throw new OperationCanceledException("not now");
    }

    [ComImport, Guid("DCB00008-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface INetworkCostManager
    {
        [PreserveSig]
        int GetCost(out uint cost, IntPtr destination);
    }
}
