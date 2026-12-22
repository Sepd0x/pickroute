using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace SRT.Core;

// ------------------------------------------------------------ CS2 config of each account (Steam/userdata/<id32>/730)

/// <summary>A file of CS2's per-account config.</summary>
public enum CfgPart { Keys, Convars, Video, Machine }

/// <summary>The text of each part (null = the account doesn't have it).</summary>
public sealed class CfgSet
{
    public Dictionary<CfgPart, string> Files { get; } = new();
    public string Get(CfgPart p) => Files.TryGetValue(p, out var t) ? t : null;
    public bool Empty => Files.Count == 0;
    /// <summary>M2 (1.1.2): the account's files are there but couldn't be read (one in use or locked): empty, but not "no config".</summary>
    public bool ReadFailed { get; set; }
}

/// <summary>The sync modes, as saved in settings.json (ConfigMode) and as the Tags of the Sync choices on the Configs page.</summary>
public static class CfgMode
{
    public const string Off = "off", Main = "main", Previous = "previous", Latest = "latest";
    public static readonly IReadOnlyList<string> All = new[] { Off, Main, Previous, Latest };
}

/// <summary>
/// Why a copy was made, as saved in the queue and the backups (CfgJob.Reason, CfgBackup.Reason). New, Login and Cs2 touch one account;
/// Manual (Sync now) and Closed (CS2 closed, Latest change wins only) every account; Copy is the player's own Copy; Restore and
/// Queued only name a backup or a report.
/// </summary>
public static class CfgTrigger
{
    public const string New = "new", Login = "login", Cs2 = "cs2", Closed = "closed", Manual = "manual", Copy = "copy", Restore = "restore", Queued = "queued";
    /// <summary>A crosshair code put on accounts (<see cref="CfgJob.Crosshair"/>): asked for by the player, like Copy.</summary>
    public const string Crosshair = "crosshair";
    /// <summary>CS2's max ping set from the Regions page (<see cref="CfgJob.MaxPing"/>): asked for by the player, like Copy.</summary>
    public const string MaxPing = "maxping";
    /// <summary>A pro player's crosshair and viewmodel put on an account (<see cref="CfgJob.Pro"/>): picked by the player, or at random
    /// for a new account with Configs' switch on. Kept in the queue like a crosshair.</summary>
    public const string Pro = "pro";

    /// <summary>The player asked for it: it stays in the queue when the sync is turned off, and goes in after CS2 closes.</summary>
    public static bool Asked(string reason) => reason is Copy or Manual or Crosshair or MaxPing or Pro;

    /// <summary>A copy the app's sync makes (not one the player asked for on one account): it never changes or spreads a pro look.</summary>
    public static bool IsSync(string reason) => reason is New or Login or Cs2 or Closed or Manual;

    /// <summary>A copy the sync makes by itself (not Sync now).</summary>
    public static bool Automatic(string reason) => IsSync(reason) && reason != Manual;
}

/// <summary>A copy to do: from an account or a snapshot, to one account. Waits in the queue while CS2 is open.</summary>
public sealed class CfgJob
{
    public string SourceId { get; set; }
    public string Snapshot { get; set; }
    public string Target { get; set; }
    /// <summary>A crosshair share code to put in the target's own settings, instead of a source (category "crosshair" only).</summary>
    public string Crosshair { get; set; }
    /// <summary>The name it has in the crosshair library, for the backups and the Log (null for a code pasted as it is).</summary>
    public string CrosshairName { get; set; }
    /// <summary>CS2's max ping (mm_dedicated_search_maxping) to put in the target's own machine settings, instead of a source (category "hud" only).</summary>
    public int? MaxPing { get; set; }
    /// <summary>The regions blocked the max ping was worked out for (the Regions page's key): another set makes it stale in the queue.</summary>
    public string MaxPingFor { get; set; }
    /// <summary>A pro player (<see cref="ProLook"/>, by name) whose crosshair and viewmodel go in the target's own settings, instead of a source.</summary>
    public string Pro { get; set; }
    /// <summary>
    /// The max ping the account's file had as the job went to the queue: a different one when CS2 closes was set in CS2 after the
    /// click, and that choice is left as it is.
    /// </summary>
    public int? MaxPingWas { get; set; }
    /// <summary>
    /// The account's own max ping going back (Play in's Back to how it was): the player's value, not one worked out for some regions,
    /// so it never goes stale in the queue.
    /// </summary>
    public bool MaxPingRestore { get; set; }
    public List<string> Categories { get; set; } = new();
    public string Reason { get; set; }
    public DateTime At { get; set; }
    /// <summary>
    /// When it went to the queue, the target had a config of its own (false: none yet, or only what the CS2 open then wrote for a
    /// new account). Without one, what CS2 saves in game after that is its first-run config, not a choice to keep. Null: queued by an
    /// older version (the old rule).
    /// </summary>
    public bool? TargetHadConfig { get; set; }
}

public sealed class CfgState
{
    /// <summary>Accounts already seen: one that isn't here is new and gets the config once.</summary>
    public List<string> Known { get; set; }
    /// <summary>SteamID64 -> part -> SHA-1 of what the app wrote last. A file that still has it was not changed in game.</summary>
    public Dictionary<string, Dictionary<string, string>> Written { get; set; } = new();
    public List<CfgJob> Pending { get; set; } = new();
    /// <summary>SteamID64 -> the mark of a copy to it that hasn't finished: written before its first file, gone with the last (null: none).
    /// An account still here after the app closed has only half of the copy.</summary>
    [System.Text.Json.Serialization.JsonConverter(typeof(CfgCut.Json))]
    public Dictionary<string, CfgCut> Cut { get; set; }
    public string LastSyncId { get; set; }
    public DateTime? LastSyncAt { get; set; }
    public string LastResult { get; set; }
    /// <summary>The last result as data (when, why, copied/same/waiting/not changed), so its line follows the app's language;
    /// LastResult stays for a state saved by an older version.</summary>
    public DateTime? LastAt { get; set; }
    public string LastWhy { get; set; }
    public int[] LastCounts { get; set; }
}

public sealed class CfgBackup
{
    public string SteamId { get; set; }
    public DateTime At { get; set; }
    public string Reason { get; set; }
    public string From { get; set; }
    public string SyncId { get; set; }
    /// <summary>Paths under 730 that were saved here.</summary>
    public List<string> Files { get; set; } = new();
    /// <summary>Paths under 730 that didn't exist before: an undo removes them.</summary>
    public List<string> Created { get; set; } = new();
    [System.Text.Json.Serialization.JsonIgnore] public string Dir { get; set; }
    /// <summary>The oldest backup of the account: its config from before the app first changed it. Never pruned.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool Original { get; set; }
}

public sealed class CfgSnapshot
{
    public string Name { get; set; }
    public DateTime Created { get; set; }
    public string From { get; set; }            // local only: never in an exported .zip
    public List<string> Parts { get; set; } = new();
    [System.Text.Json.Serialization.JsonIgnore] public string Dir { get; set; }
}

public enum CfgOutcome { Copied, Same, Queued, Skipped, Failed }

public sealed record CfgResult(CfgOutcome Outcome, string Target, List<string> Categories, string Detail = null);

/// <summary>One setting that differs between two configs.</summary>
public sealed record CfgDiff(string Category, string Key, string Label, string A, string B);

/// <summary>
/// The crosshair, read from the user convars (null fields = not in the file, CS2's default applies).
/// <paramref name="Pixels"/>: CS2's newer crosshair (style 7), whose length, gap and thickness are pixels at <paramref name="ScreenHeight"/>.
/// </summary>
public sealed record Crosshair(double? Style, double? Size, double? Gap, double? Thickness, bool? Dot, bool? Outline, double? OutlineThickness, int Color, byte R, byte G, byte B, byte Alpha, bool? TStyle,
    bool Pixels = false, double? ScreenHeight = null, int OutlineMode = 0, byte OutlineR = 0, byte OutlineG = 0, byte OutlineB = 0, byte OutlineA = 255);

/// <summary>
/// What CS2 draws, in whole screen pixels: bar length, gap from the center to each bar, thickness (also the dot's size), whether the
/// bars show (not with Dot Only), the dot, T style (no top bar), the outline (0 off, 1 all round, 2 only the top and left sides) and its width.
/// </summary>
public sealed record CrosshairPx(int Length, int Gap, int Thickness, bool Lines, bool Dot, bool T, int Outline, int OutlineWidth);

/// <summary>
/// CS2 writes its config files without escapes: a bind on the \ key is saved as "\" (seen on a real keys file). The Steam dialect
/// would read that as an escaped quote, so these files use <see cref="KeyValues.Cs2"/>, exactly as CS2 writes them.
/// </summary>
public static class Vcfg
{
    public static VdfNode Parse(string text) => KeyValues.Cs2.Parse(text);

    /// <summary>The same layout CS2 writes (tabs, LF; the caller picks the line endings). Throws on a quote, which this format can't hold.</summary>
    public static string Write(VdfNode n) => KeyValues.Cs2.Write(n);

    /// <summary>True if writing the parsed file gives back the same tokens (nothing bare, nothing lost).</summary>
    public static bool RoundTrips(string text) => KeyValues.Cs2.RoundTrips(text);
}

public static partial class Cs2Config
{
    /// <summary>Which file each category lives in, in the order shown. Crosshair and game share the user convars and are merged key by key.</summary>
    static readonly (string Category, CfgPart Part)[] Map =
    {
        ("binds", CfgPart.Keys), ("crosshair", CfgPart.Convars), ("game", CfgPart.Convars), ("video", CfgPart.Video), ("hud", CfgPart.Machine),
    };

    /// <summary>What can be copied, in the order shown.</summary>
    public static readonly string[] Categories = Map.Select(m => m.Category).ToArray();

    /// <param name="en">The English, for the Log (the Log stays in English).</param>
    public static string CategoryName(string c, bool en = false) => c switch
    {
        "binds" => Tr("binds", en), "crosshair" => Tr("crosshair", en), "game" => Tr("game settings", en), "video" => Tr("video", en), "hud" => Tr("HUD, radar and audio", en), _ => c,
    };

    static string Tr(string s, bool en) => en ? s : Loc.T(s);

    public static string CategoryList(IEnumerable<string> cats, bool en = false)
    {
        // In a sentence with others, "HUD, radar and audio" would read as three more items.
        var c = cats.ToList();
        var l = c.Select(x => x == "hud" && c.Count > 1 ? Tr("HUD/radar/audio", en) : CategoryName(x, en)).ToList();
        return l.Count switch { 0 => Tr("nothing", en), 1 => l[0], _ => string.Join(", ", l.Take(l.Count - 1)) + (en ? " and " : " " + Loc.T("and") + " ") + l[^1] };
    }

    /// <summary>Steam's userdata folder id (SteamID64 minus the base), or null.</summary>
    public static string Id32(string steamId64) => SteamIds.Id32(steamId64);

    /// <summary>Under 730: the file CS2 reads, its "last sent to the cloud" twin and the Steam Cloud copy (null when not clouded).</summary>
    public static (string Local, string LastClouded, string Remote) PathsOf(CfgPart p) => p switch
    {
        CfgPart.Keys => (@"local\cfg\cs2_user_keys_0_slot0.vcfg", @"local\cfg\cs2_user_keys_0_slot0.vcfg_lastclouded", @"remote\cs2_user_keys.vcfg"),
        CfgPart.Convars => (@"local\cfg\cs2_user_convars_0_slot0.vcfg", @"local\cfg\cs2_user_convars_0_slot0.vcfg_lastclouded", @"remote\cs2_user_convars.vcfg"),
        CfgPart.Video => (@"local\cfg\cs2_video.txt", null, null),
        _ => (@"local\cfg\cs2_machine_convars.vcfg", null, null),
    };

    /// <summary>File name inside a snapshot.</summary>
    public static string SnapshotFile(CfgPart p) => p switch
    {
        CfgPart.Keys => "keys.vcfg", CfgPart.Convars => "convars.vcfg", CfgPart.Video => "video.txt", _ => "machine.vcfg",
    };

    public static CfgPart[] PartsOf(string category) => Map.Where(m => m.Category == category).Select(m => m.Part).ToArray();

    /// <summary>The category is a whole file of its own (copied as a file); the others share theirs and are merged by key.</summary>
    public static bool WholeFile(string category) => PartsOf(category) is [var p] && Map.Count(m => m.Part == p) == 1;

    /// <summary>The category of one setting: its file's, or in the shared convars crosshair or game by the key.</summary>
    public static string CategoryOf(CfgPart part, string key) => part == CfgPart.Convars ? (IsCrosshairKey(key) ? "crosshair" : "game") : Map.First(m => m.Part == part).Category;

