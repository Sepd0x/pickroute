using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32.SafeHandles;
using static Pickroute.ServiceProto.Native;

namespace Pickroute.ServiceProto;

/// <summary>
/// The service's only door: one named pipe, local only, held from the first instance, with an access list that lets interactive
/// users connect but never create an instance of their own, and a token check on every connection.
/// </summary>
public sealed class PipeServer
{
    public const string PipeName = "PickrouteProto";
    public const int Protocol = 1;
    public const int MaxMessage = 64 * 1024;
    public const int MaxInstances = 4;

    /// <summary>
    /// Access list of the service's pipe. Network logons denied first. SYSTEM, Administrators and the pipe's owner (the service)
    /// get everything. Interactive users get 0x12019B: read and write data, read and write attributes (message mode), read the
    /// access list, synchronize; not FILE_CREATE_PIPE_INSTANCE (0x4, the same bit as append data and part of GENERIC_WRITE), so
    /// no program of theirs can open a second server instance and wait for the app there. Integrity label medium, no write up:
    /// low-integrity processes can't open it for writing. No ACE for ALL APPLICATION PACKAGES: AppContainers can't open it.
    /// </summary>
    public const string ServiceSddl = "D:P(D;;GA;;;NU)(A;;GA;;;SY)(A;;GA;;;BA)(A;;GA;;;OW)(A;;0x12019B;;;IU)S:(ML;;NW;;;ME)";

    readonly string _sddl;
    readonly string _name;
    readonly Intents _intents;
    readonly SecurityIdentifier _operators;

    public PipeServer(string sddl, string name = PipeName, Intents intents = null)
    {
        _sddl = sddl;
        _name = name;
        _intents = intents ?? new Intents(Intents.DefaultJournalFile());
        _operators = Caller.OperatorsSid();
    }

    /// <summary>One instance of the pipe. The first one fails if the name already exists (somebody else holds it: refuse to run).</summary>
    public static SafePipeHandle CreateInstance(string name, string sddl, bool first)
    {
        if (!ConvertSddl(sddl, 1, out var sd, IntPtr.Zero)) throw new System.ComponentModel.Win32Exception();
        try
        {
            var sa = new SECURITY_ATTRIBUTES { nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>(), lpSecurityDescriptor = sd };
            var h = CreateNamedPipe(@"\\.\pipe\" + name,
                PIPE_ACCESS_DUPLEX | FILE_FLAG_OVERLAPPED | (first ? FILE_FLAG_FIRST_PIPE_INSTANCE : 0),
                PIPE_TYPE_MESSAGE | PIPE_READMODE_MESSAGE | PIPE_WAIT | PIPE_REJECT_REMOTE_CLIENTS,
                MaxInstances, MaxMessage, MaxMessage, 0, ref sa);
            if (h.IsInvalid) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), first ? "the pipe name is already taken" : "CreateNamedPipe");
            return h;
        }
        finally { LocalFree(sd); }
    }

    public async Task RunAsync(CancellationToken stop)
    {
        var listening = new NamedPipeServerStream(PipeDirection.InOut, isAsync: true, isConnected: false, CreateInstance(_name, _sddl, first: true));
        Log("listening on \\\\.\\pipe\\" + _name);
        try
        {
            while (!stop.IsCancellationRequested)
            {
                try { await listening.WaitForConnectionAsync(stop); }
                catch (OperationCanceledException) { break; }
                var connected = listening;
                // The next instance exists before this one is handed over: the name is never free for someone else to take.
                listening = new NamedPipeServerStream(PipeDirection.InOut, isAsync: true, isConnected: false, CreateInstance(_name, _sddl, first: false));
                _ = Task.Run(async () =>
                {
                    try { await Serve(connected, stop); }
                    catch (Exception ex) { Log("connection dropped: " + ex.GetType().Name + ": " + ex.Message); }
                });
            }
        }
        finally { listening.Dispose(); }
    }

    async Task Serve(NamedPipeServerStream pipe, CancellationToken stop)
    {
        using (pipe)
        {
            pipe.ReadMode = PipeTransmissionMode.Message;   // a stream made from a handle doesn't know the pipe's mode by itself
            var caller = Caller.Of(pipe, _operators);
            var role = Caller.RoleOf(caller, _operators != null);
            Log($"connection from pid {caller?.Pid} {caller?.Name} integrity 0x{caller?.Integrity:x} appcontainer {caller?.AppContainer} interactive {caller?.Interactive}: {role}");
            if (role == Role.None) { await Send(pipe, Error("refused", "this caller may not use the service"), stop); return; }
            while (pipe.IsConnected && !stop.IsCancellationRequested)
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
                timeout.CancelAfter(TimeSpan.FromMinutes(2));   // an idle client doesn't hold an instance forever
                var request = await ReadMessage(pipe, timeout.Token);
                if (request == null) return;
                await Send(pipe, Handle(request, role, caller), stop);
            }
        }
    }

    /// <summary>One request as text, or null when the client left, sent more than <see cref="MaxMessage"/> or wasn't UTF-8.</summary>
    public static async Task<string> ReadMessage(PipeStream pipe, CancellationToken ct)
    {
        var buf = new byte[MaxMessage + 1];
        var total = 0;
        try
        {
            do
            {
                var n = await pipe.ReadAsync(buf.AsMemory(total, buf.Length - total), ct);
                if (n == 0) return null;
                total += n;
                if (total > MaxMessage) return null;
            } while (!pipe.IsMessageComplete);
            return new UTF8Encoding(false, true).GetString(buf, 0, total);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or DecoderFallbackException or InvalidOperationException) { return null; }
    }

    static async Task Send(PipeStream pipe, JsonObject answer, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(answer.ToJsonString());
        try { await pipe.WriteAsync(bytes, ct); await pipe.FlushAsync(ct); }
        catch (Exception ex) when (ex is IOException or OperationCanceledException) { }
    }

    /// <summary>Parses, checks the protocol version and the role, and runs one intent. Every failure is an answer, never a throw.</summary>
    public JsonObject Handle(string text, Role role, Caller caller)
    {
        JsonObject req;
        try { req = JsonNode.Parse(text) as JsonObject; }
        catch (JsonException) { return Error("bad-request", "not JSON"); }
        if (req == null) return Error("bad-request", "not an object");
        if (req["v"]?.GetValueKind() != JsonValueKind.Number || req["v"].GetValue<int>() != Protocol) return Error("protocol", $"protocol {Protocol} only");
        var op = req["op"]?.GetValueKind() == JsonValueKind.String ? req["op"].GetValue<string>() : null;
        var need = Intents.RoleFor(op);
        if (need == Role.None) return Error("unknown-op", "no such intent");
        if (role < need) return Error("denied", $"needs {need}");
        try { return _intents.Run(op, req, caller); }
        catch (IntentException ex) { return Error("invalid", ex.Message); }
        catch (Exception ex)
        {
            var e = ex is System.Reflection.TargetInvocationException { InnerException: { } inner } ? inner : ex;   // COM calls through reflection
            return Error("failed", e.GetType().Name + ": " + e.Message);
        }
    }

    public static JsonObject Error(string code, string message) => new() { ["ok"] = false, ["error"] = code, ["message"] = message };

    public static void Log(string line)
    {
        var text = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}";
        Console.WriteLine(text);
        try { File.AppendAllText(Intents.LogFile(), text + Environment.NewLine); } catch { }
    }
}
