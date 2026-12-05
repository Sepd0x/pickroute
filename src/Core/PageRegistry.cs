namespace SRT.Core;

/// <summary>
/// The sidebar's groups, in the order they show: from the app's core out. Integrations is the app talking to other apps (Discord,
/// later Stream Deck), last, next to the foot. Bottom is the app's own (Modules, Log, Settings): a module never asks for it.
/// </summary>
public enum NavGroup { Network, Steam, CS2, Automation, Integrations, Bottom }

/// <summary>How the sidebar draws its pages: Automatic (the list from <see cref="PageRegistry.ListFrom"/> wide, else the tiles), always the list, always the tiles.</summary>
public enum SideMode { Automatic, Expanded, Compact }

/// <summary>
/// A page of the sidebar. <paramref name="Id"/>: stable, what Pinned pages and the click map keep ("Connection"; a module's page
/// has its module's id, "example.weekly-drop", so the two never meet). <paramref name="Name"/> and <paramref name="Tip"/>: English,
/// translated when drawn, unless <see cref="Translated"/> is false (a module from outside sends them already in the app's
/// language). <paramref name="Glyph"/>: one Segoe Fluent character. <paramref name="Module"/>: the module that brings it
/// ("pickroute.phone"), null for the app itself (Log, Settings, Modules). <paramref name="AutomationId"/>: the name UI
/// Automation finds it by (the app's pages keep the x:Name they had: NavNet...). <paramref name="Mark"/>: a shape (path data)
/// the sidebar draws in white in place of the glyph, for another company's symbol; the glyph stays for the places that only
/// take a character. Only the app's own pages have one.
/// </summary>
public sealed record PageEntry(string Id, string Name, string Glyph, NavGroup Group, int Order, string Tip = null, string Module = null, string AutomationId = null, string Mark = null)
{
    /// <summary>The app's own pages and its parts ("pickroute.*") have their texts in src/Lang; a module from outside doesn't.</summary>
    public bool Translated => Module == null || Module.StartsWith("pickroute.", StringComparison.Ordinal);
}

/// <summary>
/// The list the sidebar is drawn from: nothing about the pages is fixed in the XAML. The app's pages are here from the start; a
/// module adds its page when it is turned on and takes it away when it is turned off (<see cref="Changed"/> then redraws the
/// sidebar; call both on the UI thread). Which pages show is the window's call (the parts that are on, the modules that run);
/// the content of a page is the window's too (its own pages, or what it builds from a module's declared UI).
/// </summary>
public static class PageRegistry
{
    /// <summary>
    /// Discord's symbol, the path of Discord-Symbol-Black.svg from the Symbol download on https://discord.com/branding, as it is
    /// (viewBox 0 0 126.644 96). The brand: "Feel free to use our logo in color, black or white" and "do not edit, change,
    /// distort, recolor, or reconfigure the Discord logo", so the sidebar draws it white only, never stretched.
    /// </summary>
    public const string DiscordSymbol = "M81.15,0c-1.2376,2.1973-2.3489,4.4704-3.3591,6.794-9.5975-1.4396-19.3718-1.4396-28.9945,0-.985-2.3236-2.1216-4.5967-3.3591-6.794-9.0166,1.5407-17.8059,4.2431-26.1405,8.0568C2.779,32.5304-1.6914,56.3725.5312,79.8863c9.6732,7.1476,20.5083,12.603,32.0505,16.0884,2.6014-3.4854,4.8998-7.1981,6.8698-11.0623-3.738-1.3891-7.3497-3.1318-10.8098-5.1523.9092-.6567,1.7932-1.3386,2.6519-1.9953,20.281,9.547,43.7696,9.547,64.0758,0,.8587.7072,1.7427,1.3891,2.6519,1.9953-3.4601,2.0457-7.0718,3.7632-10.835,5.1776,1.97,3.8642,4.2683,7.5769,6.8698,11.0623,11.5419-3.4854,22.3769-8.9156,32.0509-16.0631,2.626-27.2771-4.496-50.9172-18.817-71.8548C98.9811,4.2684,90.1918,1.5659,81.1752.0505l-.0252-.0505ZM42.2802,65.4144c-6.2383,0-11.4159-5.6575-11.4159-12.6535s4.9755-12.6788,11.3907-12.6788,11.5169,5.708,11.4159,12.6788c-.101,6.9708-5.026,12.6535-11.3907,12.6535ZM84.3576,65.4144c-6.2637,0-11.3907-5.6575-11.3907-12.6535s4.9755-12.6788,11.3907-12.6788,11.4917,5.708,11.3906,12.6788c-.101,6.9708-5.026,12.6535-11.3906,12.6535Z";

