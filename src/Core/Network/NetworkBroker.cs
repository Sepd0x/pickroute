namespace SRT.Core;

/// <summary>
/// Every change to Windows networking that needs admin rights: writing and removing the app's Firewall rules, adding and deleting
/// routes, and the phone adapter's default route and metric (Save mobile data). Reading needs no admin (the rules, the route
/// table, the adapters, the route Windows picks) and doesn't go through here. Today <see cref="DirectNetworkBroker"/> does it in
/// the app itself; a separate process with the rights can take the same calls without the callers changing.
/// </summary>
public interface INetworkBroker
{
    /// <summary>Writes (or rewrites) one of the app's block rules; throws when Windows refuses, like <see cref="Firewall.Apply(Firewall.FwRule)"/>.</summary>
    void ApplyRule(Firewall.FwRule rule);
    /// <summary>Removes a rule under its name now and from before, with leftovers; never throws (<see cref="Firewall.Remove"/>).</summary>
    void RemoveRule(string name);
    /// <summary>
    /// The rule <paramref name="name"/> blocks from every local IP, the phone's too, changed in place (<see cref="Firewall.BlockEverySource"/>):
    /// for when nothing will watch the phone's connection (closing with Keep and CS2 closed, a crash). Never throws. Returns how many changed.
    /// </summary>
    int BlockEverySource(string name);
    /// <summary>Removes the banned-IP rules of the ports not in <paramref name="keep"/>.</summary>
    void RemoveBannedIpExcept(IEnumerable<string> keep);
    /// <summary>Removes the rules of older versions. Left: rules named before 1.0.0 still there (-1: not read).</summary>
    (int Removed, int Left) RemoveLegacyRules();

    Task<ProcResult> AddRoute(string prefix, Adapter via, int metric = 1);
    Task<ProcResult> DeleteRoute(Net.Route route);

    /// <summary>Save mobile data on the adapter (<paramref name="on"/>: its default route ignored, metric 900) or given back (off).</summary>
    Task<ProcResult> KeepPcOffAdapter(int index, bool on);
    /// <summary>For a restore: every adapter of <paramref name="indexes"/> still ignoring its default route gets it back.</summary>
    Task<ProcResult> ResetPhoneAdapters(IReadOnlyCollection<int> indexes);
}

/// <summary>The broker the app uses, and what every caller does with it beyond the single calls.</summary>
public static class NetworkBroker
{
    static INetworkBroker _current = new DirectNetworkBroker();

    /// <summary>The broker every part of the app writes through. Never null.</summary>
    public static INetworkBroker Current
    {
        get => _current;
        set => _current = value ?? throw new ArgumentNullException(nameof(value));
    }

    public static void RemoveRules(this INetworkBroker broker, IEnumerable<string> names)
    {
        foreach (var n in names) broker.RemoveRule(n);
    }

    /// <summary>Every rule a restore removes (<see cref="Firewall.RulesToRemove"/>): <paramref name="keepRegions"/> leaves the Regions rule.</summary>
    public static void RemoveAll(this INetworkBroker broker, bool keepRegions = false) => broker.RemoveRules(Firewall.RulesToRemove(keepRegions));

    /// <summary>Only the protection rules (kill switch, IP test, CS2 lock, whole PC): what the no phone mode turns off.</summary>
    public static void RemoveProtection(this INetworkBroker broker) => broker.RemoveRules(Firewall.ProtectionRuleNames);

    /// <summary>
    /// The Regions rule of <paramref name="game"/> as it should be: written, or removed when nothing is blocked (<paramref name="rule"/> null).
    /// </summary>
    public static void SetRegionRule(this INetworkBroker broker, Firewall.FwRule rule, RegionGame game)
    {
        if (rule == null) broker.RemoveRule(game.RuleName);
        else broker.ApplyRule(rule);
    }

    /// <summary>
    /// The banned-IP rules as they should be: <paramref name="rules"/> written and the other ports' removed, or all removed when there are none.
    /// Returns how many servers are blocked, counting only the rules Windows took, and why it stopped (null = all done).
    /// </summary>
    public static (int Blocked, string Error) SetBannedIpRules(this INetworkBroker broker, IReadOnlyList<Firewall.FwRule> rules)
    {
        var blocked = 0;
        try
        {
            if (rules.Count == 0) { broker.RemoveRule(Firewall.BannedIpRuleName); return (0, null); }
            foreach (var r in rules)
            {
                broker.ApplyRule(r);
                blocked += r.RemoteIps.Count;   // one port per rule, so each address is a server
            }
            broker.RemoveBannedIpExcept(rules.Select(r => r.Name));
            return (blocked, null);
        }
        catch (Exception ex) { return (blocked, (ex.InnerException ?? ex).Message); }
    }
}

/// <summary>
/// The changes made by the app's own process, as before there was a broker: COM for the Firewall, netsh for routes, PowerShell's
/// NetTCPIP from System32 for the adapter. The tests pass their own PowerShell and route deletion to see what the Guard does.
/// </summary>
public sealed class DirectNetworkBroker : INetworkBroker
{
    readonly Func<string, int, Task<ProcResult>> _powershell;
    readonly Func<Net.Route, Task<ProcResult>> _deleteRoute;

    public DirectNetworkBroker(Func<string, int, Task<ProcResult>> powershell = null, Func<Net.Route, Task<ProcResult>> deleteRoute = null)
    {
        _powershell = powershell ?? ((args, ms) => Proc.Run("powershell", args, ms));
        _deleteRoute = deleteRoute ?? Net.DeleteRoute;
    }

    public void ApplyRule(Firewall.FwRule rule) => Firewall.Apply(rule);
    public void RemoveRule(string name) => Firewall.Remove(name);
    public int BlockEverySource(string name) => Firewall.BlockEverySource(name);
    public void RemoveBannedIpExcept(IEnumerable<string> keep) => Firewall.RemoveBannedIpExcept(keep);
    public (int Removed, int Left) RemoveLegacyRules() => Firewall.RemoveLegacy();

    public Task<ProcResult> AddRoute(string prefix, Adapter via, int metric = 1) => Net.AddRoute(prefix, via, metric);
    public Task<ProcResult> DeleteRoute(Net.Route route) => _deleteRoute(route);

    public Task<ProcResult> KeepPcOffAdapter(int index, bool on) => _powershell(Guard.PcOffPhoneArgs(index, on), 20000);
    public Task<ProcResult> ResetPhoneAdapters(IReadOnlyCollection<int> indexes) => _powershell(Guard.ResetPhonesArgs(indexes), 20000);
}
