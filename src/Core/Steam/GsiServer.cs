using System.Net;
using System.Net.Sockets;
using System.Text;

namespace SRT.Core;

/// <summary>
/// The small HTTP server CS2's Game State Integration posts to. The app runs as admin, so this is a door into an admin process and
/// takes as little as it can, and fails closed:
/// <list type="bullet">
/// <item>It listens only on 127.0.0.1, with the port held for this process alone (no other program can bind it beside the app), and
/// each connection must come from this PC.</item>
/// <item>Only "POST /" with a body up to <see cref="MaxBody"/>, by Content-Length or chunked (never both, the chunks counted against
/// the same limit before each is read): no other method or path, no other encoding, headers up to
/// <see cref="MaxHead"/>, the whole request within <see cref="Deadline"/>, at most <see cref="MaxOpen"/> at once and
/// <see cref="MaxPerSecond"/> a second.</item>
/// <item>A browser can't reach it: a request with Origin, Referer or Sec-Fetch-* is refused, and so is a Host that isn't this PC (a web
/// page that renames itself to 127.0.0.1 still sends its own name).</item>
/// <item>The token CS2 sends in "auth" must be this install's (<see cref="GameStateJson"/>); without it nothing is read.</item>
/// <item>Each answer is empty and closes the connection. Nothing from the body is ever a path, a command or an address.</item>
/// </list>
/// </summary>
public sealed class GsiServer : IDisposable
{
    public const int MaxBody = 64 * 1024;
    public const int MaxHead = 8 * 1024;
    public const int MaxHeaders = 32;
    public const int MaxOpen = 4;
    public const int MaxPerSecond = 20;
    public static readonly TimeSpan Deadline = TimeSpan.FromSeconds(5);

    readonly TcpListener _listener;
    readonly CancellationTokenSource _stop = new();
    readonly SemaphoreSlim _open = new(MaxOpen, MaxOpen);
    readonly string _token;
    readonly Action<GameSnapshot> _got;
    readonly Action<string> _refused;
    readonly object _rateLock = new();
    DateTime _second;
    int _inSecond, _taken, _refusedCount;

    public int Port { get; }
    /// <summary>POSTs taken (token good, body read).</summary>
    public int Taken => Volatile.Read(ref _taken);
    /// <summary>Requests and connections refused, for any reason.</summary>
    public int Refused => Volatile.Read(ref _refusedCount);