    static readonly List<PageEntry> _pages =
    [
        new("Connection", Loc.Key("Connection"), "", NavGroup.Network, 0, Loc.Key("The IP servers see, Change IP and the phone"), "pickroute.phone", "NavNet"),
        new("Servers", Loc.Key("Servers"), "", NavGroup.Network, 1, Loc.Key("Your servers: players, ping and Join"), "pickroute.phone", "NavServers"),
        new("Regions", Loc.Key("Regions"), "", NavGroup.Network, 2, Loc.Key("Pick where CS2 matchmaking can play"), "pickroute.regions", "NavRegions"),
        new("NetworkTest", Loc.Key("Network test"), "", NavGroup.Network, 3, Loc.Key("Can you play, and what to fix first"), "pickroute.network-test", "NavNetworkTest"),
        new("Accounts", Loc.Key("Accounts"), "", NavGroup.Steam, 0, Loc.Key("Switch Steam account with one click"), "pickroute.accounts", "NavAccounts"),
        new("Profiles", Loc.Key("Profiles"), "", NavGroup.Steam, 1, Loc.Key("Change the name, picture and details of your Steam accounts, or make them all look the same"), "pickroute.profiles", "NavProfiles"),
        new("Idle", Loc.Key("Idle"), "", NavGroup.Steam, 2, Loc.Key("Count hours in your Steam games while you do something else"), "pickroute.steam-games", "NavIdle"),
        new("Achievements", Loc.Key("Achievements"), "", NavGroup.Steam, 3, Loc.Key("A game's achievements with their dates: unlock or lock them, and undo"), "pickroute.steam-games", "NavAchievements"),
        new("Cleanup", Loc.Key("Steam cleanup"), "", NavGroup.Steam, 4, Loc.Key("Steam's caches, logs and crash dumps to the Recycle Bin"), "pickroute.accounts", "NavCleanup"),
        new("Configs", Loc.Key("Configs"), "", NavGroup.CS2, 0, Loc.Key("CS2 config copied between your accounts"), "pickroute.configs", "NavConfigs"),
        new("Crosshairs", Loc.Key("Crosshairs"), "", NavGroup.CS2, 1, Loc.Key("Saved crosshairs, put on any account in one go"), "pickroute.crosshairs", "NavCrosshairs"),
        new("Automations", Loc.Key("Automations"), "", NavGroup.Automation, 0, Loc.Key("What the app does by itself, and why it last did it"), null, "NavAutomations"),
        new("Discord", Loc.Key("Discord"), "", NavGroup.Integrations, 0, Loc.Key("What your Discord profile shows while you play, written your way"), "pickroute.discord", "NavDiscord", DiscordSymbol),
        new("Log", Loc.Key("Log"), "", NavGroup.Bottom, 1, Loc.Key("Everything the app did, with timestamps"), null, "NavLog"),
        new("Settings", Loc.Key("Settings"), "", NavGroup.Bottom, 2, null, null, "NavSettings"),
    ];

    /// <summary>
    /// Pinned from the start: the network is what the app is for, and Accounts (switched every day) stays one click away as it
    /// was before the groups. Each one pins its own after; a list someone made stays theirs.
    /// </summary>
    public static readonly string[] DefaultPinned = ["Connection", "Regions", "Accounts"];

    /// <summary>The longest name a module's page can have (the list's 200 px row and the 88 px tile).</summary>
    public const int MaxName = 24;

    /// <summary>From this window width (in DIP, at the window's zoom) the sidebar is the list; under it, the tiles.</summary>
    public const double ListFrom = 1336;

    /// <summary>Once the list shows, it stays until the window is this much narrower, so dragging the edge doesn't make it jump.</summary>
    public const double ListSlack = 24;

