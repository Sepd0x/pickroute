namespace SRT.Core;

/// <summary>
/// What's new, once after each update: the version's new things in short lines, each with the button that opens it. Not after a new
/// install (nothing is new to someone who just got the app), never with CS2 open (it waits for CS2 to close), and again any time from
/// Settings > About (Views/MainWindow.WhatsNew.cs).
/// </summary>
public static class WhatsNew
{
    /// <summary>A line: the thing's name (bold), what it does, the button's text, and where it goes: a page's id, or "Settings:" and
    /// a group of Settings.</summary>
    public sealed record Item(string Title, string Text, string Button, string Target);

    /// <summary>The lines per version, by major.minor (a patch shows its version's lines). Texts in English, translated when shown.</summary>
    static readonly Dictionary<string, Item[]> Lines = new()
    {
        ["1.2"] =
        [
            new(Loc.Key("Network test"), Loc.Key("Check your phone connection, routing, DNS and Steam. Find out what to fix first."), Loc.Key("Open Network test"), "NetworkTest"),
            new(Loc.Key("Steam cleanup"), Loc.Key("Find Steam cache files, logs and crash dumps, and move them to the Recycle Bin."), Loc.Key("Open Steam cleanup"), "Cleanup"),
            new(Loc.Key("Crosshairs"), Loc.Key("Save named crosshairs and put one on any of your accounts."), Loc.Key("Open Crosshairs"), "Crosshairs"),
            new(Loc.Key("Idle and Achievements"), Loc.Key("Count Steam playtime hours, and unlock or reset achievements."), Loc.Key("Open Idle"), "Idle"),
            new(Loc.Key("Backup"), Loc.Key("Save your settings, servers and configs in one ZIP file."), Loc.Key("Open Backup"), "Settings:Backup and restore"),
        ],
    };

    /// <summary>The lines for <paramref name="version"/> (none when it has no list).</summary>
    public static Item[] For(string version)
    {
        var key = MajorMinor(version);
        return key != null && Lines.TryGetValue(key, out var items) ? items : [];
    }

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