    GsiServer(TcpListener listener, string token, Action<GameSnapshot> got, Action<string> refused)
    {
        _listener = listener;
        _token = token;
        _got = got;
        _refused = refused;
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    /// <summary>
    /// Listens on 127.0.0.1:<paramref name="port"/> (0: a free one the system picks). Throws a SocketException when the port is taken.
    /// <paramref name="got"/> is called on a worker thread for each POST taken; <paramref name="refused"/> with why one wasn't (English).
    /// </summary>
    public static GsiServer Start(int port, string token, Action<GameSnapshot> got, Action<string> refused = null)
    {
        if (!GameStateJson.IsToken(token)) throw new ArgumentException("not a token", nameof(token));
        if (port is < 0 or > 65535) throw new ArgumentOutOfRangeException(nameof(port));
        var l = new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
        l.Start(16);
        var s = new GsiServer(l, token, got, refused);
        _ = Task.Run(s.AcceptLoop);
        return s;
    }

    async Task AcceptLoop()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient c;
            try { c = await _listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) { try { await Task.Delay(100, _stop.Token).ConfigureAwait(false); } catch { break; } continue; }
            catch (InvalidOperationException) { break; }
            if (!_open.Wait(0)) { Refuse("too many connections at once"); c.Dispose(); continue; }
            _ = Task.Run(async () =>
            {
                try { await Serve(c).ConfigureAwait(false); }
                catch { Refuse("the request broke off"); }
                finally { c.Dispose(); _open.Release(); }
            });
        }
    }

    async Task Serve(TcpClient c)
    {
        if (c.Client.RemoteEndPoint is not IPEndPoint ep || !IPAddress.IsLoopback(ep.Address)) { Refuse("not from this PC"); return; }
        c.NoDelay = true;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        cts.CancelAfter(Deadline);
        var ns = c.GetStream();
        int status;
        string why;
        if (!Allowed()) (status, why) = (429, "too many requests");
        else
        {
            byte[] body;
            try { (status, body, why) = await ReadRequest(ns, cts.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { Refuse("too slow"); return; }
            catch (IOException) { Refuse("the request broke off"); return; }
            if (status == 200)
            {
                var v = GameStateJson.Read(body, _token, out var state);
                (status, why) = v switch
                {
                    GsiVerdict.Ok => (200, null),
                    GsiVerdict.BadJson => (400, "not JSON the app reads"),
                    GsiVerdict.NoToken => (401, "no token"),
                    _ => (401, "wrong token"),
                };
                if (v == GsiVerdict.Ok)
                {
                    Interlocked.Increment(ref _taken);
                    try { _got?.Invoke(state); } catch { }
                }
            }
        }
        if (why != null) Refuse(why);
        try { await Answer(ns, status, cts.Token).ConfigureAwait(false); } catch { }
    }

    bool Allowed()
    {
        lock (_rateLock)
        {
            var now = DateTime.UtcNow;
            if (now - _second >= TimeSpan.FromSeconds(1)) { _second = now; _inSecond = 0; }
            return ++_inSecond <= MaxPerSecond;
        }
    }

    /// <summary>
    /// The Log line for a refused request, or null for none. A wrong token is CS2 still using an older cfg (it reads a new one only when
    /// it starts): the line says to restart CS2. The "too many requests" right after it is CS2 sending those updates again, not news.
    /// </summary>
    public static string RefusedLine(string why, bool afterWrongToken) => why switch
    {
        "wrong token" => "Game State Integration: CS2 is still using an older cfg. Restart CS2 once so it reads the new one; until then the app doesn't get the match info.",
        "too many requests" when afterWrongToken => null,
        _ => "Game State Integration refused a request on 127.0.0.1: " + why + ".",
    };

    void Refuse(string why)
    {
        Interlocked.Increment(ref _refusedCount);
        try { _refused?.Invoke(why); } catch { }
    }

    // ------------------------------------------------------------ HTTP, as little of it as CS2 needs

    /// <summary>
    /// Reads one request from <paramref name="s"/>: the head (up to <see cref="MaxHead"/>), its checks (<see cref="CheckHead"/>), then
    /// exactly Content-Length bytes. Status 200 with the body, or the status to answer with and why.
    /// </summary>
    public static async Task<(int Status, byte[] Body, string Why)> ReadRequest(Stream s, CancellationToken ct)
    {
        var buf = new byte[MaxHead];
        var n = 0;
        var end = -1;
        while (end < 0)
        {
            if (n >= MaxHead) return (431, null, "headers too long");
            var r = await s.ReadAsync(buf.AsMemory(n, MaxHead - n), ct).ConfigureAwait(false);
            if (r == 0) return (400, null, "closed before the headers ended");
            var from = Math.Max(0, n - 3);
            n += r;
            end = HeadEnd(buf, from, n);
        }
        var (status, length, expect, why) = CheckHead(Encoding.Latin1.GetString(buf, 0, end));
        if (status != 200) return (status, null, why);
        var have = n - (end + 4);
        if (expect && have == 0 && length != 0)
            await s.WriteAsync("HTTP/1.1 100 Continue\r\n\r\n"u8.ToArray(), ct).ConfigureAwait(false);
        if (length == Chunked) return await ReadChunked(new Bytes(s, buf, end + 4, n, ct)).ConfigureAwait(false);
        if (have > length) return (400, null, "more bytes than Content-Length");
        var body = new byte[length];
        Array.Copy(buf, end + 4, body, 0, have);
        while (have < length)
        {
            var r = await s.ReadAsync(body.AsMemory(have, length - have), ct).ConfigureAwait(false);
            if (r == 0) return (400, null, "closed before the body ended");
            have += r;
        }
        return (200, body, null);
    }

    /// <summary>What <see cref="CheckHead"/> gives as the length of a chunked body (Transfer-Encoding: chunked).</summary>
    public const int Chunked = -1;
    /// <summary>A chunk's size line: up to 8 hex digits and a short extension (left unread).</summary>
    const int MaxSizeLine = 64;
    /// <summary>The trailer lines after the last chunk: read and left alone, at most this many, each up to <see cref="MaxTrailerLine"/>.</summary>
    const int MaxTrailers = 8, MaxTrailerLine = 256;

    /// <summary>
    /// A chunked body: each chunk's size in hex on its line, the bytes, a CRLF; a size of 0 ends it, then trailer lines up to an empty
    /// one. The chunks together count against the same <see cref="MaxBody"/> as a Content-Length, checked before a chunk is read, so a
    /// chunk too big is never read. A size that isn't hex, a chunk without its CRLF or more bytes after the end are refused.
    /// </summary>
    static async Task<(int Status, byte[] Body, string Why)> ReadChunked(Bytes b)
    {
        var body = new MemoryStream();
        while (true)
        {
            var line = await b.Line(MaxSizeLine).ConfigureAwait(false);
            if (line == null) return (400, null, "a chunk size line that isn't one");
            var hex = line.Split(';')[0];
            if (hex.Length is < 1 or > 8 || !hex.All(char.IsAsciiHexDigit)) return (400, null, "a chunk size that isn't hex");
            var size = long.Parse(hex, System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture);
            if (size == 0) break;
            if (body.Length + size > MaxBody) return (413, null, "body too big");
            for (var i = 0L; i < size; i++)
            {
                var c = await b.Next().ConfigureAwait(false);
                if (c < 0) return (400, null, "closed before the body ended");
                body.WriteByte((byte)c);
            }
            if (await b.Line(0).ConfigureAwait(false) != "") return (400, null, "a chunk without its CRLF");
        }
        for (var i = 0; ; i++)
        {
            if (i > MaxTrailers) return (431, null, "too many trailer lines");
            var trailer = await b.Line(MaxTrailerLine).ConfigureAwait(false);
            if (trailer == null) return (400, null, "a trailer line that isn't one");
            if (trailer.Length == 0) break;
        }
        if (b.Buffered) return (400, null, "more bytes after the body");
        return (200, body.ToArray(), null);
    }

    /// <summary>The bytes after the head: what the head's read already took, then the stream, one at a time (the body is 64 KB at most).</summary>
    sealed class Bytes(Stream s, byte[] buf, int pos, int end, CancellationToken ct)
    {
        int _pos = pos, _end = end;
        readonly byte[] _buf = buf;

        public bool Buffered => _pos < _end;

        public async ValueTask<int> Next()
        {
            if (_pos >= _end)
            {
                _pos = 0;
                _end = await s.ReadAsync(_buf.AsMemory(), ct).ConfigureAwait(false);
                if (_end <= 0) { _end = 0; return -1; }
            }
            return _buf[_pos++];
        }

        /// <summary>A line ended by CRLF, up to <paramref name="max"/> characters; null when longer, cut short, or a bare CR or LF in it.</summary>
        public async ValueTask<string> Line(int max)
        {
            var sb = new StringBuilder();
            while (true)
            {
                var c = await Next().ConfigureAwait(false);
                if (c < 0 || c == '\n') return null;
                if (c == '\r') return await Next().ConfigureAwait(false) == '\n' ? sb.ToString() : null;
                if (sb.Length >= max || c < 0x20 && c != '\t' || c == 0x7f) return null;
                sb.Append((char)c);
            }
        }
    }

    static int HeadEnd(byte[] b, int from, int n)
    {
        for (var i = from; i + 3 < n; i++)
            if (b[i] == '\r' && b[i + 1] == '\n' && b[i + 2] == '\r' && b[i + 3] == '\n') return i;
        return -1;
    }

    /// <summary>
    /// The rules for the head, one by one (each has its test): POST, "/", HTTP/1.x, plain header lines, at most
    /// <see cref="MaxHeaders"/>, either one Content-Length up to <see cref="MaxBody"/> or Transfer-Encoding: chunked (HTTP/1.1, never
    /// both), nothing a browser sends, a Host of this PC. Status 200 with the length (<see cref="Chunked"/> for a chunked body), or the
    /// status to answer with.
    /// </summary>
    public static (int Status, int Length, bool Expect, string Why) CheckHead(string head)
    {
        var lines = (head ?? "").Split("\r\n");
        var first = lines[0].Split(' ');
        if (first.Length != 3) return (400, 0, false, "not an HTTP request line");
        if (first[2] is not ("HTTP/1.1" or "HTTP/1.0")) return (400, 0, false, "not HTTP/1.x");
        if (first[0] != "POST") return (405, 0, false, "not POST");
        if (first[1] != "/") return (404, 0, false, "not /");
        if (lines.Length - 1 > MaxHeaders) return (431, 0, false, "too many headers");
        int? length = null;
        var expect = false;
        var chunked = false;
        string host = null;
        foreach (var line in lines.Skip(1))
        {
            var colon = line.IndexOf(':');
            if (colon <= 0 || !line[..colon].All(IsTokenChar)) return (400, 0, false, "a header line that isn't one");
            var name = line[..colon];
            var value = line[(colon + 1)..].Trim(' ', '\t');
            if (value.Any(c => c < 0x20 && c != '\t' || c == 0x7f)) return (400, 0, false, "a control character in a header");
            if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
            {
                if (length != null) return (400, 0, false, "two Content-Length");
                if (value.Length is < 1 or > 9 || !value.All(char.IsAsciiDigit)) return (400, 0, false, "a Content-Length that isn't a number");
                length = int.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
            }
            else if (name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase))
            {
                if (chunked) return (400, 0, false, "two Transfer-Encoding");
                // Only "chunked" on its own: gzip or a list of encodings is a body the app would have to unpack
                if (!value.Equals("chunked", StringComparison.OrdinalIgnoreCase)) return (501, 0, false, "an encoding the app doesn't take");
                chunked = true;
            }
            else if (name.Equals("Origin", StringComparison.OrdinalIgnoreCase) || name.Equals("Referer", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("Sec-Fetch-", StringComparison.OrdinalIgnoreCase)) return (403, 0, false, "sent by a browser");
            else if (name.Equals("Host", StringComparison.OrdinalIgnoreCase))
            {
                if (host != null) return (400, 0, false, "two Host");
                host = value;
                if (!IsLocalHost(value)) return (403, 0, false, "a Host that isn't this PC");
            }
            else if (name.Equals("Expect", StringComparison.OrdinalIgnoreCase))
            {
                if (!value.Equals("100-continue", StringComparison.OrdinalIgnoreCase)) return (417, 0, false, "an Expect the app doesn't know");
                expect = true;
            }
        }
        // Both at once is how one request is read as two by two readers (request smuggling): refused, never guessed
        if (chunked && length != null) return (400, 0, false, "Content-Length and chunked together");
        if (chunked) return first[2] == "HTTP/1.1" ? (200, Chunked, expect, null) : (400, 0, false, "chunked in HTTP/1.0");
        if (length == null) return (411, 0, false, "no Content-Length");
        if (length > MaxBody) return (413, 0, false, "body too big");
        return (200, length.Value, expect, null);
    }

    static bool IsTokenChar(char c) => char.IsAsciiLetterOrDigit(c) || "!#$%&'*+-.^_`|~".Contains(c);

    /// <summary>127.0.0.1, localhost or [::1], with or without a port.</summary>
    public static bool IsLocalHost(string host)
    {
        if (string.IsNullOrEmpty(host)) return false;
        var h = host;
        var colon = h.LastIndexOf(':');
        if (colon > 0 && !h.EndsWith(']') && h.IndexOf(':') == colon)
        {
            var port = h[(colon + 1)..];
            if (port.Length is < 1 or > 5 || !port.All(char.IsAsciiDigit)) return false;
            h = h[..colon];
        }
        else if (h.StartsWith('[') && h.Contains("]:", StringComparison.Ordinal))
        {
            var port = h[(h.IndexOf("]:", StringComparison.Ordinal) + 2)..];
            if (port.Length is < 1 or > 5 || !port.All(char.IsAsciiDigit)) return false;
            h = h[..(h.IndexOf(']') + 1)];
        }
        return h.Equals("127.0.0.1", StringComparison.Ordinal) || h.Equals("localhost", StringComparison.OrdinalIgnoreCase) || h.Equals("[::1]", StringComparison.Ordinal);
    }

    static string Reason(int status) => status switch
    {
        200 => "OK", 400 => "Bad Request", 401 => "Unauthorized", 403 => "Forbidden", 404 => "Not Found", 405 => "Method Not Allowed",
        411 => "Length Required", 413 => "Content Too Large", 417 => "Expectation Failed", 429 => "Too Many Requests", 431 => "Request Header Fields Too Large", 501 => "Not Implemented",
        _ => "Error",
    };

    /// <summary>An empty answer that closes the connection; no other header (nothing a browser could use).</summary>
    public static async Task Answer(Stream s, int status, CancellationToken ct)
    {
        var text = $"HTTP/1.1 {status} {Reason(status)}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
        await s.WriteAsync(Encoding.ASCII.GetBytes(text), ct).ConfigureAwait(false);
        await s.FlushAsync(ct).ConfigureAwait(false);
    }

    public void Dispose()
    {
        try { _stop.Cancel(); } catch { }
        try { _listener.Stop(); } catch { }
    }
}
