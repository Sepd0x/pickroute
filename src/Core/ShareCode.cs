using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SRT.Core;

/// <summary>A regions preset as a share code brings it: the game it is for, its name and its regions. No id: an import gets a new one.</summary>
public sealed record SharedPreset(RegionGame Game, string Name, List<string> Blocked, List<string> Keep);

/// <summary>A crosshair as a share code brings it: its name and its CS2 code.</summary>
public sealed record SharedCrosshair(string Name, string Code);

/// <summary>What a pasted text holds: a preset, a crosshair, or why neither (<see cref="Error"/>).</summary>
public sealed record ShareRead(SharedPreset Preset, SharedCrosshair Crosshair, string Error)
{
    public bool Ok => Error == null;
}

/// <summary>
/// Share codes for a regions preset and a crosshair: "r1." or "x1." and the preset or crosshair as JSON in base64url, short enough for a
/// Discord message. A link to the site's share page has the code after the "#", so the page reads it in the browser and nothing goes to
/// a server. The app reads a code alone, the link, or a whole message with one in it.
/// <para>What a code holds is only what it shows: the game, the name and the regions, or the name and the CS2 code. Never the preset's
/// id, the account a crosshair was taken from, a date, a path, an IP or anything of this PC. Reading is strict, like a backup's
/// (<see cref="SettingsBackup"/>): a size limit before anything is decoded, every field checked, an unknown field refused, and an import
/// is always shown first and saved only with a click. A code never applies a preset and never touches an account.</para>
/// </summary>
public static class ShareCode
{
    /// <summary>The format this version writes and the newest it reads. A newer code asks to update the app.</summary>
    public const int Format = 1;
    /// <summary>The site's share page: it shows what a code holds, in the browser.</summary>
    public const string Page = "https://" + ShareCard.Site + "/share/";
    /// <summary>The longest code read (the base64url part), and the longest text looked through for one.</summary>
    public const int MaxCode = 4096, MaxText = 16 * 1024;
    /// <summary>The most region ids a preset brings (Valve's lists have about 60 cities, plus the continents), and an id's longest.</summary>
    public const int MaxIds = 120, MaxId = 64;
    const int MaxJson = 3072;

    const char RegionsTag = 'r', CrosshairTag = 'x';

    // At least 16 after the dot: the shortest real code has about 40, and "x1.5" in a message with a crosshair code isn't one
    static readonly Regex CodeRx = new(@"(?<![A-Za-z0-9_.-])([rx])(\d{1,3})\.([A-Za-z0-9_-]{16,})", RegexOptions.CultureInvariant);
    /// <summary>
    /// A region's id as the app makes it (<see cref="Regions.Group"/>: the city and country as a slug, "frankfurt-germany", "são-paulo-brazil"):
    /// lowercase letters of any script, digits and "-", not at either end.
    /// </summary>
    public static bool IsRegionId(string id) =>
        id is { Length: >= 2 and <= MaxId } && id[0] != '-' && id[^1] != '-'
        && id.All(c => c == '-' || char.GetUnicodeCategory(c) is UnicodeCategory.LowercaseLetter or UnicodeCategory.OtherLetter or UnicodeCategory.DecimalDigitNumber);

    static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // ------------------------------------------------------------ Make

    /// <summary>The code for a regions preset of <paramref name="game"/>. Only its name and regions go in.</summary>
    public static string Of(RegionPreset preset, RegionGame game)
    {
        ArgumentNullException.ThrowIfNull(preset);
        ArgumentNullException.ThrowIfNull(game);
        var o = new JsonObject { ["g"] = game.AppId, ["n"] = Name(preset.Name, RegionPresets.NameLimit) };
        if (preset.Keep is { Count: > 0 }) o["k"] = Ids(preset.Keep);
        else o["b"] = Ids(preset.Blocked ?? new());
        return Pack(RegionsTag, o);
    }

    /// <summary>The code for a saved crosshair: its name and its code as CS2 imports it today. Not the account it came from.</summary>
    public static string Of(SavedCrosshair crosshair)
    {
        ArgumentNullException.ThrowIfNull(crosshair);
        var code = CrosshairCode.ToCurrent(crosshair.Code) ?? throw new ArgumentException("not a crosshair code", nameof(crosshair));
        return Pack(CrosshairTag, new JsonObject { ["n"] = Name(crosshair.Name, CrosshairLibrary.MaxName), ["c"] = code });
    }

    /// <summary>The site's page for a code: what it holds is read there from the part after "#", which browsers never send.</summary>
    public static string Link(string code) => Page + "#" + code;

