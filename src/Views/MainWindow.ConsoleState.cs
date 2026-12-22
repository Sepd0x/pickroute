using SRT.Core;

namespace SRT;

/// <summary>
/// What CS2's console.log can say about where CS2 is. <see cref="Off"/>: CS2 runs without it (-condebug). <see cref="Unread"/>: CS2 was
/// started with it, but the file the app reads isn't growing. <see cref="Loading"/>: too early to know. <see cref="Placed"/>: it works and
/// said where CS2 is (a server, or the menu). <see cref="Quiet"/>: it hasn't said where since the app opened (the next join does).
/// </summary>
public enum ConsoleState { Off, Unread, Loading, Placed, Quiet }

// Whether CS2's console can be asked where CS2 is: "no server" from a console that works is the menu, never a missing console
public partial class MainWindow
{
    /// <param name="placed">A "Connected to" of this CS2 was read: the menu's own counts.</param>
    /// <param name="writes">CS2's command line had -condebug (null: not asked yet, or Windows wouldn't say).</param>
    /// <param name="notGrowing">The app already gave up on the file (CheckCondebug): it doesn't grow.</param>
    /// <param name="up">How long CS2 has been open (null: not known yet).</param>
    public static ConsoleState ConsoleStateOf(bool placed, bool? writes, bool notGrowing, TimeSpan? up) =>
        placed ? ConsoleState.Placed
        : writes == false || notGrowing && writes == null ? ConsoleState.Off
        : notGrowing ? ConsoleState.Unread
        : up is TimeSpan t && t >= TimeSpan.FromSeconds(DataNow.Value(DataParam.Cs2MenuWaitSeconds)) ? ConsoleState.Quiet
        : ConsoleState.Loading;

    ConsoleState ConsoleStateNow => ConsoleStateOf(_cs2MenuSeen, _cs2Flags, _condebugHinted, _cs2StartedAt is DateTime at ? DateTime.Now - at : null);

    /// <summary>Why the console names no server, for the Log. Null: nothing is wrong (CS2 is in the menu, or still loading).</summary>
    public static string NoServerWhy(ConsoleState console) => console switch
    {
        ConsoleState.Off => "CS2 runs without its console log, so which server you are on isn't known (CS2 needs -condebug, which the app adds; restart CS2 once)",
        ConsoleState.Unread => "CS2 was started with -condebug, but the console.log the app reads isn't growing, so which server you are on isn't known",
        ConsoleState.Quiet => "CS2's console hasn't said which server you are on since the app opened, so they start at your next join",
        _ => null,
    };
}
