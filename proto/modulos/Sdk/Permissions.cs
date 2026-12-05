namespace Pickroute.Modules;

/// <summary>Who enforces a permission. Os: the AppContainer capability (Windows blocks it without). Host: the app answers the call or not.</summary>
public enum EnforcedBy { Os, Host }

/// <summary>One permission, with the sentence the install screen shows.</summary>
public sealed record Permission(string Id, string Shows, EnforcedBy By, bool BuiltinOnly = false);

/// <summary>
/// Every permission there is. An Isolated module starts with none: no internet, no files outside its own folder, no window of
/// its own, no other process. What it gets is what its manifest asked for and the person accepted. The builtin-only ones are
/// how the app's own modules are described; the host refuses them to anything that is not compiled into Pickroute.exe.
/// </summary>
public static class Permissions
{
    public static readonly Permission[] All =
    [
        new("notify", "Show Windows notifications through Pickroute.", EnforcedBy.Host),
        new("internet", "Connect to the internet. Not to this PC, not to your home network.", EnforcedBy.Os),
        new("cs2.state", "Know when CS2 opens and closes, and when a match starts and ends.", EnforcedBy.Host),
        new("steam.games", "See which Steam games are installed (their id and name).", EnforcedBy.Host),
        new("files.demos", "Read your CS2 demo files (.dem), never change them.", EnforcedBy.Host),
        new("open.link", "Open https links in your browser. You see the address first.", EnforcedBy.Host),

        new("steam.accounts", "Your Steam accounts and switching between them.", EnforcedBy.Host, BuiltinOnly: true),
        new("steam.folder", "Read and change files in the Steam folder.", EnforcedBy.Host, BuiltinOnly: true),
        new("network.service", "Ask the network service for routes, the firewall and Change IP.", EnforcedBy.Host, BuiltinOnly: true),
    ];

    public static Permission? Find(string id) => All.FirstOrDefault(p => p.Id == id);

    /// <summary>The AppContainer capability SIDs a set of permissions needs (only "internet" has one: internetClient).</summary>
    public static string[] CapabilitySids(IEnumerable<string> granted) =>
        granted.Contains("internet") ? ["S-1-15-3-1"] : [];
}