    /// <summary>What Copy share link puts on the clipboard for a preset: its name, the game and the link (the whole message pastes back in).</summary>
    public static string PresetMessage(RegionPreset preset, RegionGame game) =>
        Loc.F("Pickroute regions preset “{0}” ({1}): {2}", Name(preset.Name, RegionPresets.NameLimit), game.Name, Link(Of(preset, game)));

    /// <summary>What Copy share link puts on the clipboard for a crosshair: its name and the link.</summary>
    public static string CrosshairMessage(SavedCrosshair crosshair) =>
        Loc.F("Pickroute crosshair “{0}”: {1}", Name(crosshair.Name, CrosshairLibrary.MaxName), Link(Of(crosshair)));

    static JsonArray Ids(IEnumerable<string> ids) => new(ids.Where(i => i != null).Distinct(StringComparer.Ordinal).Select(i => (JsonNode)i).ToArray());

    static string Name(string name, int max)
    {
        var n = new string((name ?? "").Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
        return n.Length > max ? n[..max].TrimEnd() : n;
    }

    static string Pack(char tag, JsonObject o) =>
        $"{tag}{Format}." + Base64Url(Encoding.UTF8.GetBytes(o.ToJsonString(Json)));

    static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    static byte[] FromBase64Url(string s)
    {
        if (s.Length % 4 == 1) return null;
        var t = s.Replace('-', '+').Replace('_', '/');
        t += new string('=', (4 - t.Length % 4) % 4);
        try { return Convert.FromBase64String(t); }
        catch (FormatException) { return null; }
    }

    // ------------------------------------------------------------ Read

    /// <summary>True when the text has something that looks like a Pickroute share code (the paste boxes take it then).</summary>
    public static bool Has(string text) => text != null && text.Length <= MaxText && CodeRx.IsMatch(text);

    /// <summary>
    /// Reads the code in <paramref name="text"/> (the code, the link, or a message with one). Nothing is saved: the caller shows what it
    /// holds and saves it on a click.
    /// </summary>
    public static ShareRead Read(string text)
    {
        static ShareRead No(string why) => new(null, null, why);
        if (string.IsNullOrWhiteSpace(text)) return No(Loc.T("Paste a Pickroute share code or link first."));
        if (text.Length > MaxText) return No(Loc.T("That text is too long to be a Pickroute share code."));
        var m = CodeRx.Match(text);
        if (!m.Success) return No(Loc.T("This isn't a Pickroute share code. Check it was copied whole."));
        if (!int.TryParse(m.Groups[2].Value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var format) || format < 1)
            return No(Loc.T("This isn't a Pickroute share code. Check it was copied whole."));
        if (format > Format) return No(Loc.T("This code was made by a newer version of Pickroute: update the app first."));
        var payload = m.Groups[3].Value;
        if (payload.Length > MaxCode) return No(Loc.T("That text is too long to be a Pickroute share code."));
        var bytes = FromBase64Url(payload);
        if (bytes == null || bytes.Length == 0 || bytes.Length > MaxJson) return No(Loc.T("This isn't a Pickroute share code. Check it was copied whole."));
        try { new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes); }
        catch (DecoderFallbackException) { return No(Loc.T("This isn't a Pickroute share code. Check it was copied whole.")); }
        if (!SettingsBackup.TryJson(bytes, out JsonObject o))
            return No(Loc.T("This isn't a Pickroute share code. Check it was copied whole."));
        return m.Groups[1].Value[0] == RegionsTag ? ReadPreset(o) : ReadCrosshair(o);
    }

    static ShareRead Damaged() => new(null, null, Loc.T("This share code is damaged. Ask for it again."));

    static bool OnlyKeys(JsonObject o, params string[] keys) => o.All(kv => keys.Contains(kv.Key, StringComparer.Ordinal));

    static string Str(JsonObject o, string key) =>
        o[key] is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;

    /// <summary>
    /// A name to keep: not empty, on one line, at most <paramref name="max"/> characters, and nothing in it that turns text around or
    /// hides it (a code comes from someone else: a bidi mark could show one name and be another).
    /// </summary>
    static string GoodName(string s, int max) =>
        s != null && SettingsBackup.Text(s, max, allowEmpty: false) && !s.Any(char.IsControl) && s.Trim() == s && PlainText.Strip(s) == s ? s : null;