    /// <summary>
    /// The crosshair's keys. The scope dot's scale and colour count too: CS2 shows them in its Crosshair/Scopes settings and puts
    /// them in the crosshair share code since its update of 30 Sep 2026.
    /// </summary>
    public static bool IsCrosshairKey(string k) => k.StartsWith("cl_crosshair", StringComparison.OrdinalIgnoreCase)
        || k.Equals("crosshair", StringComparison.OrdinalIgnoreCase) || k.Equals("cl_fixedcrosshairgap", StringComparison.OrdinalIgnoreCase)
        || k.Equals("cl_ironsight_dot_scale", StringComparison.OrdinalIgnoreCase) || k.Equals("cl_ironsight_usecrosshaircolor", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The user convars the target gets: everything from the source (crosshair and game), or only one side merged into the target's file
    /// (alone when the target has none). Null if a side can't be merged without losing something (the parser doesn't keep that file exactly).
    /// </summary>
    public static string MergeConvars(string src, string dst, bool crosshair, bool game)
    {
        if (src == null) return null;
        if (crosshair && game) return src;
        if (!crosshair && !game) return dst;
        if (!Vcfg.RoundTrips(src) || (dst != null && !Vcfg.RoundTrips(dst))) return null;
        bool Mine(string k) => crosshair ? IsCrosshairKey(k) : !IsCrosshairKey(k);
        if (dst == null)
        {
            // No file on the target: CS2 uses its defaults there, so it gets only the chosen side.
            var only = Vcfg.Parse(src);
            var c = only.Child("config")?.Child("convars");
            if (c == null) return null;
            c.Items.RemoveAll(i => i.Value is string && !Mine(i.Key));
            return Crlf(Vcfg.Write(only));
        }
        var s = Vcfg.Parse(src).Child("config")?.Child("convars");
        var root = Vcfg.Parse(dst);
        var d = root.Child("config")?.Child("convars");
        if (s == null || d == null) return null;
        // A key missing in the source means CS2's default there: it goes from the target too.
        d.Items.RemoveAll(i => i.Value is string && Mine(i.Key));
        foreach (var (k, v) in s.Items) if (v is string str && Mine(k)) d.Items.Add(new(k, str));
        return Crlf(Vcfg.Write(root));
    }

    /// <summary>
    /// Video keys that belong to this PC's display, not to the player: the refresh rate and which monitor. Copied from another account
    /// they made CS2 run a 144 Hz screen at 60 Hz. The resolution stays a player setting (stretched 4:3 is a choice), so it is copied.
    /// Snapshots and exports keep the whole file, as a record; the rule applies when a copy is written to an account (Push).
    /// </summary>
    public static readonly string[] DisplayKeys = { "setting.refreshrate_numerator", "setting.refreshrate_denominator", "setting.monitor_index" };

    /// <summary>
    /// The source's cs2_video.txt with the target's own display keys (or none, so CS2 detects them, when the target has no file).
    /// A file this parser doesn't keep exactly is copied as it is.
    /// </summary>
    public static string KeepDisplay(string src, string dst)
    {
        if (src == null) return null;
        if (!Vcfg.RoundTrips(src) || (dst != null && !Vcfg.RoundTrips(dst))) return src;
        var root = Vcfg.Parse(src);
        var s = root.Items.Select(i => i.Value).OfType<VdfNode>().FirstOrDefault();
        if (s == null) return src;
        var d = dst == null ? null : Vcfg.Parse(dst).Items.Select(i => i.Value).OfType<VdfNode>().FirstOrDefault();
        foreach (var k in DisplayKeys)
        {
            if (d?.Get(k) is string v) s.Set(k, v);
            else s.Items.RemoveAll(i => i.Value is string && i.Key.Equals(k, StringComparison.OrdinalIgnoreCase));
        }
        return Crlf(Vcfg.Write(root));
    }

    /// <summary>CS2's Max Acceptable Matchmaking Ping, in the machine convars where CS2 keeps it (see MaxPing.ReadSaved).</summary>
    public const string MaxPingKey = "mm_dedicated_search_maxping";

    /// <summary>
    /// An account's cs2_machine_convars with CS2's max ping set to <paramref name="ms"/> and nothing else changed (the line added when
    /// CS2 left it out). Null when the file isn't one this parser keeps exactly, or the value isn't one CS2's setting takes.
    /// </summary>
    public static string SetMaxPing(string machine, int ms)
    {
        if (machine == null || ms < MaxPing.Cs2Lowest || ms > MaxPing.Cs2Highest || !Vcfg.RoundTrips(machine)) return null;
        var root = Vcfg.Parse(machine);
        if (root.Child("config")?.Child("convars") is not VdfNode d) return null;
        // Every line of it, not only the first: in a file edited by hand with the line twice, CS2 may take the last one
        var text = ms.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var set = false;
        for (var i = 0; i < d.Items.Count; i++)
            if (d.Items[i].Key.Equals(MaxPingKey, StringComparison.OrdinalIgnoreCase) && d.Items[i].Value is string)
            {
                d.Items[i] = new(d.Items[i].Key, text);
                set = true;
            }
        if (!set) d.Set(MaxPingKey, text);
        return Crlf(Vcfg.Write(root));
    }

    /// <summary>A bind that isn't in the file and an explicit "&lt;unbound&gt;" are the same: the key does nothing.</summary>
    public static bool Unbound(string v) => string.IsNullOrEmpty(v) || v == "<unbound>";

    /// <summary>No settings in it: missing, empty, or only spaces and zero bytes (a file CS2 was writing when it crashed or the power went).</summary>
    public static bool Blank(string text) => string.IsNullOrWhiteSpace(text?.Trim('\0'));

    public static string Crlf(string t) => t.Replace("\r\n", "\n").Replace("\n", "\r\n");
    public static string Lf(string t) => t.Replace("\r\n", "\n");
    /// <summary>Same settings, whatever the line endings.</summary>
    public static bool SameText(string a, string b) => a != null && b != null && Lf(a).TrimEnd() == Lf(b).TrimEnd();

    /// <summary>Machine convars CS2 rewrites by itself every session (cache times, last news read, menu loadout): not settings.</summary>
    static readonly string[] Volatile = { "cachedvalue_", "ui_news_last_read_link", "cl_redemption_reset_timestamp", "ui_vanitysetting_", "ui_setting_advertiseforhire_auto_last", "panorama_console_position_and_size" };
    public static bool IsVolatile(string k) => Volatile.Any(v => k.StartsWith(v, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Same settings, the one rule for a copy (nothing to write) and the Compare page (nothing to show): same text, or the same values
    /// once read (<see cref="SameValue"/>, key by key).
    /// </summary>
    public static bool SameSettings(CfgPart p, string a, string b)
    {
        if (SameText(a, b)) return true;
        if (a == null || b == null) return false;
        var fa = Flatten(a, p);
        var fb = Flatten(b, p);
        if (fa.Count == 0 || fb.Count == 0) return false;   // can't be read: compared as text only
        return fa.Keys.Union(fb.Keys, StringComparer.OrdinalIgnoreCase).All(k => SameValue(p, k, fa.GetValueOrDefault(k), fb.GetValueOrDefault(k), true));
    }

    /// <summary>
    /// One setting is the same on both sides (null = not in the file). "1.000000" and "1" are the same number, "true" and "1" the same
    /// switch (binds are commands, not numbers); a missing bind and "&lt;unbound&gt;" are the same when both files are there; what CS2 rewrites by itself in the machine
    /// file never counts.
    /// </summary>
    public static bool SameValue(CfgPart part, string key, string a, string b, bool bothFiles) =>
        string.Equals(a, b, StringComparison.Ordinal)
        || (part == CfgPart.Keys && bothFiles && Unbound(a) && Unbound(b))
        || (part != CfgPart.Keys && SameNumber(a, b))
        || (part == CfgPart.Machine && IsVolatile(key));

    /// <summary>"1.000000" (older CS2 builds) and "1" (newer) are the same value.</summary>
    static bool SameNumber(string a, string b) => NumberOf(a) is double x && NumberOf(b) is double y && x == y;

    /// <summary>A value as CS2 reads it: a number, or a switch CS2 saves as "true"/"false" where "1"/"0" was written.</summary>
    static double? NumberOf(string s) =>
        s == "true" ? 1 : s == "false" ? 0
        : s != null && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

    public static string Sha(string text) => text == null ? null : Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(Lf(text).TrimEnd())));

    // ------------------------------------------------------------ Which copies a trigger makes

    /// <summary>
    /// The copies for a sync mode. <paramref name="trigger"/>: "new" (an account appeared) and "login" (before logging in) only touch
    /// <paramref name="target"/>; "manual" (Sync now) and "closed" (CS2 closed, Latest change wins only) touch every account.
    /// Opted-out accounts and the source itself are never targets, and an opted-out account is never the source either
    /// (except the main account picked by hand).
    /// </summary>
    public static List<CfgJob> Plan(string mode, string mainId, string previousId, string latestId, string trigger, string target,
        IEnumerable<string> all, ICollection<string> optOut, IEnumerable<string> categories)
    {
        var list = new List<CfgJob>();
        var cats = categories?.Where(Categories.Contains).Distinct().ToList() ?? new();
        if (cats.Count == 0) return list;
        if (trigger == CfgTrigger.Closed && mode != CfgMode.Latest) return list;
        var source = mode switch { CfgMode.Main => mainId, CfgMode.Previous => previousId, CfgMode.Latest => latestId, _ => null };
        if (source == null) return list;
        if (mode != CfgMode.Main && optOut?.Contains(source) == true) return list;
        // Logging in to an account that isn't on the list (hidden, Show hidden > Log in) copies nothing to it: a hidden account is
        // never copied to, as Sync now and Latest change wins already leave it out
        if (trigger == CfgTrigger.Login && all != null && !all.Contains(target)) return list;
        var targets = trigger is CfgTrigger.New or CfgTrigger.Login ? new[] { target } : all ?? Enumerable.Empty<string>();
        foreach (var t in targets.Where(t => t != null).Distinct())
        {
            if (t == source || optOut?.Contains(t) == true) continue;
            list.Add(new CfgJob { SourceId = source, Target = t, Categories = cats, Reason = trigger, At = AppClock.Now });
        }
        return list;
    }

    // ------------------------------------------------------------ Compare

    static readonly Dictionary<string, string> Labels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["sensitivity"] = "Sensitivity", ["zoom_sensitivity_ratio"] = "Zoom sensitivity", ["m_yaw"] = "Mouse yaw", ["m_pitch"] = "Mouse pitch",
        ["sensitivity_y_scale"] = "Vertical sensitivity scale", ["m_rawinput"] = "Raw input",
        ["viewmodel_fov"] = "Viewmodel FOV", ["viewmodel_offset_x"] = "Viewmodel X", ["viewmodel_offset_y"] = "Viewmodel Y", ["viewmodel_offset_z"] = "Viewmodel Z",
        ["viewmodel_presetpos"] = "Viewmodel preset", ["cl_righthand"] = "Right hand", ["cl_prefer_lefthanded"] = "Left handed",
        ["cl_crosshairstyle"] = "Crosshair: style", ["cl_crosshairsize"] = "Crosshair: size", ["cl_crosshairgap"] = "Crosshair: gap",
        ["cl_crosshairthickness"] = "Crosshair: thickness", ["cl_crosshairdot"] = "Crosshair: dot", ["cl_crosshair_drawoutline"] = "Crosshair: outline",
        ["cl_crosshair_outlinethickness"] = "Crosshair: outline thickness", ["cl_crosshaircolor"] = "Crosshair: color", ["cl_crosshaircolor_r"] = "Crosshair: red",
        ["cl_crosshaircolor_g"] = "Crosshair: green", ["cl_crosshaircolor_b"] = "Crosshair: blue", ["cl_crosshairalpha"] = "Crosshair: alpha",
        ["cl_crosshairusealpha"] = "Crosshair: use alpha", ["cl_crosshair_t"] = "Crosshair: T style", ["cl_crosshair_recoil"] = "Crosshair: follows recoil",
        ["cl_crosshairgap_useweaponvalue"] = "Crosshair: gap per weapon", ["cl_crosshair_sniper_width"] = "Crosshair: sniper width",
        ["cl_crosshair_length"] = "Crosshair: length", ["cl_crosshair_gap"] = "Crosshair: gap", ["cl_crosshair_thickness"] = "Crosshair: thickness",
        ["cl_crosshaircolor_a"] = "Crosshair: alpha", ["cl_crosshairoutline_r"] = "Crosshair: outline red", ["cl_crosshairoutline_g"] = "Crosshair: outline green",
        ["cl_crosshairoutline_b"] = "Crosshair: outline blue", ["cl_crosshairoutline_a"] = "Crosshair: outline alpha", ["cl_crosshair_screen_height"] = "Crosshair: screen height",
        ["resolution"] = "Resolution", ["setting.fullscreen"] = "Fullscreen", ["setting.nowindowborder"] = "Borderless window", ["setting.aspectratiomode"] = "Aspect ratio",
        ["setting.mat_vsync"] = "V-Sync", ["setting.msaa_samples"] = "Anti-aliasing (MSAA)", ["setting.r_low_latency"] = "NVIDIA Reflex",
        ["setting.videocfg_shadow_quality"] = "Shadow quality", ["setting.videocfg_texture_detail"] = "Texture detail", ["setting.shaderquality"] = "Shader detail",
        ["setting.videocfg_particle_detail"] = "Particle detail", ["setting.videocfg_ao_detail"] = "Ambient occlusion", ["setting.videocfg_hdr_detail"] = "HDR",
        ["setting.videocfg_fsr_detail"] = "FidelityFX Super Resolution", ["setting.r_texturefilteringquality"] = "Texture filtering", ["setting.monitor_index"] = "Monitor",
        ["setting.refreshrate_numerator"] = "Refresh rate",
        ["fps_max"] = "Max FPS", ["fps_max_ui"] = "Max FPS in menus", ["r_fullscreen_gamma"] = "Brightness (gamma)", ["volume"] = "Master volume",
        ["snd_gamevolume"] = "Game volume", ["snd_gamevoicevolume"] = "Voice volume", ["snd_menumusic_volume"] = "Menu music volume",
        ["snd_roundstart_volume"] = "Round start music", ["snd_roundend_volume"] = "Round end music", ["snd_mvp_volume"] = "MVP music",
        ["snd_tensecondwarning_volume"] = "Ten second warning", ["snd_deathcamera_volume"] = "Death camera music", ["snd_mapobjective_volume"] = "Bomb and hostage music",
        ["cl_hud_color"] = "HUD color", ["hud_scaling"] = "HUD scale", ["cl_radar_scale"] = "Radar scale", ["cl_radar_rotate"] = "Radar rotates",
        ["cl_radar_always_centered"] = "Radar centered", ["cl_radar_icon_scale_min"] = "Radar icon size", ["cl_hud_radar_scale"] = "Radar HUD size",
        ["cl_showloadout"] = "Always show inventory", ["cl_teamid_overhead_mode"] = "Teammate labels", ["cl_color"] = "Teammate color",
        ["gameinstructor_enable"] = "Game instructor", ["cl_autowepswitch"] = "Auto weapon switch", ["cl_use_opens_buy_menu"] = "Use key opens buy menu",
    };

