using System.Windows;
using SRT.Core;

namespace SRT;

// Whether a join is still wanted (Core/Servers/JoinIntent.cs): what ends one, and the look right before it is sent
public partial class MainWindow
{
    JoinIntents _joins;
    JoinIntents Joins => LazyInitializer.EnsureInitialized(ref _joins);   // also read from the thread that says the PC sleeps

    /// <summary>The app is on its way out (Quit pressed, its question open, or closing): nothing joins a server from here on.</summary>
    bool JoinsStop => AppClosing || _restored || _quitting || _closeAsking;

    /// <summary>The join the running command is for: asked for at its click, or before (<see cref="_wantedNext"/>). Null: it joins no server.</summary>
    JoinIntent _wanted;
    /// <summary>Handed to the command that starts next: a join asked for earlier (the retry on a full server), with what was true then.</summary>
    JoinIntent _wantedNext;

    /// <summary>
    /// A join asked for now, by a click or a key. It ends the ones that would still come by themselves (the retry on a full server, an
    /// automation's wait): you chose this one. The wait for a slot on Servers, which you see, ends once this one is sent (JoinStarted).
    /// </summary>
    JoinIntent AskedNow(ServerItem s)
    {
        // an automation's step: asked for when its event happened, however long it waited since, and it isn't a choice of yours. Its Change IP
        // & rejoin and Next account don't come through AutoJoin and its rule: as at a click, they never take you out of a game you went to meanwhile
        // (a Valve match is never its place: PullsOut)
        if (_autoRun?.Value is { } run) return new(s.Key, AutoCatalog.YourServer(run.Event) ?? (Cs2PlaceNow() is var at && at == JoinLook.Valve ? null : at), OnHome) { ByItself = true, AnyPlace = _autoJoining, Auto = run.Setup, Asked = run.Event.Asked };
        Joins.End(JoinOver.OtherJoin);
        return new(s.Key, Cs2PlaceNow(), OnHome) { Leaving = _sentJoin is { } on && _joinedAt < on.At && DateTime.Now - on.At < TimeSpan.FromMinutes(3) ? on.Key : null };
    }

    /// <summary>A click on either button of a join's own question (not Escape or X): it is asked for again now.</summary>
    void WantedAgain()
    {
        if (_wanted != null && _dialogKind is (AskKind.Command or AskKind.Auto)) _wanted = _wanted.Again(Cs2PlaceNow());
    }

    /// <summary>The automation step running in this code, and the event it answers.</summary>
    sealed record AutoRunning(AutoSetup Setup, AutoEvent Event);
    AsyncLocal<AutoRunning> _autoRun;

    /// <summary>
    /// A step that moves you, or waits to, after you said otherwise since its event (Cancel, a join of yours, CS2 closed, the PC asleep):
    /// it stops there, not as a failure. Null: go on.
    /// </summary>
    /// <param name="title">The server it was going to, when it is known.</param>
    /// <param name="left">CS2 closed counts too. Not for a new IP or account: those can wait for the match to end, and CS2 closing is that.</param>
    AutoDone AutoOver(AutoEvent e, string title, bool left = true)
    {
        var why = Joins.EndedSince(e.Asked);
        if (why == JoinOver.None || e.Pretend || !left && why is (JoinOver.LeftGame or JoinOver.Crashed)) return null;
        Log.Info($"Automation: it doesn't move you any more: {JoinOverForLog(why)}.");
        return new(false, title == null ? why is JoinOver.LeftGame or JoinOver.Crashed ? Loc.T("CS2 closed") : Loc.T("Cancelled.") : JoinOverText(title, why) ?? JoinFailedText(title, null, null, null)) { Stop = true, Moved = false };
    }

    /// <summary>Why the last join that wasn't sent wasn't wanted any more; an automation's step clears it before it starts one.</summary>
    JoinOver _notWanted;

    /// <summary>
    /// Right before Next account closes CS2 for the login: CS2 is on another server or in a Valve match than when the command started
    /// (<paramref name="at"/>), so you went there meanwhile, and closing it would take you out. An automation's also stops in any Valve
    /// match and on any server but its event's (<see cref="JoinArrival.PullsOut"/>), however it got there.
    /// </summary>
    bool SwitchPullsOut(ServerItem s, string at)
    {
        var now = _demo ? null : Cs2PlaceNow();
        if (now == null || !(_autoRun?.Value is { } run ? JoinArrival.PullsOut(s?.Key, AutoCatalog.YourServer(run.Event) ?? at, now) : now != at && now != s?.Key)) return false;
        Log.Info("The account isn't changed: CS2 went to another game meanwhile, and the login would close it.");
        _notWanted = JoinOver.Elsewhere;
        _commandDeclined = true;   // the pill just goes: nothing failed
        Toast(s != null ? JoinOverText(s.Title, JoinOver.Elsewhere) : Loc.T("CS2 is on another server now"), Tone.Info);
        return true;
    }

    /// <summary>
    /// A Change IP &amp; rejoin or Next account of an automation that stopped because you said otherwise meanwhile: it stops there, not as a
    /// failure. Null: it did fail (protection that went off or a phone IP not trusted any more is one, as for its own joins).
    /// </summary>
    AutoDone SwitchOver() => _notWanted is JoinOver.None or JoinOver.Protection ? null
        : new(false, JoinOverText(ListServer(_s.LastServer)?.Title ?? _s.LastServer, _notWanted) ?? Loc.T("Cancelled.")) { Stop = true, Moved = false };