    public static IReadOnlyList<PageEntry> All => _pages;

    /// <summary>A module turned on or off: the sidebar redraws.</summary>
    public static event Action Changed;

    public static PageEntry Find(string id) => _pages.FirstOrDefault(p => p.Id == id);

    /// <summary>
    /// Why a page can't go in, or null. Every page needs an id, a name and a glyph; a module from outside: one character of the
    /// private use area (U+E000 to U+F8FF, where Segoe Fluent has its icons), a name of at most <see cref="MaxName"/> letters,
    /// and a group of its own kind (never Bottom).
    /// </summary>
    public static string Invalid(PageEntry e)
    {
        if (e == null || string.IsNullOrWhiteSpace(e.Id)) return "no id";
        if (string.IsNullOrWhiteSpace(e.Name)) return "no name";
        if (string.IsNullOrEmpty(e.Glyph)) return "no icon";
        if (e.Translated) return null;
        if (e.Glyph.Length != 1 || e.Glyph[0] < '' || e.Glyph[0] > '') return "the icon is not one Segoe Fluent character";
        if (new System.Globalization.StringInfo(e.Name).LengthInTextElements > MaxName) return $"the name is longer than {MaxName} letters";
        if (e.Group == NavGroup.Bottom) return "a module's page can't go at the foot of the sidebar";
        if (e.Mark != null) return "a module's page draws a Segoe Fluent character, not a shape";
        return null;
    }

    /// <summary>Adds a page (or puts a newer one in place of the one with its id). Throws when <see cref="Invalid"/> says why not.</summary>
    public static void Add(PageEntry e)
    {
        if (Invalid(e) is string why) throw new ArgumentException($"Page {e?.Id}: {why}.");
        _pages.RemoveAll(p => p.Id == e.Id);
        _pages.Add(e);
        Changed?.Invoke();
    }

    /// <summary>Takes a page away (a module turned off or removed). Pinned pages keep its id, so it comes back pinned.</summary>
    public static bool Remove(string id)
    {
        var gone = _pages.RemoveAll(p => p.Id == id) > 0;
        if (gone) Changed?.Invoke();
        return gone;
    }

    /// <summary>The pages that show, by group and their order in it.</summary>
    public static IEnumerable<PageEntry> Shown(Func<PageEntry, bool> on) =>
        _pages.Where(on).OrderBy(p => p.Group).ThenBy(p => p.Order).ThenBy(p => p.Id, StringComparer.Ordinal);

    /// <summary>
    /// The pinned pages to draw, in the order they were pinned: an id with no page now (its module off or removed), a page that
    /// doesn't show or one at the foot is skipped, never dropped from the list.
    /// </summary>
    public static IEnumerable<PageEntry> PinnedShown(IEnumerable<string> pinned, Func<PageEntry, bool> on) =>
        (pinned ?? DefaultPinned).Distinct().Select(Find).Where(p => p != null && p.Group != NavGroup.Bottom && on(p));

    /// <summary>The group's title (English, a key of src/Lang) and its icon, for the list's headings and the tiles.</summary>
    public static (string Name, string Glyph) GroupLook(NavGroup g) => g switch
    {
        NavGroup.Network => (Loc.Key("Network"), ""),
        NavGroup.Steam => (Loc.Key("Steam"), ""),
        NavGroup.CS2 => (Loc.Key("CS2"), ""),
        NavGroup.Automation => (Loc.Key("Automation"), ""),
        // a plug: the chain read as a web link
        NavGroup.Integrations => (Loc.Key("Integrations"), ""),
        _ => ("", ""),
    };

    /// <summary>
    /// The list or the tiles: Expanded and Compact as asked; Automatic the list from <see cref="ListFrom"/> wide (in DIP, at the
    /// window's zoom), and once it shows it stays down to <see cref="ListFrom"/> − <see cref="ListSlack"/>.
    /// </summary>
    public static bool ShowList(SideMode mode, double width, bool listNow) => mode switch
    {
        SideMode.Expanded => true,
        SideMode.Compact => false,
        _ => width >= (listNow ? ListFrom - ListSlack : ListFrom),
    };
}
