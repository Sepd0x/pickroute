using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SRT.Core;

/// <summary>A server a flagged player was on: its address (to know it again) and its name in your list (to show). Only on this PC.</summary>
public sealed class FlagPlace
{
    /// <summary>"IP:port", as <see cref="SRT.ServerItem.Key"/>.</summary>
    public string Server { get; set; }
    /// <summary>The server's name in your list, or null when it has none (the address is never shown).</summary>
    public string Name { get; set; }
    public DateTime At { get; set; }
}

/// <summary>How Player flags orders the list.</summary>
public enum FlagSort { Newest, Oldest, Name, Label, LastSeen }

/// <summary>
/// Player flags beyond the matching (<see cref="PlayerMatch"/>): the profile link, the lines a flag shows, the order and filters of the
/// list in Settings, when "last seen" is written to disk, and the export and import of the flags alone.
/// </summary>
public static class PlayerFlags
{
    /// <summary>The flags file's own format when exported: <c>{"app":"Pickroute","kind":"player-flags","version":1,"flags":[…]}</c>.</summary>
    public const string Kind = "player-flags";
    public const int Version = 1;
    /// <summary>Bigger than this is not a flags file (50 000 flags with notes are about 20 MB).</summary>
    public const long MaxImportBytes = 32L * 1024 * 1024;

    static readonly Regex Hex = new("^#[0-9A-Fa-f]{6}$", RegexOptions.CultureInvariant);

    /// <summary>As flags.json is written and read (Store): names in any case, nothing written for an empty value.</summary>
    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>https://steamcommunity.com/profiles/&lt;SteamID64&gt;, or null without a valid SteamID64.</summary>
    public static string ProfileLink(string steamId) => SteamIds.IsId64(steamId) ? "https://steamcommunity.com/profiles/" + steamId : null;

    /// <summary>One link per line, each SteamID once, in the order given (the accounts the list shows).</summary>
    public static string ProfileLinks(IEnumerable<string> steamIds) =>
        string.Join(Environment.NewLine, (steamIds ?? Enumerable.Empty<string>()).Where(SteamIds.IsId64).Distinct().Select(ProfileLink));

    /// <summary>"3 Dec 2026".</summary>
    public static string Day(DateTime t) => t.ToString("d MMM yyyy", Loc.Culture);

    /// <summary>The server as shown: its name in your list, never the address.</summary>
    public static string PlaceName(FlagPlace p) => string.IsNullOrWhiteSpace(p?.Name) ? Loc.T("a server in your list") : p.Name;

    /// <summary>"6 Dec" in the current year, "6 Dec 2025" before it.</summary>
    public static string ShortDay(DateTime t, DateTime now) => t.Year == now.Year ? t.ToString("d MMM", Loc.Culture) : Day(t);

    /// <summary>
    /// The line under the name: Steam profile or Name only, when it was added, and when it was last seen. The SteamID's 17 digits
    /// cut the date off in the panel; they stay in the tooltip (<see cref="Info"/>) and in Copy SteamID64.
    /// </summary>
    public static string Detail(SRT.PlayerFlag f, DateTime now)
    {
        var parts = new List<string> { f.SteamId == null ? Loc.T("Name only") : Loc.T("Steam profile") };
        if (f.Added > DateTime.MinValue.AddDays(1)) parts.Add(Loc.F("Added {0}", ShortDay(f.Added, now)));
        if (f.LastSeen is { } s) parts.Add(Loc.F("Seen {0}", Fmt.Ago(s.At)));
        return string.Join(" · ", parts);
    }

    /// <summary>The tooltip: every line the row has, in words, with the servers' names and the note.</summary>
    public static string Info(SRT.PlayerFlag f, DateTime now)
    {
        var lines = new List<string> { f.Title, f.MatchText };
        if (f.Added > DateTime.MinValue.AddDays(1))
            lines.Add(f.AddedOn != null ? Loc.F("Flagged on {0}, on {1}", Day(f.Added), PlaceName(f.AddedOn)) : Loc.F("Flagged on {0}", Day(f.Added)));
        if (f.LastSeen is { } s) lines.Add(Loc.F("Last seen {0}, on {1}", Fmt.Ago(s.At), PlaceName(s)));
        if (f.HasNote) lines.Add(Loc.F("Note: {0}", f.Note.Trim()));
        return string.Join("\n", lines);
    }

