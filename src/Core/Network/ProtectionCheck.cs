namespace SRT.Core;

/// <summary>What keeps the Status box from saying "Protected" (<see cref="ProtectionCheck.Gap"/>). None = it may.</summary>
public enum ProtectionGap { None, Error, NotOn, Firewall, NoConnection, Block, Routes, Cs2Lock, WholePc, NothingToProtect }

/// <summary>
/// The one gate in front of the green "Protected": every state the window shows comes from a <see cref="GuardReport"/> (Turn on, the
/// start, back from sleep, a network change, the tick and Regions all sync through Guard.Sync), and green only goes up when that
/// report read everything back. The Firewall's own check is <see cref="Firewall.Check"/>, made in the same sync.
/// </summary>
public static class ProtectionCheck
{
    /// <summary>
    /// The phone's protection holds: a trusted connection, a Windows Firewall that enforces the app's rules, and the block read back.
    /// Losing it is a drop (the alarm); it is also the floor under <see cref="Gap"/>.
    /// </summary>
    public static bool Holds(GuardReport rep) => rep != null && rep.Egress != null && rep.FirewallProblem == null && rep.KillSwitchOk;

    /// <summary>
    /// The first thing that keeps "Protected" off, or None when the report read all of it back: no error, protection on (not off or No
    /// phone), Windows Firewall enforcing the rules (services, every profile in use, no group policy over them), a trusted phone
    /// connection, the block on the servers read back, every server's route (or both halves of Whole PC with its DNS and IPv6 rules)
    /// and the CS2 lock when it is on. <paramref name="servers"/> is how many server IPs the list has.
    /// </summary>
    public static ProtectionGap Gap(GuardReport rep, int servers, bool lockCs2)
    {
        if (rep == null || rep.Error != null) return ProtectionGap.Error;
        if (rep.Unprotected) return ProtectionGap.NotOn;
        if (rep.FirewallProblem != null) return ProtectionGap.Firewall;
        if (rep.Egress == null) return ProtectionGap.NoConnection;
        if (servers > 0 && !rep.KillSwitchOk) return ProtectionGap.Block;
        if (lockCs2 && rep.Cs2LockOk == false) return ProtectionGap.Cs2Lock;
        if (rep.EffectiveMode == "all") return rep.FullModeOk ? ProtectionGap.None : ProtectionGap.WholePc;
        if (servers == 0) return ProtectionGap.NothingToProtect;
        return rep.RouteOk.Count(r => r.Value) >= servers ? ProtectionGap.None : ProtectionGap.Routes;
    }

    /// <summary>The Status box's title and line when green was asked for and <paramref name="gap"/> says no.</summary>
    public static (string Title, string Sub) Text(ProtectionGap gap, GuardReport rep) => gap switch
    {
        ProtectionGap.Firewall => (Firewall.IssueTitle(rep.FirewallIssue), rep.FirewallProblem + "."),
        ProtectionGap.Block => (Loc.T("Protection incomplete"), Loc.T("The firewall block was not confirmed, so servers on your Servers page could see your home IP. Check the Log.")),
        ProtectionGap.Routes => (Loc.T("Protection incomplete"), Loc.T("Not every route to your servers was confirmed. Another VPN may be interfering.")),
        ProtectionGap.Cs2Lock => (Loc.T("Protection incomplete"), Loc.T("Your servers are protected, but the CS2 rule was not confirmed. Check the Log.")),
        ProtectionGap.WholePc => (Loc.T("Whole PC hasn't switched over"), Loc.T("Check the Log.")),
        _ => (Loc.T("Protection not confirmed"), Loc.T("The app couldn't read back everything protection needs. Check the Log.")),
    };
}
