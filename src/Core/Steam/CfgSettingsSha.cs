using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SRT.Core;

public static partial class Cs2Config
{
    /// <summary>
    /// One SHA-1 for the settings in a config file: two texts <see cref="SameSettings"/> takes as the same have the same one, and two it
    /// takes as different don't. So what CS2 writes again by itself as it closes (the order of the lines, "1.000000" as "1", "true" as
    /// "1", a key left out for "&lt;unbound&gt;", its cache times) doesn't change it. A text that can't be read as settings gets the
    /// SHA-1 of the text (<see cref="Sha"/>). Null for no file.
    /// </summary>
    /// <remarks>Saved in configs/state.json and read by later versions, so the same file must always give the same value: nothing here
    /// follows the language or the regional format of Windows.</remarks>
    public static string SettingsSha(CfgPart part, string text)
    {
        if (text == null) return null;
        // As SameText: the line endings and what is left blank at the end are not settings
        var map = Flatten(Lf(text).TrimEnd(), part);
        if (map.Count == 0) return Sha(text);
        var lines = new List<string>();
        foreach (var (key, value) in map)
        {
            if (part == CfgPart.Machine && IsVolatile(key)) continue;
            if (part == CfgPart.Keys && Unbound(value)) continue;   // as a key that isn't in the file
            // A number by its value (-0 is 0), anything else by its text. "Not a number" isn't the same as itself: by its text too
            var number = part == CfgPart.Keys ? null : NumberOf(value);
            var said = number is double d && !double.IsNaN(d)
                ? "#" + BitConverter.DoubleToInt64Bits(d == 0 ? 0 : d).ToString("X16", CultureInfo.InvariantCulture)
                : "=" + value;
            // With the lengths, no value can be taken for another key
            var name = key.ToUpperInvariant();
            lines.Add($"{name.Length.ToString(CultureInfo.InvariantCulture)}:{name}{said.Length.ToString(CultureInfo.InvariantCulture)}:{said}");
        }
        lines.Sort(StringComparer.Ordinal);
        return Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes("settings\n" + string.Join("\n", lines))));
    }
}
