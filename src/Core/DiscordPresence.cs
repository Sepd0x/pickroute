using System.Buffers.Binary;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SRT.Core;

/// <summary>
/// What Discord may show: whether CS2 is open, since when, whether the connection is protected, menu, matchmaking or community, and the
/// map and the server's name (yours, else the one it answers with; each only with its switch on in <see cref="DiscordLook"/>, links
/// and IPs taken out first). There is no
/// field for an IP, a carrier, a region or an account, so none can reach Discord; <see cref="Server"/> is a name from your list, never
/// the address. <see cref="Score"/> is the match's score from CS2's Game State Integration ("CT 8 : 5 T"), shown only with its switch on.
/// </summary>
/// <para><see cref="Hidden"/>: Hide usernames, the streamer mode or the recording build is on. Discord then gets no map, no server's name,
/// no score, no time and not "Community server" (DiscordText.Fill), whatever the Discord page says: a stream's viewers could follow you there.</para>
/// <para><see cref="Round"/>, <see cref="GameMode"/> (CS2's own word, "premier") and <see cref="MatchSince"/> come from the Game State
/// Integration while a match is on; null otherwise.</para>
/// <para><see cref="Players"/>: how many are on the community server from your list, as the server answers ("8/10"); <see cref="Phase"/>:
/// the match's phase from the Game State Integration (warmup, live, half time, game over).</para>
public readonly record struct PresenceState(bool Cs2Running, DateTime? Cs2Since, bool Protected, PlayWhere Where = PlayWhere.Menu, string Map = null, string Server = null, bool Hidden = false, string Score = null,
    int? Round = null, string GameMode = null, DateTime? MatchSince = null, string Players = null, MatchPhase Phase = MatchPhase.None);

/// <summary>
/// Discord Rich Presence through the Discord app's own local pipe (\\.\pipe\discord-ipc-0 to 9), written here instead of a library:
/// the protocol is small (a frame is opcode, length and JSON), and a library would be one more thing running inside an admin app.
/// No token and no sign-in: Discord asks only for the app's public Application ID (<see cref="ApplicationId"/>).
/// <list type="bullet">
/// <item>Off by default (Settings.DiscordPresence); off, the app never opens the pipe.</item>
/// <item>The app runs as admin and Discord doesn't: any program could make a pipe with that name first. So the pipe is opened with
/// anonymous impersonation (the other end can't act as the app), it must belong to a Discord process, and what comes back is read
/// with a size limit and only looked at for READY and errors.</item>
/// <item>Discord takes at most 5 updates in 20 s: an update goes only when what is shown changes, and not more than once in
/// <see cref="MinGap"/>.</item>
/// </list>
/// </summary>
public sealed class DiscordPresence : IDisposable
{
    /// <summary>
    /// The Pickroute application on Discord's developer portal: public (every Rich Presence app ships its own), not a secret. With it
    /// the presence can be turned on (<see cref="Available"/>); it is still off until the person turns it on on the Discord page.
    /// </summary>
    public const string ApplicationId = "1578562495906451468";

    public const int MaxFrame = 64 * 1024;
    public static readonly TimeSpan MinGap = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(1);
    const string PipePrefix = "discord-ipc-";

    public enum Op : uint { Handshake = 0, Frame = 1, Close = 2, Ping = 3, Pong = 4 }

    readonly string _clientId, _pipePrefix;
    readonly Func<int, bool> _serverOk;
    readonly SemaphoreSlim _gate = new(1, 1);
    NamedPipeClientStream _pipe;
    /// <summary>The pipe being connected (before READY), so Dispose can close it too.</summary>
    volatile NamedPipeClientStream _connecting;
    volatile bool _disposed;
    string _sentKey;
    bool _sentHidden;
    DateTime _sentAt = DateTime.MinValue, _failedAt = DateTime.MinValue;

    public static bool Available => IsId(ApplicationId);

    /// <param name="pipePrefix">The pipes' name before the number (tests use their own).</param>
    /// <param name="serverOk">Is the process at the other end Discord? By its process ID (tests pass their own).</param>
    public DiscordPresence(string clientId = ApplicationId, string pipePrefix = PipePrefix, Func<int, bool> serverOk = null)
    {
        _clientId = clientId;
        _pipePrefix = pipePrefix;
        _serverOk = serverOk ?? IsDiscord;
    }

