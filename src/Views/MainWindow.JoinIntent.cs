using System.Windows;
using SRT.Core;

namespace SRT;

// Whether a join is still wanted (Core/Servers/JoinIntent.cs): what ends one, and the look right before it is sent
public partial class MainWindow
{
    JoinIntents _joins;
    JoinIntents Joins => _joins ??= new();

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
        Joins.End(JoinOver.OtherJoin);
        return new(s.Key, Cs2PlaceNow(), OnHome);
    }

    /// <summary>Asked right before a join is sent: false, with the reason in the Log (and on screen when it isn't your own Cancel), when it isn't wanted any more.</summary>
    bool StillWanted(ServerItem s)
    {
        var why = Joins.WhyNot(_wanted ??= AskedNow(s), new(Cs2PlaceNow(), OnHome, ProtectionChanged(OnHome, _protOn, _distrust), JoinsStop, CommandCancelled));
        if (why == JoinOver.None) return true;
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
        JoinOver.Protection => "protection changed while the join was waiting",
        JoinOver.Elsewhere => "CS2 went to another game meanwhile",
        _ => "",
    };

    /// <summary>What the toast says; null when you did it yourself in the app (Cancel, another join, Quit, the automation's switch).</summary>
    public static string JoinOverText(string title, JoinOver why) => why switch
    {
        JoinOver.LeftGame => Loc.F("Didn't join {0}: {1}", title, Loc.T("CS2 closed")),
        JoinOver.Elsewhere => Loc.F("Didn't join {0}: {1}", title, Loc.T("CS2 is on another server now")),
        JoinOver.Slept => JoinFailedText(title, null, null, null),
        JoinOver.Protection => Loc.F("Not joining {0}: protection changed while the join was waiting.", title),
        _ => null,
    };

    /// <summary>Cancel, on the wait for a slot or on a command that joins: everything that would still join a server by itself ends with it, seen on screen or not.</summary>
    void CancelJoins()
    {
        Joins.End(JoinOver.Cancelled);
        if (_slotServer != null) Log.Info($"Stopped waiting for a slot on {_slotServer.Key}.");
        StopSlotWait();
    }

    /// <summary>CS2 closed, and the app didn't close it: what was waiting to join a server is over.</summary>
    void LeftCs2() => Joins.End(JoinOver.LeftGame);

    // ------------------------------------------------------------ The server said full: the app tries again

    /// <summary>The retry waiting now; another refusal, or anything that ends it, takes its place.</summary>
    JoinIntent _fullRetry;
}
