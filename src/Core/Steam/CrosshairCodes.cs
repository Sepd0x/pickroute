using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;

namespace SRT.Core;

// ------------------------------------------------------------ CS2 crosshair share codes
//
// The byte layouts and the decoding rules are ported from csgo-sharecode 7.0.0 by AkiVer (MIT License,
// https://github.com/akiver/csgo-sharecode, notice in THIRD-PARTY-NOTICES). The tests use the codes of its test suite.

/// <summary>
/// The layout of a share code. <see cref="LegacyV1"/>, <see cref="LegacyV3"/> and <see cref="LegacyV4"/> are the
/// CSGO-xxxxx-xxxxx-xxxxx-xxxxx-xxxxx codes (CS:GO era, CS2 of 23 Sep 2026, CS2 of 24 Sep 2026); <see cref="Cs2V1"/> is
/// the CS + 44 characters code CS2 makes since its update of 30 Sep 2026 (build 1.41.8.8).
/// </summary>
public enum XhFormat { LegacyV1, LegacyV3, LegacyV4, Cs2V1 }

/// <summary>
/// A crosshair as a share code holds it: every field of every format. In <see cref="XhFormat.LegacyV1"/> length, gap and
/// thickness are the old units (tenths); in the others they are whole pixels on a screen <see cref="ScreenHeight"/> high.
/// </summary>
public sealed record ShareCrosshair
{
    public XhFormat Format { get; init; } = XhFormat.Cs2V1;
    /// <summary>cl_crosshairstyle. Since Sep 2026: 0 Dynamic Cross, 1 Dynamic Circle, 2 Dynamic Cross (Legacy), 3 Static Circle,
    /// 4 Static Cross, 5 Static Cross (Shot Feedback), 6 Dot Only, 7 Dynamic Quad, 8 Static Square, 9 Static Quad.</summary>
    public int Style { get; init; }
    public bool FollowRecoil { get; init; }
    public bool CenterDot { get; init; }
    public bool TStyle { get; init; }
    /// <summary>0 none, 1 all round, 2 half (top and left). The older formats only have 0 and 1.</summary>
    public int OutlineMode { get; init; }
    public int Red { get; init; }
    public int Green { get; init; }
    public int Blue { get; init; }
    public int Alpha { get; init; }
    public int OutlineRed { get; init; }
    public int OutlineGreen { get; init; }
    public int OutlineBlue { get; init; }
    public int OutlineAlpha { get; init; } = 255;
    public double Gap { get; init; }
    public double Length { get; init; }
    public double Thickness { get; init; }
    public int DynamicSpreadLimit { get; init; }
    public int SplitDistance { get; init; }
    public double InnerSplitAlpha { get; init; }
    public double OuterSplitAlpha { get; init; }
    public double SplitSizeRatio { get; init; }
    public int ScreenHeight { get; init; }
    /// <summary>cl_ironsight_dot_scale (0.1 to 2) and cl_ironsight_usecrosshaircolor: only in <see cref="XhFormat.Cs2V1"/>.</summary>
    public double ScopeDotScale { get; init; } = 1;
    public bool ScopeDotUseCrosshairColor { get; init; }
    // Only in LegacyV1
    /// <summary>Outline thickness (0.5 steps).</summary>
    public double Outline { get; init; }
    /// <summary>cl_crosshaircolor: 0 red, 1 green, 2 yellow, 3 blue, 4 cyan, 5 custom (red/green/blue).</summary>
    public int Color { get; init; }
    public double FixedGap { get; init; }
    public bool AlphaEnabled { get; init; }
    public bool DeployedWeaponGap { get; init; }
}

public static class CrosshairCode
{
    /// <summary>Base 57: no I, g, l, 0 or 1.</summary>
    public const string Dictionary = "ABCDEFGHJKLMNOPQRSTUVWXYZabcdefhijkmnopqrstuvwxyz23456789";
    const int LegacyBytes = 18, LegacyChars = 25, Cs2Bytes = 32, Cs2Chars = 44;
    static readonly Regex LegacyRx = new($"^CSGO(-?[{Dictionary}]{{5}}){{5}}$");
    static readonly Regex Cs2Rx = new($"^CS[{Dictionary}]{{{Cs2Chars}}}$");
    // A code inside a longer text (a message, a page): the new one first, so "CSGO-..." isn't read as part of one.
    static readonly Regex FindRx = new($@"(?<![{Dictionary}-])(CSGO(?:-[{Dictionary}]{{5}}){{5}}|CS[{Dictionary}]{{{Cs2Chars}}})(?![{Dictionary}-])");

