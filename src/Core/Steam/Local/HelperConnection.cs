using System.IO.Pipes;
using System.Runtime.InteropServices;

namespace SRT.Core;

/// <summary>
/// The app's side of one helper: its process and its pipe. Requests go one at a time, each with a time limit; a helper that
/// doesn't answer in time, answers something that doesn't parse, or isn't the process the app started, is ended. When the helper
/// leaves on its own, <see cref="EndedWhy"/> says why and <see cref="Ended"/> fires once.
/// </summary>
public sealed class HelperConnection : IDisposable
{
    readonly HelperProcess _proc;
    readonly NamedPipeClientStream _pipe;
    readonly LineReader _reader;
    readonly SemaphoreSlim _one = new(1, 1);
    readonly CancellationTokenSource _cts = new();
    readonly Dictionary<int, TaskCompletionSource<HelperReply>> _waiting = new();
    int _next;
    int _ended;

    public int Pid => _proc.Pid;
    public bool Alive => _ended == 0 && !_proc.Exited;
    public string EndedWhy { get; private set; }
    public event Action<HelperConnection> Ended;

    public static readonly TimeSpan AskWait = TimeSpan.FromSeconds(30);

    /// <summary>The app's end of a helper's pipe. The helper may only learn who connected, never act as the app's admin account
    /// (identification level, not impersonation).</summary>
    public static NamedPipeClientStream Client(string name) =>
        new(".", name, PipeDirection.InOut, PipeOptions.Asynchronous, System.Security.Principal.TokenImpersonationLevel.Identification);

    HelperConnection(HelperProcess proc, NamedPipeClientStream pipe)
    {
        _proc = proc;
        _pipe = pipe;
        _reader = new LineReader(pipe);
    }

