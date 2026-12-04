/* Copyright (c) 2024 Rick (rick 'at' gibbed 'dot' us)
 *
 * This software is provided 'as-is', without any express or implied
 * warranty. In no event will the authors be held liable for any damages
 * arising from the use of this software.
 *
 * Permission is granted to anyone to use this software for any purpose,
 * including commercial applications, and to alter it and redistribute it
 * freely, subject to the following restrictions:
 *
 * 1. The origin of this software must not be misrepresented; you must not
 *    claim that you wrote the original software. If you use this software
 *    in a product, an acknowledgment in the product documentation would
 *    be appreciated but is not required.
 *
 * 2. Altered source versions must be plainly marked as such, and must not
 *    be misrepresented as being the original software.
 *
 * 3. This notice may not be removed or altered from any source
 *    distribution.
 */

// ALTERED SOURCE VERSION. Based on SAM.Game (KeyValue.cs, KeyValueType.cs, StreamHelpers.cs and Manager.LoadUserGameStatsSchema,
// GetLocalizedString) of Steam Achievement Manager 7.0 (https://github.com/gibbed/SteamAchievementManager). Changes: reads from
// bytes with limits (file size, depth, string length, child count) and stops at the end of the data instead of reading past it;
// a broken file is a reason, never an exception; only the achievements are kept (no stats editor yet); "#" names fall back to
// the id as SAM shows them.

using System.Globalization;
using System.Text;

namespace SRT.Core;

/// <summary>A node of Valve's binary KeyValues (appcache/stats/UserGameStatsSchema_&lt;appid&gt;.bin).</summary>
public sealed class BinaryKv
{
    public enum Kind : byte { None = 0, String = 1, Int32 = 2, Float32 = 3, Pointer = 4, WideString = 5, Color = 6, UInt64 = 7, End = 8 }

    public string Name { get; init; } = "<root>";
    public Kind Type { get; init; }
    public object Value { get; init; }
    public List<BinaryKv> Children { get; } = new();
    public bool Valid { get; init; } = true;

    static readonly BinaryKv Missing = new() { Valid = false };

    /// <summary>The child with that name (any case), or an invalid node, so paths can be chained.</summary>
    public BinaryKv this[string key] => Children.FirstOrDefault(c => string.Equals(c.Name, key, StringComparison.OrdinalIgnoreCase)) ?? Missing;

    public string AsString(string fallback) => Valid && Value != null ? Convert.ToString(Value, CultureInfo.InvariantCulture) : fallback;

    public int AsInt(int fallback) => !Valid ? fallback : Value switch
    {
        string s => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : fallback,
        int i => i,
        float f => (int)f,
        ulong u => (int)(u & 0xFFFFFFFF),
        uint u => (int)u,
        _ => fallback,
    };

    public bool AsBool(bool fallback) => !Valid ? fallback : Value switch
    {
        string s => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v != 0 : fallback,
        int i => i != 0,
        float f => (int)f != 0,
        ulong u => u != 0,
        _ => fallback,
    };

    // Limits: real schemas are a few hundred KB at most, a few levels deep.
    public const int MaxBytes = 32 * 1024 * 1024, MaxDepth = 32, MaxString = 64 * 1024, MaxChildren = 200_000;

    /// <summary>Parses the whole file. Null and the reason when it isn't binary KeyValues this reader understands.</summary>
    public static BinaryKv Parse(byte[] data, out string why)
    {
        why = null;
        if (data == null || data.Length == 0) { why = "The file is empty."; return null; }
        if (data.Length > MaxBytes) { why = "The file is too big to be a stats schema."; return null; }
        var root = new BinaryKv();
        var pos = 0;
        var count = 0;
        try
        {
            ReadChildren(data, ref pos, root, 0, ref count);
            if (pos != data.Length) { why = "The file has data after its end."; return null; }
            return root;
        }
        catch (FormatException ex) { why = ex.Message; return null; }
    }

    static void ReadChildren(byte[] d, ref int pos, BinaryKv into, int depth, ref int count)
    {
        if (depth > MaxDepth) throw new FormatException("The file is nested too deep.");
        while (true)
        {
            if (pos >= d.Length) throw new FormatException("The file ends in the middle.");
            var type = (Kind)d[pos++];
            if (type == Kind.End) return;
            if (++count > MaxChildren) throw new FormatException("The file has too many entries.");
            var name = ReadString(d, ref pos);
            BinaryKv node;
            switch (type)
            {
                case Kind.None:
                    node = new BinaryKv { Name = name, Type = type };
                    ReadChildren(d, ref pos, node, depth + 1, ref count);
                    break;
                case Kind.String: node = new BinaryKv { Name = name, Type = type, Value = ReadString(d, ref pos) }; break;
                case Kind.Int32: node = new BinaryKv { Name = name, Type = type, Value = BitConverter.ToInt32(Take(d, ref pos, 4)) }; break;
                case Kind.Float32: node = new BinaryKv { Name = name, Type = type, Value = BitConverter.ToSingle(Take(d, ref pos, 4)) }; break;
                case Kind.UInt64: node = new BinaryKv { Name = name, Type = type, Value = BitConverter.ToUInt64(Take(d, ref pos, 8)) }; break;
                case Kind.Color:
                case Kind.Pointer: node = new BinaryKv { Name = name, Type = type, Value = BitConverter.ToUInt32(Take(d, ref pos, 4)) }; break;
                default: throw new FormatException($"Unknown entry type {(int)type}.");
            }
            into.Children.Add(node);
        }
    }