    /// <summary>True for a code of the CS2 container (CS + 44 characters, what CS2 makes and imports today).</summary>
    public static bool IsCs2(string code) => code != null && Cs2Rx.IsMatch(code.Trim());

    /// <summary>True for a CSGO-xxxxx-... code: a match code or an older crosshair code.</summary>
    public static bool IsLegacy(string code) => code != null && LegacyRx.IsMatch(code.Trim());

    /// <summary>The first crosshair code in a text (pasted with the words around it), or null.</summary>
    public static string Find(string text) => text == null ? null : FindRx.Match(text) is { Success: true } m ? m.Groups[1].Value : null;

    public static bool TryDecode(string code, out ShareCrosshair crosshair)
    {
        try { crosshair = Decode(code); return true; }
        catch (FormatException) { crosshair = null; return false; }
    }

    /// <summary>The crosshair of a code, with the values CS2 applies (it clamps them on import). Throws FormatException.</summary>
    public static ShareCrosshair Decode(string code)
    {
        code = code?.Trim() ?? throw new FormatException("not a crosshair code");
        if (Cs2Rx.IsMatch(code))
        {
            var b = CharsToBytes(code[2..], Cs2Bytes);
            Checksum(b);
            return b[1] == 1 ? DecodeCs2V1(b) : throw new FormatException("a crosshair code of a newer CS2 version");
        }
        if (LegacyRx.IsMatch(code))
        {
            var b = CharsToBytes(code.Replace("CSGO", "").Replace("-", ""), LegacyBytes);
            Checksum(b);
            return b[1] switch
            {
                1 => DecodeLegacyV1(b),
                3 => DecodeLegacyV3(b),
                4 => DecodeLegacyV4(b),
                _ => throw new FormatException("not a crosshair code"),   // 2 never existed; a match code lands here too
            };
        }
        throw new FormatException("not a crosshair code");
    }

    /// <summary>The code of a crosshair, in its own format.</summary>
    public static string Encode(ShareCrosshair c)
    {
        var b = c.Format switch
        {
            XhFormat.LegacyV1 => LegacyV1Bytes(c),
            XhFormat.LegacyV3 => LegacyV3Bytes(c),
            XhFormat.LegacyV4 => LegacyV4Bytes(c),
            _ => Cs2V1Bytes(c),
        };
        b[0] = (byte)(b.Skip(1).Sum(x => x) & 0xff);
        if (c.Format == XhFormat.Cs2V1) return "CS" + BytesToChars(b, Cs2Chars);
        var s = BytesToChars(b, LegacyChars);
        return $"CSGO-{s[..5]}-{s[5..10]}-{s[10..15]}-{s[15..20]}-{s[20..]}";
    }

    // ------------------------------------------------------------ The base 57 number

    /// <summary>The characters are a number in base 57, least significant first; its bytes are big-endian.</summary>
    static byte[] CharsToBytes(string chars, int length)
    {
        var big = BigInteger.Zero;
        for (var i = chars.Length - 1; i >= 0; i--) big = big * Dictionary.Length + Dictionary.IndexOf(chars[i]);
        var bytes = big.ToByteArray(isUnsigned: true, isBigEndian: true);
        if (bytes.Length > length) throw new FormatException("not a crosshair code");   // more than the format holds
        var o = new byte[length];
        bytes.CopyTo(o, length - bytes.Length);
        return o;
    }

    static string BytesToChars(byte[] bytes, int count)
    {
        var big = new BigInteger(bytes, isUnsigned: true, isBigEndian: true);
        var s = new char[count];
        for (var i = 0; i < count; i++)
        {
            s[i] = Dictionary[(int)(big % Dictionary.Length)];
            big /= Dictionary.Length;
        }
        return new string(s);
    }

    /// <summary>Byte 0 of every crosshair code is the sum of the others.</summary>
    static void Checksum(byte[] b)
    {
        if (b[0] != (b.Skip(1).Sum(x => x) & 0xff)) throw new FormatException("the code has a typo (its check doesn't match)");
    }

    static int Clamp(double v, int min, int max) => (int)Math.Clamp(Math.Round(v, MidpointRounding.AwayFromZero), min, max);
    static int Bit(bool v) => v ? 1 : 0;

    // ------------------------------------------------------------ cs2-v1: 32 bytes

