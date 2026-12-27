using System.Threading;

namespace SRT.Core;

/// <summary>Why a join that was asked for isn't sent any more. <see cref="None"/>: it is still wanted.
/// <see cref="WaitCancelled"/>: Cancel on the bar of a wait for a slot, noted apart: it ends what the app would send by itself, not a join you
/// clicked for another server, which has its own Cancel.</summary>
public enum JoinOver { None, Closing, Cancelled, TurnedOff, Slept, OtherJoin, LeftGame, Crashed, Protection, Elsewhere, WaitCancelled }

/// <summary>
/// One join someone asked for, and how things were then: a click, the start of a wait for a slot, a server that said full, an event an
/// automation answers. It is only sent while it is still wanted (<see cref="JoinIntents.WhyNot"/>), however long the app waited.
/// </summary>
/// <param name="key">The server.</param>
/// <param name="from">Where CS2 was (as <see cref="JoinLook.Place"/>): going somewhere else since then means you chose that.</param>
/// <param name="home">It would have gone out on the home connection: one asked for behind the phone never does.</param>
public sealed class JoinIntent(string key, string from, bool home)
{
    public string Key { get; } = key;
    public string From { get; } = from;
    public bool Home { get; } = home;
    /// <summary>Its place in the order of what happened (<see cref="JoinIntents.Next"/>), never a clock: clocks go back.</summary>
    public long Asked { get; init; } = JoinIntents.Next();
    /// <summary>When, in <see cref="Environment.TickCount64"/>'s ms.</summary>
    public long AskedMs { get; init; } = Environment.TickCount64;
    /// <summary>The app sends it later by itself (a slot that opened, the retry on a full server, an automation), not right at a click.</summary>
    public bool ByItself { get; init; }
    /// <summary>The automation it is for: turned off, its join isn't wanted any more.</summary>
    public AutoSetup Auto { get; init; }
    /// <summary>The server a join was on its way to when this one was asked for: CS2 getting there meanwhile isn't a newer choice. Null: none.</summary>
    public string Leaving { get; init; }
    /// <summary>
    /// The same join after a click on one of its questions: you are here and still want it, whatever happened before the click. The
    /// connection stays the one it was asked for on.
    /// </summary>
    public JoinIntent Again(string place) => new(Key, place, Home) { ByItself = ByItself, Auto = Auto, AnyPlace = AnyPlace, Leaving = Leaving, Straight = Straight, _opens = _opens };
    /// <summary>A join an automation sends itself (Rejoin, Next server…): where CS2 may be then is its rule (<see cref="JoinArrival.PullsOut"/>: the server its event was on), not <see cref="From"/>.</summary>
    public bool AnyPlace { get; init; }
    long _opens;
    /// <summary>From here on the app closes CS2, or opens it, for this join: CS2 closing after this isn't you leaving it.</summary>
    public bool OpensCs2 { get => _opens > 0; set => _opens = !value ? 0 : _opens > 0 ? _opens : JoinIntents.Next(); }
    internal long OpensFrom => _opens;
    /// <summary>Goes straight to CS2 (+connect), as Join anyway does, without its words: nobody pressed that.</summary>
    public bool Straight { get; set; }
}

/// <summary>What is true at the moment a join would be sent.</summary>
/// <param name="Place">Where CS2 is (as <see cref="JoinLook.Place"/>); null in the menu, closed or not known.</param>
/// <param name="Home">It would go out on the home connection.</param>
/// <param name="PhoneLost">Meant for the phone, and protection is off or the phone's IP isn't trusted.</param>
public readonly record struct JoinNow(string Place = null, bool Home = false, bool PhoneLost = false, bool Closing = false, bool Cancelled = false);

/// <summary>
/// The one place that knows whether a join is still wanted. What ends one (Cancel, another join, leaving CS2, the PC going to sleep)
/// is noted here once, in order, and every join is looked at again right before it is sent.
/// </summary>
public sealed class JoinIntents
{
    static long _order;
    /// <summary>The next place in the order of what happened.</summary>
    public static long Next() => Interlocked.Increment(ref _order);

    /// <summary>CS2 that closes this soon after a click on Join was already closing: that join opens it again, as asked.</summary>
    public const int ClosingAlreadyMs = 10_000;

    readonly long[] _ended = new long[Enum.GetValues<JoinOver>().Length];
    long _leftMs;

    /// <summary>What was asked for before this moment is over, for this reason.</summary>
    public void End(JoinOver why)
    {
        if (why == JoinOver.LeftGame) Interlocked.Exchange(ref _leftMs, Environment.TickCount64);
        Interlocked.Exchange(ref _ended[(int)why], Next());
    }

    bool Since(JoinOver why, long asked) => Interlocked.Read(ref _ended[(int)why]) > asked;
    bool Before(JoinOver why, long moment) => Interlocked.Read(ref _ended[(int)why]) < moment;

    /// <summary>What ended a join asked for at <paramref name="asked"/>, by what the person did since; None: nothing did.</summary>
    /// <param name="byItself">The app would send it by itself (<see cref="JoinIntent.ByItself"/>): Cancel on a wait for a slot ends it too.</param>
    public JoinOver EndedSince(long asked, bool byItself = true) =>
        Since(JoinOver.Cancelled, asked) || byItself && Since(JoinOver.WaitCancelled, asked) ? JoinOver.Cancelled
        : Since(JoinOver.Slept, asked) ? JoinOver.Slept
        : Since(JoinOver.OtherJoin, asked) ? JoinOver.OtherJoin
        : Since(JoinOver.LeftGame, asked) ? JoinOver.LeftGame
        : Since(JoinOver.Crashed, asked) ? JoinOver.Crashed
        : JoinOver.None;

    /// <summary>Why this join must not be sent now, or None. Asked right before it is sent, with nothing awaited in between.</summary>
    public JoinOver WhyNot(JoinIntent join, JoinNow now)
    {
        if (now.Closing) return JoinOver.Closing;
        if (now.Cancelled) return JoinOver.Cancelled;
        if (join.Auto is { On: false }) return JoinOver.TurnedOff;
        var ended = EndedSince(join.Asked, join.ByItself);
        if (ended == JoinOver.LeftGame && (join.OpensCs2 && !Before(JoinOver.LeftGame, join.OpensFrom) || !join.ByItself && Interlocked.Read(ref _leftMs) - join.AskedMs < ClosingAlreadyMs)) ended = JoinOver.None;
        // you didn't close it: a join you clicked opens CS2 again, one the app would send by itself doesn't
        if (ended == JoinOver.Crashed && (!join.ByItself || join.OpensCs2)) ended = JoinOver.None;
        if (ended != JoinOver.None) return ended;
        if (now.PhoneLost || now.Home && !join.Home) return JoinOver.Protection;
        if (!join.AnyPlace && now.Place != null && now.Place != join.From && now.Place != join.Key && now.Place != join.Leaving) return JoinOver.Elsewhere;
        return JoinOver.None;
    }
}