    /// <summary>
    /// The flags the list shows: the search (name, Steam name, label, SteamID, note), one label or all, only the followed ones, and only
    /// the ones with no Steam profile (<paramref name="nameOnly"/>: matched by name, so a new name loses them).
    /// </summary>
    public static bool Shown(SRT.PlayerFlag f, string query, string label, bool followedOnly, bool nameOnly = false)
    {
        if (f == null) return false;
        if (followedOnly && !f.Follow) return false;
        if (nameOnly && f.SteamId != null) return false;
        if (!string.IsNullOrEmpty(label) && !string.Equals(f.Label, label, StringComparison.OrdinalIgnoreCase)) return false;
        if (string.IsNullOrWhiteSpace(query)) return true;
        var q = query.Trim();
        return new[] { f.Name, f.Persona, f.Label, f.SteamId, f.Note }.Any(s => s?.Contains(q, StringComparison.OrdinalIgnoreCase) == true);
    }

    /// <summary>The labels the flags have, each once (case ignored), by name: what the label filter offers.</summary>
    public static List<string> Labels(IEnumerable<SRT.PlayerFlag> flags) =>
        flags.Where(f => !string.IsNullOrWhiteSpace(f?.Label)).Select(f => f.Label.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(l => l, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>
    /// The colour a new flag gets for its label: that of the newest flag with the same label (case ignored), so three Cheaters are
    /// one colour; a label nobody has yet gets <paramref name="fallback"/>. Flags that exist are never coloured again.
    /// </summary>
    public static string LabelColor(IEnumerable<SRT.PlayerFlag> flags, string label, string fallback)
    {
        var l = label?.Trim();
        if (string.IsNullOrEmpty(l)) return fallback;
        SRT.PlayerFlag best = null;
        foreach (var f in flags ?? Enumerable.Empty<SRT.PlayerFlag>())
        {
            if (f?.Color == null || !Hex.IsMatch(f.Color) || !string.Equals(f.Label?.Trim(), l, StringComparison.OrdinalIgnoreCase)) continue;
            if (best == null || f.Added >= best.Added) best = f;   // on the same time the later one in the list
        }
        return best?.Color ?? fallback;
    }

    /// <summary>The order of the list. Ties go by name, so the order never jumps between two looks.</summary>
    public static System.Collections.IComparer Comparer(FlagSort sort) => new FlagComparer(sort);

    sealed class FlagComparer : System.Collections.IComparer, IComparer<SRT.PlayerFlag>
    {
        readonly FlagSort _sort;
        public FlagComparer(FlagSort sort) => _sort = sort;
        public int Compare(object x, object y) => Compare(x as SRT.PlayerFlag, y as SRT.PlayerFlag);
        public int Compare(SRT.PlayerFlag a, SRT.PlayerFlag b)
        {
            if (ReferenceEquals(a, b)) return 0;
            if (a == null) return 1;
            if (b == null) return -1;
            var c = _sort switch
            {
                FlagSort.Newest => b.Added.CompareTo(a.Added),
                FlagSort.Oldest => a.Added.CompareTo(b.Added),
                FlagSort.Label => string.Compare(a.Label, b.Label, StringComparison.CurrentCultureIgnoreCase),
                // never seen last
                FlagSort.LastSeen => (b.LastSeen?.At ?? DateTime.MinValue).CompareTo(a.LastSeen?.At ?? DateTime.MinValue),
                _ => 0,
            };
            return c != 0 ? c : string.Compare(a.Shown, b.Shown, StringComparison.CurrentCultureIgnoreCase);
        }
    }

    // ------------------------------------------------------------ Last seen

    /// <summary>Seen again on the same server less than this after the last time: nothing changes (the list is read every 30 s).</summary>
    public static readonly TimeSpan SeenStep = TimeSpan.FromMinutes(1);
    /// <summary>flags.json is written for "last seen" at most this often, unless someone moved to another server.</summary>
    public static readonly TimeSpan SeenSaveEvery = TimeSpan.FromMinutes(10);
    /// <summary>A move to another server is written at most this often (many flagged players hopping never write every 30 s).</summary>
    public static readonly TimeSpan SeenMoveSaveEvery = TimeSpan.FromMinutes(1);

    /// <summary>
    /// The flag was seen on <paramref name="server"/> now: its <see cref="SRT.PlayerFlag.LastSeen"/> becomes that, unless it was the same
    /// server less than <see cref="SeenStep"/> ago. Returns 0 (nothing changed), 1 (same server, later) or 2 (another server).
    /// </summary>
    public static int MarkSeen(SRT.PlayerFlag f, string server, string name, DateTime now)
    {
        if (f == null || string.IsNullOrEmpty(server)) return 0;
        var old = f.LastSeen;
        var moved = old == null || old.Server != server;
        if (!moved && now - old.At < SeenStep && now >= old.At) return 0;
        f.LastSeen = new FlagPlace { Server = server, Name = string.IsNullOrWhiteSpace(name) ? null : name.Trim(), At = now };
        return moved ? 2 : 1;
    }

    /// <summary>Whether "last seen" changes go to disk now: a move after <see cref="SeenMoveSaveEvery"/>, the rest after <see cref="SeenSaveEvery"/>.</summary>
    public static bool SeenSaveDue(bool moved, DateTime savedAt, DateTime now) =>
        now < savedAt || now - savedAt >= (moved ? SeenMoveSaveEvery : SeenSaveEvery);

    // ------------------------------------------------------------ Export and import

    /// <summary>What a flag takes into an export: who, the label, the colour, the Steam name, the note and the day. Never the servers.</summary>
    public static readonly string[] ExportFields = { "Name", "SteamId", "Label", "Color", "Persona", "Note", "Added" };

    /// <summary>
    /// The flags alone, as a file for another PC or a copy: each flag's <see cref="ExportFields"/>, nothing of this PC (the servers it
    /// was flagged and last seen on, Follow) and nothing else of the app. Letters with accents stay as they are (ç, never written as \u00E7).
    /// </summary>
    public static string ExportJson(IEnumerable<SRT.PlayerFlag> flags)
    {
        var list = new JsonArray();
        foreach (var f in flags ?? Enumerable.Empty<SRT.PlayerFlag>())
        {
            if (f == null) continue;
            var o = new JsonObject { ["Name"] = f.Name };
            if (f.SteamId != null) o["SteamId"] = f.SteamId;
            if (f.Label != null) o["Label"] = f.Label;
            if (f.Color != null) o["Color"] = f.Color;
            if (f.Persona != null) o["Persona"] = f.Persona;
            if (f.Note != null) o["Note"] = f.Note;
            o["Added"] = f.Added;
            list.Add(o);
        }
        var root = new JsonObject { ["app"] = "Pickroute", ["kind"] = Kind, ["version"] = Version, ["flags"] = list };
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }

    /// <summary>What an import would do: the new flags (not added yet), how many the list has already, how many were damaged and how many didn't fit.</summary>
    public sealed record ImportPlan(List<SRT.PlayerFlag> New, int Already, int Bad, int NoRoom, List<(SRT.PlayerFlag Flag, string Note)> Notes)
    {
        public bool Nothing => New.Count == 0 && Notes.Count == 0;
    }

    /// <summary>
    /// Reads a flags file (this export, or a flags.json copied from another PC) and checks every flag: a name of 1 to 200 characters,
    /// a label up to 200, a SteamID64 or none, a colour #RRGGBB (else the Staff red), a note up to <see cref="SRT.PlayerFlag.MaxNote"/>,
    /// places with a plain IPv4:port (older exports had them, and a flags.json copy still does). Hidden marks that turn text around
    /// are taken out. Null when it isn't a flags file at all.
    /// </summary>
    public static List<SRT.PlayerFlag> Parse(byte[] bytes, DateTime now, out int bad)
    {
        bad = 0;
        if (bytes == null || bytes.Length == 0 || bytes.LongLength > MaxImportBytes) return null;
        if (!SettingsBackup.TryJson<JsonNode>(bytes, out var root)) return null;
        JsonArray items;
        if (root is JsonArray a) items = a;
        else if (root is JsonObject o && o["kind"]?.GetValueKind() == JsonValueKind.String && (string)o["kind"] == Kind && o["flags"] is JsonArray fa) items = fa;
        else return null;
        var list = new List<SRT.PlayerFlag>();
        foreach (var n in items)
        {
            SRT.PlayerFlag f = null;
            try { f = n is JsonObject ? n.Deserialize<SRT.PlayerFlag>(Json) : null; }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or NotSupportedException) { }
            if (Clean(f, now) is SRT.PlayerFlag ok) list.Add(ok);
            else bad++;
        }
        return list;
    }

    /// <summary>One flag from a file made fit for the list, or null when it can't be.</summary>
    public static SRT.PlayerFlag Clean(SRT.PlayerFlag f, DateTime now)
    {
        if (f == null) return null;
        string Plain(string s) => PlainText.Strip(s)?.Trim();
        var name = Plain(f.Name);
        var label = Plain(f.Label);
        var persona = Plain(f.Persona);
        var note = f.Note == null ? null : NoteText(f.Note);
        if (string.IsNullOrEmpty(name) || name.Length > 200 || label?.Length > 200 || persona?.Length > 200 || note?.Length > SRT.PlayerFlag.MaxNote) return null;
        if (f.SteamId != null && !SteamIds.IsId64(f.SteamId)) return null;
        var added = f.Added > now || f.Added < new DateTime(2000, 1, 1) ? now : f.Added;
        return new SRT.PlayerFlag
        {
            Name = name,
            SteamId = f.SteamId,
            Label = string.IsNullOrEmpty(label) ? "Staff" : label,
            Color = f.Color != null && Hex.IsMatch(f.Color) ? f.Color : SRT.PlayerFlag.StaffColor,
            Persona = string.IsNullOrEmpty(persona) ? null : persona,
            Note = string.IsNullOrEmpty(note) ? null : note,
            Added = added,
            AddedOn = Place(f.AddedOn, now),
            LastSeen = Place(f.LastSeen, now),
            Follow = false,   // an imported flag never starts asking Steam where someone is: Follow is turned on here
        };
    }

    /// <summary>A note as kept: hidden marks out, line breaks kept (as \n), other control characters as a space, trimmed.</summary>
    public static string NoteText(string s)
    {
        if (s == null) return null;
        var lines = s.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Select(l => PlainText.Strip(l)?.TrimEnd());
        return string.Join("\n", lines).Trim();
    }

    static FlagPlace Place(FlagPlace p, DateTime now)
    {
        if (p == null || PlayerMatch.ServerKey(p.Server) != p.Server) return null;
        var name = PlainText.Strip(p.Name)?.Trim();
        if (name?.Length > 200) return null;
        return new FlagPlace { Server = p.Server, Name = string.IsNullOrEmpty(name) ? null : name, At = p.At > now ? now : p.At };
    }

    /// <summary>
    /// Joins <paramref name="incoming"/> to <paramref name="have"/> without doubles: one flag per SteamID, and a flag without one is the
    /// same as one without one that has the same name. What is there stays as it is; a note comes in only where there was none.
    /// Past <paramref name="max"/> flags the rest is counted as not fitting.
    /// </summary>
    public static ImportPlan Merge(IReadOnlyCollection<SRT.PlayerFlag> have, IEnumerable<SRT.PlayerFlag> incoming, int bad, int max = SRT.PlayerFlag.Max)
    {
        var byId = new Dictionary<string, SRT.PlayerFlag>();
        var byName = new Dictionary<string, SRT.PlayerFlag>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in have.Where(f => f != null))
        {
            if (f.SteamId != null) byId.TryAdd(f.SteamId, f);
            else if (Key(f.Name) is string k) byName.TryAdd(k, f);
        }
        var added = new List<SRT.PlayerFlag>();
        var notes = new List<(SRT.PlayerFlag, string)>();
        var fresh = new HashSet<SRT.PlayerFlag>(ReferenceEqualityComparer.Instance);
        var noted = new HashSet<SRT.PlayerFlag>(ReferenceEqualityComparer.Instance);
        int already = 0, noRoom = 0;
        foreach (var f in incoming.Where(f => f != null))
        {
            var same = f.SteamId != null ? byId.GetValueOrDefault(f.SteamId) : byName.GetValueOrDefault(Key(f.Name) ?? "");
            if (same != null)
            {
                already++;
                if (same.HasNote || !f.HasNote) continue;
                if (fresh.Contains(same)) same.Note = f.Note;   // twice in the file itself: the first one gets the note
                else if (noted.Add(same)) notes.Add((same, f.Note));   // yours gets it only once you say yes
                continue;
            }
            if (have.Count + added.Count >= max) { noRoom++; continue; }
            added.Add(f);
            fresh.Add(f);
            if (f.SteamId != null) byId[f.SteamId] = f;
            else byName[Key(f.Name)] = f;
        }
        return new ImportPlan(added, already, bad, noRoom, notes);
    }

    static string Key(string name) => string.IsNullOrWhiteSpace(name) ? null : Regex.Replace(name.Trim(), @"\s+", " ");

    /// <summary>The question before an import joins anything: "12 new, 3 you have already, 1 damaged (left out)".</summary>
    public static string ImportQuestion(ImportPlan p)
    {
        string N(int n) => n.ToString("N0", Loc.Culture);
        var parts = new List<string> { Loc.F("{0} new", N(p.New.Count)) };
        if (p.Already > 0) parts.Add(Loc.F("{0} you have already (kept as they are)", N(p.Already)));
        if (p.Notes.Count > 0) parts.Add(Loc.F("notes for {0} you have that had none", N(p.Notes.Count)));
        if (p.Bad > 0) parts.Add(Loc.F("{0} damaged (left out)", N(p.Bad)));
        if (p.NoRoom > 0) parts.Add(Loc.F("{0} don't fit (the list keeps {1})", N(p.NoRoom), N(SRT.PlayerFlag.Max)));
        return string.Join(", ", parts) + ". " + Loc.T("Follow is off on the new ones: turn it on where you want it.");
    }
}