    const int GapMin = -3840, GapMax = 3840;

    static ShareCrosshair DecodeCs2V1(byte[] b)
    {
        var height = b[2] | (b[3] << 8);
        if (height == 0) throw new FormatException("CS2 refuses this code (its screen height is 0)");
        // Bytes 18 to 21: a little-endian bit field, four 7-bit values then the scope dot colour flag at bit 28.
        var bits = (uint)(b[18] | (b[19] << 8) | (b[20] << 16) | (b[21] << 24));
        // CS2 raises the screen height to 240 and caps each field to its ConVar's range on import: the same here.
        return new ShareCrosshair
        {
            Format = XhFormat.Cs2V1,
            Style = Math.Min(b[4] & 0x1f, 9),
            FollowRecoil = (b[4] & 0x20) != 0,
            CenterDot = (b[4] & 0x40) != 0,
            TStyle = (b[4] & 0x80) != 0,
            OutlineMode = Math.Min(b[13] >> 6, 2),
            Red = b[5], Green = b[6], Blue = b[7], Alpha = b[8],
            OutlineRed = b[9], OutlineGreen = b[10], OutlineBlue = b[11], OutlineAlpha = b[12],
            Gap = Math.Clamp((int)(short)(b[14] | (b[15] << 8)), GapMin, GapMax),
            Length = b[16],
            Thickness = Math.Min(b[13] & 0x3f, 32),
            DynamicSpreadLimit = b[17],
            SplitDistance = (int)(bits & 0x7f),
            InnerSplitAlpha = Math.Min((bits >> 7) & 0x7f, 100) / 100.0,
            OuterSplitAlpha = (Math.Min((bits >> 14) & 0x7f, 70) + 30) / 100.0,
            SplitSizeRatio = Math.Min((bits >> 21) & 0x7f, 100) / 100.0,
            ScreenHeight = Math.Max(height, 240),
            ScopeDotScale = Math.Min((b[22] + 10) / 100.0, 2),
            ScopeDotUseCrosshairColor = ((bits >> 28) & 1) == 1,
        };
    }

    static byte[] Cs2V1Bytes(ShareCrosshair c)
    {
        // Rounded, not cut: 0.29 * 100 is 28.999999999999996
        var inner = Clamp(Math.Clamp(c.InnerSplitAlpha, 0, 1) * 100, 0, 100);
        var outer = Clamp(Math.Clamp(c.OuterSplitAlpha, 0.3, 1) * 100, 30, 100) - 30;
        var ratio = Clamp(Math.Clamp(c.SplitSizeRatio, 0, 1) * 100, 0, 100);
        var bits = (uint)Clamp(c.SplitDistance, 0, 127) | (uint)inner << 7 | (uint)outer << 14 | (uint)ratio << 21 | (uint)Bit(c.ScopeDotUseCrosshairColor) << 28;
        var height = Clamp(c.ScreenHeight, 0, 65535);
        var gap = Clamp(c.Gap, GapMin, GapMax);
        var b = new byte[Cs2Bytes];
        b[1] = 1;
        b[2] = (byte)(height & 0xff);
        b[3] = (byte)(height >> 8);
        b[4] = (byte)(Clamp(c.Style, 0, 9) | Bit(c.FollowRecoil) << 5 | Bit(c.CenterDot) << 6 | Bit(c.TStyle) << 7);
        b[5] = (byte)Clamp(c.Red, 0, 255);
        b[6] = (byte)Clamp(c.Green, 0, 255);
        b[7] = (byte)Clamp(c.Blue, 0, 255);
        b[8] = (byte)Clamp(c.Alpha, 0, 255);
        b[9] = (byte)Clamp(c.OutlineRed, 0, 255);
        b[10] = (byte)Clamp(c.OutlineGreen, 0, 255);
        b[11] = (byte)Clamp(c.OutlineBlue, 0, 255);
        b[12] = (byte)Clamp(c.OutlineAlpha, 0, 255);
        b[13] = (byte)(Clamp(c.Thickness, 0, 32) | Clamp(c.OutlineMode, 0, 2) << 6);
        b[14] = (byte)(gap & 0xff);
        b[15] = (byte)((gap >> 8) & 0xff);
        b[16] = (byte)Clamp(c.Length, 0, 255);
        b[17] = (byte)Clamp(c.DynamicSpreadLimit, 0, 255);
        b[18] = (byte)(bits & 0xff);
        b[19] = (byte)((bits >> 8) & 0xff);
        b[20] = (byte)((bits >> 16) & 0xff);
        b[21] = (byte)(bits >> 24);
        b[22] = (byte)(Clamp(Math.Clamp(c.ScopeDotScale, 0.1, 2) * 100, 10, 200) - 10);
        return b;
    }

