using System.Buffers.Binary;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace SRT.Core;

/// <summary>
/// A picture from this PC for the Discord page's own image: Discord takes only links, so the picture goes to catbox.moe (a free image
/// host, no account) and its link fills the box. Only when you press Upload after being told it becomes public; never in the demo.
/// <list type="bullet">
/// <item>Only PNG, JPEG, GIF or WebP, by the first bytes (not the name), up to <see cref="MaxBytes"/>.</item>
/// <item>What a picture carries besides the picture (EXIF with the place a photo was taken, the camera, comments, XMP) is taken out
/// first (<see cref="Stripped"/>), and the file goes as "picture.png", never under its own name.</item>
/// <item>The answer is taken only as a catbox file link that may go to Discord (<see cref="LinkFrom"/>); anything else is an error.</item>
/// </list>
/// </summary>
public static class DiscordUpload
{
    /// <summary>Bigger than this isn't sent: a profile picture is small, and Discord shrinks it anyway.</summary>
    public const int MaxBytes = 8 * 1024 * 1024;
    public const string Endpoint = "https://catbox.moe/user/api.php";
    public const string Host = "catbox.moe";
    static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    /// <summary>The picture's kind by its first bytes: "png", "jpg", "gif", "webp", or null for anything else.</summary>
    public static string KindOf(ReadOnlySpan<byte> b) =>
        b.Length < 12 ? null
        : b[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }) ? "png"
        : b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF ? "jpg"
        : b[..4].SequenceEqual("GIF8"u8) ? "gif"
        : b[..4].SequenceEqual("RIFF"u8) && b[8..12].SequenceEqual("WEBP"u8) ? "webp"
        : null;

    /// <summary>Why this file can't go, or null: empty, too big, or not a PNG, JPEG, GIF or WebP.</summary>
    public static string Problem(byte[] bytes)
    {
        if (bytes == null || bytes.Length == 0) return Loc.T("The file is empty.");
        if (bytes.Length > MaxBytes) return Loc.F("The picture is bigger than {0} MB.", MaxBytes / (1024 * 1024));
        return KindOf(bytes) == null ? Loc.T("Only PNG, JPEG, GIF or WebP pictures.") : null;
    }

    /// <summary>The link catbox answered with, when it is one of its file links that may go to Discord; else null.</summary>
    public static string LinkFrom(string answer)
    {
        var a = answer?.Trim();
        if (a == null || !Regex.IsMatch(a, @"^https://files\.catbox\.moe/[A-Za-z0-9]{4,32}\.(png|jpe?g|gif|webp)$", RegexOptions.CultureInvariant)) return null;
        return DiscordText.ImageUrlProblem(a) == null ? a : null;
    }

    /// <summary>
    /// Sends the picture (already checked and stripped) and gives its link, or the reason it didn't go. <paramref name="handler"/>: for
    /// the tests, a catbox that answers without the internet.
    /// </summary>
    public static async Task<(string Link, string Error)> Send(byte[] picture, HttpMessageHandler handler = null, CancellationToken ct = default)
    {
        if (Problem(picture) is string p) return (null, p);
        var kind = KindOf(picture);
        using var http = handler == null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        http.Timeout = Timeout;
        http.DefaultRequestHeaders.UserAgent.ParseAdd(AppIds.UserAgent);
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent("fileupload"), "reqtype");
        var file = new ByteArrayContent(picture);
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(kind == "jpg" ? "image/jpeg" : "image/" + kind);
        form.Add(file, "fileToUpload", "picture." + kind);
        try
        {
            using var r = await http.PostAsync(Endpoint, form, ct).ConfigureAwait(false);
            var body = await r.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!r.IsSuccessStatusCode) return (null, Loc.F("catbox.moe didn't take the picture ({0}). Try again later, or paste a link.", (int)r.StatusCode));
            return LinkFrom(body.Length > 512 ? null : body) is string link ? (link, null)
                : (null, Loc.T("catbox.moe answered without a link. Try again later, or paste a link."));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            return (null, Loc.F("Couldn't reach catbox.moe ({0}). Try again later, or paste a link.", ex.Message));
        }
    }

    // ------------------------------------------------------------ What a picture carries besides the picture

    /// <summary>
    /// The picture without what it carries besides it: JPEG's APP1 to APP15 and comments (EXIF, XMP, the camera, the place), PNG's text,
    /// time and EXIF chunks, WebP's EXIF and XMP chunks (and their flags), GIF's comments. The picture itself is not touched. A file
    /// that doesn't read as expected comes back null: it isn't sent.
    /// </summary>
    public static byte[] Stripped(byte[] b)
    {
        try
        {
            return KindOf(b) switch
            {
                "jpg" => Jpeg(b),
                "png" => Png(b),
                "webp" => Webp(b),
                "gif" => Gif(b),
                _ => null,
            };
        }
        catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or InvalidDataException) { return null; }
    }

    static byte[] Jpeg(byte[] b)
    {
        using var o = new MemoryStream(b.Length);
        o.Write(b, 0, 2);   // SOI
        var i = 2;
        while (i + 4 <= b.Length)
        {
            if (b[i] != 0xFF) throw new InvalidDataException("not a marker");
            var m = b[i + 1];
            if (m == 0xFF) { i++; continue; }   // fill byte
            if (m == 0xDA)   // start of scan: the picture itself, to the end
            {
                o.Write(b, i, b.Length - i);
                return o.ToArray();
            }
            var len = BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(i + 2));
            if (len < 2 || i + 2 + len > b.Length) throw new InvalidDataException("cut segment");
            var drop = m is >= 0xE1 and <= 0xEF || m == 0xFE;   // APP1 to APP15 (EXIF, XMP, the colour profile, makers' notes) and comments
            if (!drop) o.Write(b, i, 2 + len);
            i += 2 + len;
        }
        throw new InvalidDataException("no picture data");
    }

    static readonly string[] PngDrop = ["tEXt", "zTXt", "iTXt", "eXIf", "tIME"];

    static byte[] Png(byte[] b)
    {
        using var o = new MemoryStream(b.Length);
        o.Write(b, 0, 8);
        var i = 8;
        while (i + 12 <= b.Length)
        {
            var len = (int)BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(i));
            if (len < 0 || i + 12 + len > b.Length) throw new InvalidDataException("cut chunk");
            var type = System.Text.Encoding.ASCII.GetString(b, i + 4, 4);
            if (!PngDrop.Contains(type)) o.Write(b, i, 12 + len);
            i += 12 + len;
            if (type == "IEND") return o.ToArray();
        }
        throw new InvalidDataException("no IEND");
    }

    static byte[] Webp(byte[] b)
    {
        using var o = new MemoryStream(b.Length);
        o.Write(b, 0, 12);
        var i = 12;
        var vp8x = -1;
        while (i + 8 <= b.Length)
        {
            var type = System.Text.Encoding.ASCII.GetString(b, i, 4);
            var len = (int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(i + 4));
            var whole = 8 + len + (len & 1);   // chunks are padded to an even size
            if (len < 0 || i + 8 + len > b.Length) throw new InvalidDataException("cut chunk");
            whole = Math.Min(whole, b.Length - i);
            if (type is not ("EXIF" or "XMP "))
            {
                if (type == "VP8X") vp8x = (int)o.Position;
                o.Write(b, i, whole);
            }
            i += whole;
        }
        var r = o.ToArray();
        if (vp8x >= 0 && vp8x + 8 < r.Length) r[vp8x + 8] &= unchecked((byte)~0x0C);   // no EXIF (0x08) nor XMP (0x04) any more
        BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(4), (uint)(r.Length - 8));
        return r;
    }

    static byte[] Gif(byte[] b)
    {
        // Header (6) and the logical screen (7), then the global colour table; blocks to the trailer, comment extensions left out
        using var o = new MemoryStream(b.Length);
        var i = 13;
        if (b.Length < 14) throw new InvalidDataException("too short");
        if ((b[10] & 0x80) != 0) i += 3 * (1 << ((b[10] & 0x07) + 1));
        if (i > b.Length) throw new InvalidDataException("cut table");
        o.Write(b, 0, i);
        while (i < b.Length)
        {
            var start = i;
            switch (b[i])
            {
                case 0x3B: o.WriteByte(0x3B); return o.ToArray();   // trailer
                case 0x21:   // extension: label, then sub-blocks
                {
                    var label = b[i + 1];
                    i = SkipBlocks(b, i + 2);
                    if (label != 0xFE) o.Write(b, start, i - start);   // 0xFE: comment
                    break;
                }
                case 0x2C:   // image: descriptor (10), local table, LZW size, sub-blocks
                {
                    var flags = b[i + 9];
                    i += 10;
                    if ((flags & 0x80) != 0) i += 3 * (1 << ((flags & 0x07) + 1));
                    i = SkipBlocks(b, i + 1);
                    o.Write(b, start, i - start);
                    break;
                }
                default: throw new InvalidDataException("unknown block");
            }
        }
        throw new InvalidDataException("no trailer");
    }

    static int SkipBlocks(byte[] b, int i)
    {
        while (true)
        {
            if (i >= b.Length) throw new InvalidDataException("cut blocks");
            var n = b[i];
            i += 1 + n;
            if (n == 0) return i;
        }
    }
}
