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
    /// <summary>The most of catbox's answer that is read (a link is under 100 bytes): a longer one is an error, never read whole.</summary>
    public const int MaxAnswerBytes = 4096;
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
        // No redirects: followed, the picture would be sent again to wherever the answer pointed. The answer is one short line
        using var http = handler == null ? new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }, true) : new HttpClient(handler, disposeHandler: false);
        http.Timeout = Timeout;
        http.MaxResponseContentBufferSize = MaxAnswerBytes;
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
    /// The picture without what it carries besides it: JPEG's APP1 to APP15, comments and APP0's thumbnails (EXIF, XMP, the camera,
    /// the place, a small copy of the uncropped photo), every PNG
    /// chunk and every WebP chunk that doesn't draw the picture (text, time, EXIF, XMP, colour profiles, chunks a program made up; WebP's
    /// flags follow), GIF's comments and application blocks (XMP; the loop count
    /// stays). The picture ends at its own end (JPEG's end of image, PNG's IEND, WebP's RIFF size, GIF's trailer): what a file carries
    /// after it (a motion photo's video, a second picture with its own EXIF) is not sent. The picture itself is not touched. A file that
    /// doesn't read as expected comes back null: it isn't sent.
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
        var scans = 0;
        while (i + 2 <= b.Length)
        {
            if (b[i] != 0xFF) throw new InvalidDataException("not a marker");
            var m = b[i + 1];
            if (m == 0xFF) { i++; continue; }   // fill byte
            if (m == 0xD9)   // end of image: the picture ends here, and so does what is sent
            {
                if (scans == 0) throw new InvalidDataException("no picture data");
                o.Write(b, i, 2);
                return o.ToArray();
            }
            if (m is 0x01 or >= 0xD0 and <= 0xD7) { o.Write(b, i, 2); i += 2; continue; }   // markers with no length
            if (i + 4 > b.Length) throw new InvalidDataException("cut segment");
            var len = BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(i + 2));
            if (len < 2 || i + 2 + len > b.Length) throw new InvalidDataException("cut segment");
            var drop = m is >= 0xE1 and <= 0xEF || m == 0xFE;   // APP1 to APP15 (EXIF, XMP, the colour profile, makers' notes) and comments
            if (m == 0xE0) Jfif(b, i, len, o);
            else if (!drop) o.Write(b, i, 2 + len);
            i += 2 + len;
            if (m != 0xDA) continue;
            // Start of scan: the picture's data runs to the next marker (FF 00 is a data byte, FF D0 to D7 are restarts inside it).
            // A progressive JPEG has several scans with tables between them, so the segments go on until the end of image.
            scans++;
            var from = i;
            while (i + 1 < b.Length && !(b[i] == 0xFF && b[i + 1] != 0x00 && b[i + 1] is not (>= 0xD0 and <= 0xD7))) i++;
            if (i + 1 >= b.Length) throw new InvalidDataException("no end of image");
            o.Write(b, from, i - from);
        }
        throw new InvalidDataException("no end of image");
    }

    /// <summary>
    /// APP0 at <paramref name="i"/>: a JFIF header goes on with its version, units and density but without its thumbnail (a small copy
    /// of the photo as it was taken, before any crop); anything else in APP0 (a JFXX thumbnail, a program's own data) is left out.
    /// </summary>
    static void Jfif(byte[] b, int i, int len, Stream o)
    {
        const int Header = 14;   // "JFIF\0", version (2), units (1), density (2 + 2), thumbnail width and height (1 + 1)
        if (len < 7 || !b.AsSpan(i + 4, 5).SequenceEqual("JFIF\0"u8)) return;
        if (len <= 2 + Header) { o.Write(b, i, 2 + len); return; }   // no room for a thumbnail
        o.Write([0xFF, 0xE0, 0, 2 + Header]);
        o.Write(b, i + 4, Header - 2);
        o.Write([0, 0]);   // no thumbnail
    }

    // Only what draws the picture: the header, the palette, the pixels, transparency, how its colours read, and an animation's frames.
    // Every other chunk is left out: text (tEXt, zTXt, iTXt), eXIf, tIME, the colour profile, and chunks a program made up for itself.
    static readonly string[] PngKeep = ["IHDR", "PLTE", "IDAT", "IEND", "tRNS", "gAMA", "cHRM", "sRGB", "acTL", "fcTL", "fdAT"];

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
            if (PngKeep.Contains(type)) o.Write(b, i, 12 + len);
            i += 12 + len;
            if (type == "IEND") return o.ToArray();
        }
        throw new InvalidDataException("no IEND");
    }

    static byte[] Webp(byte[] b)
    {
        using var o = new MemoryStream(b.Length + 1);
        o.Write(b, 0, 12);
        // The picture ends where its RIFF header says: whatever a file carries after that is not sent
        var end = (int)Math.Min(b.Length, 8L + BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(4)));
        var vp8x = WebpChunks(b, 12, end, o, WebpKeep);
        var r = o.ToArray();
        if (r.Length == 12) throw new InvalidDataException("no picture data");
        if (vp8x >= 0 && vp8x + 8 < r.Length) r[vp8x + 8] &= unchecked((byte)~0x2C);   // no colour profile (0x20), EXIF (0x08) nor XMP (0x04) any more
        BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(4), (uint)(r.Length - 8));
        return r;
    }

    // Only what draws the picture: the pixels (VP8, VP8L), the header, transparency and an animation's frames. EXIF, XMP, the colour
    // profile and any chunk WebP doesn't define are left out, inside an animation's frames too.
    static readonly string[] WebpKeep = ["VP8 ", "VP8L", "VP8X", "ALPH", "ANIM", "ANMF"];
    static readonly string[] WebpFrameKeep = ["VP8 ", "VP8L", "ALPH"];
    const int WebpFrameHeader = 16;

    /// <summary>Writes the chunks of <paramref name="b"/> from <paramref name="i"/> to <paramref name="end"/> that are in <paramref name="keep"/>; gives where VP8X went (or -1).</summary>
    static int WebpChunks(byte[] b, int i, int end, Stream o, string[] keep)
    {
        var vp8x = -1;
        while (i + 8 <= end)
        {
            var type = System.Text.Encoding.ASCII.GetString(b, i, 4);
            var len = (int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(i + 4));
            if (len < 0 || len > end - i - 8) throw new InvalidDataException("cut chunk");
            if (keep.Contains(type))
            {
                if (type == "VP8X") vp8x = (int)o.Position;
                if (type == "ANMF")
                {
                    // A frame: its place, size and timing, then chunks of its own
                    if (len < WebpFrameHeader) throw new InvalidDataException("cut frame");
                    using var frame = new MemoryStream(len);
                    frame.Write(b, i + 8, WebpFrameHeader);
                    WebpChunks(b, i + 8 + WebpFrameHeader, i + 8 + len, frame, WebpFrameKeep);
                    WebpChunk(o, b.AsSpan(i, 4), frame.ToArray());
                }
                else WebpChunk(o, b.AsSpan(i, 4), b.AsSpan(i + 8, len));
            }
            i += 8 + len + (len & 1);   // chunks are padded to an even size
        }
        return vp8x;
    }

    static void WebpChunk(Stream o, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> size = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(size, (uint)data.Length);
        o.Write(type);
        o.Write(size);
        o.Write(data);
        if ((data.Length & 1) != 0) o.WriteByte(0);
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
                    // Kept: the frame's timing and transparency (0xF9), drawn text (0x01) and the animation's loop count (the NETSCAPE or
                    // ANIMEXTS application block). Comments (0xFE) and every other application block (XMP, ICC, makers' own) are left out.
                    var keep = label is 0xF9 or 0x01 || label == 0xFF && IsLoopBlock(b, start);
                    if (keep) o.Write(b, start, i - start);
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

    /// <summary>The application block at <paramref name="at"/> (0x21 0xFF, 11, the name) is the one that says how many times a GIF loops.</summary>
    static bool IsLoopBlock(byte[] b, int at) =>
        at + 14 <= b.Length && b[at + 2] == 11
        && (b.AsSpan(at + 3, 11).SequenceEqual("NETSCAPE2.0"u8) || b.AsSpan(at + 3, 11).SequenceEqual("ANIMEXTS1.0"u8));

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