    // ------------------------------------------------------------ legacy: 18 bytes

    static ShareCrosshair DecodeLegacyV1(byte[] b) => new()
    {
        Format = XhFormat.LegacyV1,
        Gap = (sbyte)b[2] / 10.0,
        Outline = b[3] / 2.0,
        Red = b[4], Green = b[5], Blue = b[6], Alpha = b[7],
        SplitDistance = b[8] & 7,
        FollowRecoil = ((b[8] >> 4) & 8) == 8,
        FixedGap = (sbyte)b[9] / 10.0,
        Color = b[10] & 7,
        OutlineMode = (b[10] & 8) == 8 ? 1 : 0,
        InnerSplitAlpha = (b[10] >> 4) / 10.0,
        OuterSplitAlpha = (b[11] & 0xf) / 10.0,
        SplitSizeRatio = (b[11] >> 4) / 10.0,
        Thickness = b[12] / 10.0,
        CenterDot = ((b[13] >> 4) & 1) == 1,
        DeployedWeaponGap = ((b[13] >> 4) & 2) == 2,
        AlphaEnabled = ((b[13] >> 4) & 4) == 4,
        TStyle = ((b[13] >> 4) & 8) == 8,
        Style = (b[13] & 0xf) >> 1,
        Length = b[14] / 10.0,
    };

    /// <summary>legacy-v3 and v4 share everything but the outline: bytes 10 to 13 are a little-endian bit field.</summary>
    static ShareCrosshair DecodePixels(byte[] b, XhFormat f)
    {
        var bits = (uint)(b[10] | (b[11] << 8) | (b[12] << 16) | (b[13] << 24));
        return new ShareCrosshair
        {
            Format = f,
            Style = b[2] & 0xf,
            FollowRecoil = (b[2] & 0x10) != 0,
            CenterDot = (b[2] & 0x40) != 0,
            TStyle = (b[2] & 0x80) != 0,
            Red = b[3], Green = b[4], Blue = b[5], Alpha = b[6],
            Gap = b[7],
            Length = b[8],
            DynamicSpreadLimit = b[9],
            SplitDistance = (int)(bits & 0x7f),
            InnerSplitAlpha = ((bits >> 7) & 0x1f) / 20.0,
            OuterSplitAlpha = (((bits >> 12) & 0xf) + 6) / 20.0,
            SplitSizeRatio = ((bits >> 16) & 0x7f) / 100.0,
            Thickness = (bits >> 23) & 0x1f,
            ScreenHeight = b[14] | (b[15] << 8),
        };
    }

    static ShareCrosshair DecodeLegacyV3(byte[] b) => DecodePixels(b, XhFormat.LegacyV3) with { OutlineMode = (b[2] & 0x20) != 0 ? 1 : 0 };

    static ShareCrosshair DecodeLegacyV4(byte[] b) => DecodePixels(b, XhFormat.LegacyV4) with { OutlineMode = (b[13] >> 4) & 3 };

    static byte[] LegacyV1Bytes(ShareCrosshair c) => new byte[]
    {
        0, 1,
        (byte)(Clamp(c.Gap * 10, -128, 127) & 0xff),
        (byte)Clamp(c.Outline * 2, 0, 255),
        (byte)Clamp(c.Red, 0, 255), (byte)Clamp(c.Green, 0, 255), (byte)Clamp(c.Blue, 0, 255), (byte)Clamp(c.Alpha, 0, 255),
        (byte)(Clamp(c.SplitDistance, 0, 7) | Bit(c.FollowRecoil) << 7),
        (byte)(Clamp(c.FixedGap * 10, -128, 127) & 0xff),
        (byte)(Clamp(c.Color, 0, 7) | Bit(c.OutlineMode > 0) << 3 | Clamp(c.InnerSplitAlpha * 10, 0, 15) << 4),
        (byte)(Clamp(c.OuterSplitAlpha * 10, 0, 15) | Clamp(c.SplitSizeRatio * 10, 0, 15) << 4),
        (byte)Clamp(c.Thickness * 10, 0, 255),
        (byte)(Clamp(c.Style, 0, 7) << 1 | Bit(c.CenterDot) << 4 | Bit(c.DeployedWeaponGap) << 5 | Bit(c.AlphaEnabled) << 6 | Bit(c.TStyle) << 7),
        (byte)Clamp(c.Length * 10, 0, 255),
        0, 0, 0,
    };

