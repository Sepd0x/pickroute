using System.Diagnostics;
using Pickroute.Modules;

namespace Pickroute.ModuleHost.Engine;

/// <summary>
/// The whole API a module from the store can call. Small on purpose, every method checked against what the person granted, and
/// none of them forwards anything to the network service, the Steam accounts or the app's settings: a module can't make the
/// app do for it what it couldn't do itself (no confused deputy). A method that isn't here doesn't exist for modules.
/// </summary>
static class HostApi
{
    /// <summary>The methods, with the permission each needs (null: none).</summary>
    public static readonly IReadOnlyDictionary<string, string> Methods = new Dictionary<string, string>
    {
        ["host.info"] = null,          // app version and language
        ["notify.show"] = "notify",    // a Windows notification, rate limited
        ["cs2.state"] = "cs2.state",   // "open" or "closed"
        ["steam.games"] = "steam.games",
        ["demos.list"] = "files.demos",
        ["demos.read"] = "files.demos",
        ["link.open"] = "open.link",
    };

    public static Reply Handle(ModuleSession s, Call c)
    {
        if (!Methods.TryGetValue(c.Method, out var need)) return new Reply(c.Id, false, Error: $"no method \"{c.Method}\"");
        if (need is not null && !s.Record.Granted.Contains(need)) return new Reply(c.Id, false, Error: $"needs the \"{need}\" permission");
        return c.Method switch
        {
            "host.info" => new Reply(c.Id, true, "Pickroute module host (prototype), API " + Protocol.Api),
            "notify.show" => s.Notify(c.Arg) ? new Reply(c.Id, true) : new Reply(c.Id, false, Error: "at most one notification every 10 s"),
            "cs2.state" => new Reply(c.Id, true, Process.GetProcessesByName("cs2").Length > 0 ? "open" : "closed"),
            _ => new Reply(c.Id, false, Error: "not in the prototype"),
        };
    }
}
