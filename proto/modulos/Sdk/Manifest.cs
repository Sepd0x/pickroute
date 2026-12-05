using System.Text.RegularExpressions;

namespace Pickroute.Modules;

/// <summary>
/// Where a module runs. Builtin: compiled into Pickroute.exe and signed with it (Accounts, Configs, Profiles, Servers); it can be
/// turned off but not uninstalled, and only it may hold the builtin-only permissions. Isolated: its own process, without admin,
/// in an AppContainer inside a Job Object, talking to the app over a named pipe; everything from the store is Isolated.
/// </summary>
public enum ModuleKind { Isolated, Builtin }

/// <summary>A sidebar page. Category is one of <see cref="ModuleManifest.Categories"/>.</summary>
public sealed record PageInfo(string Title, string Icon, string Category);

/// <summary>One field the automation editor shows for a trigger or an action (text, number, bool or a choice).</summary>
public sealed record FieldInfo(string Id, string Title, string Type, string[]? Choices = null);

/// <summary>Something the module can tell the automations ("the weekly drop reset").</summary>
public sealed record TriggerInfo(string Id, string Title, FieldInfo[]? Fields = null);

/// <summary>Something the automations can ask the module to do ("mark this week as claimed").</summary>
public sealed record ActionInfo(string Id, string Title, FieldInfo[]? Fields = null);

/// <summary>
/// module.json. The host reads it before anything of the module runs: the store, the install screen, Settings > Modules and the
/// automation editor show it without starting the process.
/// </summary>
public sealed record ModuleManifest
{
    /// <summary>Lowercase, dotted, never reused: "pickroute.accounts", "example.weekly-drop".</summary>
    public required string Id { get; init; }
    public required string Name { get; init; }
    /// <summary>Semver, "1.2.0" or "1.2.0-beta.1".</summary>
    public required string Version { get; init; }
    /// <summary>The host API it was built for. The host runs every version from <see cref="Protocol.MinApi"/> to its own.</summary>
    public int Api { get; init; } = Protocol.Api;
    public string? Author { get; init; }
    public string? Description { get; init; }
    public ModuleKind Kind { get; init; } = ModuleKind.Isolated;
    /// <summary>The exe, relative to the module's folder (Isolated only).</summary>
    public string? Entry { get; init; }
    /// <summary>Ids from <see cref="Permissions.All"/>; shown before install and again when an update adds one.</summary>
    public string[] Permissions { get; init; } = [];
    /// <summary>Its sidebar pages. None: a module can live only for the automations. A store module has at most one; the app's
    /// own Connection and Servers are one module with two pages, as they are one switch today.</summary>
    public PageInfo[] Pages { get; init; } = [];
    public TriggerInfo[] Triggers { get; init; } = [];
    public ActionInfo[] Actions { get; init; } = [];
    /// <summary>Builtin only: the part needs the network service (firewall, routes). An Isolated module never does.</summary>
    public bool NeedsService { get; init; }

    /// <summary>The sidebar groups a module page may go in (the app's NavGroup without Bottom, which holds Modules, Log and Settings).</summary>
    public static readonly string[] Categories = ["Network", "Steam", "CS2", "Automation"];

    static readonly Regex IdRx = new(@"^[a-z0-9]+(\.[a-z0-9][a-z0-9-]*)+$", RegexOptions.CultureInvariant);
    static readonly Regex VersionRx = new(@"^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$", RegexOptions.CultureInvariant);
    static readonly Regex LocalIdRx = new(@"^[a-z0-9][a-z0-9-]{0,39}$", RegexOptions.CultureInvariant);

    /// <summary>What is wrong with the manifest; empty when it can be installed.</summary>
    public IReadOnlyList<string> Problems()
    {
        var p = new List<string>();
        if (Id is null || Id.Length > 60 || !IdRx.IsMatch(Id)) p.Add("id: lowercase words joined by dots, at most 60 characters");
        if (Id is not null && Kind == ModuleKind.Isolated && Id.StartsWith("pickroute.", StringComparison.Ordinal))
            p.Add("id: pickroute.* is for the app's own modules");
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > 40) p.Add("name: 1 to 40 characters");
        if (Version is null || !VersionRx.IsMatch(Version)) p.Add("version: semver (1.2.0)");
        if (Api < Protocol.MinApi || Api > Protocol.Api) p.Add($"api: {Api} is not one this host runs ({Protocol.MinApi} to {Protocol.Api})");
        if (Description is { Length: > 300 }) p.Add("description: at most 300 characters");
        if (Kind == ModuleKind.Isolated)
        {
            if (string.IsNullOrEmpty(Entry) || Entry.Contains("..") || Path.IsPathRooted(Entry) || !Entry.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                p.Add("entry: an .exe inside the module's folder");
            if (NeedsService) p.Add("needsService: only the app's own modules reach the network service");
        }
        foreach (var id in Permissions ?? [])
        {
            var perm = Modules.Permissions.Find(id);
            if (perm is null) p.Add($"permissions: \"{id}\" is not a permission");
            else if (perm.BuiltinOnly && Kind != ModuleKind.Builtin) p.Add($"permissions: \"{id}\" is only for the app's own modules");
        }
        if ((Permissions ?? []).Distinct().Count() != (Permissions ?? []).Length) p.Add("permissions: listed twice");
        if (Kind == ModuleKind.Isolated && Pages.Length > 1) p.Add("pages: a store module has at most one page");
        foreach (var page in Pages)
        {
            if (string.IsNullOrWhiteSpace(page.Title) || page.Title.Length > 24) p.Add("pages: a title of 1 to 24 characters");
            if (!Categories.Contains(page.Category)) p.Add($"pages: the category is one of {string.Join(", ", Categories)}");
        }
        foreach (var (kind, ids) in new[] { ("triggers", Triggers.Select(t => t.Id)), ("actions", Actions.Select(a => a.Id)) })
        {
            var list = ids.ToList();
            if (list.Any(i => i is null || !LocalIdRx.IsMatch(i))) p.Add($"{kind}: ids are lowercase words with dashes");
            if (list.Distinct().Count() != list.Count) p.Add($"{kind}: an id is used twice");
        }
        return p;
    }

    /// <summary>The permissions an update adds: these need the person's yes again before the new version runs.</summary>
    public static string[] Added(ModuleManifest old, ModuleManifest next) => [.. next.Permissions.Except(old.Permissions)];
}