    static byte[] PixelBytes(ShareCrosshair c, int maxStyle)
    {
        var inner = Clamp(Math.Clamp(c.InnerSplitAlpha, 0, 1) * 20, 0, 20);
        var outer = Clamp(Math.Clamp(c.OuterSplitAlpha, 0.3, 1) * 20, 6, 20) - 6;
        var ratio = Clamp(Math.Clamp(c.SplitSizeRatio, 0, 1) * 100, 0, 100);
        var bits = (uint)Clamp(c.SplitDistance, 0, 127) | (uint)inner << 7 | (uint)outer << 12 | (uint)ratio << 16 | (uint)Clamp(c.Thickness, 0, 31) << 23;
        var height = Clamp(c.ScreenHeight, 0, 65535);
        return new byte[]
        {
            0, 0,
            (byte)(Clamp(c.Style, 0, maxStyle) | Bit(c.FollowRecoil) << 4 | Bit(c.CenterDot) << 6 | Bit(c.TStyle) << 7),
            (byte)Clamp(c.Red, 0, 255), (byte)Clamp(c.Green, 0, 255), (byte)Clamp(c.Blue, 0, 255), (byte)Clamp(c.Alpha, 0, 255),
            (byte)Clamp(c.Gap, 0, 255), (byte)Clamp(c.Length, 0, 255), (byte)Clamp(c.DynamicSpreadLimit, 0, 255),
            (byte)(bits & 0xff), (byte)((bits >> 8) & 0xff), (byte)((bits >> 16) & 0xff), (byte)(bits >> 24),
            (byte)(height & 0xff), (byte)(height >> 8),
            0, 0,
        };
    }

    static byte[] LegacyV3Bytes(ShareCrosshair c)
    {
        var b = PixelBytes(c, 7);
        b[1] = 3;
        b[2] |= (byte)(Bit(c.OutlineMode > 0) << 5);
        return b;
    }

    static byte[] LegacyV4Bytes(ShareCrosshair c)
    {
        var b = PixelBytes(c, 8);
        b[1] = 4;
        b[13] |= (byte)(Clamp(c.OutlineMode, 0, 2) << 4);
        return b;
    }

    // ------------------------------------------------------------ To the code CS2 imports today

    /// <summary>The colours of cl_crosshaircolor 0 to 4 (5 is custom: red/green/blue).</summary>
    static readonly (int R, int G, int B)[] Presets = { (250, 50, 50), (50, 250, 50), (250, 250, 50), (50, 50, 250), (50, 250, 250) };

    /// <summary>
    /// The crosshair in the format CS2 imports today (<see cref="XhFormat.Cs2V1"/>). The legacy-v3/v4 codes convert exactly (the
    /// outline turns black, the scope dot keeps CS2's defaults). A legacy-v1 code (from before 23 Sep 2026) has no pixels, so it is
    /// drawn at <paramref name="height"/>: length and thickness in 1/480 of the screen, the gap 4 + the value, as the app draws an
    /// older crosshair; the outline width and the style are approximate (the old styles don't map one to one).
    /// </summary>
    public static ShareCrosshair ToCs2(ShareCrosshair c, int height = 1080)
    {
        if (c.Format == XhFormat.Cs2V1) return c;
        if (c.Format != XhFormat.LegacyV1)
            return c with { Format = XhFormat.Cs2V1, OutlineRed = 0, OutlineGreen = 0, OutlineBlue = 0, OutlineAlpha = 255, ScopeDotScale = 1, ScopeDotUseCrosshairColor = false };
        var k = height / 480.0;
        var (r, g, b) = c.Color is >= 0 and < 5 ? Presets[c.Color] : (c.Red, c.Green, c.Blue);
        return new ShareCrosshair
        {
            Format = XhFormat.Cs2V1,
            // Old 1 and 4 were static, 5 the legacy dynamic one; 0, 2 and 3 the classic dynamic one.
            Style = c.Style switch { 1 or 4 => 4, 5 => 2, _ => 0 },
            FollowRecoil = c.FollowRecoil, CenterDot = c.CenterDot, TStyle = c.TStyle, OutlineMode = c.OutlineMode > 0 ? 1 : 0,
            Red = r, Green = g, Blue = b, Alpha = c.AlphaEnabled ? c.Alpha : 255,
            OutlineRed = 0, OutlineGreen = 0, OutlineBlue = 0, OutlineAlpha = 255,
            Length = Math.Round(c.Length * k, MidpointRounding.ToEven),
            Gap = Math.Round(4 + c.Gap, MidpointRounding.ToEven),
            Thickness = Math.Max(1, Math.Round(c.Thickness * k, MidpointRounding.ToEven)),
            DynamicSpreadLimit = DefaultSpreadLimit,
            SplitDistance = c.SplitDistance, InnerSplitAlpha = c.InnerSplitAlpha, OuterSplitAlpha = Math.Max(0.3, c.OuterSplitAlpha), SplitSizeRatio = c.SplitSizeRatio,
            ScreenHeight = height, ScopeDotScale = 1,
        };
    }

