using SRT.Core;

namespace SRT;

// An automation's join, followed until CS2's console names the server (Core/Servers/JoinArrival.cs). A join by hand is sent the same way
// and not waited for.
public partial class MainWindow
{
    /// <summary>The last join sent to CS2, and what its console said about it since.</summary>
    sealed class SentJoin(string key, bool full, string from)
    {
        public readonly string Key = key, From = from;
        public readonly bool Full = full;
        public readonly DateTime At = DateTime.Now;
        /// <summary>CS2's console showed it connecting to the server.</summary>
        public bool Trying;
        /// <summary>The server (or Steam) turned it away, or never answered.</summary>
        public KickKind? Refused;
    }

    SentJoin _sentJoin;
    /// <summary>When CS2's console was last read (the 5 s tick, which can be late behind a slow network check).</summary>
    DateTime _consoleReadAt;

    /// <summary>Where CS2 is: after a kick it is out, though its console only says so once the menu loads.</summary>
    string PlaceNow => _kicks.OnValve ? JoinLook.Valve : _lastKickAt > _joinedAt ? null : _consoleServer;

    /// <summary>Right before the connect goes to CS2 (Connect and ConnectWhenMenuReady).</summary>
    void NoteJoinSent(ServerItem s, bool full) => _sentJoin = new(s.Key, full, PlaceNow);

    /// <summary>A console line about the join on its way: CS2 trying the server it is for.</summary>
    void NoteJoinLine(string line)
    {
        if (_sentJoin is { Trying: false } j && Cs2Console.TriedServer(line) == j.Key) j.Trying = true;
    }

    /// <summary>A disconnect read after a join was sent: that join ended there (full, banned, kicked, no answer).</summary>
    void NoteJoinRefused(Disconnect d)
    {
        if (_sentJoin is not { } j || !Cs2Console.Acts(d.Kind)) return;
        // the kick the automation answers, read in two parts: its line is older than the join (the console's time has no fractions)
        if (Cs2Console.TimeOf(d.Line, DateTime.Now) is DateTime at && at < j.At.AddSeconds(-1)) return;
        j.Refused ??= d.Kind;
    }

    JoinLook LookAtJoin(SentJoin j, AutoSetup s) => new(PlaceNow, Joined: _joinedAt > j.At, j.Trying, Refused: j.Refused != null || _noSteamLogonAt > j.At,
        // a console.log that grows is alive even before it says where CS2 is
        Console: _cs2LogOk ? true : ConsoleStateNow switch { ConsoleState.Placed => true, ConsoleState.Off or ConsoleState.Unread => false, _ => null },
        Running: Steam.Cs2Running, Cancelled: CommandCancelled || _restored, TurnedOff: !s.On, Behind: DateTime.Now - _consoleReadAt > TimeSpan.FromSeconds(7));

    /// <summary>
    /// Inside the Join command, after its connect: how it ended. It only waits, so Cancel shows, and a button or a hotkey takes over at
    /// once instead of being refused as busy.
    /// </summary>
    async Task<JoinEnd> FollowJoin(ServerItem to, SentJoin j, AutoSetup s)
    {
        using var wait = CommandWait();
        var end = await JoinArrival.Follow(j.Key, j.From, () => LookAtJoin(j, s), () => SendJoinAgain(to, j), Task.Delay);
        if (end is not JoinEnd.Arrived) Log.Info($"Automation join: {j.Key}: {EndForLog(end)}.");
        return end;
    }

    /// <summary>The second and last send, after the same check as the first: false when protection changed meanwhile (or Steam couldn't open it).</summary>
    bool SendJoinAgain(ServerItem to, SentJoin j)
    {
        if (ProtectionChanged(OnHome, _protOn, _distrust))
        {
            Log.Warn($"Not joining {j.Key}: protection changed while the join was waiting.");
            Toast(Loc.F("Not joining {0}: protection changed while the join was waiting.", to.Title), false);
            return false;
        }
        Log.Info($"CS2 did nothing with the join for {j.Key} in {JoinArrival.Wait.TotalSeconds:0} s: sending it once more.");
        try { Steam.OpenUrl(ConnectUrl(j.Key, j.Full)); return true; }
        catch (Exception ex) { Log.Error("Join: " + Loc.En(ex.Message)); Toast(Loc.T(JoinSteamErrorText), Tone.Error); return false; }
    }

    static string EndForLog(JoinEnd end) => end switch
    {
        JoinEnd.Unknown => "sent to CS2, which has no console log to say whether it got in",
        JoinEnd.Stayed => "sent twice, and CS2 didn't move",
        JoinEnd.NotThere => "CS2 took the join but isn't on the server",
        JoinEnd.Refused => "the server turned it away",
        JoinEnd.Elsewhere => "CS2 joined another server meanwhile, so it isn't sent again",
        JoinEnd.Closed => "CS2 closed meanwhile",
        JoinEnd.TurnedOff => "the automation was turned off meanwhile",
        JoinEnd.NotSent => "not sent again",
        _ => "stopped waiting for it",
    };

    /// <summary>
    /// What an automation's join step did, from how the join ended. Only a join CS2 didn't take is a failure (three in a row stop the
    /// automation): turned away, cancelled or somewhere else by then, the run stops there.
    /// </summary>
    /// <param name="left">CS2 isn't where it was when the join was sent.</param>
    /// <param name="said">What the app said on screen when it didn't send the join again.</param>
    public static AutoDone JoinStep(JoinEnd end, string title, string joined, bool left, KickKind? refused = null, string said = null)
    {
        AutoDone Stop(string why) => new(false, why) { Stop = true };
        var done = end switch
        {
            JoinEnd.Arrived => new AutoDone(true, joined),
            JoinEnd.Unknown => new AutoDone(true, Loc.F("Sent the join for {0} to CS2. Without CS2's console log the app can't tell whether you got in", title)) { Unconfirmed = true },
            JoinEnd.Stayed => new AutoDone(false, Loc.F("CS2 didn't move to {0}: the app sent the join twice and CS2 did nothing with it. Join it yourself", title)),
            JoinEnd.NotThere => new AutoDone(false, Loc.F("CS2 took the join for {0}, but isn't on it", title)),
            JoinEnd.Refused => Stop(Loc.F("Didn't join {0}: {1}", title, refused switch
            {
                KickKind.Full => Loc.T("the server is full"),
                KickKind.NoAnswer => Loc.T("the server never answered"),
                _ => Loc.T("the server turned you away"),
            })),
            JoinEnd.Elsewhere => Stop(Loc.F("Didn't join {0}: {1}", title, Loc.T("CS2 is on another server now"))),
            JoinEnd.Closed => Stop(Loc.F("Didn't join {0}: {1}", title, Loc.T("CS2 closed"))),
            JoinEnd.TurnedOff => Stop(Loc.T("You turned it off meanwhile")),
            JoinEnd.NotSent => new AutoDone(false, JoinFailedText(title, null, null, said)),
            _ => Stop(JoinFailedText(title, null, null, null)),
        };
        return done with { Moved = JoinArrival.Moved(end, left) };
    }
}
