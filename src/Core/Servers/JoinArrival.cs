namespace SRT.Core;

/// <summary>
/// How a join ended, as CS2 shows it. <see cref="Arrived"/>: its console names the server. <see cref="Unknown"/>: this CS2 has no console
/// that can say. <see cref="Stayed"/>: sent twice and CS2 is where it was. <see cref="NotThere"/>: CS2 took the join (it left, or it is
/// connecting) but isn't on the server. <see cref="Refused"/>: the server turned it away. <see cref="Elsewhere"/>: CS2 joined another server.
/// The rest stopped the wait: CS2 closed, Cancel, the automation turned off, protection changed before the second send.
/// </summary>
public enum JoinEnd { Arrived, Unknown, Stayed, NotThere, Refused, Elsewhere, Closed, Cancelled, TurnedOff, NotSent }

/// <summary>What the wait for a join reads at each look.</summary>
/// <param name="Place">Where CS2 is by its console: a server ("1.2.3.4:27015"), <see cref="Valve"/>, or null (the menu).</param>
/// <param name="Joined">CS2 connected to a server (<paramref name="Place"/>) after the join was sent.</param>
/// <param name="Trying">Its console shows it connecting to the server the join is for.</param>
/// <param name="Console">CS2's console says where CS2 is (true), CS2 runs without it (false), or it isn't known yet (null).</param>
/// <param name="Behind">The console wasn't read for a while, so a move may not have been seen yet.</param>
public readonly record struct JoinLook(string Place, bool Joined, bool Trying, bool Refused, bool? Console, bool Running = true, bool Cancelled = false, bool TurnedOff = false, bool Behind = false)
{
    public const string Valve = "valve";
}

/// <summary>
/// After an automation sent a join: waits for CS2's console to name the server, sends it once more when CS2 did nothing with it, and
/// says how it ended. Opening the address in Steam is no proof: CS2 can ignore it and stay on the server the automation was leaving.
/// </summary>
public static class JoinArrival
{
    /// <summary>How long each send has to show. The moves in real logs show within a few seconds.</summary>
    public static readonly TimeSpan Wait = TimeSpan.FromSeconds(15), Every = TimeSpan.FromSeconds(1);

    /// <param name="key">The server the join is for.</param>
    /// <param name="from">Where CS2 was when it was sent (as <see cref="JoinLook.Place"/>).</param>
    /// <param name="sendAgain">Sends it once more after the last protection check. False: protection changed, nothing was sent.</param>
    public static async Task<JoinEnd> Follow(string key, string from, Func<JoinLook> look, Func<bool> sendAgain, Func<TimeSpan, Task> pause)
    {
        for (var send = 1; ; send++)
        {
            JoinLook now = default;
            // with the console read late, up to as long again: a second send to a CS2 that already moved would drop it from the server
            for (var waited = TimeSpan.Zero; waited < Wait || now.Behind && waited < Wait * 2; waited += Every)
            {
                await pause(Every);
                now = look();
                if (Ended(key, from, now) is { } end) return end;
            }
            // nothing was ever read from this CS2's console: neither a yes nor a no
            if (now.Console != true) return JoinEnd.Unknown;
            // it was already there, so the join changed nothing
            if (now.Place == key) return JoinEnd.Arrived;
            var took = now.Trying || now.Place != from;
            if (send == 2) return took ? JoinEnd.NotThere : JoinEnd.Stayed;
            // CS2 left for the menu (you, or a join that failed) or is still connecting: another send would pull you out of it or start it over
            if (!took && !sendAgain()) return JoinEnd.NotSent;
        }
    }

    // Joined again where it was: that server changed its map (CS2 connects to it again), so CS2 hasn't gone anywhere
    static JoinEnd? Ended(string key, string from, JoinLook now) =>
        now.Cancelled ? JoinEnd.Cancelled
        : now.TurnedOff ? JoinEnd.TurnedOff
        : !now.Running ? JoinEnd.Closed
        : now.Refused ? JoinEnd.Refused
        : now.Joined && now.Place == key ? JoinEnd.Arrived
        : now.Joined && now.Place != null && now.Place != from ? JoinEnd.Elsewhere
        : now.Console == false ? JoinEnd.Unknown
        : null;

    /// <summary>
    /// Whether it counts as a move (the limit all automations share): CS2 left or may have. Only a join CS2 ignored, or one stopped
    /// with CS2 where it was, moved nobody.
    /// </summary>
    public static bool Moved(JoinEnd end, bool left) => end switch
    {
        JoinEnd.Stayed or JoinEnd.NotSent => false,
        JoinEnd.Cancelled or JoinEnd.TurnedOff => left,
        _ => true,
    };
}