    /// <summary>The code CS2 imports today for any crosshair code (null if it isn't one).</summary>
    public static string ToCurrent(string code, int height = 1080) => TryDecode(code, out var c) ? Encode(ToCs2(c, height)) : null;

    // ------------------------------------------------------------ ConVars

    static string N(double v) => v.ToString(CultureInfo.InvariantCulture);

    /// <summary>The ConVars a crosshair sets, in the user convars file (the older keys for a legacy-v1 crosshair, the pixel ones else).</summary>
    public static List<(string Key, string Value)> ToConvars(ShareCrosshair c)
    {
        if (c.Format == XhFormat.LegacyV1)
            return new()
            {
                ("cl_crosshair_drawoutline", Bit(c.OutlineMode > 0).ToString()),
                ("cl_crosshair_dynamic_maxdist_splitratio", N(c.SplitSizeRatio)),
                ("cl_crosshair_dynamic_splitalpha_innermod", N(c.InnerSplitAlpha)),
                ("cl_crosshair_dynamic_splitalpha_outermod", N(c.OuterSplitAlpha)),
                ("cl_crosshair_dynamic_splitdist", N(c.SplitDistance)),
                ("cl_crosshair_outlinethickness", N(c.Outline)),
                ("cl_crosshair_t", Bit(c.TStyle).ToString()),
                ("cl_crosshairalpha", N(c.Alpha)),
                ("cl_crosshaircolor", N(c.Color)),
                ("cl_crosshaircolor_b", N(c.Blue)),
                ("cl_crosshaircolor_g", N(c.Green)),
                ("cl_crosshaircolor_r", N(c.Red)),
                ("cl_crosshairdot", Bit(c.CenterDot).ToString()),
                ("cl_crosshairgap", N(c.Gap)),
                ("cl_crosshairgap_useweaponvalue", Bit(c.DeployedWeaponGap).ToString()),
                ("cl_crosshairsize", N(c.Length)),
                ("cl_crosshairstyle", N(c.Style)),
                ("cl_crosshairthickness", N(c.Thickness)),
                ("cl_crosshairusealpha", Bit(c.AlphaEnabled).ToString()),
                ("cl_fixedcrosshairgap", N(c.FixedGap)),
                ("cl_crosshair_recoil", Bit(c.FollowRecoil).ToString()),
            };
        var l = new List<(string, string)>
        {
            ("cl_crosshair_drawoutline", N(c.OutlineMode)),
            ("cl_crosshair_dynamic_maxdist_splitratio", N(c.SplitSizeRatio)),
            ("cl_crosshair_dynamic_splitalpha_innermod", N(c.InnerSplitAlpha)),
            ("cl_crosshair_dynamic_splitalpha_outermod", N(c.OuterSplitAlpha)),
            ("cl_crosshair_dynamic_splitdist", N(c.SplitDistance)),
            ("cl_crosshair_dynamic_spread_limit", N(c.DynamicSpreadLimit)),
            ("cl_crosshair_gap", N(c.Gap)),
            ("cl_crosshair_length", N(c.Length)),
            ("cl_crosshair_recoil", Bit(c.FollowRecoil).ToString()),
            ("cl_crosshair_screen_height", N(c.ScreenHeight)),
            ("cl_crosshair_t", Bit(c.TStyle).ToString()),
            ("cl_crosshair_thickness", N(c.Thickness)),
            ("cl_crosshaircolor_a", N(c.Alpha)),
            ("cl_crosshaircolor_b", N(c.Blue)),
            ("cl_crosshaircolor_g", N(c.Green)),
            ("cl_crosshaircolor_r", N(c.Red)),
            ("cl_crosshairdot", Bit(c.CenterDot).ToString()),
        };
        if (c.Format == XhFormat.Cs2V1)
            l.AddRange(new[]
            {
                ("cl_crosshairoutline_a", N(c.OutlineAlpha)),
                ("cl_crosshairoutline_b", N(c.OutlineBlue)),
                ("cl_crosshairoutline_g", N(c.OutlineGreen)),
                ("cl_crosshairoutline_r", N(c.OutlineRed)),
            });
        l.Add(("cl_crosshairstyle", N(c.Style)));
        if (c.Format == XhFormat.Cs2V1) l.AddRange(new[] { ("cl_ironsight_dot_scale", N(c.ScopeDotScale)), ("cl_ironsight_usecrosshaircolor", Bit(c.ScopeDotUseCrosshairColor).ToString()) });
        return l;
    }

