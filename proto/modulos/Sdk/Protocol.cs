using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pickroute.Modules;

/// <summary>
/// The messages between a module and the app, one JSON object each, with a 4-byte length in front (little-endian). The module
/// speaks first (Hello); the app answers once (Welcome) with the permissions it got. Nothing here reaches the network service:
/// the host answers a Call itself or refuses it.
/// </summary>
public static class Protocol
{
    /// <summary>The host API this SDK speaks; a manifest's Api must be between <see cref="MinApi"/> and this.</summary>
    public const int Api = 1, MinApi = 1;
    /// <summary>The largest message either side accepts (a page with 500 table rows fits).</summary>
    public const int MaxBytes = 256 * 1024;
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(Hello), "hello")]
[JsonDerivedType(typeof(Welcome), "welcome")]
[JsonDerivedType(typeof(SetUi), "ui")]
[JsonDerivedType(typeof(UiEvent), "event")]
[JsonDerivedType(typeof(Call), "call")]
[JsonDerivedType(typeof(Reply), "reply")]
[JsonDerivedType(typeof(Fire), "fire")]
[JsonDerivedType(typeof(RunAction), "action")]
[JsonDerivedType(typeof(ActionDone), "done")]
[JsonDerivedType(typeof(LogLine), "log")]
[JsonDerivedType(typeof(Facts), "facts")]
[JsonDerivedType(typeof(Stop), "stop")]
public abstract record Msg;

/// <summary>Module to host, first: which module and which API it speaks. The host checks it against the manifest it launched.</summary>
public sealed record Hello(int Api, string Module, string Version) : Msg;

/// <summary>Host to module, once: the permissions it got, the app's language and its own data folder (the AppContainer's).</summary>
public sealed record Welcome(int Api, string[] Granted, string Locale, string DataDir) : Msg;

/// <summary>Module to host: the whole page. Sent again whenever it changes; the host redraws.</summary>
public sealed record SetUi(UiPage Page) : Msg;

/// <summary>Host to module: something on the page was used. Value: the toggle ("true"/"false") or the field's text. Item: the list row.</summary>
public sealed record UiEvent(string Node, string Kind, string? Value = null, string? Item = null) : Msg;

/// <summary>Module to host: a host API call ("notify.show"). The host checks the permission first.</summary>
public sealed record Call(int Id, string Method, string? Arg = null) : Msg;

public sealed record Reply(int Id, bool Ok, string? Value = null, string? Error = null) : Msg;

/// <summary>Module to host: one of its triggers happened (only ids from its manifest count).</summary>
public sealed record Fire(string Trigger, string? Data = null) : Msg;

/// <summary>Host to module: an automation runs one of its actions.</summary>
public sealed record RunAction(int Id, string Action, string? Arg = null) : Msg;

public sealed record ActionDone(int Id, bool Ok, string? Error = null) : Msg;

/// <summary>Module to host: a line for the app's Log, with the module's name in front.</summary>
public sealed record LogLine(string Level, string Text) : Msg;

/// <summary>Prototype only: what the module could and couldn't do from inside its box.</summary>
public sealed record Facts(Dictionary<string, string> Items) : Msg;

/// <summary>Host to module: close now. A module that doesn't is ended with its Job Object.</summary>
public sealed record Stop : Msg;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    PropertyNameCaseInsensitive = true,
    UseStringEnumConverter = true,
    WriteIndented = false)]
[JsonSerializable(typeof(Msg))]
[JsonSerializable(typeof(ModuleManifest))]
public partial class ModuleJson : JsonSerializerContext;

/// <summary>
/// One message stream over a pipe: length-prefixed JSON, one writer at a time. A message longer than
/// <see cref="Protocol.MaxBytes"/>, or one that isn't a message, ends the connection.
/// </summary>
public sealed class MsgStream(Stream stream) : IAsyncDisposable
{
    readonly SemaphoreSlim _write = new(1, 1);

    public async Task SendAsync(Msg m, CancellationToken ct = default)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(m, ModuleJson.Default.Msg);
        if (body.Length > Protocol.MaxBytes) throw new InvalidDataException($"message of {body.Length} bytes, more than {Protocol.MaxBytes}");
        var head = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(head, body.Length);
        await _write.WaitAsync(ct);
        try
        {
            await stream.WriteAsync(head, ct);
            await stream.WriteAsync(body, ct);
            await stream.FlushAsync(ct);
        }
        finally { _write.Release(); }
    }

    /// <summary>The next message; null when the other side closed.</summary>
    public async Task<Msg?> ReadAsync(CancellationToken ct = default)
    {
        var head = new byte[4];
        if (!await Fill(head, ct)) return null;
        var n = BinaryPrimitives.ReadInt32LittleEndian(head);
        if (n <= 0 || n > Protocol.MaxBytes) throw new InvalidDataException($"message length {n}");
        var body = new byte[n];
        if (!await Fill(body, ct)) throw new EndOfStreamException("closed inside a message");
        return JsonSerializer.Deserialize(body, ModuleJson.Default.Msg) ?? throw new InvalidDataException("empty message");
    }

    async Task<bool> Fill(byte[] buf, CancellationToken ct)
    {
        var got = 0;
        while (got < buf.Length)
        {
            var r = await stream.ReadAsync(buf.AsMemory(got), ct);
            if (r == 0) return got == 0 ? false : throw new EndOfStreamException("closed inside a message");
            got += r;
        }
        return true;
    }

    public async ValueTask DisposeAsync()
    {
        await stream.DisposeAsync();
        _write.Dispose();
    }
}