    /// <summary>Asked right before a join is sent: false, with the reason in the Log (and on screen when it isn't your own Cancel), when it isn't wanted any more.</summary>
    bool StillWanted(ServerItem s)
    {
        var why = Joins.WhyNot(_wanted ??= AskedNow(s), new(Cs2PlaceNow(), OnHome, ProtectionChanged(OnHome, _protOn, _distrust), JoinsStop, CommandCancelled));
        if (why == JoinOver.None) return true;
        _notWanted = why;
        Log.Info($"Not joining {s.Key}: {JoinOverForLog(why)}.");
        _commandDeclined = true;   // the pill just goes: nothing failed
        // an automation says it in its own record
        if (!_autoJoining && JoinOverText(s.Title, why) is string text) Toast(text, why == JoinOver.Protection ? Tone.Warn : Tone.Info);
        return false;
    }

    static string JoinOverForLog(JoinOver why) => why switch
    {
        JoinOver.Closing => "the app is closing",
        JoinOver.Cancelled => "it was cancelled",
        JoinOver.TurnedOff => "the automation was turned off meanwhile",
        JoinOver.Slept => "the PC went to sleep after it was asked for",
        JoinOver.OtherJoin => "another server was chosen after it",
        JoinOver.LeftGame => "CS2 was closed after it was asked for",
        JoinOver.Crashed => "CS2 crashed, or was closed from outside, after it was asked for",
        JoinOver.Protection => "protection changed while the join was waiting",
        JoinOver.Elsewhere => "CS2 went to another game meanwhile",
        _ => "",
    };

    /// <summary>What the toast says; null when you did it yourself in the app (Cancel, another join, Quit, the automation's switch).</summary>
    public static string JoinOverText(string title, JoinOver why) => why switch
    {
        JoinOver.LeftGame or JoinOver.Crashed => Loc.F("Didn't join {0}: {1}", title, Loc.T("CS2 closed")),
        JoinOver.Elsewhere => Loc.F("Didn't join {0}: {1}", title, Loc.T("CS2 is on another server now")),
        JoinOver.Slept => JoinFailedText(title, null, null, null),
        JoinOver.Protection => Loc.F("Not joining {0}: protection changed while the join was waiting.", title),
        _ => null,
    };

    /// <summary>Cancel, on the wait for a slot or on a command that joins: everything that would still join a server by itself ends with it, seen on screen or not.</summary>
    /// <param name="bar">Cancel on the wait's bar: a join (or a Change IP &amp; rejoin) you asked for to another server goes on, it has its own Cancel at the top.</param>
    void CancelJoins(bool bar = false)
    {
        Joins.End(bar && _wanted is { ByItself: false } yours && yours.Key != _slotServer?.Key ? JoinOver.WaitCancelled : JoinOver.Cancelled);
        if (_slotServer != null) Log.Info($"Stopped waiting for a slot on {_slotServer.Key}.");
        StopSlotWait();
    }

    /// <summary>
    /// CS2 closed, and the app didn't close it: what was waiting to join a server is over. A wait for a slot after a crash
    /// (<paramref name="normal"/> false), or started just before (CS2 may have been closing already), stays and only says when a slot
    /// opens: it doesn't open CS2 again by itself.
    /// </summary>
    void LeftCs2(bool normal)
    {
        Joins.End(normal ? JoinOver.LeftGame : JoinOver.Crashed);
        if (_slotServer is not { } s || _slotWanted is not { } w) return;
        if (normal && Environment.TickCount64 - w.AskedMs < JoinIntents.ClosingAlreadyMs) { SlotTells("CS2 closed right after the wait started"); return; }
        if (!normal) { SlotTells("CS2 crashed, or was closed from outside, after the wait started"); return; }
        Log.Info($"Stopped waiting for a slot on {s.Key}: you closed CS2.");
        StopSlotWait();
        Toast(JoinOverText(s.Title, JoinOver.LeftGame), Tone.Info);
    }

    // ------------------------------------------------------------ Wait for a slot: when the slot is only said, not joined

    /// <summary>What was asked for as the wait started (its place, its connection). Null: no wait.</summary>
    JoinIntent _slotWanted;
    /// <summary>CS2's match info said a match as the wait started.</summary>
    bool _slotStartedInMatch;
    /// <summary>Something changed since the wait started that makes joining by itself a surprise: why, for the Log. The slot is then
    /// said, with Join in the bar, as with "Join automatically" off.</summary>
    volatile string _slotOnlyTells;

    void SlotTells(string why) { if (_slotServer != null) _slotOnlyTells ??= why; }

    string SlotOnlyTells() => _slotOnlyTells
        ?? (OnHome && _slotWanted is { Home: false } ? "protection was turned off after the wait started, so the server would see your home IP"
        // Without CS2's console the app can't see where CS2 is: only its match info says you are in a game that started after the wait
        : _match.InMatch && !_slotStartedInMatch && Steam.Cs2Running && ConsoleStateNow is ConsoleState.Off or ConsoleState.Unread ? "you are in a match that started after the wait"
        : null);

    // ------------------------------------------------------------ The server said full: the app tries again

    /// <summary>The retry waiting now; another refusal, or anything that ends it, takes its place.</summary>
    JoinIntent _fullRetry;
}
