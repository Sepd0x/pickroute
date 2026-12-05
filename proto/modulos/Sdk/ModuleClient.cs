using System.Collections.Concurrent;
using System.IO.Pipes;

namespace Pickroute.Modules;

/// <summary>
/// The module's side of the pipe: connect, say hello, then send pages, triggers and calls, and get events and actions back.
/// The pipe name comes from the app on the command line (--pipe); the app accepts only the process it launched.
/// </summary>
public sealed class ModuleClient : IAsyncDisposable
{
    readonly MsgStream _s;
    readonly ConcurrentDictionary<int, TaskCompletionSource<Reply>> _calls = new();
    int _next;

    ModuleClient(MsgStream s, Welcome w) { _s = s; Welcome = w; }

    /// <summary>What the app granted, its language and the module's data folder.</summary>
    public Welcome Welcome { get; }

    public bool Has(string permission) => Welcome.Granted.Contains(permission);

    /// <summary>A control on the page was used.</summary>
    public Func<UiEvent, Task>? OnUi { get; set; }

    /// <summary>An automation runs an action; return null when it worked, or what went wrong.</summary>
    public Func<RunAction, Task<string?>>? OnAction { get; set; }

    public static async Task<ModuleClient> ConnectAsync(string pipe, string module, string version, CancellationToken ct = default)
    {
        var p = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous);
        await p.ConnectAsync(5000, ct);
        var s = new MsgStream(p);
        await s.SendAsync(new Hello(Protocol.Api, module, version), ct);
        var w = await s.ReadAsync(ct) as Welcome ?? throw new InvalidDataException("the app didn't answer with a welcome");
        return new ModuleClient(s, w);
    }

    public Task ShowAsync(UiPage page, CancellationToken ct = default) => _s.SendAsync(new SetUi(page), ct);
    public Task FireAsync(string trigger, string? data = null, CancellationToken ct = default) => _s.SendAsync(new Fire(trigger, data), ct);
    public Task LogAsync(string text, string level = "info", CancellationToken ct = default) => _s.SendAsync(new LogLine(level, text), ct);
    public Task FactsAsync(Dictionary<string, string> facts, CancellationToken ct = default) => _s.SendAsync(new Facts(facts), ct);

    /// <summary>A host API call. Refused calls come back with Ok false and the reason.</summary>
    public async Task<Reply> CallAsync(string method, string? arg = null, CancellationToken ct = default)
    {
        var id = Interlocked.Increment(ref _next);
        var tcs = new TaskCompletionSource<Reply>(TaskCreationOptions.RunContinuationsAsynchronously);
        _calls[id] = tcs;
        await _s.SendAsync(new Call(id, method, arg), ct);
        using var reg = ct.Register(() => tcs.TrySetCanceled());
        return await tcs.Task;
    }

    /// <summary>Reads until the app says Stop or closes the pipe.</summary>
    public async Task RunAsync(CancellationToken ct = default)
    {
        while (!ct.IsCancellationRequested)
        {
            var m = await _s.ReadAsync(ct);
            switch (m)
            {
                case null or Stop: return;
                case Reply r: if (_calls.TryRemove(r.Id, out var t)) t.TrySetResult(r); break;
                case UiEvent e: if (OnUi is not null) await OnUi(e); break;
                case RunAction a:
                    string? err;
                    try { err = OnAction is null ? "this module has no actions" : await OnAction(a); }
                    catch (Exception ex) { err = ex.Message; }
                    await _s.SendAsync(new ActionDone(a.Id, err is null, err), ct);
                    break;
            }
        }
    }

    public ValueTask DisposeAsync() => _s.DisposeAsync();
}
