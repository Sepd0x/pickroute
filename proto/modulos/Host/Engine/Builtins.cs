using Pickroute.Modules;

namespace Pickroute.ModuleHost.Engine;

/// <summary>
/// Today's parts as the app's own modules ("builtin": in Pickroute.exe, same process, signed with it). Regions is the core and
/// never turns off. Connection and Servers stay one module, because today they are one switch ("Connection and Servers") and
/// both need the phone. Log and Settings are the app itself, not modules.
/// </summary>
static class Builtins
{
    /// <summary>The four switches of today's Settings > Pages (Settings.PartPhone, PartAccounts, PartConfigs, PartProfiles).</summary>
    public readonly record struct Parts(bool Phone, bool Accounts, bool Configs, bool Profiles)
    {
        public static readonly Parts All = new(true, true, true, true);
    }

    static ModuleManifest M(string id, string name, string[] perms, PageInfo[] pages, bool service = false) => new()
    {
        Id = id, Name = name, Version = "1.2.0", Kind = ModuleKind.Builtin, Permissions = perms, Pages = pages, NeedsService = service,
    };

    public static readonly ModuleManifest Regions = M("pickroute.regions", "Regions", ["network.service"],
        [new("Regions", "", "Network")], service: true);
    public static readonly ModuleManifest Phone = M("pickroute.phone", "Connection and Servers", ["network.service", "cs2.state", "notify"],
        [new("Connection", "", "Network"), new("Servers", "", "Network")], service: true);
    public static readonly ModuleManifest Accounts = M("pickroute.accounts", "Accounts", ["steam.accounts", "notify"],
        [new("Accounts", "", "Steam")]);
    public static readonly ModuleManifest Configs = M("pickroute.configs", "Configs", ["steam.accounts", "steam.folder"],
        [new("Configs", "", "CS2")]);
    public static readonly ModuleManifest Profiles = M("pickroute.profiles", "Profiles", ["steam.accounts", "steam.folder"],
        [new("Profiles", "", "Steam")]);

    public static readonly ModuleManifest[] All = [Regions, Phone, Accounts, Configs, Profiles];

    /// <summary>
    /// The first start of the version with modules: one record per builtin, on exactly when its part was on, in the sidebar, with
    /// its permissions (nothing to accept: it is the app). Nobody loses a page and nobody gets a page they had turned off.
    /// </summary>
    public static ModuleRecord[] FromParts(Parts p) =>
    [
        new(Regions.Id, Regions.Version, ModuleKind.Builtin, true, true, Regions.Permissions, [], Core: true),
        new(Phone.Id, Phone.Version, ModuleKind.Builtin, p.Phone, true, Phone.Permissions, []),
        new(Accounts.Id, Accounts.Version, ModuleKind.Builtin, p.Accounts, true, Accounts.Permissions, []),
        new(Configs.Id, Configs.Version, ModuleKind.Builtin, p.Configs, true, Configs.Permissions, []),
        new(Profiles.Id, Profiles.Version, ModuleKind.Builtin, p.Profiles, true, Profiles.Permissions, []),
    ];

    /// <summary>
    /// The other way, written on every save: settings.json keeps PartPhone and the rest, so going back to 1.1.x opens with the same
    /// pages. A module that is on but hidden from the sidebar counts as on (its work runs).
    /// </summary>
    public static Parts ToParts(IEnumerable<ModuleRecord> records)
    {
        bool On(string id) => records.FirstOrDefault(r => r.Id == id) is { } r ? Lifecycle.Runs(r) : true;
        return new Parts(On(Phone.Id), On(Accounts.Id), On(Configs.Id), On(Profiles.Id));
    }

    /// <summary>The Steam accounts watcher runs while any running module holds steam.accounts (today: Accounts, Configs or Profiles).</summary>
    public static bool AccountsWatcher(IEnumerable<ModuleRecord> records) =>
        records.Any(r => Lifecycle.Runs(r) && r.Granted.Contains("steam.accounts"));

    /// <summary>The page a sidebar entry opens belongs to this module (for "opening a page turns its part on", as today).</summary>
    public static ModuleManifest OwnerOfPage(string page) => All.FirstOrDefault(m => m.Pages.Any(p => p.Title == page));
}
