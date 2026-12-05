using System.Buffers;
using System.Globalization;
using System.Text;

namespace SRT.Core;

/// <summary>
/// Text written by someone else (a share code, the ideas list, a notice) before the app shows it: without the characters that turn
/// text around or hide it (the bidi marks that show "gpj.exe" as "exe.jpg", zero width, the tag characters above U+FFFF that a
/// check one UTF-16 unit at a time never sees), without control characters or line breaks, and never half a character.
/// </summary>
public static class PlainText
{
    /// <summary>
    /// The text with every hidden character left out and every control character or line break as one space (spaces are not
    /// collapsed). A lone surrogate (half a character) is left out too.
    /// </summary>
    public static string Strip(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        var sb = new StringBuilder(s.Length);
        var rest = s.AsSpan();
        while (!rest.IsEmpty)
        {
            var status = Rune.DecodeFromUtf16(rest, out var r, out var used);
            rest = rest[used..];
            if (status != OperationStatus.Done) continue;
            var cat = Rune.GetUnicodeCategory(r);
            if (cat == UnicodeCategory.Format) continue;
            if (Rune.IsControl(r) || cat is UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator) sb.Append(' ');
            else sb.Append(r.ToString());
        }
        return sb.ToString();
    }

    /// <summary>The first <paramref name="max"/> UTF-16 units at most, never cutting a character in two.</summary>
    public static string Cut(string s, int max)
    {
        if (s == null || s.Length <= max) return s;
        var n = Math.Max(0, max);
        if (n > 0 && char.IsHighSurrogate(s[n - 1])) n--;
        return s[..n];
    }
}