    /// <summary>
    /// Starts a helper for <paramref name="appId"/> and connects to it: the pipe must belong to the process just started
    /// (GetNamedPipeServerProcessId), so a program that made a pipe of the same name first is never talked to. Throws with the reason.
    /// </summary>
    public static async Task<HelperConnection> Open(IHelperStarter starter, uint appId, string fake = null, CancellationToken ct = default)
    {
        var name = SteamHelper.NewPipeName();
        var proc = starter.Start(SteamHelper.Args(appId, name, fake));
        NamedPipeClientStream pipe = null;
        try
        {
            pipe = Client(name);
            using (var wait = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                wait.CancelAfter(SteamHelper.ConnectWait);
                while (true)
                {
                    if (proc.Exited) throw new InvalidOperationException(ExitText(proc.ExitCode));
                    try { await pipe.ConnectAsync(500, wait.Token).ConfigureAwait(false); break; }
                    catch (TimeoutException) { }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException("The Steam helper didn't answer in 15 s."); }
                }
            }
            if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var serverPid) || serverPid != proc.Pid)
                throw new InvalidOperationException("Another program answered in the Steam helper's place, so it wasn't used.");
            var c = new HelperConnection(proc, pipe);
            c.StartReading();
            return c;
        }
        catch
        {
            pipe?.Dispose();
            proc.Kill();
            proc.WaitExit(2000);
            proc.Dispose();
            throw;
        }
    }

    /// <summary>What the helper's exit code means, for a helper that left before answering.</summary>
    public static string ExitText(int? code) => code switch
    {
        SteamHelper.ExitElevated => "The Steam helper refused to run as admin.",
        SteamHelper.ExitArgs => "The Steam helper didn't understand how it was started.",
        SteamHelper.ExitNoApp => "The Steam helper didn't hear from the app in time.",
        SteamHelper.ExitNoSteam => "Steam couldn't take the game.",
        SteamHelper.ExitEnded => "Steam closed or switched account.",
        SteamHelper.ExitBroken => "The Steam helper got a message it didn't understand.",
        0 => "The Steam helper stopped.",
        null => "The Steam helper is still running.",
        _ => $"The Steam helper stopped unexpectedly (code {code}).",
    };

    /// <summary>What the helper itself said when it left ("ended"): the best reason there is, so it wins over the app's own.</summary>
    volatile string _helperWhy;
    Task _reading = Task.CompletedTask;

    void StartReading() => _reading = Task.Run(async () =>
    {
        string why = null;
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var line = await _reader.Next(_cts.Token).ConfigureAwait(false);
                if (line == null) break;
                var r = HelperProtocol.Read<HelperReply>(line);
                if (r == null) { why = "The Steam helper said something the app doesn't understand."; break; }
                if (r.Event == HelperProtocol.EventEnded) { _helperWhy = string.IsNullOrEmpty(r.Error) ? "The Steam helper stopped." : r.Error; continue; }
                TaskCompletionSource<HelperReply> tcs;
                lock (_waiting) { _waiting.Remove(r.Re, out tcs); }
                tcs?.TrySetResult(r);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { why ??= ex is InvalidDataException ? ex.Message : "The Steam helper's pipe broke."; }
        End(why);
    });

    void End(string why)
    {
        if (Interlocked.Exchange(ref _ended, 1) != 0) return;
        why = _helperWhy ?? why;
        if (why == null) { _proc.WaitExit(1000); why = ExitText(_proc.ExitCode); }
        EndedWhy = why;
        List<TaskCompletionSource<HelperReply>> pending;
        lock (_waiting) { pending = _waiting.Values.ToList(); _waiting.Clear(); }
        foreach (var t in pending) t.TrySetException(new InvalidOperationException(why));
        try { _pipe.Dispose(); } catch { }
        if (!_proc.WaitExit(2000)) _proc.Kill();
        Ended?.Invoke(this);
    }

    /// <summary>Asks the helper; its answer, or an exception with the reason. A helper that takes longer than <paramref name="wait"/> is ended.</summary>
    public async Task<HelperReply> Ask(string op, List<AchievementChange> changes = null, TimeSpan? wait = null, int from = 0)
    {
        if (_ended != 0) throw new InvalidOperationException(EndedWhy ?? "The Steam helper stopped.");
        await _one.WaitAsync().ConfigureAwait(false);
        try
        {
            var re = Interlocked.Increment(ref _next);
            var tcs = new TaskCompletionSource<HelperReply>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_waiting) _waiting[re] = tcs;
            try { await HelperProtocol.WriteLine(_pipe, HelperProtocol.Write(new HelperRequest { Re = re, Op = op, Changes = changes, From = from }), _cts.Token).ConfigureAwait(false); }
            catch (Exception)
            {
                // The helper may have left saying why just before: its last line is read first (1 s at most)
                await Task.WhenAny(_reading, Task.Delay(1000)).ConfigureAwait(false);
                End("The Steam helper's pipe broke.");
                throw new InvalidOperationException(EndedWhy);
            }
            var limit = wait ?? AskWait;
            if (await Task.WhenAny(tcs.Task, Task.Delay(limit)).ConfigureAwait(false) != tcs.Task)
            {
                End($"The Steam helper didn't answer in {limit.TotalSeconds.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} s, so it was stopped.");
                throw new TimeoutException(EndedWhy);
            }
            return await tcs.Task.ConfigureAwait(false);
        }
        finally { _one.Release(); }
    }

    /// <summary>Stops the helper: "quit" with 2 s to answer, then the pipe closes (the helper leaves on that too), then the kill.</summary>
    public async Task Stop(string why)
    {
        if (_ended == 0)
        {
            try { await Ask(HelperProtocol.OpQuit, wait: TimeSpan.FromSeconds(2)).ConfigureAwait(false); } catch { }
        }
        _cts.Cancel();
        End(why);
    }

    public void Dispose()
    {
        _cts.Cancel();
        End(EndedWhy ?? "The app stopped the Steam helper.");
        _proc.Kill();
        _proc.Dispose();
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out int pid);
}
