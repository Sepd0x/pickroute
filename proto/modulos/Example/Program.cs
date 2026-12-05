using System.Diagnostics;
using Pickroute.Modules;

namespace WeeklyDrop;

// The example module. Started by the app with --pipe <name>; --mode picks what it does:
//   ui (default)  the Weekly drop page, its triggers and its action
//   probe         what it can and can't reach from inside its box (prototype)
//   alloc:<MB>    takes that much memory, to see the Job Object's cap
//   burn:<ms>     spins for that long, to see the CPU cap
//   sleep         no pipe, just waits: the child that proves the Job Object ends the whole tree
static class Program
{
    public const string Id = "example.weekly-drop", Version = "0.1.0";

    static async Task<int> Main(string[] args)
    {
        var a = Args.Parse(args);
        if (a.Mode == "sleep") { Thread.Sleep(Timeout.Infinite); return 0; }
        if (a.Pipe is null) { Console.Error.WriteLine("--pipe <name> is needed: the app starts this module."); return 2; }

        await using var app = await ModuleClient.ConnectAsync(a.Pipe, Id, Version);
        var run = app.RunAsync();
        if (a.Mode == "probe") await app.FactsAsync(Probe.Run(a, app.Welcome.DataDir));
        else if (a.Mode.StartsWith("alloc:", StringComparison.Ordinal)) await app.FactsAsync(Load.Alloc(int.Parse(a.Mode[6..])));
        else if (a.Mode.StartsWith("burn:", StringComparison.Ordinal)) await app.FactsAsync(Load.Burn(int.Parse(a.Mode[5..])));
        else if (a.Mode == "calls") _ = Task.Run(async () => await app.FactsAsync(await Calls(app)));
        else await new DropPage(app).StartAsync();
        await run;
        return 0;
    }

    /// <summary>Tries the host API: what it answers, what it refuses, and a trigger the manifest doesn't have.</summary>
    static async Task<Dictionary<string, string>> Calls(ModuleClient app)
    {
        static string R(Reply r) => r.Ok ? "ok" + (r.Value is null ? "" : ": " + r.Value) : "refused: " + r.Error;
        var f = new Dictionary<string, string>
        {
            ["host.info"] = R(await app.CallAsync("host.info")),
            ["notify.show"] = R(await app.CallAsync("notify.show", "Test notification")),
            ["notify.show again"] = R(await app.CallAsync("notify.show", "Second one at once")),
            ["cs2.state"] = R(await app.CallAsync("cs2.state")),
            ["network.routes"] = R(await app.CallAsync("network.routes")),
            ["steam.accounts"] = R(await app.CallAsync("steam.accounts")),
        };
        await app.FireAsync("not-in-manifest");
        await app.FireAsync("reset");
        return f;
    }
}

sealed record Args(string? Pipe, string Mode, string[] Read, string[] Write, int Loopback, string? ServicePipe)
{
    public static Args Parse(string[] args)
    {
        string? Get(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        string[] List(string name) => Get(name)?.Split('|', StringSplitOptions.RemoveEmptyEntries) ?? [];
        return new(Get("--pipe"), Get("--mode") ?? "ui", List("--read"), List("--write"),
            int.TryParse(Get("--loopback"), out var port) ? port : 0, Get("--service-pipe"));
    }
}

static class Load
{
    /// <summary>Takes memory in 4 MB pieces, touching every page, until the goal or until Windows says no.</summary>
    public static Dictionary<string, string> Alloc(int mb)
    {
        var keep = new List<byte[]>();
        var got = 0;
        var result = "ok";
        try
        {
            while (got < mb)
            {
                var b = new byte[4 << 20];
                for (var i = 0; i < b.Length; i += 4096) b[i] = 1;
                keep.Add(b);
                got += 4;
            }
        }
        catch (OutOfMemoryException) { result = "OutOfMemory"; }
        var f = new Dictionary<string, string> { ["asked MB"] = mb.ToString(), ["got MB"] = got.ToString(), ["result"] = result };
        GC.KeepAlive(keep);
        return f;
    }

    /// <summary>Spins on every core for the wall time asked and says how much of the PC it really got.</summary>
    public static Dictionary<string, string> Burn(int ms)
    {
        var me = Process.GetCurrentProcess();
        var cpu0 = me.TotalProcessorTime;
        var sw = Stopwatch.StartNew();
        var n = Environment.ProcessorCount;
        var threads = Enumerable.Range(0, n).Select(_ => new Thread(() => { var x = 0UL; while (sw.ElapsedMilliseconds < ms) x = x * 31 + 7; GC.KeepAlive(x); })).ToList();
        threads.ForEach(t => t.Start());
        threads.ForEach(t => t.Join());
        var wall = sw.Elapsed.TotalMilliseconds;
        me.Refresh();
        var cpu = (me.TotalProcessorTime - cpu0).TotalMilliseconds;
        return new() { ["wall ms"] = wall.ToString("0"), ["cpu ms"] = cpu.ToString("0"), ["cores"] = n.ToString(), ["share %"] = (100 * cpu / (wall * n)).ToString("0.0") };
    }
}
