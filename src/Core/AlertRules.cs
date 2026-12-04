namespace SRT.Core;

/// <summary>How a drop of the phone's connection is told, in a series of drops (a loose cable, a phone switching its USB mode).</summary>
public enum DropNotice
{
    /// <summary>The usual alarm: the notification and, with CS2 open, the sound.</summary>
    Full,
    /// <summary>One notification that counts the drops, no sound: the drops before it were already told.</summary>
    Counter,
    /// <summary>Nothing new pops up: the counter on screen (if it is still there) takes the new count.</summary>
    Quiet,
}

/// <summary>
/// The phone's drops in the last <see cref="Window"/>. Twenty drops in an hour gave 41 notifications (each drop and each "Protection is
/// back."), each with a Windows notification while the app was in the notification area: from the <see cref="Series"/>th drop in the
/// window there is one notification with a counter instead.
/// </summary>
public sealed class DropSeries
{
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(10);
    /// <summary>The drop that turns the alarms into one counter.</summary>
    public const int Series = 3;

    readonly List<DateTime> _at = new();

    /// <summary>Drops in the window (as of the last call).</summary>
    public int Count { get; private set; }

    /// <summary>A drop now; how many in the window, this one included.</summary>
    public int Drop(DateTime now)
    {
        Prune(now);
        _at.Add(now);
        return Count = _at.Count;
    }

    /// <summary>A series is on: the window has <see cref="Series"/> drops or more.</summary>
    public bool InSeries(DateTime now)
    {
        Prune(now);
        return (Count = _at.Count) >= Series;
    }

    void Prune(DateTime now) => _at.RemoveAll(t => now - t > Window || t > now);

    /// <summary>
    /// How this drop is told. A drop whose block isn't confirmed (<paramref name="safe"/> false) always gets the full alarm: then you
    /// must not join a server.
    /// </summary>
    public static DropNotice NoticeFor(int count, bool safe) =>
        !safe || count < Series ? DropNotice.Full : count == Series ? DropNotice.Counter : DropNotice.Quiet;

    /// <summary>"Protection is back." only outside a series: within one, the counter already says the phone comes and goes.</summary>
    public static bool TellBack(bool inSeries) => !inSeries;
}

/// <summary>
/// Windows notifications (the app in the notification area): at most <see cref="PerHour"/> an hour, and the same text at most once in
/// <see cref="SameText"/>. What isn't shown there still goes to the Log and to the window's notification.
/// </summary>
public sealed class BalloonGate
{
    public const int PerHour = 6;
    public static readonly TimeSpan SameText = TimeSpan.FromMinutes(10);

    readonly List<(DateTime At, string Text)> _shown = new();

    public bool Allow(string text, DateTime now)
    {
        _shown.RemoveAll(s => now - s.At > TimeSpan.FromHours(1) || s.At > now);
        if (_shown.Count >= PerHour) return false;
        if (_shown.Any(s => s.Text == text && now - s.At < SameText)) return false;
        _shown.Add((now, text));
        return true;
    }
}
