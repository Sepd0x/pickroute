using Pickroute.Modules;

namespace Pickroute.ModuleHost.Engine;

/// <summary>
/// What the app keeps about one module (modules.json). Installed, on, in the sidebar and uninstalled are four separate things:
/// a module can be installed and off; on and out of the sidebar (it still runs for the automations); off keeps its data and
/// its place in the sidebar for when it comes back. Pending: permissions an update added that the person hasn't accepted yet;
/// until then the module doesn't run.
/// </summary>
sealed record ModuleRecord(string Id, string Version, ModuleKind Kind, bool Enabled, bool InNav, string[] Granted, string[] Pending, bool Core = false);

static class Lifecycle
{
    /// <summary>Install: files in place, the person accepted these permissions. Off and in the sidebar, so turning it on shows it.</summary>
    public static ModuleRecord Install(ModuleManifest m, IEnumerable<string> accepted)
    {
        var problems = m.Problems();
        if (problems.Count > 0) throw new InvalidOperationException("manifest: " + string.Join("; ", problems));
        var ok = accepted.Where(m.Permissions.Contains).Distinct().ToArray();
        return new ModuleRecord(m.Id, m.Version, m.Kind, Enabled: false, InNav: m.Pages.Length > 0, ok, []);
    }

    public static ModuleRecord Enable(ModuleRecord r) => r with { Enabled = true };

    public static ModuleRecord Disable(ModuleRecord r) =>
        r.Core ? throw new InvalidOperationException($"{r.Id} is the app's core and can't be turned off") : r with { Enabled = false };

    public static ModuleRecord SetInNav(ModuleRecord r, bool shown) => r with { InNav = shown };

    /// <summary>
    /// An update. Permissions it no longer asks for are dropped at once; ones it adds wait for the person (Pending) and the
    /// module stays stopped until then. The version moves on either way.
    /// </summary>
    public static ModuleRecord Update(ModuleRecord r, ModuleManifest next)
    {
        var kept = r.Granted.Where(next.Permissions.Contains).ToArray();
        var added = next.Permissions.Except(r.Granted).Except(r.Pending).Concat(r.Pending.Where(next.Permissions.Contains)).Distinct().ToArray();
        return r with { Version = next.Version, Granted = kept, Pending = added };
    }

    /// <summary>The person said yes to what the update added. Saying no is turning it off, or uninstalling.</summary>
    public static ModuleRecord Accept(ModuleRecord r) => r with { Granted = [.. r.Granted.Concat(r.Pending).Distinct()], Pending = [] };

    /// <summary>Runs now: on, with nothing waiting for the person.</summary>
    public static bool Runs(ModuleRecord r) => r.Enabled && r.Pending.Length == 0;

    /// <summary>In the sidebar: running, shown, and it has a page.</summary>
    public static bool InSidebar(ModuleRecord r, ModuleManifest m) => Runs(r) && r.InNav && m.Pages.Length > 0;

    /// <summary>What uninstalling does, in order. The app's own modules can't be uninstalled: they are in the exe; they turn off.</summary>
    public static string[] UninstallSteps(ModuleRecord r, bool removeData) => r.Kind == ModuleKind.Builtin
        ? throw new InvalidOperationException($"{r.Id} is part of the app: turn it off instead")
        : [
            "stop the process (Stop, then the Job Object after 3 s)",
            "drop its automations' triggers and actions (the automations that use them are kept, marked as missing a module)",
            "remove the install folder",
            .. removeData ? new[] { "remove the AppContainer profile and its data folder" } : [],
            "remove the record",
        ];
}
