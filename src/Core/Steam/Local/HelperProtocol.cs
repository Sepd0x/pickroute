using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SRT.Core;

/// <summary>
/// What the app and a Steam helper say to each other over the helper's pipe: one JSON object per line, UTF-8. The app asks
/// (<see cref="HelperRequest"/>), the helper answers with the same <c>Re</c> number (<see cref="HelperReply"/>), and once, before it
/// leaves on its own, it says why (<see cref="HelperReply.Event"/> = "ended"). The helper runs as you, without admin, and the app
/// reads what it says as it reads any file: within limits, and an answer that doesn't parse ends the helper.
/// </summary>
public static class HelperProtocol
{
    /// <summary>The longest line either side reads: a game's whole list of achievements fits many times over.</summary>
    public const int MaxLine = 8 * 1024 * 1024;

    public const string OpHello = "hello", OpAchievements = "achievements", OpSet = "set", OpQuit = "quit";
    /// <summary>The library helper only (<c>--steam-app library</c>): the games the signed-in account owns.</summary>
    public const string OpLibrary = "library";
    public const string EventEnded = "ended";
    /// <summary>How many achievements one "set" may change: more than any game has.</summary>
    public const int MaxChanges = 10_000;
    /// <summary>How many achievements one Apply (or Undo) may change: sent <see cref="MaxChanges"/> at a time until the last.</summary>
    public const int MaxApply = 100_000;

    static readonly JsonSerializerOptions Json = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        MaxDepth = 8,
    };

    public static string Write<T>(T message) => JsonSerializer.Serialize(message, Json);

    /// <summary>A line as a message, or null when it isn't one (too long, not JSON, wrong shape).</summary>
    public static T Read<T>(string line) where T : class
    {
        if (string.IsNullOrWhiteSpace(line) || line.Length > MaxLine) return null;
        try { return JsonSerializer.Deserialize<T>(line, Json); }
        catch (JsonException) { return null; }
        catch (NotSupportedException) { return null; }
    }

    /// <summary>A request the helper can act on: a known op, and for "set" a list within the limit, each with an id.</summary>
    public static bool Valid(HelperRequest r) => r != null && r.Re > 0 && r.Op switch
    {
        OpHello or OpAchievements or OpQuit => true,
        OpLibrary => r.From is >= 0 and < SteamLibrary.MaxApps,
        OpSet => r.Changes is { Count: > 0 and <= MaxChanges } && r.Changes.All(c => !string.IsNullOrEmpty(c?.Id) && c.Id.Length <= 512),
        _ => false,
    };

    public static async Task WriteLine(Stream s, string line, CancellationToken ct)
    {
        var b = Encoding.UTF8.GetBytes(line.Replace("\n", "").Replace("\r", "") + "\n");
        await s.WriteAsync(b, ct).ConfigureAwait(false);
        await s.FlushAsync(ct).ConfigureAwait(false);
    }
}

/// <summary>
/// Reads lines from one stream: null at its end, and an <see cref="InvalidDataException"/> for a line longer than
/// <see cref="HelperProtocol.MaxLine"/> (the other side is broken or isn't the helper; the caller ends the conversation).
/// </summary>
public sealed class LineReader
{
    readonly Stream _s;
    readonly byte[] _buf = new byte[64 * 1024];
    int _at, _len;
    readonly int _max;

    public LineReader(Stream s, int max = HelperProtocol.MaxLine) { _s = s; _max = max; }

    public async Task<string> Next(CancellationToken ct)
    {
        var line = new MemoryStream();
        while (true)
        {
            if (_at == _len)
            {
                _len = await _s.ReadAsync(_buf, ct).ConfigureAwait(false);
                _at = 0;
                if (_len == 0) return line.Length == 0 ? null : Text(line);
            }
            var nl = Array.IndexOf(_buf, (byte)'\n', _at, _len - _at);
            var end = nl < 0 ? _len : nl;
            if (line.Length + (end - _at) > _max) throw new InvalidDataException("A line from the other side is too long.");
            line.Write(_buf, _at, end - _at);
            _at = nl < 0 ? _len : nl + 1;
            if (nl >= 0) return Text(line).TrimEnd('\r');
        }
    }

    static string Text(MemoryStream m) => Encoding.UTF8.GetString(m.GetBuffer(), 0, (int)m.Length);
}

public sealed class HelperRequest
{
    public int Re { get; set; }
    public string Op { get; set; }
    public List<AchievementChange> Changes { get; set; }
    /// <summary>library: the first app of the page asked for (0, then the answer's <see cref="HelperReply.Next"/>).</summary>
    public int From { get; set; }
}

public sealed class AchievementChange
{
    public string Id { get; set; }
    public bool On { get; set; }
}

public sealed class HelperReply
{
    public int Re { get; set; }
    public bool Ok { get; set; }
    /// <summary>Why it didn't work, in English (the app translates it with Loc when it has the text).</summary>
    public string Error { get; set; }
    /// <summary>"ended" when the helper leaves on its own; <see cref="Error"/> says why.</summary>
    public string Event { get; set; }

    // hello
    public uint AppId { get; set; }
    public string SteamId { get; set; }
    public string Language { get; set; }
    public bool Owned { get; set; }
    public uint Purchased { get; set; }
    /// <summary>A free game (only free packages hold it, <see cref="SteamLibrary.FreeApps"/>): no refund, so no refund window. Said
    /// only when <see cref="Purchased"/> is in that window.</summary>
    public bool Free { get; set; }

    // achievements, set
    public List<AchievementState> Items { get; set; }
    public List<string> Failed { get; set; }

    // library
    public List<LibraryApp> Games { get; set; }
    /// <summary>Where the next page starts (<see cref="HelperRequest.From"/>); 0 on the last page.</summary>
    public int Next { get; set; }
}

public sealed class AchievementState
{
    public string Id { get; set; }
    public string Name { get; set; }
    public string Desc { get; set; }
    public string Icon { get; set; }
    public string IconGray { get; set; }
    public bool Hidden { get; set; }
    public bool Protected { get; set; }
    public bool Achieved { get; set; }
    /// <summary>Unix seconds, 0 when locked or unknown.</summary>
    public uint Unlocked { get; set; }
}