    /// <summary>The lines to paste in CS2's console: <c>cl_crosshair_gap "4"; ...</c>, one per line.</summary>
    public static string ConsoleText(ShareCrosshair c) => string.Join("\n", ToConvars(c).Select(x => $"{x.Key} \"{x.Value}\""));

    // Values for keys a file doesn't have. Taken from the CS2 defaults seen in codes made by the game; spread limit and the split
    // values are an assumption (CS2 doesn't document its defaults).
    const int DefaultSpreadLimit = 255;

    static double? Num(IReadOnlyDictionary<string, string> m, string k) =>
        m.TryGetValue(k, out var v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;

    static bool Flag(IReadOnlyDictionary<string, string> m, string k) => m.TryGetValue(k, out var v) && (v is "true" or "1" || Num(m, k) is double d && d != 0);

    /// <summary>
    /// The crosshair of an account's user convars (as <see cref="Cs2Config.Flatten"/> gives them), as the code CS2 makes today, so
    /// an account's crosshair can be shared or kept. A file from before Sep 2026 (no cl_crosshair_length, style under 7) is read as
    /// the older crosshair and converted (<see cref="ToCs2"/>). Null when the file has no crosshair keys.
    /// </summary>
    public static ShareCrosshair FromConvars(IReadOnlyDictionary<string, string> m, int height = 1080)
    {
        if (m == null || !m.Keys.Any(Cs2Config.IsCrosshairKey)) return null;
        double D(string k, double def) => Num(m, k) ?? def;
        int I(string k, int def, int min, int max) => Clamp(D(k, def), min, max);
        var pixels = m.ContainsKey("cl_crosshair_length") || D("cl_crosshairstyle", 0) >= 7;
        int Outline(int max) => m.TryGetValue("cl_crosshair_drawoutline", out var ov) ? ov switch { "true" => 1, "false" => 0, _ => I("cl_crosshair_drawoutline", 0, 0, max) } : -1;
        if (!pixels)
        {
            var old = new ShareCrosshair
            {
                Format = XhFormat.LegacyV1,
                Style = I("cl_crosshairstyle", 2, 0, 5),
                Length = D("cl_crosshairsize", 5), Gap = D("cl_crosshairgap", 1), Thickness = D("cl_crosshairthickness", 0.5),
                Outline = D("cl_crosshair_outlinethickness", 1), OutlineMode = Math.Max(0, Outline(1)),
                Color = I("cl_crosshaircolor", 1, 0, 5),
                Red = I("cl_crosshaircolor_r", 50, 0, 255), Green = I("cl_crosshaircolor_g", 250, 0, 255), Blue = I("cl_crosshaircolor_b", 50, 0, 255),
                Alpha = I("cl_crosshairalpha", 200, 0, 255), AlphaEnabled = !m.ContainsKey("cl_crosshairusealpha") || Flag(m, "cl_crosshairusealpha"),
                CenterDot = Flag(m, "cl_crosshairdot"), TStyle = Flag(m, "cl_crosshair_t"), FollowRecoil = Flag(m, "cl_crosshair_recoil"),
                SplitDistance = I("cl_crosshair_dynamic_splitdist", 7, 0, 7), InnerSplitAlpha = D("cl_crosshair_dynamic_splitalpha_innermod", 1),
                OuterSplitAlpha = D("cl_crosshair_dynamic_splitalpha_outermod", 0.5), SplitSizeRatio = D("cl_crosshair_dynamic_maxdist_splitratio", 0.3),
            };
            return ToCs2(old, height);
        }
        var outline = Outline(2);
        return new ShareCrosshair
        {
            Format = XhFormat.Cs2V1,
            Style = I("cl_crosshairstyle", 7, 0, 9),
            FollowRecoil = Flag(m, "cl_crosshair_recoil"), CenterDot = Flag(m, "cl_crosshairdot"), TStyle = Flag(m, "cl_crosshair_t"),
            OutlineMode = outline < 0 ? 1 : outline,   // without the key the new crosshair has its outline on, as the Configs page reads it
            Red = I("cl_crosshaircolor_r", 50, 0, 255), Green = I("cl_crosshaircolor_g", 250, 0, 255), Blue = I("cl_crosshaircolor_b", 50, 0, 255),
            Alpha = I("cl_crosshaircolor_a", 255, 0, 255),
            OutlineRed = I("cl_crosshairoutline_r", 0, 0, 255), OutlineGreen = I("cl_crosshairoutline_g", 0, 0, 255), OutlineBlue = I("cl_crosshairoutline_b", 0, 0, 255),
            OutlineAlpha = I("cl_crosshairoutline_a", 255, 0, 255),
            Gap = I("cl_crosshair_gap", 4, GapMin, GapMax), Length = I("cl_crosshair_length", 8, 0, 255), Thickness = I("cl_crosshair_thickness", 2, 0, 32),
            DynamicSpreadLimit = I("cl_crosshair_dynamic_spread_limit", DefaultSpreadLimit, 0, 255),
            SplitDistance = I("cl_crosshair_dynamic_splitdist", 7, 0, 127),
            InnerSplitAlpha = Math.Round(Math.Clamp(D("cl_crosshair_dynamic_splitalpha_innermod", 1), 0, 1), 2),
            OuterSplitAlpha = Math.Round(Math.Clamp(D("cl_crosshair_dynamic_splitalpha_outermod", 0.5), 0.3, 1), 2),
            SplitSizeRatio = Math.Round(Math.Clamp(D("cl_crosshair_dynamic_maxdist_splitratio", 0.3), 0, 1), 2),
            ScreenHeight = I("cl_crosshair_screen_height", 1080, 240, 65535),
            ScopeDotScale = Math.Round(Math.Clamp(D("cl_ironsight_dot_scale", 1), 0.1, 2), 2),
            ScopeDotUseCrosshairColor = Flag(m, "cl_ironsight_usecrosshaircolor"),
        };
    }

    /// <summary>The code of an account's crosshair (null without crosshair settings).</summary>
    public static string FromAccount(CfgSet s, int height = 1080) =>
        FromConvars(Cs2Config.Flatten(s?.Get(CfgPart.Convars), CfgPart.Convars), height) is ShareCrosshair c ? Encode(c) : null;

    /// <summary>
    /// The user convars file with the crosshair put in (values replaced where the key is, added at the end where it isn't), or null
    /// when the file isn't one this parser keeps exactly. The crosshair goes in the format CS2 reads today; the older keys stay, unused.
    /// </summary>
    public static string Apply(string convars, ShareCrosshair c)
    {
        if (convars == null || !Vcfg.RoundTrips(convars)) return null;
        var root = Vcfg.Parse(convars);
        var d = root.Child("config")?.Child("convars");
        if (d == null) return null;
        foreach (var (k, v) in ToConvars(ToCs2(c, c.ScreenHeight > 0 ? c.ScreenHeight : 1080))) d.Set(k, v);
        return Cs2Config.Crlf(Vcfg.Write(root));
    }

    /// <summary>
    /// The crosshair as an account gets it (<see cref="Apply"/>), read the way the Configs page reads an account's file: the same
    /// record its drawn preview (<c>CrosshairImage</c>) and its summary line take.
    /// </summary>
    public static Crosshair Preview(ShareCrosshair c)
    {
        var set = new CfgSet();
        set.Files[CfgPart.Convars] = Cs2Config.Crlf("\"config\"\n{\n\t\"convars\"\n\t{\n" + string.Concat(ToConvars(ToCs2(c, c.ScreenHeight > 0 ? c.ScreenHeight : 1080)).Select(x => $"\t\t\"{x.Key}\"\t\t\"{x.Value}\"\n")) + "\t}\n}\n");
        return Cs2Config.ReadCrosshair(set);
    }
}