    /// <summary>An Application ID: a Discord snowflake, digits only.</summary>
    public static bool IsId(string id) => id is { Length: >= 15 and <= 22 } && id.All(char.IsAsciiDigit);

    /// <summary>The application this one talks as (a new ID needs a new connection).</summary>
    public string ClientId => _clientId;

    /// <summary>Connected to Discord now.</summary>
    public bool Connected => _pipe?.IsConnected == true;

    // ------------------------------------------------------------ What is shown

    /// <summary>
    /// The activity Discord shows, or null for none (CS2 closed: nothing to show). Discord puts the application's name (Pickroute) on top;
    /// "details" and "state" are the two lines under it, as each person wrote them (<see cref="DiscordText.Activity"/>).
    /// </summary>
    public static JsonObject Activity(PresenceState s, DiscordLook look = null, DateTime? nowUtc = null, Func<string, bool> siteHas = null) =>
        DiscordText.Activity(s, look, nowUtc ?? DateTime.UtcNow, siteHas);

    /// <summary>Which of the site's pictures may be sent (<see cref="DiscordSiteImages.Has"/> in the app); null: all of them.</summary>
    public Func<string, bool> SiteHas { get; init; }

    /// <summary>The SET_ACTIVITY command for this process (a null activity clears it).</summary>
    public static string SetActivity(JsonObject activity, int pid, string nonce) => new JsonObject
    {
        ["cmd"] = "SET_ACTIVITY",
        ["args"] = new JsonObject { ["pid"] = pid, ["activity"] = activity },
        ["nonce"] = nonce,
    }.ToJsonString();

    // ------------------------------------------------------------ Frames

    /// <summary>A frame: opcode and length (both 32-bit little-endian), then the JSON in UTF-8.</summary>
    public static byte[] Frame(Op op, string json)
    {
        var body = Encoding.UTF8.GetBytes(json ?? "");
        if (body.Length > MaxFrame) throw new InvalidDataException("frame too big");
        var f = new byte[8 + body.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(f, (uint)op);
        BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(4), (uint)body.Length);
        body.CopyTo(f, 8);
        return f;
    }