    static ShareRead ReadPreset(JsonObject o)
    {
        if (!OnlyKeys(o, "g", "n", "b", "k") || o["g"] is not JsonValue gv || gv.GetValueKind() != JsonValueKind.Number) return Damaged();
        if (!gv.TryGetValue<int>(out var appId)) return Damaged();
        var game = RegionGames.All.FirstOrDefault(g => g.AppId == appId);
        if (game == null) return new(null, null, Loc.T("This preset is for a game Pickroute doesn't pick regions for."));
        var name = GoodName(Str(o, "n"), RegionPresets.NameLimit);
        if (name == null) return Damaged();
        var hasKeep = o.ContainsKey("k");
        if (hasKeep == o.ContainsKey("b")) return Damaged();   // one of the two, never both
        var ids = IdList(o[hasKeep ? "k" : "b"], allowContinents: hasKeep);
        if (ids == null || hasKeep && ids.Count == 0) return Damaged();
        return new(hasKeep ? new SharedPreset(game, name, new(), ids) : new SharedPreset(game, name, ids, null), null, null);
    }

    static List<string> IdList(JsonNode node, bool allowContinents)
    {
        if (node is not JsonArray a || a.Count > MaxIds) return null;
        var list = new List<string>();
        foreach (var item in a)
        {
            if (item is not JsonValue v || v.GetValueKind() != JsonValueKind.String) return null;
            var id = v.GetValue<string>();
            var ok = IsRegionId(id) || allowContinents && Regions.ContinentOrder.Any(c => Regions.ContinentKey(c) == id);
            if (!ok || list.Contains(id)) return null;
            list.Add(id);
        }
        return list;
    }

    static ShareRead ReadCrosshair(JsonObject o)
    {
        if (!OnlyKeys(o, "n", "c")) return Damaged();
        var name = GoodName(Str(o, "n"), CrosshairLibrary.MaxName);
        var code = Str(o, "c");
        if (name == null || code == null || code.Length > 64 || CrosshairCode.Find(code) != code || !CrosshairCode.TryDecode(code, out _)) return Damaged();
        return new(null, new SharedCrosshair(name, code), null);
    }

    // ------------------------------------------------------------ Show before saving

    /// <summary>
    /// The ids of a shared preset that aren't in today's list (Valve renames and adds cities; those are left as they are), as words.
    /// Empty when the list isn't read: then nothing can be said about them.
    /// </summary>
    public static List<string> Missing(SharedPreset p, IReadOnlyList<RegionInfo> regions)
    {
        if (regions is not { Count: > 0 }) return new();
        var known = regions.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        return ((p.Keep is { Count: > 0 } ? p.Keep : p.Blocked) ?? new())
            .Where(id => !id.StartsWith("continent:", StringComparison.Ordinal) && !known.Contains(id)).Select(CityOf).ToList();
    }

    /// <summary>The preset as the app keeps it (a new id), for <see cref="RegionPresets.Resolve"/> and the checks before saving.</summary>
    static RegionPreset AsPreset(SharedPreset p) => new(Guid.Empty, p.Name, p.Blocked ?? new(), p.Keep is { Count: > 0 } ? p.Keep : null);

    /// <summary>With today's list read, the preset would leave no region on (or keeps on only cities that left the list): it isn't imported.</summary>
    public static bool LeavesNothing(SharedPreset p, IReadOnlyList<RegionInfo> regions) =>
        regions is { Count: > 0 } && RegionPresets.Resolve(AsPreset(p), regions) == null;

    /// <summary>A saved preset with the same regions (the same cities kept on, or the same cities off), whatever its name; null when none.</summary>
    public static RegionPreset SameAs(IReadOnlyList<RegionPreset> presets, SharedPreset p)
    {
        static bool Same(IEnumerable<string> a, IEnumerable<string> b) => new HashSet<string>(a ?? Array.Empty<string>(), StringComparer.Ordinal).SetEquals(b ?? Array.Empty<string>());
        var keep = p.Keep is { Count: > 0 };
        return presets?.FirstOrDefault(x => x != null && (keep ? x.Keep is { Count: > 0 } && Same(x.Keep, p.Keep) : x.Keep is not { Count: > 0 } && Same(x.Blocked, p.Blocked)));
    }

