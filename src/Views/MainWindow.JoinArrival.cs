using SRT.Core;

namespace SRT;

// An automation's join, followed until CS2's console names the server (Core/Servers/JoinArrival.cs). A join by hand is sent the same way
// and not waited for.
public partial class MainWindow
{
    /// <summary>The last join sent to CS2, and what its console said about it since.</summary>
    sealed class SentJoin(string key, string from)
    {
        public readonly string Key = key, From = from;
        public readonly DateTime At = DateTime.Now;
        /// <summary>Where CS2's console shows it connecting to (<see cref="JoinArrival.Try"/>).</summary>
        public string Trying;
        /// <summary>The server (or Steam) turned it away, or never answered.</summary>
        public KickKind? Refused;
        /// <summary>The automation that sent it, or null.</summary>
        public AutoSetup Auto;
    }

    SentJoin _sentJoin;
    /// <summary>When CS2's console was last read (the 5 s tick, which can be late behind a slow network check).</summary>
    DateTime _consoleReadAt;

    /// <summary>Where CS2 is, as the app last read it: after a kick it is out, though its console only says so once the menu loads.</summary>
    string PlaceNow => _kicks.OnValve ? JoinLook.Valve : _lastKickAt > _joinedAt || _noSteamLogonAt > _joinedAt ? null : _consoleServer;

    /// <summary>
    /// Where CS2 is at this moment: what its console.log says now, also what the app hasn't read yet (its own reading is 5 s old, or
    /// more behind a slow network check). Null with CS2 closed.
    /// </summary>
    string Cs2PlaceNow()
    {
        if (!Steam.Cs2Running) return null;
        var since = _consoleReadAt != default ? _consoleReadAt : _cs2StartedAt ?? DateTime.Now;
        return Cs2Console.LastConnectSince(ConsoleTail.LastLines(Cs2ConsoleLog()), since, DateTime.Now) is string line ? PlaceOf(line) : PlaceNow;
    }

    /// <summary>The place a "Connected to" line names (as <see cref="JoinLook.Place"/>).</summary>
    static string PlaceOf(string line) => Cs2Console.IsValveServer(line) ? JoinLook.Valve : Cs2Console.ConnectedServer(line);

    /// <summary>Right before the connect goes to CS2 (Connect and ConnectWhenMenuReady).</summary>
    void NoteJoinSent(ServerItem s)
    {
        // Every join passes here (the one after Restart Steam doesn't pass JoinStarted): a slot opening seconds later would take you out of it
        if (_slotServer is { } waited) { Log.Info($"Stopped waiting for a slot on {waited.Key}: you joined {s.Key}."); StopSlotWait(); }
        // your join is the newest thing said: an automation whose event came after the click (CS2 opened for this very join) doesn't take you on
        if (_wanted is { Auto: null }) Joins.End(JoinOver.OtherJoin);
        _sentJoin = new(s.Key, Cs2PlaceNow()) { Auto = _wanted?.Auto };
    }

    /// <summary>A console line about the join on its way: CS2 trying a server.</summary>
    void NoteJoinLine(string line)
    {
        if (_sentJoin is { } j) j.Trying = JoinArrival.Try(line, j.Trying, j.Key, j.From);
    }

    /// <summary>A disconnect read after a join was sent: that join ended there (full, banned, kicked, no answer).</summary>
    void NoteJoinRefused(KickKind kind, string line, string server)
    {
        if (_sentJoin is not { } j || !Cs2Console.Acts(kind)) return;
        // the kick the automation answers, read in two parts: its line is older than the join (the console's time has no fractions)
        if (Cs2Console.TimeOf(line, DateTime.Now) is DateTime at && at < j.At.AddSeconds(-1)) return;
        // CS2 never tried the server of the join, and the one it is still on threw it out: that one's answer, not this one's
        if (server != null && server == j.From && j.Trying != j.Key) return;
        j.Refused ??= kind;
    }

