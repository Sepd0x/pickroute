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
/// the sidebar draws in the icons' colour, smaller to carry their ink, in place of the glyph, for another company's symbol; the glyph stays for the places that only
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
    /// (viewBox 0 0 126.644 96). Its shape is never edited or stretched; the sidebar and search draw it in the icons' own colours
    /// so it sits with them.
    /// </summary>
    public const string DiscordSymbol = "M81.15,0c-1.2376,2.1973-2.3489,4.4704-3.3591,6.794-9.5975-1.4396-19.3718-1.4396-28.9945,0-.985-2.3236-2.1216-4.5967-3.3591-6.794-9.0166,1.5407-17.8059,4.2431-26.1405,8.0568C2.779,32.5304-1.6914,56.3725.5312,79.8863c9.6732,7.1476,20.5083,12.603,32.0505,16.0884,2.6014-3.4854,4.8998-7.1981,6.8698-11.0623-3.738-1.3891-7.3497-3.1318-10.8098-5.1523.9092-.6567,1.7932-1.3386,2.6519-1.9953,20.281,9.547,43.7696,9.547,64.0758,0,.8587.7072,1.7427,1.3891,2.6519,1.9953-3.4601,2.0457-7.0718,3.7632-10.835,5.1776,1.97,3.8642,4.2683,7.5769,6.8698,11.0623,11.5419-3.4854,22.3769-8.9156,32.0509-16.0631,2.626-27.2771-4.496-50.9172-18.817-71.8548C98.9811,4.2684,90.1918,1.5659,81.1752.0505l-.0252-.0505ZM42.2802,65.4144c-6.2383,0-11.4159-5.6575-11.4159-12.6535s4.9755-12.6788,11.3907-12.6788,11.5169,5.708,11.4159,12.6788c-.101,6.9708-5.026,12.6535-11.3907,12.6535ZM84.3576,65.4144c-6.2637,0-11.3907-5.6575-11.3907-12.6535s4.9755-12.6788,11.3907-12.6788,11.4917,5.708,11.3906,12.6788c-.101,6.9708-5.026,12.6535-11.3906,12.6535Z";

    /// <summary>
    /// Steam's symbol (a trademark of Valve), the four outlines of the symbol in the STEAM logo of steam_brandAssets.eps, the file
    /// on Steamworks' marketing branding page, as they are: moved to 0,0 (76.8 x 76.9), nonzero fill (F1) like the file. The Steam group's tile draws it in the icons' own colours, at the ink of the other group icons.
    /// </summary>
    public const string SteamSymbol = "F1 M38.316,0 C28.655,0.002 19.348,3.641 12.248,10.194 C5.148,16.746 0.775,25.732 0,35.362 L20.605,43.887 C22.408,42.649 24.545,41.989 26.732,41.993 L27.34,41.993 L36.5,28.714 L36.5,28.523 C36.51,25.656 37.37,22.857 38.97,20.479 C40.57,18.1 42.838,16.249 45.49,15.16 C48.141,14.07 51.056,13.79 53.866,14.355 C56.676,14.921 59.255,16.307 61.279,18.337 C63.302,20.368 64.678,22.952 65.234,25.764 C65.789,28.576 65.499,31.49 64.4,34.137 C63.3,36.785 61.441,39.047 59.057,40.638 C56.673,42.23 53.871,43.079 51.004,43.079 L50.674,43.079 L37.638,52.404 L37.638,52.917 C37.645,55.621 36.645,58.23 34.833,60.236 C33.021,62.242 30.526,63.502 27.836,63.77 C25.146,64.038 22.452,63.295 20.28,61.686 C18.108,60.076 16.613,57.715 16.086,55.064 L1.355,48.98 C3.305,55.862 7.136,62.064 12.418,66.887 C17.699,71.711 24.221,74.966 31.251,76.286 C38.281,77.606 45.54,76.939 52.211,74.359 C58.883,71.779 64.702,67.39 69.016,61.684 C73.329,55.978 75.965,49.182 76.628,42.06 C77.29,34.938 75.953,27.773 72.766,21.369 C69.579,14.966 64.668,9.578 58.587,5.812 C52.506,2.047 45.495,0.052 38.342,0.053 L38.316,0 Z M45.023,24.509 C44.226,25.702 43.8,27.105 43.8,28.54 L43.757,28.523 C43.754,29.481 43.942,30.43 44.308,31.315 C44.674,32.2 45.212,33.004 45.891,33.681 C46.57,34.357 47.376,34.892 48.262,35.255 C49.149,35.618 50.098,35.802 51.056,35.797 C52.492,35.797 53.895,35.371 55.088,34.574 C56.281,33.776 57.211,32.643 57.761,31.317 C58.31,29.991 58.454,28.532 58.174,27.124 C57.894,25.717 57.202,24.424 56.188,23.409 C55.173,22.394 53.88,21.703 52.472,21.423 C51.065,21.143 49.606,21.287 48.28,21.836 C46.954,22.385 45.82,23.315 45.023,24.509 Z M59.078,23.168 C60.139,24.758 60.705,26.628 60.703,28.54 C60.698,31.099 59.68,33.553 57.87,35.362 C56.06,37.172 53.607,38.191 51.048,38.195 C49.136,38.197 47.266,37.631 45.676,36.57 C44.085,35.509 42.845,34 42.113,32.234 C41.38,30.467 41.188,28.524 41.561,26.648 C41.933,24.773 42.854,23.05 44.206,21.698 C45.558,20.346 47.281,19.425 49.156,19.053 C51.031,18.68 52.975,18.872 54.741,19.605 C56.508,20.337 58.017,21.577 59.078,23.168 Z M24.098,58.34 L19.371,56.384 C20.056,57.812 21.143,59.01 22.497,59.831 C23.851,60.652 25.415,61.061 26.998,61.008 C28.581,60.955 30.115,60.443 31.411,59.534 C32.708,58.625 33.713,57.358 34.302,55.888 C34.891,54.418 35.04,52.808 34.73,51.255 C34.42,49.702 33.664,48.272 32.556,47.141 C31.447,46.01 30.034,45.226 28.487,44.884 C26.941,44.542 25.328,44.658 23.846,45.217 L28.722,47.233 C30.195,47.846 31.364,49.02 31.971,50.494 C32.579,51.969 32.576,53.626 31.963,55.098 C31.35,56.571 30.177,57.74 28.702,58.348 C27.227,58.956 25.571,58.953 24.098,58.34 Z";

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

    /// <summary>
    /// Pinned on a new install (Settings.NewInstall writes it out): Servers too, after Connection, since Game only (the first mode)
    /// sends only the servers on that list and at 1240 px it was folded inside Network. A settings file from before keeps its
    /// Pinned as it was (no list there still means <see cref="DefaultPinned"/>), so nobody's sidebar changes on an update.
    /// </summary>
    public static readonly string[] NewInstallPinned = ["Connection", "Servers", "Regions", "Accounts"];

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

    /// <summary>The shape a group's tile draws in place of its character: Steam's symbol for the Steam group, else null.</summary>
    public static string GroupMark(NavGroup g) => g == NavGroup.Steam ? SteamSymbol : null;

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