    /// <summary>
    /// A region's id read back as words when it isn't in the list read: the id is the city and the country as one slug
    /// (<see cref="Regions.Group"/>), so "los-angeles-united-states" is "Los Angeles" and "singapore-singapore" is "Singapore".
    /// </summary>
    public static string CityOf(string id)
    {
        id ??= "";
        static string Slug(string s) => new string(s.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');
        var city = id;
        foreach (var country in Regions.KnownCountries.Select(Slug).OrderByDescending(c => c.Length))
            if (id.Length > country.Length + 1 && id.EndsWith("-" + country, StringComparison.Ordinal)) { city = id[..^(country.Length + 1)]; break; }
        if (city == id && id.Length % 2 == 1 && id[id.Length / 2] == '-' && id[..(id.Length / 2)] == id[(id.Length / 2 + 1)..]) city = id[..(id.Length / 2)];   // a city that is its country
        return string.Join(" ", city.Split('-', StringSplitOptions.RemoveEmptyEntries).Select(w => char.ToUpperInvariant(w[0]) + w[1..]));
    }

    /// <summary>
    /// The review before a shared preset is saved: the game, what it allows and blocks with today's list (by city; by the ids read as
    /// words when the list isn't read yet), the cities that aren't in today's list by name, how it differs from the regions on now
    /// (<paramref name="blockedNow"/>), and that saving doesn't change the regions.
    /// </summary>
    public static string PresetQuestion(SharedPreset p, IReadOnlyList<RegionInfo> regions, IEnumerable<string> blockedNow = null)
    {
        static string Word(string id) => id.StartsWith("continent:", StringComparison.Ordinal) ? Loc.T(id["continent:".Length..]) : CityOf(id);
        string List(IReadOnlyList<string> l) => l.Count <= 12 ? string.Join(", ", l) : Loc.F("{0} and {1} more", string.Join(", ", l.Take(12)), l.Count - 12);
        var keep = p.Keep is { Count: > 0 };
        var lines = new List<string> { Loc.F("For {0}.", p.Game.Name) };
        if (regions is { Count: > 0 })
        {
            if (RegionPresets.Resolve(AsPreset(p), regions) is not { } resolved)
                lines.Add(keep ? Loc.T("None of the regions it allows is in Valve's list today.") : Loc.T("It blocks every region in today's list."));
            else
            {
                // what stays on says more than a long list of what goes off ("Europe + Dubai" is 9 cities, its off list 21)
                var blocked = resolved.Blocked;
                var on = regions.Where(r => !blocked.Contains(r.Id)).Select(r => r.City).Distinct().ToList();
                lines.Add(blocked.Count == 0 ? Loc.T("Allows every region.") : Loc.F("Allows {0} of {1} regions: {2}.", on.Count, regions.Count, List(on)));
                if (blocked.Count > 0) lines.Add(Loc.F("Blocks the remaining {0}.", blocked.Count));
                if (blockedNow != null)
                {
                    var now = new HashSet<string>(blockedNow, StringComparer.Ordinal);
                    now.IntersectWith(regions.Select(r => r.Id));
                    var turnsOn = regions.Where(r => now.Contains(r.Id) && !blocked.Contains(r.Id)).Select(r => r.City).ToList();
                    var turnsOff = regions.Where(r => !now.Contains(r.Id) && blocked.Contains(r.Id)).Select(r => r.City).ToList();
                    if (turnsOn.Count == 0 && turnsOff.Count == 0) lines.Add(Loc.T("The same regions you have on now."));
                    if (turnsOn.Count > 0) lines.Add(Loc.F("Compared with now, it turns on: {0}.", List(turnsOn)));
                    if (turnsOff.Count > 0) lines.Add(Loc.F("Compared with now, it turns off: {0}.", List(turnsOff)));
                }
            }
            if (Missing(p, regions) is { Count: > 0 } missing) lines.Add(Loc.F("Not in Valve's list today, so left out: {0}.", List(missing)));
        }
        else if (keep) lines.Add(Loc.F("Allows only: {0}.", List(p.Keep.Select(Word).ToList())));
        else if ((p.Blocked?.Count ?? 0) == 0) lines.Add(Loc.T("Allows every region."));
        else lines.Add(Loc.F("Blocks: {0}.", List(p.Blocked.Select(Word).ToList())));
        lines.Add(Loc.T("Saving does not change your current region settings."));
        return string.Join("\n", lines);
    }

    /// <summary>A free name for an import: the shared one, or "Name (2)"… when a preset has it already (cut to fit the limit).</summary>
    public static string FreePresetName(IReadOnlyList<RegionPreset> presets, string name)
    {
        bool Taken(string n) => presets?.Any(p => p != null && string.Equals(p.Name, n, StringComparison.OrdinalIgnoreCase)) == true;
        if (!Taken(name)) return name;
        for (var k = 2; ; k++)
        {
            var tail = $" ({k})";
            var n = (name.Length + tail.Length > RegionPresets.NameLimit ? name[..(RegionPresets.NameLimit - tail.Length)].TrimEnd() : name) + tail;
            if (!Taken(n)) return n;
        }
    }
}
