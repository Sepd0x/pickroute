namespace SRT.Core;

/// <summary>
/// What's new, once after each update: the version's new pages in short lines, each with its switch (the same as Settings > Modules),
/// set to what the person has now, and the other pages folded under them. Nothing changes until Save; Not now leaves everything as
/// it was. Not after a new install (the install's What goes in step picked the pages already), never with CS2 open (it waits for CS2
/// to close), and again any time from Settings > About and Settings > Modules (Views/MainWindow.WhatsNew.cs).
/// </summary>
public static class WhatsNew
{
    /// <summary>A page: its name (bold), what it does, its id, and the part that turns it on and off (null: always on, no switch).</summary>
    public sealed record Item(string Title, string Text, string Page, AppPart? Part);

    /// <summary>The new pages per version, by major.minor (a patch shows its version's lines). Texts in English, translated when shown.</summary>
    static readonly Dictionary<string, Item[]> Lines = new()
    {
        ["1.2"] =
        [
            new(Loc.Key("Network test"), Loc.Key("Check your phone connection, routing, DNS and Steam. Find out what to fix first."), "NetworkTest", null),
            new(Loc.Key("Steam cleanup"), Loc.Key("Find Steam cache files, logs and crash dumps, and move them to the Recycle Bin."), "Cleanup", AppPart.Cleanup),
            new(Loc.Key("Crosshairs"), Loc.Key("Save named crosshairs and put one on any of your accounts."), "Crosshairs", AppPart.Crosshairs),
            new(Loc.Key("Idle"), Loc.Key("Count Steam playtime hours in your games while you do something else. Use at your own risk."), "Idle", AppPart.SteamGames),
            new(Loc.Key("Achievements"), Loc.Key("See a game's achievements with their dates, and unlock or lock them. Use at your own risk."), "Achievements", AppPart.Achievements),
            new(Loc.Key("Discord"), Loc.Key("Choose how your CS2 activity appears on your Discord profile. Off until you turn it on there."), "Discord", AppPart.Discord),
            new(Loc.Key("Automations"), Loc.Key("Set up automatic actions and see when and why they ran."), "Automations", null),
        ],
    };

    /// <summary>The smaller new things of a version, said in one line under the pages (no switch: they are in Settings or everywhere).</summary>
    static readonly Dictionary<string, string> Also = new()
    {
        ["1.2"] = Loc.Key("Also new: Backup and restore in Settings > Maintenance, search with Ctrl+K, and Polish and German."),
    };

    /// <summary>
    /// The pages that were there before, folded under the new ones, so every switch is on one screen: the parts that aren't new in
    /// this version, in the order Settings > Modules shows them.
    /// </summary>
    public static readonly Item[] Others =
    [
        new(Loc.Key("Connection and Servers"), Loc.Key("The phone: protection, Change IP and the server list."), "Connection", AppPart.Phone),
        new(Loc.Key("Accounts"), Loc.Key("Steam accounts in one click, with ban and cooldown marks."), "Accounts", AppPart.Accounts),
        new(Loc.Key("Configs"), Loc.Key("CS2 configs per account: backups and copies."), "Configs", AppPart.Configs),
        new(Loc.Key("Profiles"), Loc.Key("The same look on several Steam accounts."), "Profiles", AppPart.Profiles),
    ];

    /// <summary>The new pages for <paramref name="version"/> (none when it has no list).</summary>
    public static Item[] For(string version)
    {
        var key = MajorMinor(version);
        return key != null && Lines.TryGetValue(key, out var items) ? items : [];
    }

    /// <summary>The line of smaller new things for <paramref name="version"/>, or null.</summary>
    public static string AlsoFor(string version) => MajorMinor(version) is string key && Also.TryGetValue(key, out var line) ? line : null;

    /// <summary>What changed in one version, in one line, for the notice after an update the app installed by itself (no line: only the
    /// version and its release notes).</summary>
    static readonly Dictionary<string, string> Short = new()
    {
        ["1.2.6"] = Loc.Key("Clearer messages when an update fails, and fixes in Automations and Configs."),
    };

    /// <summary>The line for exactly <paramref name="version"/>, or null.</summary>
    public static string ShortFor(string version) => Short.TryGetValue(Updater.Clean(version ?? "").Split('+')[0], out var line) ? line : null;

    /// <summary>The other pages for <paramref name="version"/>: <see cref="Others"/> without the ones that are new in it.</summary>
    public static Item[] OthersFor(string version)
    {
        var news = For(version).Select(i => i.Part).Where(p => p != null).ToHashSet();
        return Others.Where(o => !news.Contains(o.Part)).ToArray();
    }

    /// <summary>
    /// The parts after Save: <paramref name="now"/> with each switch that was shown set as it was left. A part with no switch here
    /// keeps its value, so the screen never changes what it doesn't show.
    /// </summary>
    public static Parts Picked(Parts now, IReadOnlyDictionary<AppPart, bool> switches)
    {
        var p = now;
        foreach (var (part, on) in switches ?? new Dictionary<AppPart, bool>()) p = p.With(part, on);
        return p;
    }

    /// <summary>The parts that Save turns on or off, in the order the parts are listed (nothing when no switch moved).</summary>
    public static List<(AppPart Part, bool On)> Changes(Parts before, Parts after) =>
        Enum.GetValues<AppPart>().Where(p => before.Has(p) != after.Has(p)).Select(p => (p, after.Has(p))).ToList();

    /// <summary>"1.2" from "1.2.0", "v1.2.1" or "1.2.0-beta.3"; null when it isn't a version.</summary>
    public static string MajorMinor(string version)
    {
        var v = Updater.Clean(version ?? "");
        var parts = v.Split('-', 2)[0].Split('.');
        return parts.Length >= 2 && int.TryParse(parts[0], out var a) && int.TryParse(parts[1], out var b) ? a + "." + b : null;
    }

    /// <summary>
    /// What's new is due at this start: an update to a version that has lines and whose lines weren't shown. <paramref name="seen"/>
    /// null is a settings file from before What's new (that copy was updated); a new install marks its version seen instead
    /// (<see cref="SeenAtNewInstall"/>). Not in the demo or the recording build.
    /// </summary>
    public static bool Due(string seen, string current, bool newInstall, bool demo = false)
    {
        if (demo || newInstall || For(current).Length == 0) return false;
        var now = MajorMinor(current);
        return seen == null || MajorMinor(seen) is not string was || Updater.Compare(was + ".0", now + ".0") < 0;
    }

    /// <summary>A new install has nothing new to show: its version counts as seen.</summary>
    public static bool SeenAtNewInstall(bool newInstall, string seen) => newInstall && seen == null;

    /// <summary>It may open now: the window is on screen, nothing else is open on top, and CS2 is closed.</summary>
    public static bool MayShow(bool windowShown, bool busy, bool cs2Running) => windowShown && !busy && !cs2Running;
}