    static readonly string[] ColorNames = { "red", "green", "yellow", "blue", "cyan", "custom" };

    /// <summary>The settings that differ, in words where known (category order, then label).</summary>
    public static List<CfgDiff> Diff(CfgSet a, CfgSet b)
    {
        var list = new List<CfgDiff>();
        foreach (var part in new[] { CfgPart.Convars, CfgPart.Keys, CfgPart.Video, CfgPart.Machine })
        {
            var fa = Flatten(a?.Get(part), part);
            var fb = Flatten(b?.Get(part), part);
            if (fa == null && fb == null) continue;
            foreach (var k in (fa?.Keys ?? Enumerable.Empty<string>()).Union(fb?.Keys ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase))
            {
                string va = null, vb = null;
                fa?.TryGetValue(k, out va);
                fb?.TryGetValue(k, out vb);
                if (SameValue(part, k, va, vb, fa != null && fb != null)) continue;
                var cat = CategoryOf(part, k);
                var label = part == CfgPart.Keys ? $"Key {k}" : Labels.TryGetValue(BaseKey(k), out var l) ? l : k;
                list.Add(new CfgDiff(cat, k, label, Show(k, va, part, fa == null), Show(k, vb, part, fb == null)));
            }
        }
        var order = Categories.ToList();
        return list.OrderBy(d => order.IndexOf(d.Category)).ThenBy(d => Labels.ContainsKey(BaseKey(d.Key)) || d.Category == "binds" ? 0 : 1)
            .ThenBy(d => d.Label, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>"fps_max_ui$2" is fps_max_ui for a split-screen slot.</summary>
    static string BaseKey(string k) => k.Contains('$') ? k[..k.IndexOf('$')] : k;

    static string Show(string key, string v, CfgPart part, bool noFile)
    {
        if (noFile) return "no file";
        if (v == null) return part == CfgPart.Keys ? "unbound" : "default";
        if (part == CfgPart.Keys) return v == "<unbound>" ? "unbound" : v;
        if (v == "true") return "on";
        if (v == "false") return "off";
        if (key.Equals("cl_crosshaircolor", StringComparison.OrdinalIgnoreCase) && int.TryParse(v, out var c) && c >= 0 && c < ColorNames.Length) return ColorNames[c];
        if (key.Equals("setting.fullscreen", StringComparison.OrdinalIgnoreCase) || key.Equals("setting.nowindowborder", StringComparison.OrdinalIgnoreCase)
            || key.Equals("setting.mat_vsync", StringComparison.OrdinalIgnoreCase)) return v == "1" ? "on" : v == "0" ? "off" : v;
        return v;
    }

    /// <summary>Leaf settings of a part (the "config/convars" style wrappers left out), or null without the file.</summary>
    public static Dictionary<string, string> Flatten(string text, CfgPart part)
    {
        if (text == null) return null;
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        VdfNode root;
        try { root = Vcfg.Parse(text); } catch { return map; }
        var top = root.Items.Select(i => i.Value).OfType<VdfNode>().FirstOrDefault();
        if (top == null) return map;
        // config { convars { ... } } and config { bindings { ... } }: one level more
        if (top.Items.Count == 1 && top.Items[0].Value is VdfNode only) top = only;
        void Walk(VdfNode n, string prefix)
        {
            foreach (var (k, v) in n.Items)
            {
                var key = prefix + k;
                if (v is VdfNode c) Walk(c, key + "/");
                else map[key] = (string)v;
            }
        }
        Walk(top, "");
        if (part == CfgPart.Video && map.TryGetValue("setting.defaultres", out var w) && map.TryGetValue("setting.defaultresheight", out var h))
        {
            map.Remove("setting.defaultres");
            map.Remove("setting.defaultresheight");
            map["resolution"] = $"{w}x{h}";
        }
        // The GPU ids and the version of the file change with the PC, not with the player.
        if (part == CfgPart.Video) foreach (var k in new[] { "VendorID", "DeviceID", "Version", "Autoconfig", "setting.knowndevice" }) map.Remove(k);
        return map;
    }

    static double? Num(Dictionary<string, string> m, string k) =>
        m.TryGetValue(k, out var v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;

    static bool? Bool(Dictionary<string, string> m, string k) => m.TryGetValue(k, out var v) ? v is "true" or "1" : null;

    public static Crosshair ReadCrosshair(CfgSet s)
    {
        var m = Flatten(s?.Get(CfgPart.Convars), CfgPart.Convars);
        if (m == null || !m.Keys.Any(IsCrosshairKey)) return null;
        // CS2's newer crosshair (style 7) has its own keys, in pixels, and its own r/g/b/a colour; the old keys stay in the file, unused.
        var px = m.ContainsKey("cl_crosshair_length") || (Num(m, "cl_crosshairstyle") ?? 0) >= 7;
        var color = px ? 5 : (int)(Num(m, "cl_crosshaircolor") ?? 1);   // 5 = custom, so r/g/b are read
        byte B(string k, double def) => (byte)Math.Clamp(Num(m, k) ?? def, 0, 255);
        (byte r, byte g, byte b) = color switch
        {
            0 => ((byte)250, (byte)50, (byte)50), 1 => ((byte)50, (byte)250, (byte)50), 2 => ((byte)250, (byte)250, (byte)50),
            3 => ((byte)50, (byte)50, (byte)250), 4 => ((byte)50, (byte)250, (byte)250),
            _ => (B("cl_crosshaircolor_r", 50), B("cl_crosshaircolor_g", 250), B("cl_crosshaircolor_b", 50)),
        };
        var alpha = px ? B("cl_crosshaircolor_a", 255) : Bool(m, "cl_crosshairusealpha") == false ? (byte)255 : B("cl_crosshairalpha", 200);
        // The outline: "true"/"false" in the older files; 0, 1 (all round) or 2 (half: top and left only) since Sep 2026
        int? outline = m.TryGetValue("cl_crosshair_drawoutline", out var ov) ? ov switch { "true" => 1, "false" => 0, _ => Num(m, "cl_crosshair_drawoutline") is double d ? Math.Clamp((int)d, 0, px ? 2 : 1) : 0 } : null;
        // Without the key CS2 uses its default: on (1) in the new crosshair (cs2crosshaircode.com, boostpirate.com), off in the older one
        if (outline == null && px) outline = 1;
        return new Crosshair(Num(m, "cl_crosshairstyle"), Num(m, px ? "cl_crosshair_length" : "cl_crosshairsize"), Num(m, px ? "cl_crosshair_gap" : "cl_crosshairgap"),
            Num(m, px ? "cl_crosshair_thickness" : "cl_crosshairthickness"),
            Bool(m, "cl_crosshairdot"), outline == null ? null : outline > 0, Num(m, "cl_crosshair_outlinethickness"), color, r, g, b, alpha, Bool(m, "cl_crosshair_t"),
            px, px ? Num(m, "cl_crosshair_screen_height") : null, outline ?? 0,
            px ? B("cl_crosshairoutline_r", 0) : (byte)0, px ? B("cl_crosshairoutline_g", 0) : (byte)0, px ? B("cl_crosshairoutline_b", 0) : (byte)0, px ? B("cl_crosshairoutline_a", 255) : (byte)255);
    }

    /// <summary>
    /// The crosshair in CS2's pixels on a screen <paramref name="height"/> px high.
    /// Since CS2's update of 22-23 Sep 2026: length, gap (from the center) and thickness are pixels on a screen
    /// cl_crosshair_screen_height high, rescaled to the screen in use (720p with 2 px is 4 px at 1440p); the outline is 1 px, all
    /// round (1) or only on the top and left (2); style 6 is Dot Only, with the dot as big as the thickness.
    /// The older files: length and thickness in 1/480 of the screen height, rounded to whole pixels half to even (size 2 is 4 px at
    /// 1080p and 3 px at 768p), and the gap 4 + the value, in pixels.
    /// </summary>
    public static CrosshairPx CrosshairPixels(Crosshair c, int height = 1080)
    {
        static int Px(double v) => (int)Math.Round(v, MidpointRounding.ToEven);
        if (c.Pixels)
        {
            var k = (double)height / Math.Clamp(c.ScreenHeight ?? 1080, 240, 65535);
            var dotOnly = c.Style == 6;
            return new CrosshairPx(Px((c.Size ?? 8) * k), Px((c.Gap ?? 4) * k), Px((c.Thickness ?? 2) * k), !dotOnly, c.Dot == true || dotOnly, c.TStyle == true, c.OutlineMode, 1);
        }
        var o = height / 480.0;
        return new CrosshairPx(Px((c.Size ?? 5) * o), Px(4 + (c.Gap ?? 1)), Math.Max(1, Px((c.Thickness ?? 0.5) * o)), true, c.Dot == true, c.TStyle == true,
            c.OutlineMode, Math.Max(1, Px(c.OutlineThickness ?? 1)));
    }

    /// <summary>
    /// A custom colour as a word ("#00FF0…" was cut in the middle of the hex; the crosshair drawn next to it
    /// shows the exact colour). Grey, white and black when there's little colour, else the hue's name.
    /// </summary>
    public static string ColorWord(int? r, int? g, int? b)
    {
        if (r == null || g == null || b == null) return Loc.T("custom");
        double R = r.Value / 255.0, G = g.Value / 255.0, B = b.Value / 255.0;
        double max = Math.Max(R, Math.Max(G, B)), min = Math.Min(R, Math.Min(G, B)), l = (max + min) / 2, d = max - min;
        var s = d == 0 ? 0 : d / (1 - Math.Abs(2 * l - 1));
        if (s < 0.2 || d < 0.08) return l > 0.8 ? Loc.T("white") : l < 0.2 ? Loc.T("black") : Loc.T("grey");
        var h = max == R ? 60 * (((G - B) / d) % 6) : max == G ? 60 * ((B - R) / d + 2) : 60 * ((R - G) / d + 4);
        if (h < 0) h += 360;
        return h < 15 || h >= 345 ? Loc.T("red") : h < 40 ? Loc.T("orange") : h < 70 ? Loc.T("yellow") : h < 160 ? Loc.T("green")
            : h < 200 ? Loc.T("cyan") : h < 260 ? Loc.T("blue") : h < 290 ? Loc.T("purple") : Loc.T("pink");
    }

    /// <summary>"size 1 · gap -4 · thick 1 · cyan · dot off", or null without crosshair settings.</summary>
    public static string CrosshairSummary(CfgSet s) => CrosshairSummary(ReadCrosshair(s));

    /// <summary>The same line for a crosshair already read (a saved one on the Crosshairs page, from <see cref="CrosshairCode.Preview"/>).</summary>
    public static string CrosshairSummary(Crosshair c)
    {
        if (c == null) return null;
        string N(double? v) => v?.ToString("0.##", CultureInfo.InvariantCulture) ?? "?";
        var color = c.Color >= 0 && c.Color < ColorNames.Length - 1 ? Loc.T(ColorNames[c.Color]) : ColorWord(c.R, c.G, c.B);
        return Loc.F("{0} {1} · gap {2} · thick {3} · {4}", c.Pixels ? Loc.T("length") : Loc.T("size"), N(c.Size), N(c.Gap), N(c.Thickness), color)
            + (c.Dot == true ? " · " + Loc.T("dot") : "") + (c.Outline == true ? c.OutlineMode == 2 ? " · " + Loc.T("half outline") : " · " + Loc.T("outline") : "");
    }
}

/// <summary>
/// Copies, backups, snapshots and the queue. Every path comes in from outside, so the tests run on made-up userdata folders.
/// Never writes while cs2.exe is open (the game saves on exit and would undo the copy): the copy waits in the queue.
/// </summary>
public sealed partial class Cs2ConfigStore
{
    public string UserData { get; }
    public string Root { get; }
    public Func<bool> Cs2Running { get; set; } = () => Steam.Cs2Running;
    /// <summary>When the CS2 open now started (null: Windows won't say). A new account's file written since then is CS2's first-run config.</summary>
    public Func<DateTime?> Cs2StartedAt { get; set; } = Cs2Launch.StartedAt;
    public int KeepBackups { get; set; } = 20;
    public CfgState State { get; }

    string StatePath => Path.Combine(Root, "state.json");
    string BackupRoot => Path.Combine(Root, "backups");
    string SnapshotRoot => Path.Combine(Root, "snapshots");
    const long MaxFile = 1024 * 1024;
    /// <summary>When this run of the app opened the store: a Copy or Sync now queued before it is from an earlier run.</summary>
    readonly DateTime _opened = AppClock.Now;

    public Cs2ConfigStore(string userData, string root)
    {
        UserData = userData;
        Root = root;
        Directory.CreateDirectory(Root);
        State = Store.Load(StatePath, () => new CfgState());
        State.Written ??= new();
        State.Pending ??= new();
        FinishSnapshotSwaps();
    }

    public void SaveState() => Store.Save(StatePath, State);

    public string Dir(string steamId) => UserData != null && Cs2Config.Id32(steamId) is string id ? Path.Combine(UserData, id, "730") : null;

    public bool HasConfig(string steamId) => Dir(steamId) is string d && !Redirected(d) && Enum.GetValues<CfgPart>().Any(p => File.Exists(Path.Combine(d, Cs2Config.PathsOf(p).Local)));

    /// <summary>The account's CS2 folder (or one on the way) is a link or junction: the app neither reads nor writes it, so it isn't "no config yet".</summary>
    public bool IsLinked(string steamId) => Dir(steamId) is string d && Redirected(d);

    /// <summary>The text of a small file. With <paramref name="real"/>: null unless the open file really is there (not reached through a link).</summary>
    /// <remarks>Null too when it isn't there or is too big; a file that is there but can't be read (in use, no permission) throws: that isn't "no file".</remarks>
    static string ReadText(string path, string real = null)
    {
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > MaxFile) return null;
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (fs.Length > MaxFile || (real != null && !SamePath(FinalPath(fs.SafeFileHandle), real))) return null;
            return new StreamReader(fs, Encoding.UTF8).ReadToEnd();
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }   // gone since the check
    }

    /// <summary>
    /// A file in the app's own folder (backups, snapshots), null unless the open file really is there: users can write in that
    /// folder too, and a link there would make the admin app read any file and copy it into an account.
    /// </summary>
    /// <remarks>A file that is there but can't be read: with <paramref name="fail"/> it throws (a restore must not go half-way); otherwise it
    /// reads as missing and the Log says so once per file (snapshots are read each time Compare changes).</remarks>
    string ReadOwn(string path, bool fail = false)
    {
        try
        {
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Root));
            var rel = Path.GetRelativePath(root, Path.GetFullPath(path));
            if (rel == "." || rel.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(rel)) return null;
            using var h = OpenDir(root);
            var text = FinalPath(h) is string real ? ReadText(path, Path.Combine(real, rel)) : null;
            lock (WarnedOwn) WarnedOwn.Remove(path);
            return text;
        }
        catch (Exception ex) when (!fail)
        {
            bool first;
            lock (WarnedOwn) first = WarnedOwn.Add(path);
            if (first) Log.Warn($"Config: a saved config file ({Path.GetFileName(path)}) couldn't be read ({Why(ex)}), so it was left out.");
            return null;
        }
    }

    static readonly HashSet<string> WarnedLinked = new(), WarnedRead = new(), WarnedOwn = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Each account's files as the last <see cref="Read"/> found them (the Configs page read every account's files on each
    /// visit, 25 ms with 40 accounts, 140 ms with 150). Only the text of a read that passed every link check is kept, and it is used
    /// again only while every file has the same size and time, the app wrote no config since, and the folder is still no link
    /// (checked on every read, before this).
    /// </summary>
    readonly Dictionary<string, (string Stamp, int Writes, Dictionary<CfgPart, string> Files)> _readCache = new();

    /// <summary>Config files the app wrote or removed (any store): a read kept from before one of them is read again.</summary>
    static int _ownWrites;

    /// <summary>How many reads went to the disk (tests: a second read of files that didn't change doesn't).</summary>
    public int DiskReads => Volatile.Read(ref _diskReads);
    int _diskReads;

    /// <summary>
    /// Size and time of each of the account's files, or null when one changed in the last 2 s: the clock can give two writes close
    /// together the same time, so a file is only taken as unchanged once its time is older than that.
    /// </summary>
    static string ReadStamp(string dir730)
    {
        try
        {
            var sb = new StringBuilder();
            var recent = DateTime.UtcNow.AddSeconds(-2);
            foreach (var p in Enum.GetValues<CfgPart>())
            {
                var fi = new FileInfo(Path.Combine(dir730, Cs2Config.PathsOf(p).Local));
                if (!fi.Exists) { sb.Append("-|"); continue; }
                if (fi.LastWriteTimeUtc > recent) return null;
                sb.Append(fi.Length).Append(':').Append(fi.LastWriteTimeUtc.Ticks).Append(':').Append((int)fi.Attributes).Append('|');
            }
            return sb.ToString();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    public CfgSet Read(string steamId)
    {
        var set = new CfgSet();
        if (Dir(steamId) is not string d) return set;
        // The app runs as admin: a source folder that is a link could make it copy any file on the PC into another account.
        if (Redirected(d))
        {
            bool first;
            lock (WarnedLinked) first = WarnedLinked.Add(steamId);   // the Configs page reads off the UI thread
            if (first) Log.Warn("Config: an account's CS2 folder goes through a link or junction, so it was not read.");
            return set;   // (a copy into it is refused when it writes, with its own reason: SafeFile.SteamLinked)
        }
        // Many accounts: what an earlier read found, while no file of it changed since (see ReadStamp)
        var writes = Volatile.Read(ref _ownWrites);
        var stamp = ReadStamp(d);
        lock (_readCache)
            if (stamp != null && _readCache.TryGetValue(steamId, out var known) && known.Stamp == stamp && known.Writes == writes)
            {
                foreach (var (p, t) in known.Files) set.Files[p] = t;
                return set;
            }
        Interlocked.Increment(ref _diskReads);
        var held = new List<SafeFileHandle>();
        try
        {
            var real = Path.Combine(HoldUserData(held), Cs2Config.Id32(steamId), "730");
            foreach (var p in Enum.GetValues<CfgPart>())
            {
                var rel = Cs2Config.PathsOf(p).Local;
                if (ReadText(Path.Combine(d, rel), Path.Combine(real, rel)) is string t) set.Files[p] = t;
            }
            lock (WarnedRead) WarnedRead.Remove(steamId);   // read fine again: the next failure is logged too
            lock (_readCache)
                if (stamp != null) _readCache[steamId] = (stamp, writes, new Dictionary<CfgPart, string>(set.Files));
                else _readCache.Remove(steamId);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            lock (_readCache) _readCache.Remove(steamId);
            // A file in use or locked is not "no file": nothing is read rather than half a config (a copy from it would leave a part out).
            // Otherwise the page only says "No CS2 config" with no reason. Once per account until a read works again (pages read often).
            set.Files.Clear();
            set.ReadFailed = true;
            bool first;
            lock (WarnedRead) first = WarnedRead.Add(steamId);
            if (first) Log.Warn($"Config: an account's CS2 config couldn't be read ({Why(ex)}), so it shows as having none.");
        }
        finally { foreach (var h in held) h.Dispose(); }
        return set;
    }

    /// <summary>When the account's config was last changed in game: files that still hold what the app wrote don't count.</summary>
    public DateTime? Changed(string steamId) => Changed(steamId, null);

    /// <summary>The same, with the files' text from a <see cref="Read"/> just made (the Configs page): each file isn't read a second time for its SHA-1.</summary>
    public DateTime? Changed(string steamId, CfgSet read)
    {
        State.Written.TryGetValue(steamId, out var mine);
        return Changed(steamId, read, mine);
    }

    /// <summary>
    /// The same, with a copy of what the app wrote to this account (<see cref="CfgState.Written"/>, taken on the UI thread): the Configs
    /// page reads off it, while a copy on the UI thread may be changing that list.
    /// </summary>
    public DateTime? Changed(string steamId, CfgSet read, IReadOnlyDictionary<string, string> mine)
    {
        if (Dir(steamId) is not string d || Redirected(d)) return null;
        DateTime? best = null;
        foreach (var p in Enum.GetValues<CfgPart>())
        {
            var path = Path.Combine(d, Cs2Config.PathsOf(p).Local);
            if (!File.Exists(path)) continue;
            if (mine != null && mine.TryGetValue(p.ToString(), out var sha)
                && sha == (read != null && read.Files.TryGetValue(p, out var text) ? Cs2Config.Sha(text) : ShaNow(path))) continue;
            var t = File.GetLastWriteTime(path);
            if (best == null || t > best) best = t;
        }
        return best;
    }

    /// <summary>
    /// The SHA-1 of a config file as it is now. One that can't be read now (null) counts as changed in game, so its date is used;
    /// reading that account's config (<see cref="Read"/>) says why in the Log.
    /// </summary>
    static string ShaNow(string path)
    {
        try { return Cs2Config.Sha(ReadText(path)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Latest change wins: the account changed most recently in game (null if none was). Never one whose copy was cut short
    /// (<see cref="CutOf"/>, for a sync of <paramref name="cats"/>): it has old files of its own next to the copied ones.</summary>
    public string PickLatest(IEnumerable<string> ids, IEnumerable<string> cats = null) =>
        ids.Where(i => CutOf(i, cats) == null).Select(i => (Id: i, At: Changed(i))).Where(x => x.At != null).OrderByDescending(x => x.At).Select(x => x.Id).FirstOrDefault();

    /// <summary>The account folder (or a folder on the way) is a link or junction: the app runs as admin and only writes to real folders.</summary>
    static bool Redirected(string dir730) =>
        SafeFile.Linked(Path.GetDirectoryName(dir730), dir730, Path.Combine(dir730, "local"), Path.Combine(dir730, "local", "cfg"), Path.Combine(dir730, "remote"));

    // ------------------------------------------------------------ Links held off
    // Every user can write in Steam's userdata, and a folder there swapped for a junction between a check and the write would send
    // the admin app somewhere else. So reads check where the open file really is, and writes hold the folders open while they run.

    const string Linked = SafeFile.SteamLinked;

    /// <summary>
    /// A short reason for the Log and the toasts. .NET's own messages carry the path, and the path has userdata\&lt;id32&gt;
    /// (the account's SteamID), so those are swapped for a plain reason. The app's own messages have no path and stay.
    /// </summary>
    public static string Why(Exception ex) => !ex.Message.Contains('\\') ? ex.Message : ex switch
    {
        UnauthorizedAccessException => "no permission to write the config files",
        FileNotFoundException or DirectoryNotFoundException => "a config file or folder is missing",
        IOException => "a file is in use, try again with Steam closed",
        _ => ex.GetType().Name,
    };

    /// <summary><see cref="Why"/> for a toast or a label: the plain reasons in the app's language (the Log keeps the English).</summary>
    public static string WhyText(Exception ex) => ex.Message.Contains('\\') ? Loc.T(Why(ex)) : Loc.T(ex.Message);

    static string FinalPath(SafeFileHandle h) => SafeFile.FinalPath(h);
    static bool SamePath(string a, string b) => SafeFile.Same(a, b);
    static SafeFileHandle OpenDir(string path) => SafeFile.OpenDir(path, "can't open the Steam folder");

    /// <summary>Userdata's real path, with it and the Steam folder held. The Steam folder may be a link (moved to another drive); userdata may not.</summary>
    string HoldUserData(List<SafeFileHandle> held)
    {
        var ud = Path.TrimEndingDirectorySeparator(Path.GetFullPath(UserData));
        var steam = Path.GetDirectoryName(ud) ?? throw new IOException(Linked);
        var hs = OpenDir(steam);
        held.Add(hs);
        var hu = OpenDir(ud);
        held.Add(hu);
        var real = FinalPath(hu);
        if (FinalPath(hs) is not string rs || !SamePath(real, Path.Combine(rs, Path.GetFileName(ud)))) throw new IOException(Linked);
        return real;
    }

    /// <summary>
    /// Holds the account's 730 folder and the folders of <paramref name="rels"/> open (in <paramref name="held"/>), making the missing
    /// ones one at a time, each inside a folder already held. Throws when one is a link or junction. Returns 730's real path.
    /// </summary>
    string Pin(string steamId, IEnumerable<string> rels, List<SafeFileHandle> held)
    {
        var real = HoldUserData(held);
        var id = Cs2Config.Id32(steamId);
        var dirs = new List<string> { id, Path.Combine(id, "730") };
        foreach (var rel in rels)
        {
            var parts = (Path.GetDirectoryName(rel) ?? "").Split('\\', '/', StringSplitOptions.RemoveEmptyEntries);
            for (var i = 1; i <= parts.Length; i++)
            {
                var d = Path.Combine(new[] { id, "730" }.Concat(parts[..i]).ToArray());
                if (!dirs.Contains(d, StringComparer.OrdinalIgnoreCase)) dirs.Add(d);
            }
        }
        foreach (var d in dirs)
        {
            var path = Path.Combine(UserData, d);
            if (!Directory.Exists(path)) Directory.CreateDirectory(path);   // its parent is held, so it is made in the real folder
            var h = OpenDir(path);
            held.Add(h);
            if (!SamePath(FinalPath(h), Path.Combine(real, d))) throw new IOException(Linked);
        }
        return Path.Combine(real, id, "730");
    }

    /// <summary>The app's own folders (snapshots): the folder is resolved once, the file written by handle (SafeFile).</summary>
    static void WriteAtomic(string path, string text) => SafeFile.Write(path, new UTF8Encoding(false).GetBytes(text));

    /// <summary>
    /// Steam's userdata, which programs without admin rights can change: written by handle under 730's real path from Pin (SafeFile),
    /// so a folder emptied and turned into a link after Pin can't take the write somewhere else.
    /// </summary>
    static void WriteHeld(string real730, string rel, string text)
    {
        Interlocked.Increment(ref _ownWrites);   // before and after: a read made while it writes isn't kept as the new text
        try { SafeFile.Write(real730, rel, new UTF8Encoding(false).GetBytes(text)); }
        finally { Interlocked.Increment(ref _ownWrites); }
    }

    static bool ReadOnly(string path) => File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly);

    public CfgSet Source(CfgJob job) => job.MaxPing is int ms ? MaxPingSource(job, ms) : job.Pro != null ? ProSource(job) : job.Crosshair != null ? CrosshairSource(job)
        : job.Snapshot != null ? ReadSnapshot(job.Snapshot) : Read(job.SourceId);

    /// <summary>
    /// The pro an account was given (SteamID64 -> the player's name, null: none), from the app's settings. The mark only counts while
    /// the account's crosshair is still that pro's (<see cref="HasProLook"/>): changed in game, by a Copy or a restore, the account
    /// follows the sync as before, and the mark counts again if the pro's crosshair comes back (an Undo).
    /// </summary>
    public Func<string, string> ProOf { get; set; } = _ => null;

    /// <summary>The main account in "From a main account" (null in the other modes): it passes its look on even with a pro's.</summary>
    public Func<string> MainId { get; set; } = () => null;

    /// <summary>The account has the pro's look it was given: the mark, and that pro's crosshair in <paramref name="convars"/>.</summary>
    public bool HasProLook(string steamId, string convars) =>
        steamId != null && ProOf(steamId) is string nick && ProLook.Find(nick) is ProPlayer p && ProLook.HasCrosshairOf(convars, p);

    /// <summary>
    /// For a pro player's look: the target's own game settings file with the crosshair and viewmodel put in, or a file with only them
    /// when it has none (a new account that never opened CS2), so <see cref="Push"/> does what a Copy does (backup, the queue, Undo).
    /// </summary>
    CfgSet ProSource(CfgJob job)
    {
        var set = new CfgSet();
        if (ProLook.Find(job.Pro) is not ProPlayer p) throw new InvalidDataException("that pro player isn't in this version's list");
        var mine = Read(job.Target).Get(CfgPart.Convars);
        // a file that is there but wasn't read (too big) is not "no file": a new one with only the look would replace it whole
        if (mine == null && ConvarsOnDisk(job.Target)) throw new InvalidDataException("its game settings file couldn't be read, so it was left as it is");
        set.Files[CfgPart.Convars] = ProLook.Apply(mine, p) ?? throw new InvalidDataException("its game settings file has content this version can't change");
        return set;
    }

    /// <summary>
    /// Puts a pro player's crosshair and viewmodel on each account, as a Copy: a backup first, only those keys change, and while CS2
    /// is open each one waits in the queue. Also on accounts with no CS2 settings file yet. One sync id for all, so Undo takes them back.
    /// </summary>
    public List<CfgResult> ApplyPro(ProPlayer p, IEnumerable<string> targets, string syncId)
    {
        var results = new List<CfgResult>();
        foreach (var t in targets.Where(t => t != null).Distinct())
        {
            var job = new CfgJob { Target = t, Pro = p.Nick, Categories = new() { "crosshair", "game" }, Reason = CfgTrigger.Pro, At = AppClock.Now };
            try { results.Add(Push(job, syncId, ProLabel(job))); }
            catch (Exception ex) { results.Add(new CfgResult(CfgOutcome.Failed, t, job.Categories, Why(ex))); }
        }
        return results;
    }

    /// <summary>"pro player ZywOo": what a backup says it came from (the Log stays in English).</summary>
    public static string ProLabel(CfgJob j) => $"pro player {j.Pro}";

    /// <summary>
    /// The account has a crosshair of its own: its game settings file has crosshair keys. A file CS2 wrote since the CS2 open now
    /// started is a new account's first-run config, not a choice (as <see cref="HadOwnConfig"/>); one that can't be read counts as one.
    /// </summary>
    public bool HasOwnCrosshair(string steamId)
    {
        if (Dir(steamId) is not string d || Redirected(d)) return true;
        var path = Path.Combine(d, Cs2Config.PathsOf(CfgPart.Convars).Local);
        try
        {
            if (!File.Exists(path)) return false;
            if (Cs2Running() && Cs2StartedAt() is DateTime s && File.GetLastWriteTime(path) >= s) return false;
            var set = Read(steamId);
            // there but not read (too big, or not the account's own file): counts as its own, never replaced
            return set.ReadFailed || set.Get(CfgPart.Convars) == null || Cs2Config.ReadCrosshair(set) != null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
    }

    /// <summary>The account's user convars file is on disk (whether or not it could be read).</summary>
    bool ConvarsOnDisk(string steamId)
    {
        try { return Dir(steamId) is string d && File.Exists(Path.Combine(d, Cs2Config.PathsOf(CfgPart.Convars).Local)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
    }

    /// <summary>
    /// For CS2's max ping: the target's own machine settings with that one line changed, so <see cref="Push"/> does what a Copy does
    /// (backup, the queue while CS2 is open, Undo). Empty when the target has no such file yet (CS2 makes it the first time it runs);
    /// throws when the file can't be changed without losing something.
    /// </summary>
    CfgSet MaxPingSource(CfgJob job, int ms)
    {
        var set = new CfgSet();
        // CS2's own 25 to 350, what the Regions button writes: a queue in a state.json changed by hand could hold 999 or 3
        if (ms < MaxPing.Cs2Lowest || ms > MaxPing.Cs2Highest) throw new InvalidDataException($"that max ping is outside what CS2 takes ({MaxPing.Cs2Lowest} to {MaxPing.Cs2Highest})");
        if (Read(job.Target).Get(CfgPart.Machine) is not string mine) return set;
        set.Files[CfgPart.Machine] = Cs2Config.SetMaxPing(mine, ms) ?? throw new InvalidDataException("its machine settings file has content this version can't change");
        return set;
    }

    /// <summary>
    /// Sets CS2's max ping on each account, as the Regions page asks: a backup first, only that line changes, and while CS2 is open
    /// each one waits in the queue (CS2 saves its settings as it closes and would put the old value back). One sync id for all, so
    /// Undo last sync takes them all back.
    /// </summary>
    public List<CfgResult> ApplyMaxPing(int ms, IEnumerable<string> targets, string syncId, string forRegions = null, bool restore = false)
    {
        var results = new List<CfgResult>();
        foreach (var t in targets.Where(t => t != null).Distinct())
        {
            var job = new CfgJob { Target = t, MaxPing = ms, MaxPingFor = forRegions, MaxPingRestore = restore, Categories = new() { "hud" }, Reason = CfgTrigger.MaxPing, At = AppClock.Now };
            try { results.Add(Push(job, syncId, $"max ping {ms}")); }
            catch (Exception ex) { results.Add(new CfgResult(CfgOutcome.Failed, t, job.Categories, Why(ex))); }
        }
        return results;
    }

    /// <summary>The max ping in the account's machine settings now (CS2's default when the line isn't there; null: no file or unreadable).</summary>
    int? SavedMaxPing(string steamId)
    {
        try { return Read(steamId).Get(CfgPart.Machine) is string m ? MaxPing.ReadSaved(m, null) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The max ping waiting in the queue for CS2 to close (null: none).</summary>
    public int? QueuedMaxPing => State.Pending.LastOrDefault(j => j.MaxPing != null)?.MaxPing;

    /// <summary>Takes the max ping out of the queue (its Undo before CS2 closed). Returns how many accounts it was for.</summary>
    public int DropQueuedMaxPing() => DropQueuedMaxPing(_ => true);

    /// <summary>Takes out the queued max pings <paramref name="which"/> picks (stale ones: the regions or their pings changed). How many.</summary>
    public int DropQueuedMaxPing(Func<CfgJob, bool> which)
    {
        var n = State.Pending.RemoveAll(j => j.MaxPing != null && which(j));
        if (n > 0) SaveState();
        return n;
    }

    /// <summary>
    /// For a crosshair code: the target's own game settings file with the crosshair put in, so <see cref="Push"/> does what a Copy
    /// of the crosshair does (backup, the Steam Cloud twins, the queue while CS2 is open, Undo). Empty when the target has no such
    /// file yet; throws when the code isn't one or the file can't be changed without losing something.
    /// </summary>
    CfgSet CrosshairSource(CfgJob job)
    {
        var set = new CfgSet();
        if (!CrosshairCode.TryDecode(job.Crosshair, out var x)) throw new InvalidDataException("not a crosshair code");
        if (Read(job.Target).Get(CfgPart.Convars) is not string mine) return set;
        set.Files[CfgPart.Convars] = CrosshairCode.Apply(mine, x) ?? throw new InvalidDataException("its game settings file has content this version can't change");
        return set;
    }

    /// <summary>
    /// Puts a crosshair code on each account, as a Copy of the crosshair: a backup first, only the crosshair keys change, and while CS2
    /// is open each one waits in the queue. One sync id for all, so Undo last sync takes them all back.
    /// </summary>
    public List<CfgResult> ApplyCrosshair(string code, IEnumerable<string> targets, string syncId, string name = null, Func<CfgJob, string> label = null)
    {
        var results = new List<CfgResult>();
        foreach (var t in targets.Where(t => t != null).Distinct())
        {
            var job = new CfgJob { Target = t, Crosshair = code?.Trim(), CrosshairName = name, Categories = new() { "crosshair" }, Reason = CfgTrigger.Crosshair, At = AppClock.Now };
            try { results.Add(Push(job, syncId, (label ?? CrosshairLabel)(job))); }
            catch (Exception ex) { results.Add(new CfgResult(CfgOutcome.Failed, t, job.Categories, Why(ex))); }
        }
        return results;
    }

    /// <summary>"crosshair Main" or "crosshair code CS...": what a backup says it came from (the Log stays in English).</summary>
    public static string CrosshairLabel(CfgJob j) => j.CrosshairName != null ? $"crosshair {j.CrosshairName}" : $"crosshair code {j.Crosshair}";

    /// <summary>Runs one copy: backup of what changes, then the new files. With CS2 open it goes to the queue instead.</summary>
    public CfgResult Push(CfgJob job, string syncId, string fromLabel = null)
    {
        var cats = job.Categories.Where(Cs2Config.Categories.Contains).Distinct().ToList();
        if (Cs2Running())
        {
            State.Pending.RemoveAll(j => j.Target == job.Target && QueueReplaces(job, j));   // the newest copy of a kind replaces the older one
            if (job.At == default) job.At = AppClock.Now;            // when it was decided: a change in game after that wins (FlushPending)
            job.TargetHadConfig ??= HadOwnConfig(job);
            if (job.MaxPing != null) job.MaxPingWas ??= SavedMaxPing(job.Target);
            State.Pending.Add(job);
            SaveState();
            return new CfgResult(CfgOutcome.Queued, job.Target, cats, "CS2 is open");
        }
        var dir = Dir(job.Target);
        if (dir == null) return new CfgResult(CfgOutcome.Failed, job.Target, cats, "no Steam userdata folder");
        // An account whose copy was cut short (CfgCut): the sync never copies from it, and in Latest change wins it doesn't write over what
        // was changed in game there since. A Copy the player asked for does both, and settles it
        if (CfgTrigger.IsSync(job.Reason))
        {
            if (CutOf(job.SourceId, cats) != null)
                return new CfgResult(CfgOutcome.Skipped, job.Target, cats, "a copy to the account it copies from was cut short, so that one has only part of it. Use Copy to pick the config to keep");
            if (Mode() == CfgMode.Latest && CutOf(job.Target, cats) is CfgCut half && (half.Damaged || ChangedAfterCut(job.Target, half, cats)))
                return new CfgResult(CfgOutcome.Skipped, job.Target, cats, (half.Damaged ? "a copy to it was cut short, and the note of what was copied can't be read"
                    : "it changed in CS2 after a copy to it was cut short") + ". Use Copy to pick the config to keep");
        }
        // Set by hand in CS2 after the click (the file has neither what it had then nor ours): the player's newer choice stays
        if (job.MaxPing is int want && job.MaxPingWas is int was && SavedMaxPing(job.Target) is int now && now != was && now != want)
            return new CfgResult(CfgOutcome.Skipped, job.Target, cats, $"its max ping was changed in CS2 to {now} after it was queued, so it was left");
        var src = Source(job);
        if (src.Empty) return new CfgResult(CfgOutcome.Skipped, job.Target, cats, job.MaxPing != null ? "it has no machine settings file yet (open CS2 once with it)"
            : job.Crosshair != null ? "it has no game settings file yet (open CS2 once with it)" : "the source has no CS2 config yet");
        // A part the source doesn't have (a snapshot with some files only, an account that never saved its video) isn't "the same".
        // A file left empty (0 bytes or zeros, after a CS2 crash or a power cut) is no config either: copied, it reset the others'
        var missing = cats.Where(c => Cs2Config.PartsOf(c).All(p => Cs2Config.Blank(src.Get(p)))).ToList();
        if (missing.Count > 0 && missing.Count == cats.Count) return new CfgResult(CfgOutcome.Skipped, job.Target, cats, $"the source has no {Cs2Config.CategoryList(missing, en: true)}");
        if (missing.Count > 0) Log.Info($"Config: the source has no {Cs2Config.CategoryList(missing, en: true)}, so that part was left out.");

        // What each file becomes (path under 730 -> text)
        var plan = new Dictionary<string, string>();
        var done = new List<string>();
        var clouded = File.Exists(Path.Combine(dir, "remotecache.vdf"));   // Steam already syncs this account's cloud files on this PC
        var current = Read(job.Target);
        // M2 (1.1.2): a target that couldn't be read is not an empty one. Copy only the crosshair (or game) merges into what it has: with
        // nothing read, the merge wrote the crosshair alone and the rest of its settings (sensitivity, viewmodel...) were gone
        if (current.ReadFailed) return new CfgResult(CfgOutcome.Failed, job.Target, cats, "its CS2 config couldn't be read (a file in use or locked), so nothing was written");
        CfgResult skipped = null;   // why nothing was written, when it isn't "already the same"
        // The parts this copy brings whole from an account or a snapshot (a mark left by a copy cut short loses them): never the ones where
        // it only puts something in the target's own file (a crosshair, a pro's look, the max ping), which don't bring what was missing
        HashSet<CfgPart> whole = new(), locked = new();
        var ownEdit = job.Crosshair != null || job.Pro != null || job.MaxPing != null;
        var asked = job.Reason == CfgTrigger.Copy && !ownEdit;
        bool Put(CfgPart p, string text)
        {
            if (Cs2Config.Blank(text)) return false;
            var (local, last, remote) = Cs2Config.PathsOf(p);
            // Only when the file CS2 reads changes: then its cloud twins follow, as CS2 does when it saves.
            // The max ping line twice with two values is never "the same": the page reads one and the comparison the other
            if (Cs2Config.SameSettings(p, text, current.Get(p)) && !(job.MaxPing != null && p == CfgPart.Machine && MaxPing.Conflicting(current.Get(p))))
            {
                if (!ownEdit && Whole(p, cats)) whole.Add(p);
                return false;
            }
            // A file marked read-only is the player's choice (so CS2 keeps it): it stays, the other files still sync.
            if (new[] { local, last, remote }.FirstOrDefault(r => r != null && ReadOnly(Path.Combine(dir, r))) is string ro)
            {
                Log.Warn($"Config: {Path.GetFileName(ro)} is read-only, so it was left as it is.");
                skipped = new CfgResult(CfgOutcome.Skipped, job.Target, cats, $"{Path.GetFileName(ro)} is read-only");
                // A Copy the player asked for settles a mark all the same: the file stays because they set it so
                if (asked && Whole(p, cats) && State.Cut?.GetValueOrDefault(job.Target) is { Damaged: false }) { whole.Add(p); locked.Add(p); }
                return false;
            }
            plan[local] = Cs2Config.Crlf(text);
            if (last != null && (clouded || File.Exists(Path.Combine(dir, last)))) plan[last] = Cs2Config.Crlf(text);
            if (remote != null && clouded) plan[remote] = Cs2Config.Lf(text);
            if (!ownEdit && Whole(p, cats)) whole.Add(p);
            return true;
        }
        foreach (var c in cats.Where(Cs2Config.WholeFile))
            foreach (var p in Cs2Config.PartsOf(c))
                if (Put(p, p == CfgPart.Video ? Cs2Config.KeepDisplay(src.Get(p), current.Get(p)) : src.Get(p))) done.Add(c);   // the display stays this PC's
        bool cross = cats.Contains("crosshair"), game = cats.Contains("game");
        if ((cross || game) && src.Get(CfgPart.Convars) is string conv)
        {
            var merged = Cs2Config.MergeConvars(conv, current.Get(CfgPart.Convars), cross, game);
            // An account with a pro look keeps its crosshair and viewmodel through a sync, and never passes them on (Latest change
            // wins, the previous account); the main account picked by hand still does: a pro put on it is the look the others copy
            if (merged != null && CfgTrigger.IsSync(job.Reason) && (HasProLook(job.Target, current.Get(CfgPart.Convars))
                    || (job.SourceId != null && job.SourceId != MainId() && HasProLook(job.SourceId, conv))))
                merged = ProLook.KeepLook(merged, current.Get(CfgPart.Convars));
            if (merged == null)
            {
                Log.Warn("Config: the game settings file has content this version can't merge, so only whole files were copied.");
                skipped = new CfgResult(CfgOutcome.Failed, job.Target, cats, "its game settings file can't be merged, so the crosshair and game settings were not copied");
            }
            else if (Put(CfgPart.Convars, merged))
            {
                if (cross) done.Add("crosshair");
                if (game) done.Add("game");
            }
        }
        // A mark of a copy cut short (on the target, or on the account a Copy was asked from) loses the parts that are done now
        var none = new Dictionary<CfgPart, string>();
        var all = asked && (Ticked() ?? Cs2Config.Categories).All(cats.Contains);
        Dictionary<CfgPart, string> had = null;
        void Finish(IReadOnlyDictionary<CfgPart, string> wrote)
        {
            had ??= Shas(job.Target, current);
            // The crosshair alone leaves the file's other settings as they were: a change there is the player's, also when the crosshair was the same
            var full = whole.Where(p => !locked.Contains(p) && Cs2Config.Categories.Where(c => Cs2Config.PartsOf(c).Contains(p)).All(cats.Contains)).ToList();
            FinishCut(job.Target, current, had, wrote, whole, full, all);
        }
        void SaveFinished(Action finish)
        {
            var kept = new Dictionary<string, CfgCut>(State.Cut);
            finish();
            try { SaveState(); }
            catch { State.Cut = kept; throw; }
        }
        // The account a Copy was asked from: the player picked its config, so its mark goes too, once this copy is in
        void FinishSource()
        {
            if (!asked || job.SourceId == null || State.Cut?.ContainsKey(job.SourceId) != true) return;
            var parts = Enum.GetValues<CfgPart>().Where(p => Whole(p, cats) && !Cs2Config.Blank(src.Get(p))).ToList();
            try
            {
                MatchTwins(job.SourceId, src, Leaving(job.SourceId, parts, all), job.Reason);
                SaveFinished(() => FinishCut(job.SourceId, src, Shas(job.SourceId, src), none, parts, Array.Empty<CfgPart>(), all));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn($"Config: the account it was copied from still counts as half copied ({Why(ex)}). Copy from it again.");
            }
        }
        // The parts already the same: their cloud copies can still be from before the copy that was cut short
        MatchTwins(job.Target, current, Leaving(job.Target, whole, all).Where(p => !plan.ContainsKey(Cs2Config.PathsOf(p).Local)).ToList(), job.Reason);
        if (plan.Count == 0)
        {
            if ((skipped == null || locked.Count > 0) && State.Cut?.ContainsKey(job.Target) == true) SaveFinished(() => Finish(none));
            if (skipped != null) return skipped;
            FinishSource();
            return new CfgResult(CfgOutcome.Same, job.Target, cats);
        }
        if (Redirected(dir)) return new CfgResult(CfgOutcome.Failed, job.Target, cats, Linked);

        var held = new List<SafeFileHandle>();
        try
        {
            string real;
            try { real = Pin(job.Target, plan.Keys, held); }
            catch (IOException ex) { return new CfgResult(CfgOutcome.Failed, job.Target, cats, Why(ex)); }
            Backup(job.Target, dir, plan.Keys, job.Reason, fromLabel, syncId, real);
            // Marked on the disk before the first file: if the app closes half-way, this account is known to have only part of the copy
            var before = State.Cut?.GetValueOrDefault(job.Target);
            had = Shas(job.Target, current);
            var writes = Enum.GetValues<CfgPart>().Where(p => plan.ContainsKey(Cs2Config.PathsOf(p).Local)).ToDictionary(p => p, p => Cs2Config.SettingsSha(p, plan[Cs2Config.PathsOf(p).Local]));
            // Not for a crosshair, a pro's look or the max ping on an account without a mark: they change one file, which ends old or new and never
            // half, and the account can hold the player's newest change (it has to stay the one Latest change wins copies from)
            try { if (!ownEdit || before != null) SaveCut(job.Target, before?.Damaged == true ? before : CfgCut.Starting(before, had, writes, whole)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new CfgResult(CfgOutcome.Failed, job.Target, cats, "the app couldn't save its note of this copy (state.json), so nothing was written");
            }
            var wrote = new List<string>();
            try { foreach (var (rel, text) in plan) { WriteHeld(real, rel, text); wrote.Add(rel); } }
            finally
            {
                // Also after a write that failed half-way: what did go in is the app's, and Undo can take it back.
                if (!State.Written.TryGetValue(job.Target, out var mine)) State.Written[job.Target] = mine = new();
                foreach (var p in Enum.GetValues<CfgPart>())
                    if (wrote.Contains(Cs2Config.PathsOf(p).Local)) mine[p.ToString()] = Cs2Config.Sha(plan[Cs2Config.PathsOf(p).Local]);
                State.LastSyncId = syncId;
                State.LastSyncAt = AppClock.Now;
                // Every file is in, or none: this copy left nothing half done. A write that failed between two leaves the mark
                var marks = State.Cut == null ? null : new Dictionary<string, CfgCut>(State.Cut);
                if (wrote.Count == 0 || wrote.Count == plan.Count) SetCut(job.Target, before);
                if (wrote.Count == plan.Count) Finish(writes);
                try { SaveState(); }
                catch { State.Cut = marks; throw; }   // as it still is on the disk
            }
        }
        finally { foreach (var h in held) h.Dispose(); }
        FinishSource();
        return new CfgResult(CfgOutcome.Copied, job.Target, Cs2Config.Categories.Where(done.Contains).ToList());
    }

    /// <summary>
    /// A copy that goes to the queue takes out an older one for the same account only of its kind: a sync replaces a sync, a crosshair
    /// a crosshair, a Copy a Copy of the same things or fewer. A Copy or a crosshair the player asked for is never taken out by a sync or
    /// by the other kind (as <see cref="DropQueued"/> keeps them); the queue runs them in the order they came. A new account's first copy
    /// goes out only for one that covers it: with a pro it brings everything, and a Sync now of fewer things would lose the rest.
    /// </summary>
    static bool QueueReplaces(CfgJob newer, CfgJob older)
    {
        static bool Kept(string reason) => reason is CfgTrigger.Copy or CfgTrigger.Crosshair or CfgTrigger.MaxPing or CfgTrigger.Pro;
        var covers = (older.Categories ?? new()).All((newer.Categories ?? new()).Contains);
        if (!Kept(newer.Reason) && !Kept(older.Reason)) return older.Reason != CfgTrigger.New || covers;
        return newer.Reason == older.Reason && covers;
    }

    /// <summary>
    /// The target has a config of its own as the copy goes to the queue. A new account's files written since the CS2 open now started
    /// are CS2's first-run config, not the player's (Steam Cloud brings an account's own files before CS2 starts). A config that
    /// can't be read counts as one, so it is never overwritten by mistake.
    /// </summary>
    bool HadOwnConfig(CfgJob job)
    {
        if (Dir(job.Target) is not string d) return false;
        // a pro's look is for a new account (or one the player picked now): what the CS2 open now wrote is its first-run config too
        var started = job.Reason is CfgTrigger.New or CfgTrigger.Pro ? Cs2StartedAt() : null;
        foreach (var p in Enum.GetValues<CfgPart>())
        {
            var path = Path.Combine(d, Cs2Config.PathsOf(p).Local);
            try
            {
                if (!File.Exists(path)) continue;
                if (started is DateTime s && File.GetLastWriteTime(path) >= s) continue;
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
        }
        return false;
    }

    /// <summary>
    /// The queue, once CS2 is closed. Returns what ran (empty while CS2 is still open). <paramref name="only"/>: just those jobs, the
    /// rest wait (the Regions page's max ping goes in with Configs off, while Configs' own copies wait for it to be on again).
    /// </summary>
    public List<CfgResult> FlushPending(string syncId, Func<CfgJob, string> label = null, Func<CfgJob, bool> only = null)
    {
        var results = new List<CfgResult>();
        if (State.Pending.Count == 0 || Cs2Running()) return results;
        var jobs = State.Pending.Where(j => only == null || only(j)).ToList();
        if (jobs.Count == 0) return results;
        State.Pending.RemoveAll(jobs.Contains);
        SaveState();
        foreach (var j in jobs)
        {
            // An automatic copy decided before the account was played: what it saved in game since then wins.
            // A Copy or Sync now the player asked for in this run still goes in; one left from an earlier run is treated the same way
            // (the account may have been played since without the app).
            // A target with no config of its own when queued (a new account) has no choice in game to keep: the first config CS2
            // wrote for it doesn't stop the copy. Only in this run: left from an earlier one, the account may have been played for days
            // since, with keys, video and sensitivity of its own.
            // The max ping changes one line of a file CS2 rewrites every time it closes, so a change since is no choice to keep
            var asked = CfgTrigger.Asked(j.Reason) && (j.At >= _opened || j.MaxPing != null);
            var firstConfig = j.TargetHadConfig == false && j.At >= _opened;
            if (!asked && !firstConfig && Changed(j.Target) is DateTime c && c > j.At)
            {
                results.Add(new CfgResult(CfgOutcome.Skipped, j.Target, j.Categories, "it changed in game after the copy was queued"));
                continue;
            }
            try { results.Add(Push(j, syncId, label?.Invoke(j))); }
            catch (Exception ex) { results.Add(new CfgResult(CfgOutcome.Failed, j.Target, j.Categories, Why(ex))); }
        }
        return results;
    }

    /// <summary>Takes sync copies out of the queue (Sync turned off, an account opted out). A Copy the player asked for stays.</summary>
    public int DropQueued(Func<CfgJob, bool> which)
    {
        var n = State.Pending.RemoveAll(j => j.Reason is not (CfgTrigger.Copy or CfgTrigger.Crosshair or CfgTrigger.MaxPing or CfgTrigger.Pro) && which(j));
        if (n > 0) SaveState();
        return n;
    }

    /// <summary>
    /// Sync turned off: its waiting copies go, except the rest of a new account whose pro look waits too. That copy comes also with
    /// Sync off, so without it the account kept the pro's crosshair and CS2's defaults for everything else.
    /// </summary>
    public int DropSyncQueue()
    {
        var withPro = State.Pending.Where(j => j.Reason == CfgTrigger.Pro).Select(j => j.Target).ToHashSet();
        return DropQueued(j => j.Reason != CfgTrigger.New || !withPro.Contains(j.Target));
    }

    // ------------------------------------------------------------ Backups

    /// <summary>Copies what is there now. <paramref name="real"/> is 730's real path: a file that turns out to be a link stops it.</summary>
    void Backup(string steamId, string dir, IEnumerable<string> rels, string reason, string from, string syncId, string real)
    {
        var b = new CfgBackup { SteamId = steamId, At = AppClock.Now, Reason = reason, From = from, SyncId = syncId };
        var stamp = Paths.Stamp(b.At, "yyyyMMdd-HHmmss-fff");
        var bdir = Path.Combine(BackupRoot, Cs2Config.Id32(steamId), stamp);
        for (var i = 2; Directory.Exists(bdir); i++) bdir = Path.Combine(BackupRoot, Cs2Config.Id32(steamId), $"{stamp}-{i}");
        Directory.CreateDirectory(bdir);
        foreach (var rel in rels.Distinct())
        {
            var path = Path.Combine(dir, rel);
            if (File.Exists(path))
            {
                var to = Path.Combine(bdir, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                using (var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (!SamePath(FinalPath(s.SafeFileHandle), Path.Combine(real, rel))) throw new IOException(Linked);
                    using var t = new FileStream(to, FileMode.Create, FileAccess.Write);
                    s.CopyTo(t);
                    // On the disk before the first file of the account is replaced: the new config is (SafeFile), and a power cut right
                    // after it would leave a backup of zeros
                    t.Flush(flushToDisk: true);
                }
                b.Files.Add(rel);
            }
            else b.Created.Add(rel);
        }
        Store.Save(Path.Combine(bdir, "backup.json"), b);
        try
        {
            // The newest ones, plus the original: the account's config from before the app ever changed it. The one just made counts
            // as the newest whatever the clock says (put back a little, it dated it before the others and it went). The original is
            // the first by name, as Backups marks it: a folder whose creation time is wrong (a clock set by hand, a copy) isn't it.
            var dirs = Paths.NewestFirst(Directory.GetDirectories(Path.GetDirectoryName(bdir)!), justMade: bdir);
            var original = dirs.MinBy(d => Path.GetFileName(d), StringComparer.Ordinal);
            foreach (var old in dirs.Skip(Math.Max(1, KeepBackups)).Where(d => d != original).ToList())
                Directory.Delete(old, true);
        }
        catch (Exception ex) { Log.Warn("Could not tidy the old config backups: " + Why(ex)); }
    }

    /// <summary>
    /// Each backup already read, by its folder, with the folder's time then. Before, the Configs page read every backup.json twice on
    /// each visit, walking every folder of every backup (20 per account: 780 with 39 accounts, 150 ms each time; 3000 with 150
    /// accounts, 670 ms). Now it lists the account folders and their backup folders only, and reads a backup.json again only in a
    /// folder that is new or whose time changed (Store.Save writes through a .tmp, which changes the folder's time).
    /// </summary>
    readonly Dictionary<string, (DateTime At, CfgBackup B)> _backupsRead = new(StringComparer.OrdinalIgnoreCase);
    readonly object _backupsLock = new();

    /// <summary>How many backup.json files this store has read (tests: a second look reads none of the ones it knows).</summary>
    public int BackupFilesRead { get; private set; }

    /// <summary>The folders under one folder, as the old Directory.GetFiles(AllDirectories) walked them: never into a link or junction.</summary>
    static IEnumerable<DirectoryInfo> RealDirs(DirectoryInfo d) =>
        d.EnumerateDirectories("*", new EnumerationOptions { IgnoreInaccessible = false, AttributesToSkip = 0 }).Where(x => !x.Attributes.HasFlag(FileAttributes.ReparsePoint));

    public List<CfgBackup> Backups()
    {
        var list = new List<CfgBackup>();
        if (!Directory.Exists(BackupRoot)) return list;
        lock (_backupsLock)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // backups\<account>\<time>\backup.json, the only place Backup writes one
            foreach (var acc in RealDirs(new DirectoryInfo(BackupRoot)))
                foreach (var dir in RealDirs(acc))
                {
                    var d = dir.FullName;
                    seen.Add(d);
                    CfgBackup b;
                    if (_backupsRead.TryGetValue(d, out var known) && known.At == dir.LastWriteTimeUtc) b = known.B;
                    else
                    {
                        var f = Path.Combine(d, "backup.json");
                        b = File.Exists(f) ? Store.Load<CfgBackup>(f, () => null) : null;
                        if (b != null) { BackupFilesRead++; b.Dir = d; }
                        _backupsRead[d] = (dir.LastWriteTimeUtc, b);
                    }
                    if (b?.SteamId == null) continue;
                    // A copy: whoever gets the list can change it without changing the next one
                    list.Add(new CfgBackup { SteamId = b.SteamId, At = b.At, Reason = b.Reason, From = b.From, SyncId = b.SyncId, Files = new(b.Files ?? new()), Created = new(b.Created ?? new()), Dir = b.Dir });
                }
            foreach (var gone in _backupsRead.Keys.Where(k => !seen.Contains(k)).ToList()) _backupsRead.Remove(gone);
        }
        foreach (var g in list.GroupBy(b => b.SteamId)) g.MinBy(b => b.Dir, StringComparer.Ordinal)!.Original = true;
        return list.OrderByDescending(b => b.At).ToList();
    }

    /// <summary>Puts a backup back (after a backup of what is there now, so it can be undone too). False while CS2 is open.</summary>
    public bool Restore(CfgBackup b, string syncId)
    {
        if (Cs2Running()) return false;
        var dir = Dir(b.SteamId) ?? throw new IOException(Loc.T("no Steam userdata folder"));
        if (Redirected(dir)) throw new IOException(Linked);
        // Read first: the backup made just below can push this one out of the kept ones.
        // A saved file that is there but can't be read stops it here, before anything is written (it was left out, and the restore said it went fine).
        var read = b.Files.Where(Safe).Select(rel => (rel, text: ReadOwn(Path.Combine(b.Dir, rel), fail: true))).ToList();
        // A file the backup lists that is gone from it (or is no longer the backup's own file) was
        // left out, and Restore said it went fine with the account's current file still in its place. Now nothing is written.
        if (read.FirstOrDefault(x => x.text == null).rel is string gone)
            throw new IOException(Loc.F("{0} is missing from this backup, so nothing was restored", Path.GetFileName(gone)));
        var saved = read;
        var rels = b.Files.Concat(b.Created).Where(Safe).ToList();
        // Before anything is written: a read-only file would stop the restore half-way (one the copy created too: it can't be deleted).
        if (saved.Select(x => x.rel).Concat(b.Created.Where(Safe)).FirstOrDefault(r => ReadOnly(Path.Combine(dir, r))) is string ro)
            throw new IOException(Loc.F("{0} is read-only: clear that in its Properties first", Path.GetFileName(ro)));
        var held = new List<SafeFileHandle>();
        var left = new List<string>();
        var had = new Dictionary<CfgPart, string>();
        var puts = new Dictionary<CfgPart, string>();
        var parts = new HashSet<CfgPart>();
        CfgCut before = null;
        try
        {
            var real = Pin(b.SteamId, rels, held);
            // Every file the restore touches: one missing now goes in as created, so undoing the restore removes it again.
            Backup(b.SteamId, dir, rels, CfgTrigger.Restore, null, syncId, real);
            // Marked like a copy (Push): a restore cut short leaves part of the backup next to files of now. A file it takes away has nothing
            // to be written, so what it has now stands for it
            var now = Read(b.SteamId);
            had = Shas(b.SteamId, now);
            parts = Enum.GetValues<CfgPart>().Where(p => rels.Contains(Cs2Config.PathsOf(p).Local)).ToHashSet();
            before = State.Cut?.GetValueOrDefault(b.SteamId);
            var writes = new Dictionary<CfgPart, string>();
            foreach (var p in parts)
            {
                puts[p] = saved.FirstOrDefault(x => x.rel == Cs2Config.PathsOf(p).Local).text is string t ? Cs2Config.SettingsSha(p, t) : null;
                if ((puts[p] ?? had.GetValueOrDefault(p)) is string sha) writes[p] = sha;
            }
            if (writes.Count > 0) SaveCut(b.SteamId, before?.Damaged == true ? before : CfgCut.Starting(before, had, writes, parts));
            var wrote = 0;
            try { foreach (var (rel, text) in saved) { WriteHeld(real, rel, text); wrote++; } }
            catch when (wrote == 0) { SetCut(b.SteamId, before); SaveState(); throw; }   // nothing changed: no half restore
            // Files the copy created didn't exist before it: the account goes back to CS2's defaults there (deleted as themselves,
            // only in 730's real folder). One still there afterwards (in use, refused) is said, not taken as done.
            foreach (var rel in b.Created.Where(Safe))
            {
                Interlocked.Increment(ref _ownWrites);   // a read kept from before it (Read) is read again
                if (!SafeFile.Delete(real, rel) && File.Exists(Path.Combine(real, rel))) left.Add(rel);
            }
        }
        finally { foreach (var h in held) h.Dispose(); }
        // What the restore wrote is the app's, not a change made in game (Latest change wins). A created file that stayed is still the app's copy.
        if (!State.Written.TryGetValue(b.SteamId, out var mine)) State.Written[b.SteamId] = mine = new();
        foreach (var p in Enum.GetValues<CfgPart>())
        {
            var local = Cs2Config.PathsOf(p).Local;
            if (saved.FirstOrDefault(x => x.rel == local).text is string t) mine[p.ToString()] = Cs2Config.Sha(t);
            else if (b.Created.Contains(local) && !left.Contains(local)) mine.Remove(p.ToString());
        }
        // The files the backup has are whole again. A mark from before the restore stays while a file of that copy isn't in this backup
        parts.RemoveWhere(p => left.Contains(Cs2Config.PathsOf(p).Local));
        if (before?.Damaged == true) { if (had.Keys.All(parts.Contains)) SetCut(b.SteamId, null); }
        else if (State.Cut?.GetValueOrDefault(b.SteamId) is CfgCut cut) SetCut(b.SteamId, cut.Finished(had, puts, parts));
        State.LastSyncId = syncId;
        State.LastSyncAt = AppClock.Now;
        SaveState();
        // The caller logs and shows it (Restore and Undo last sync), like the other reasons a restore stops.
        if (left.Count > 0) throw new IOException(Loc.F("{0} couldn't be removed: close what has it open and restore again", Path.GetFileName(left[0])));
        return true;
    }

    /// <summary>The files the app copies (all under local\cfg or remote, which are checked for links): a backup.json can name nothing else.</summary>
    static readonly HashSet<string> Known = new(Enum.GetValues<CfgPart>().Select(Cs2Config.PathsOf)
        .SelectMany(p => new[] { p.Local, p.LastClouded, p.Remote }).Where(x => x != null), StringComparer.OrdinalIgnoreCase);

    /// <summary>A path from a backup.json is one of the files the app copies.</summary>
    static bool Safe(string rel) => !string.IsNullOrEmpty(rel) && Known.Contains(rel.Replace('/', '\\'));

    /// <summary>
    /// Undo last sync: every backup of the last sync goes back. Returns how many accounts; -1 while CS2 is open.
    /// An account that can't be restored stays as it is (its id goes in <paramref name="failed"/>) and the others still go back.
    /// </summary>
    /// <summary>The last sync left backups to put back (Undo last sync has something to do).</summary>
    public bool CanUndo => CanUndoWith(Backups());

    /// <summary>The same, from a list of backups already read (the Configs page reads them once per visit).</summary>
    public bool CanUndoWith(IEnumerable<CfgBackup> backups) => State.LastSyncId is string last && backups.Any(b => b.SyncId == last);

    /// <summary>
    /// A file the sync wrote to the account no longer holds what it wrote (<see cref="CfgState.Written"/>): the player changed it in
    /// game since, or removed it. Only the files the backup covers count.
    /// </summary>
    bool ChangedSinceSync(CfgBackup b)
    {
        if (Dir(b.SteamId) is not string d || !State.Written.TryGetValue(b.SteamId, out var mine)) return false;
        var rels = b.Files.Concat(b.Created).Where(Safe).Select(r => r.Replace('/', '\\')).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Enum.GetValues<CfgPart>())
        {
            var local = Cs2Config.PathsOf(p).Local;
            if (!rels.Contains(local) || !mine.TryGetValue(p.ToString(), out var sha)) continue;
            var path = Path.Combine(d, local);
            if (!File.Exists(path) || ShaNow(path) != sha) return true;
        }
        return false;
    }

    public int UndoLast(string syncId, List<string> failed = null)
    {
        if (State.LastSyncId == null) return 0;
        if (Cs2Running()) return -1;
        var last = State.LastSyncId;
        // The queue can put more than one copy into an account in one sync (a Copy and a crosshair), each with its backup: every file
        // goes back to what it was before the first copy of the sync that touched it.
        var list = Backups().Where(b => b.SyncId == last).GroupBy(b => b.SteamId)
            .Select(g => g.OrderBy(b => b.At).ThenBy(b => b.Dir, StringComparer.Ordinal).ToList()).ToList();
        static string Key(string rel) => rel.Replace('/', '\\');
        var done = 0;
        foreach (var g in list)
        {
            var id = g[0].SteamId;
            // Changed in game since the sync: putting the whole file back would lose that without a word. It stays as it is, and
            // Backups still has what was there before the sync.
            if (g.Any(ChangedSinceSync))
            {
                Log.Warn("Config undo: an account was changed in game after the last sync, so it stayed as it is. Its backup is under Backups.");
                failed?.Add(id);
                continue;
            }
            try
            {
                var put = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var ok = true;
                foreach (var b in g)
                {
                    // Only the files an earlier copy of this sync didn't save (Backups gives copies: the backup.json stays as it is)
                    var files = b.Files.Where(r => !put.Contains(Key(r))).ToList();
                    var created = b.Created.Where(r => !put.Contains(Key(r))).ToList();
                    foreach (var r in b.Files.Concat(b.Created)) put.Add(Key(r));
                    if (files.Count + created.Count == 0) continue;
                    b.Files = files;
                    b.Created = created;
                    if (!Restore(b, syncId)) { ok = false; break; }
                }
                if (ok) done++; else failed?.Add(id);
            }
            catch (Exception ex) { Log.Warn($"Config undo: an account stayed as it was: {Why(ex)}"); failed?.Add(id); }
        }
        // The undo's own backups would make it "the last sync": a second Undo would put the sync back. Nothing left to undo
        // (the button greys out); the undo itself can still be reverted from Backups. Untouched when nothing went back, to try again.
        if (State.LastSyncId != last)
        {
            State.LastSyncId = null;
            SaveState();
        }
        return done;
    }

    // ------------------------------------------------------------ Snapshots

    static string SafeName(string name)
    {
        var n = new string((name ?? "").Trim().Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.' ? c : '_').ToArray()).Trim(' ', '.');
        return n.Length == 0 ? null : n.Length > 40 ? n[..40].TrimEnd(' ', '.') : n;
    }

    public CfgSnapshot FindSnapshot(string name) => Snapshots().FirstOrDefault(x => string.Equals(x.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The snapshot's own folder, else a free one: two names can make the same folder name ("Retakes/A" and "Retakes_A"). A folder
    /// whose old version waits in snapshots-old isn't free either: a swap that failed twice (the new version and the way back) left
    /// another snapshot's only copy there, and a save in that folder would delete it after its own swap.
    /// </summary>
    string SnapshotDir(string name)
    {
        if (FindSnapshot(name) is CfgSnapshot old) return old.Dir;
        var safe = SafeName(name);
        var dir = Path.Combine(SnapshotRoot, safe);
        for (var i = 2; Directory.Exists(dir) || Directory.Exists(Path.Combine(SnapshotKeep, Path.GetFileName(dir))); i++)
        {
            var suffix = "-" + i;
            dir = Path.Combine(SnapshotRoot, (safe.Length + suffix.Length > 40 ? safe[..(40 - suffix.Length)].TrimEnd(' ', '.') : safe) + suffix);
        }
        return dir;
    }

    public List<CfgSnapshot> Snapshots()
    {
        var list = new List<CfgSnapshot>();
        if (!Directory.Exists(SnapshotRoot)) return list;
        foreach (var d in Directory.GetDirectories(SnapshotRoot))
        {
            var s = Store.Load<CfgSnapshot>(Path.Combine(d, "snapshot.json"), () => null);
            if (s?.Name == null) continue;
            s.Dir = d;
            list.Add(s);
        }
        return list.OrderByDescending(s => s.Created).ToList();
    }

    public CfgSnapshot SaveSnapshot(string name, CfgSet set, string from)
    {
        if (SafeName(name) == null) throw new ArgumentException(Loc.T("Give the snapshot a name."));
        if (set == null || set.Empty) throw new InvalidOperationException(Loc.T("That account has no CS2 config yet: open CS2 on it once."));
        var dir = SnapshotDir(name);
        var leaf = Path.GetFileName(dir);
        // The new version is written whole in a folder of its own and only then takes the snapshot's place: written over the old one
        // file by file, a write that failed half-way (a full disk) left a snapshot with parts of both. The old one stays until the swap.
        var stage = Path.Combine(SnapshotStage, leaf);
        var keep = Path.Combine(SnapshotKeep, leaf);
        var s = new CfgSnapshot { Name = PlainText.Cut(name.Trim(), SettingsBackup.MaxSnapshotName).TrimEnd(), Created = AppClock.Now, From = from, Dir = dir };
        try
        {
            if (Directory.Exists(stage)) Directory.Delete(stage, true);
            Directory.CreateDirectory(stage);
            foreach (var (p, text) in set.Files)
            {
                WriteAtomic(Path.Combine(stage, Cs2Config.SnapshotFile(p)), Cs2Config.Crlf(text));
                s.Parts.Add(p.ToString());
            }
            Store.Save(Path.Combine(stage, "snapshot.json"), s);
            Directory.CreateDirectory(SnapshotRoot);
            if (Directory.Exists(dir))
            {
                if (Directory.Exists(keep)) Directory.Delete(keep, true);   // left by a swap that finished: the snapshot itself is in dir
                Directory.CreateDirectory(SnapshotKeep);
                MoveDir(dir, keep);
            }
            try { MoveDir(stage, dir); }
            catch
            {
                if (Directory.Exists(keep) && !Directory.Exists(dir)) MoveDir(keep, dir);
                throw;
            }
        }
        catch
        {
            try { if (Directory.Exists(stage)) Directory.Delete(stage, true); } catch { }
            throw;
        }
        try { if (Directory.Exists(keep)) Directory.Delete(keep, true); } catch { }
        return s;
    }

    /// <summary>Where a snapshot's new version is written before the swap, and where the old one waits during it (beside "snapshots").</summary>
    string SnapshotStage => Path.Combine(Root, "snapshots-new");
    string SnapshotKeep => Path.Combine(Root, "snapshots-old");

    /// <summary>A folder renamed, tried again for about half a second: an antivirus can hold a file just written for a moment.</summary>
    static void MoveDir(string from, string to)
    {
        for (var i = 0; ; i++)
        {
            try { Directory.Move(from, to); return; }
            catch (Exception ex) when (i < 5 && ex is IOException or UnauthorizedAccessException) { Thread.Sleep(100); }
        }
    }

    /// <summary>
    /// A swap cut off (the app closed between the two renames): an old version with no snapshot in its place goes back, a new version
    /// never swapped in goes. Not in a copy that writes nothing (the other copy may be in the middle of a swap).
    /// </summary>
    void FinishSnapshotSwaps()
    {
        if (Paths.ReadOnly) return;
        try
        {
            if (Directory.Exists(SnapshotKeep))
                foreach (var d in Directory.GetDirectories(SnapshotKeep))
                {
                    var dir = Path.Combine(SnapshotRoot, Path.GetFileName(d));
                    if (Directory.Exists(dir)) Directory.Delete(d, true);
                    else { Directory.CreateDirectory(SnapshotRoot); MoveDir(d, dir); }
                }
            if (Directory.Exists(SnapshotStage)) Directory.Delete(SnapshotStage, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Config snapshots: an interrupted save couldn't be tidied (" + ex.Message + ")."); }
    }

    public CfgSet ReadSnapshot(string name)
    {
        var set = new CfgSet();
        var s = FindSnapshot(name);
        if (s == null) return set;
        foreach (var p in Enum.GetValues<CfgPart>())
            if (ReadOwn(Path.Combine(s.Dir, Cs2Config.SnapshotFile(p))) is string t) set.Files[p] = t;
        return set;
    }

    public void DeleteSnapshot(string name)
    {
        var s = FindSnapshot(name);
        if (s != null) Directory.Delete(s.Dir, true);
    }

    /// <summary>A .zip to share: the config files and the name. The account it came from stays on this PC.</summary>
    public void ExportSnapshot(string name, string zipPath)
    {
        var s = FindSnapshot(name) ?? throw new FileNotFoundException(Loc.F("No snapshot called {0}", name));
        // Built in memory and written by handle (SafeFile): the folder you pick (Desktop, Downloads) is one other programs can change.
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string entry, string text)
            {
                using var w = new StreamWriter(zip.CreateEntry(entry, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
                w.Write(text);
            }
            Add("snapshot.json", JsonSerializer.Serialize(new { s.Name, s.Created, s.Parts, App = "Pickroute " + AppInfo.Version }, new JsonSerializerOptions { WriteIndented = true }));
            foreach (var p in Enum.GetValues<CfgPart>())
                if (ReadOwn(Path.Combine(s.Dir, Cs2Config.SnapshotFile(p)), fail: true) is string t) Add(Cs2Config.SnapshotFile(p), t);   // never a zip with a part left out
        }
        SafeFile.WriteExport(zipPath, ms.ToArray());
    }

    /// <summary>Reads a snapshot .zip (only the known files, each small and readable as KeyValues). Returns the name it got here.</summary>
    public string ImportSnapshot(string zipPath)
    {
        var set = new CfgSet();
        string name = null;
        using (var zip = ZipFile.OpenRead(zipPath))
        {
            if (zip.Entries.Count > 64) throw new InvalidDataException(Loc.T("The .zip has too many files for a snapshot."));
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var e in zip.Entries)
            {
                var isMeta = e.FullName == "snapshot.json";
                var part = isMeta ? null : Enum.GetValues<CfgPart>().Cast<CfgPart?>().FirstOrDefault(p => Cs2Config.SnapshotFile(p.Value) == e.FullName);
                if (!isMeta && part == null) continue;   // anything else in the zip is ignored, unopened
                if (!seen.Add(e.FullName)) throw new InvalidDataException(Loc.F("{0} is in the .zip twice.", e.FullName));
                if (e.Length > MaxFile) throw new InvalidDataException(Loc.F("{0} is too big for a config file.", e.FullName));
                using var r = new StreamReader(e.Open(), Encoding.UTF8);
                // Read no more than the limit, whatever the zip says the size is.
                var buf = new char[MaxFile + 1];
                var n = r.ReadBlock(buf, 0, buf.Length);
                if (n > MaxFile) throw new InvalidDataException(Loc.F("{0} is too big for a config file.", e.FullName));
                var text = new string(buf, 0, n);
                if (isMeta)
                {
                    try { name = JsonDocument.Parse(text).RootElement.GetProperty("Name").GetString(); } catch { }
                    continue;
                }
                var node = Vcfg.Parse(text);   // throws on a file nested too deep
                if (node.Items.Count == 0) throw new InvalidDataException(Loc.F("{0} is not a CS2 config file.", e.FullName));
                set.Files[part.Value] = text;
            }
        }
        if (set.Empty) throw new InvalidDataException(Loc.T("The .zip has no CS2 config files."));
        name = SafeName(name) ?? SafeName(Path.GetFileNameWithoutExtension(zipPath)) ?? "Imported";
        var taken = Snapshots().Select(s => s.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var final = name;
        // SaveSnapshot finds a free folder itself; the suffix goes on a cut name so it always changes the name (names stop at 40).
        for (var i = 2; taken.Contains(final); i++)
        {
            if (i > 999) throw new InvalidDataException(Loc.T("Too many snapshots with that name: delete or rename some first."));
            var suffix = $" ({i})";
            final = (name.Length + suffix.Length > 40 ? name[..(40 - suffix.Length)].TrimEnd(' ', '.') : name) + suffix;
        }
        SaveSnapshot(final, set, "imported");
        return final;
    }
}
