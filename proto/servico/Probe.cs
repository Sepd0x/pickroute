using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.Json.Nodes;
using static Pickroute.ServiceProto.Native;

namespace Pickroute.ServiceProto;

/// <summary>
/// What the account this runs under may do, tried for real and undone at once: a disabled Firewall rule to a documentation address
/// (added, then removed), a /32 route to a documentation address on the loopback adapter (added, then removed) and the loopback
/// adapter's IPv4 settings written back unchanged. Nothing is left behind and no traffic changes.
/// </summary>
public static class Probe
{
    const string ProbeRule = Intents.RulePrefix + " - probe";
    const string ProbeIp = "192.0.2.77";

    public static JsonObject Run()
    {
        using var me = WindowsIdentity.GetCurrent();
        var o = new JsonObject
        {
            ["account"] = me.Name,
            ["sid"] = me.User?.Value,
            ["integrity"] = "0x" + IntegrityRid(me.Token).ToString("x"),
            ["admin"] = new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator),
            ["netConfigOperators"] = new WindowsPrincipal(me).IsInRole(new SecurityIdentifier("S-1-5-32-556")),
        };
        o["firewallRead"] = Try(() => $"ok ({Intents.Firewall.OurRules().Count} rules of the prototype)");
        o["firewallWrite"] = Try(FirewallWrite);
        o["routeWrite"] = Try(RouteWrite);
        o["interfaceWrite"] = Try(InterfaceWrite);
        return o;
    }

    static string Try(Func<string> step)
    {
        try { return step(); }
        catch (Exception ex) { var e = ex.InnerException ?? ex; return $"{e.GetType().Name} 0x{e.HResult:x8}: {e.Message}"; }
    }

    static string FirewallWrite()
    {
        var policy = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("E2B3C97F-6AE1-41AC-817A-F6F92166D7DD"), true)!)!;
        var rules = policy.GetType().InvokeMember("Rules", System.Reflection.BindingFlags.GetProperty, null, policy, null)!;
        var rule = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("2C5BC43E-3369-4C33-AB0C-BE9469677AF4"), true)!)!;
        void Set(string n, object v) => rule.GetType().InvokeMember(n, System.Reflection.BindingFlags.SetProperty, null, rule, new[] { v });
        Set("Name", ProbeRule);
        Set("Direction", 2);
        Set("Action", 0);
        Set("RemoteAddresses", ProbeIp);
        Set("Enabled", false);
        rules.GetType().InvokeMember("Add", System.Reflection.BindingFlags.InvokeMethod, null, rules, new[] { rule });
        rules.GetType().InvokeMember("Remove", System.Reflection.BindingFlags.InvokeMethod, null, rules, new object[] { ProbeRule });
        return Intents.Firewall.Read(ProbeRule) == null ? "ok (added and removed)" : "added, but still there after Remove";
    }

    static string RouteWrite()
    {
        var add = Intents.Routes.Add(ProbeIp, 1, "0.0.0.0");
        if (add != 0) return "error " + add + (add == 5 ? " (access denied)" : "");
        var del = Intents.Routes.Delete(ProbeIp, 1, "0.0.0.0");
        return del == 0 ? "ok (added and removed)" : "added, delete error " + del;
    }

    static unsafe string InterfaceWrite()
    {
        var row = new MIB_IPINTERFACE_ROW();
        InitializeIpInterfaceEntry(ref row);
        row.Family = 2;
        row.InterfaceIndex = 1;
        var get = GetIpInterfaceEntry(ref row);
        if (get != 0) return "read error " + get;
        // SitePrefixLength (offset 144) must be 0 for IPv4 when writing; everything else goes back as it was read
        var p = (byte*)System.Runtime.CompilerServices.Unsafe.AsPointer(ref row);
        *(uint*)(p + 144) = 0;
        var set = SetIpInterfaceEntry(ref row);
        return set == 0 ? "ok (written back unchanged)" : "error " + set + (set == 5 ? " (access denied)" : "");
    }
}
