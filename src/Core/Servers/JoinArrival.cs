namespace SRT.Core;

/// <summary>
/// How a join ended, as CS2 shows it. <see cref="Arrived"/>: its console names the server. <see cref="Unknown"/>: this CS2 has no console
/// that can say. <see cref="Stayed"/>: CS2 is where it was. <see cref="NotThere"/>: CS2 took the join (it tried the server) but isn't
/// on it. <see cref="Refused"/>: the server turned it away. <see cref="Elsewhere"/>: CS2 joined another server. <see cref="Menu"/>: CS2
/// never tried the server and is in the menu (you left the one you were on, or it kicked you).
/// The rest stopped the wait: CS2 closed, Cancel, the automation turned off.
/// </summary>
public enum JoinEnd { Arrived, Unknown, Stayed, NotThere, Refused, Elsewhere, Menu, Closed, Cancelled, TurnedOff }

/// <summary>What the wait for a join reads at each look.</summary>
/// <param name="Place">Where CS2 is by its console: a server ("1.2.3.4:27015"), <see cref="Valve"/>, or null (the menu).</param>
/// <param name="Joined">CS2 connected to a server (<paramref name="Place"/>) after the join was sent.</param>
/// <param name="Trying">The server (or <see cref="Valve"/>) its console shows it connecting to, or null (<see cref="JoinArrival.Try"/>).</param>
/// <param name="Console">CS2's console says where CS2 is (true), CS2 runs without it (false), or it isn't known yet (null).</param>
public readonly record struct JoinLook(string Place, bool Joined, string Trying, bool Refused, bool? Console, bool Running = true, bool Cancelled = false, bool TurnedOff = false)
{
    public const string Valve = "valve";
}

/// <summary>
/// After an automation sent a join: waits for CS2's console to name the server and says how it ended. Opening the address in Steam is
/// no proof: CS2 can ignore it and stay on the server the automation was leaving. The join is sent once: a second one, sent because
/// nothing seemed to happen, could take you out of a server you joined meanwhile.
/// </summary>
public static class JoinArrival
{
    /// <summary>How long a join has to show (the moves in real logs show within a few seconds), up to twice that with CS2 still connecting.</summary>
    public static readonly TimeSpan Wait = TimeSpan.FromSeconds(15), Every = TimeSpan.FromSeconds(1);

    /// <param name="key">The server the join is for.</param>
    /// <param name="from">Where CS2 was when it was sent (as <see cref="JoinLook.Place"/>).</param>
    /// <param name="look">
    /// What the app knows now. True: the time is up, so CS2's console.log itself is read too. The app's own reading of it can be many
    /// seconds old, and "CS2 didn't move" would be said of a CS2 that just did.
    /// </param>
    public static async Task<JoinEnd> Follow(string key, string from, Func<bool, JoinLook> look, Func<TimeSpan, Task> pause)
    {
        for (var waited = Every; ; waited += Every)
        {
            await pause(Every);
            var late = waited >= Wait;
            var now = look(late);
            if (Ended(key, from, now) is { } end) return end;
            if (!late) continue;
            // nothing was ever read from this CS2's console: neither a yes nor a no
            if (now.Console != true) return JoinEnd.Unknown;
            // it was already there, so the join changed nothing
            if (now.Place == key) return JoinEnd.Arrived;
            // still connecting: the server's answer, or none, shows in the next seconds
            if (now.Trying != null && waited < Wait * 2) continue;
            return now.Trying == key ? JoinEnd.NotThere
                : now.Trying != null ? JoinEnd.Elsewhere
                : now.Place != from ? JoinEnd.Menu : JoinEnd.Stayed;
        }
    }

    /// <summary>
    /// Going to <paramref name="to"/> now would take you out of a game the automation knows nothing about: CS2 is on a server (or in a
    /// Valve match) that is neither the one it runs for (<paramref name="expected"/>) nor the one it goes to. Read right before it acts:
    /// between the event and here the app asks servers, waits for Steam or for a player to leave, and you may be playing elsewhere.
    /// A Valve match always counts, also as the expected place: an automation never runs there, and with an event that names no server
    /// the expected place is read here, in a match the engine hasn't seen yet.
    /// </summary>
    /// <param name="to">The server of the join; null for closing CS2.</param>
    public static bool PullsOut(string to, string expected, string now) => now == JoinLook.Valve || now != null && now != expected && now != to;

    /// <summary>
    /// The try CS2 is on after a console line: the join's own (kept once seen, also when it fails: its end is the server's answer), or one
    /// you made to somewhere else, until CS2 is somewhere again. The server it is leaving, reconnected at its map change, isn't one.
    /// </summary>
    /// <param name="trying">The try before this line.</param>
    public static string Try(string line, string trying, string key, string from) =>
        Cs2Console.IsConnectLine(line) ? (trying == key ? trying : null)
        : Cs2Console.ConnectingTo(line) is { } to && (to == key || to != from) ? to
        : trying;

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
        JoinEnd.Stayed => false,
        JoinEnd.Cancelled or JoinEnd.TurnedOff => left,
        _ => true,
    };
}