    static ReadOnlySpan<byte> Take(byte[] d, ref int pos, int n)
    {
        if (pos + n > d.Length) throw new FormatException("The file ends in the middle.");
        var s = d.AsSpan(pos, n);
        pos += n;
        return s;
    }

    static string ReadString(byte[] d, ref int pos)
    {
        var end = Array.IndexOf(d, (byte)0, pos, Math.Min(MaxString + 1, d.Length - pos));
        if (end < 0) throw new FormatException(d.Length - pos > MaxString ? "A text in the file is too long." : "The file ends in the middle.");
        var s = Encoding.UTF8.GetString(d, pos, end - pos);
        pos = end + 1;
        return s;
    }
}

/// <summary>An achievement as the game's schema defines it.</summary>
public sealed record AchievementDef(string Id, string Name, string Description, string Icon, string IconGray, bool Hidden, int Permission)
{
    /// <summary>Set by the game's servers only: SAM refuses to change these, and so does the app.</summary>
    public bool Protected => (Permission & 3) != 0;
}

public static class StatsSchema
{
    /// <summary>Where Steam keeps the schema it downloaded for a game.</summary>
    public static string FilePath(string steamDir, uint appId) =>
        Path.Combine(steamDir, "appcache", "stats", "UserGameStatsSchema_" + appId.ToString(CultureInfo.InvariantCulture) + ".bin");

    /// <summary>
    /// The achievements of the schema, in its order. <paramref name="language"/> is Steam's name for it ("english", "portuguese"...);
    /// a name or description missing in it falls back to English, then to the plain value, then to the id (name) or nothing.
    /// Null and the reason when the file doesn't parse or has no "stats" for the game.
    /// </summary>
    public static List<AchievementDef> Achievements(byte[] file, uint appId, string language, out string why)
    {
        var kv = BinaryKv.Parse(file, out why);
        if (kv == null) return null;
        var stats = kv[appId.ToString(CultureInfo.InvariantCulture)]["stats"];
        if (!stats.Valid) { why = "The schema has no stats for this game."; return null; }
        var list = new List<AchievementDef>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var stat in stats.Children)
        {
            if (!stat.Valid) continue;
            var t = stat["type"];
            var type = 0;
            // The newer schemas name the type, the older ones number it
            if (t.Valid && t.Type == BinaryKv.Kind.String && t.Value is string ts)
                type = ts.ToLowerInvariant() switch { "int" or "integer" => 1, "float" => 2, "avgrate" or "averagerate" => 3, "achievements" => 4, "groupachievements" => 5, _ => 0 };
            if (type == 0) type = stat["type_int"].Valid ? stat["type_int"].AsInt(0) : t.AsInt(0);
            if (type is not (4 or 5)) continue;
            foreach (var bits in stat.Children.Where(c => string.Equals(c.Name, "bits", StringComparison.OrdinalIgnoreCase)))
                foreach (var bit in bits.Children)
                {
                    var id = bit["name"].AsString("");
                    if (id.Length == 0 || !seen.Add(id)) continue;
                    var display = bit["display"];
                    var name = Localized(display["name"], language, id);
                    if (name.StartsWith('#')) name = id;   // an untranslated token, as SAM shows it
                    list.Add(new AchievementDef(id, name, Localized(display["desc"], language, ""),
                        NullIfEmpty(display["icon"].AsString("")), NullIfEmpty(display["icon_gray"].AsString("")) ?? NullIfEmpty(display["icon"].AsString("")),
                        display["hidden"].AsBool(false), bit["permission"].AsInt(0)));
                }
        }
        return list;
    }

    static string NullIfEmpty(string s) => string.IsNullOrEmpty(s) ? null : s;

    /// <summary>SAM's GetLocalizedString: the language, then English, then the node's own value, then the fallback.</summary>
    public static string Localized(BinaryKv node, string language, string fallback)
    {
        var s = node[language ?? "english"].AsString("");
        if (s.Length == 0 && language != "english") s = node["english"].AsString("");
        if (s.Length == 0 && node.Type != BinaryKv.Kind.None) s = node.AsString("");
        return s.Length == 0 ? fallback : s;
    }
}