    /// <summary>Reads one frame; a length over <see cref="MaxFrame"/> or a cut frame throws (the connection is then dropped).</summary>
    public static async Task<(Op Op, string Json)> ReadFrame(Stream s, CancellationToken ct)
    {
        var head = new byte[8];
        await s.ReadExactlyAsync(head, ct);
        var op = BinaryPrimitives.ReadUInt32LittleEndian(head);
        var len = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(4));
        if (len > MaxFrame) throw new InvalidDataException("frame too big");
        var body = new byte[len];
        await s.ReadExactlyAsync(body, ct);
        return ((Op)op, Encoding.UTF8.GetString(body));
    }

    /// <summary>A reply's "evt" ("READY", "ERROR") or null; never anything else from it (READY carries your Discord name).</summary>
    public static string EventOf(string json)
    {
        try { return JsonNode.Parse(json) is JsonObject o && o["evt"] is JsonValue v && v.GetValueKind() == JsonValueKind.String ? (string)v : null; }
        catch (Exception ex) when (ex is JsonException or ArgumentException) { return null; }
    }

    // ------------------------------------------------------------ Talking to Discord

    /// <summary>
    /// Shows <paramref name="state"/> (or nothing, with <paramref name="on"/> false). Connects when needed, at most once a minute after a
    /// failure, and sends only a change. Never throws: Discord closed or a refused pipe just leaves nothing shown.
    /// </summary>
    public async Task Update(bool on, PresenceState state, DateTime? now = null, DiscordLook look = null)
    {
        var t = now ?? DateTime.UtcNow;
        if (_disposed) return;   // turned off: a late tick never opens the pipe again
        if (!await _gate.WaitAsync(0)) return;   // the last update is still going: the next tick has the newest state
        try
        {
            if (!on || !IsId(_clientId)) { if (_pipe != null) await Clear(); Drop(); return; }
            var activity = Activity(state, look, t, SiteHas);
            var key = activity?.ToJsonString() ?? "";
            if (key == _sentKey && Connected) return;
            // Hide usernames just came on (OBS opened): the map, the server and the time leave Discord now, not 15 seconds later
            if (t - _sentAt < MinGap && t >= _sentAt && !(state.Hidden && !_sentHidden)) return;
            if (!Connected)
            {
                if (activity == null) { _sentKey = key; return; }   // nothing to show: no reason to open the pipe
                if (t - _failedAt < RetryAfter && t >= _failedAt) return;
                if (!await Connect()) { _failedAt = t; return; }
            }
            await Send(SetActivity(activity, Environment.ProcessId, Guid.NewGuid().ToString("N")));
            _sentKey = key;
            _sentHidden = state.Hidden;
            _sentAt = t;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ObjectDisposedException or OperationCanceledException or TimeoutException or UnauthorizedAccessException)
        {
            Log.WarnOnce("discord", "Discord Rich Presence stopped (" + ex.Message + "); it tries again in a minute.");
            _failedAt = t;
            Drop();
        }
        finally { _gate.Release(); }
    }

    async Task Clear()
    {
        try { if (Connected) await Send(SetActivity(null, Environment.ProcessId, Guid.NewGuid().ToString("N"))); }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException or InvalidDataException) { }
        _sentKey = null;
    }

    async Task<bool> Connect()
    {
        for (var i = 0; i < 10; i++)
        {
            // Anonymous: whatever is at the other end can't take the app's (admin) identity through the pipe
            var p = new NamedPipeClientStream(".", _pipePrefix + i, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Anonymous);
            try
            {
                // Turned off while connecting: Dispose closes this one too (it isn't _pipe until READY)
                _connecting = p;
                if (_disposed) { p.Dispose(); return false; }
                await p.ConnectAsync(200);
                if (!GetNamedPipeServerProcessId(p.SafePipeHandle.DangerousGetHandle(), out var pid) || !_serverOk((int)pid))
                {
                    Log.WarnOnce("discord-pipe-" + i, $"A program that isn't Discord holds the pipe {_pipePrefix}{i}; Rich Presence leaves it alone.");
                    p.Dispose();
                    continue;
                }
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                var hello = Frame(Op.Handshake, new JsonObject { ["v"] = 1, ["client_id"] = _clientId }.ToJsonString());
                await p.WriteAsync(hello, cts.Token);
                var (op, json) = await ReadFrame(p, cts.Token);
                if (op != Op.Frame || EventOf(json) != "READY") { p.Dispose(); Log.WarnOnce("discord-ready", "Discord didn't accept Rich Presence (no READY)."); return false; }
                _pipe = p;
                // Turned off while Discord was saying READY: nothing is shown, and the pipe closes (no one else would close it)
                if (_disposed) { Drop(); return false; }
                Log.Again("discord");
                return true;
            }
            catch (Exception ex) when (ex is TimeoutException or IOException or InvalidDataException or OperationCanceledException or UnauthorizedAccessException or ObjectDisposedException)
            {
                p.Dispose();
                if (_disposed) return false;
            }
            finally { if (_connecting == p) _connecting = null; }
        }
        return false;
    }

    async Task Send(string json)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        // Dispose may have taken the pipe away meanwhile: that is a closed pipe, not a crash
        var pipe = _disposed ? null : _pipe;
        if (pipe == null) throw new ObjectDisposedException("discord-ipc");
        await pipe.WriteAsync(Frame(Op.Frame, json), cts.Token);
        // Discord answers each command; a PING gets its PONG. The answer is read only to keep the pipe from filling up.
        for (var i = 0; i < 4; i++)
        {
            var (op, body) = await ReadFrame(pipe, cts.Token);
            if (op == Op.Ping) { await pipe.WriteAsync(Frame(Op.Pong, body), cts.Token); continue; }
            if (op == Op.Close) throw new IOException("Discord closed the connection");
            if (EventOf(body) == "ERROR") throw new InvalidDataException("Discord refused the activity");
            return;
        }
    }

    void Drop()
    {
        try { _pipe?.Dispose(); } catch { }
        _pipe = null;
        _sentKey = null;
    }

    /// <summary>The process at the other end is Discord (stable, PTB or Canary).</summary>
    static bool IsDiscord(int pid)
    {
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById(pid);
            return p.ProcessName is "Discord" or "DiscordPTB" or "DiscordCanary" or "DiscordDevelopment";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return false; }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetNamedPipeServerProcessId(IntPtr pipe, out uint serverProcessId);

    public void Dispose()
    {
        // Closing the pipe is enough: Discord takes the activity away when its pipe closes. The gate stays (an update may still hold it).
        // Marked first, so an update still connecting never shows anything after this (Connect and Update look at it)
        _disposed = true;
        try { _connecting?.Dispose(); } catch { }
        Drop();
    }
}