    /// <param name="late">Also reads what CS2's console.log says at this moment.</param>
    JoinLook LookAtJoin(SentJoin j, AutoSetup s, bool late)
    {
        string line = null, trying = j.Trying;
        if (late)
            foreach (var l in ConsoleTail.LastLines(Cs2ConsoleLog()).Where(l => Cs2Console.WrittenSince(l, j.At, DateTime.Now)))
            {
                trying = JoinArrival.Try(l, trying, j.Key, j.From);
                if (Cs2Console.IsConnectLine(l)) line = l;
            }
        return new(line != null ? PlaceOf(line) : PlaceNow, Joined: _joinedAt > j.At || Cs2Console.IsJoin(line), trying, Refused: j.Refused != null,
            // a console.log that grows is alive even before it says where CS2 is
            Console: _cs2LogOk || line != null ? true : ConsoleStateNow switch { ConsoleState.Placed => true, ConsoleState.Off or ConsoleState.Unread => false, _ => null },
            Running: Steam.Cs2Running, Cancelled: CommandCancelled || _restored, TurnedOff: !s.On);
    }

    /// <summary>
    /// Inside the Join command, after its connect: how it ended. It only waits, so Cancel shows, and a button or a hotkey takes over at
    /// once instead of being refused as busy.
    /// </summary>
    async Task<JoinEnd> FollowJoin(SentJoin j, AutoSetup s)
    {
        using var wait = CommandWait();
        var end = await JoinArrival.Follow(j.Key, j.From, late => LookAtJoin(j, s, late), Task.Delay);
        if (end is not JoinEnd.Arrived) Log.Info($"Automation join: {j.Key}: {EndForLog(end)}.");
        return end;
    }

    static string EndForLog(JoinEnd end) => end switch
    {
        JoinEnd.Unknown => "sent to CS2, which has no console log to say whether it got in",
        JoinEnd.Stayed => "sent, and CS2 didn't move",
        JoinEnd.NotThere => "CS2 took the join but isn't on the server",
        JoinEnd.Refused => "the server turned it away",
        JoinEnd.Elsewhere => "CS2 joined another server meanwhile",
        JoinEnd.Menu => "CS2 is in the menu, and never tried the server",
        JoinEnd.Closed => "CS2 closed meanwhile",
        JoinEnd.TurnedOff => "the automation was turned off meanwhile",
        _ => "stopped waiting for it",
    };

    /// <summary>
    /// What an automation's join step did, from how the join ended. Only a join CS2 didn't take is a failure (three in a row stop the
    /// automation): turned away, cancelled or somewhere else by then, the run stops there.
    /// </summary>
    /// <param name="left">CS2 isn't where it was when the join was sent.</param>
    public static AutoDone JoinStep(JoinEnd end, string title, string joined, bool left, KickKind? refused = null)
    {
        AutoDone Stop(string why) => new(false, why) { Stop = true };
        var done = end switch
        {
            JoinEnd.Arrived => new AutoDone(true, joined),
            JoinEnd.Unknown => new AutoDone(true, Loc.F("Sent the join for {0} to CS2. Without CS2's console log the app can't tell whether you got in", title)) { Unconfirmed = true },
            JoinEnd.Stayed => new AutoDone(false, Loc.F("CS2 didn't move to {0}: the app sent the join, but CS2 ignored it. Join it yourself", title)),
            JoinEnd.NotThere => new AutoDone(false, Loc.F("CS2 tried to join {0}, but didn't get in", title)),
            JoinEnd.Refused => Stop(Loc.F("Didn't join {0}: {1}", title, refused switch
            {
                KickKind.Full => Loc.T("the server is full"),
                KickKind.NoAnswer => Loc.T("the server never answered"),
                _ => Loc.T("the server turned you away"),
            })),
            JoinEnd.Elsewhere => Stop(Loc.F("Didn't join {0}: {1}", title, Loc.T("CS2 is on another server now"))),
            JoinEnd.Menu => Stop(Loc.F("Didn't join {0}: {1}", title, Loc.T("CS2 is in the menu now"))),
            JoinEnd.Closed => Stop(Loc.F("Didn't join {0}: {1}", title, Loc.T("CS2 closed"))),
            JoinEnd.TurnedOff => Stop(Loc.T("You turned it off meanwhile")),
            _ => Stop(JoinFailedText(title, null, null, null)),
        };
        return done with { Moved = JoinArrival.Moved(end, left) };
    }
}
