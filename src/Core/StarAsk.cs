namespace SRT.Core;

/// <summary>What the star request remembers (star.json): the first days of use, and that it was asked. Never sent anywhere.</summary>
public sealed class StarAskState
{
    /// <summary>The local days the app was used, "yyyy-MM-dd", only the first <see cref="StarAsk.OnDay"/>.</summary>
    public List<string> Days { get; set; } = new();
    /// <summary>The line went into the notice center: never again, whatever is pressed.</summary>
    public bool Asked { get; set; }
}

/// <summary>
/// 1.2.0. One line in the notice center asking for a star on GitHub, once in the life of the install: from the
/// <see cref="OnDay"/>rd day of use, right after something worked (a new IP, an account switch, a region turned off, protection
/// turned on), never while CS2 is open and never as a pop-up or a toast, and never counted on the bell. Dismiss takes it away and it never comes back; ignored,
/// it goes with the notice center's old notices. Nothing about it is counted or sent.
/// </summary>
public static class StarAsk
{
    public const string FileName = "star.json";
    /// <summary>The day of use it can come on (the 3rd, or a later one).</summary>
    public const int OnDay = 3;
    public const string Text = "Pickroute helps? A star on GitHub helps others find it.";
    public const string StarButton = "Star on GitHub";
    /// <summary>The second button: it takes the line away and it never comes back (Asked stays), so Dismiss, not "Not now".</summary>
    public const string Dismiss = "Dismiss";
    /// <summary>The project's page on GitHub (the star is there).</summary>
    public static string Url => "https://github.com/" + Updater.Repo;

    /// <summary>Today is a day of use. True when it was new (and star.json should be saved).</summary>
    public static bool NoteDay(StarAskState st, DateTime localNow)
    {
        if (st == null || st.Asked) return false;
        st.Days ??= new();
        var day = localNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        if (st.Days.Count >= OnDay || st.Days.Contains(day)) return false;
        st.Days.Add(day);
        return true;
    }

    /// <summary>The line can go in now: not asked yet, the 3rd day of use or later, and CS2 closed.</summary>
    public static bool Due(StarAskState st, bool cs2Running) => st is { Asked: false } && !cs2Running && (st.Days?.Count ?? 0) >= OnDay;

    /// <summary>
    /// After something worked: the line goes into <paramref name="center"/> when it is <see cref="Due"/>, and is marked asked for
    /// good. Null (and nothing marked) when it isn't due or there is no notice center.
    /// </summary>
    public static Notice Ask(NoticeCenter center, StarAskState st, bool cs2Running, DateTime? at = null)
    {
        if (center == null || !Due(st, cs2Running)) return null;
        var n = center.AddAsk(NoticeArea.App, NoticeAsk.Star, Text, at);
        if (n != null) st.Asked = true;
        return n;
    }
}
