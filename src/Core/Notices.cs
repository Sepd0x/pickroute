namespace SRT.Core;

/// <summary>Where a notice came from: the page or part of the app it is about.</summary>
public enum NoticeArea { App, Connection, Servers, Regions, Accounts, Configs, Profiles, Settings, Update, Drops }

public enum NoticeLevel { Info, Ok, Warn, Error }

/// <summary>One notice in the notice center. The text is kept in English, as the Log keeps it, and shown in the app's language.</summary>
public sealed class Notice
{
    public long Id { get; set; }
    public DateTime At { get; set; }
    public NoticeArea Area { get; set; }
    public NoticeLevel Level { get; set; }
    public string Text { get; set; }
    /// <summary>The same notice again: counted here instead of a new row.</summary>
    public int Times { get; set; } = 1;
    public bool Read { get; set; }
    /// <summary>
    /// 1.2.0. A notice that asks something and has its own buttons (<see cref="NoticeAsk"/>), added with
    /// <see cref="NoticeCenter.AddAsk"/>; null for every other notice. Its buttons take it away (<see cref="NoticeCenter.Remove"/>).
    /// </summary>
    public string Ask { get; set; }
}

/// <summary>The notices that ask something, and what their buttons say and do.</summary>
public static class NoticeAsk
{
    /// <summary>The star request (<see cref="StarAsk"/>): Star on GitHub opens the project's page, Not now takes it away. Both for good.</summary>
    public const string Star = "star";
}

/// <summary>
/// The notice center: one list of what the app told you, from every page, with read and unread. Each notice the app shows (the toast
/// at the top of the window, the Windows notification from the tray, a reminder) goes in through <see cref="Add"/>. The same text
/// again within <see cref="Merge"/> is counted on the row it already has (and is unread again), so a failure every few seconds is one
/// row. Kept in notices.json, newest first, at most <see cref="Max"/> and <see cref="Keep"/> old. Never in a bug report or a backup:
/// it can hold an IP or a server, as the Log can.
/// </summary>
public sealed class NoticeCenter
{
    public const string FileName = "notices.json";
    public const int Max = 200, MaxText = 500;
    public static readonly TimeSpan Keep = TimeSpan.FromDays(14);
    public static readonly TimeSpan Merge = TimeSpan.FromMinutes(10);

    readonly object _lock = new();
    readonly string _path;
    List<Notice> _items;

    /// <summary>Something was added or read: the badge and the list redraw.</summary>
    public event Action Changed;

    /// <param name="path">notices.json, or null to keep the list in memory only (tests, a copy that writes nothing).</param>
    public NoticeCenter(string path)
    {
        _path = path;
        _items = path == null ? new() : (Store.Load(path, () => new List<Notice>()) ?? new());
        _items.RemoveAll(n => n == null || string.IsNullOrWhiteSpace(n.Text));
        Trim(AppClock.Now);
    }

    /// <summary>Newest first.</summary>
    public IReadOnlyList<Notice> Items { get { lock (_lock) return _items.OrderByDescending(n => n.At).ToList(); } }

    public int Unread { get { lock (_lock) return _items.Count(n => !n.Read); } }

    /// <summary>
    /// Adds a notice, or counts it on the same unread-or-read row from the last <see cref="Merge"/> (same area, level and text). Returns
    /// the row. Empty text adds nothing. <paramref name="read"/>: it was seen as it came (a toast that said OK on the page you're on),
    /// so it doesn't count on the bell.
    /// </summary>
    public Notice Add(NoticeArea area, NoticeLevel level, string text, DateTime? at = null, bool read = false)
    {
        text = Clean(text);
        if (text == null) return null;
        var now = at ?? AppClock.Now;
        Notice n;
        lock (_lock)
        {
            n = _items.FirstOrDefault(x => x.Ask == null && x.Area == area && x.Level == level && x.Text == text && now - x.At < Merge && now >= x.At);
            if (n != null)
            {
                n.Times++;
                n.At = now;
                n.Read = read;
                _items.Remove(n);
                _items.Insert(0, n);
            }
            else
            {
                n = new Notice { Id = (_items.Count == 0 ? 0 : _items.Max(x => x.Id)) + 1, At = now, Area = area, Level = level, Text = text, Read = read };
                _items.Insert(0, n);
            }
            Trim(now);
        }
        Save();
        Changed?.Invoke();
        return n;
    }

    /// <summary>
    /// 1.2.0. A notice that asks something (<see cref="NoticeAsk"/>): always a row of its own, never counted on another. Null when
    /// <paramref name="ask"/> or the text is empty.
    /// </summary>
    public Notice AddAsk(NoticeArea area, string ask, string text, DateTime? at = null)
    {
        text = Clean(text);
        if (text == null || string.IsNullOrWhiteSpace(ask)) return null;
        var now = at ?? AppClock.Now;
        Notice n;
        lock (_lock)
        {
            n = new Notice { Id = (_items.Count == 0 ? 0 : _items.Max(x => x.Id)) + 1, At = now, Area = area, Level = NoticeLevel.Info, Text = text, Ask = ask };
            _items.Insert(0, n);
            Trim(now);
        }
        Save();
        Changed?.Invoke();
        return n;
    }

    /// <summary>1.2.0. Takes one notice away (the buttons of a notice that asks, and the bell's Dismiss). False when it isn't there.</summary>
    public bool Remove(long id)
    {
        lock (_lock) { if (_items.RemoveAll(n => n.Id == id) == 0) return false; }
        Save();
        Changed?.Invoke();
        return true;
    }

    public void MarkRead(long id)
    {
        lock (_lock) { if (_items.FirstOrDefault(n => n.Id == id) is not { Read: false } n) return; n.Read = true; }
        Save();
        Changed?.Invoke();
    }

    /// <summary>The bell's right-click Mark as unread: the row counts on the bell again.</summary>
    public void MarkUnread(long id)
    {
        lock (_lock) { if (_items.FirstOrDefault(n => n.Id == id) is not { Read: true } n) return; n.Read = false; }
        Save();
        Changed?.Invoke();
    }


    /// <summary>Marks every notice read, or only one area's (the page you opened).</summary>
    public void MarkAllRead(NoticeArea? area = null)
    {
        lock (_lock)
        {
            var any = false;
            foreach (var n in _items.Where(n => !n.Read && (area == null || n.Area == area))) { n.Read = true; any = true; }
            if (!any) return;
        }
        Save();
        Changed?.Invoke();
    }

    public void Clear()
    {
        lock (_lock) { if (_items.Count == 0) return; _items.Clear(); }
        Save();
        Changed?.Invoke();
    }

    /// <summary>One line, no control characters, at most <see cref="MaxText"/>; null when nothing is left.</summary>
    public static string Clean(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        // Line and paragraph separators are new lines too; format characters (the bidi marks that show "gpj.exe" as "exe.jpg", the
        // invisible ones) are left out: these texts can come from someone else (a backup, a name in it)
        var t = new string(text.Where(c => char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format)
            .Select(c => char.IsControl(c) || char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator ? ' ' : c).ToArray()).Trim();
        while (t.Contains("  ")) t = t.Replace("  ", " ");
        if (t.Length > MaxText) t = t[..(MaxText - 1)].TrimEnd() + "…";
        return t.Length == 0 ? null : t;
    }

    void Trim(DateTime now)
    {
        _items.RemoveAll(n => now - n.At > Keep);
        if (_items.Count > Max) _items.RemoveRange(Max, _items.Count - Max);
    }

    void Save()
    {
        if (_path == null) return;
        try { lock (_lock) Store.Save(_path, _items); }
        catch (Exception ex) { Log.WarnOnce("notices-save", "Couldn't save the notice center (" + ex.Message + ")."); }
    }

    /// <summary>The window's toast tones, as notice levels.</summary>
    public static NoticeLevel LevelOf(string tone) => tone switch { "Ok" => NoticeLevel.Ok, "Error" => NoticeLevel.Error, "Info" => NoticeLevel.Info, _ => NoticeLevel.Warn };

    /// <summary>The area of a page, by the title the window gives it ("Connection", "Servers"…); App for anything else.</summary>
    public static NoticeArea AreaOf(string page) => Enum.TryParse<NoticeArea>(page, true, out var a) && a != NoticeArea.Drops && a != NoticeArea.Update ? a : NoticeArea.App;

    /// <summary>The page a notice's row opens (the weekly drops live in Accounts, an update in Settings), or null for the app as a whole.</summary>
    public static string PageOf(NoticeArea area) => area switch
    {
        NoticeArea.App => null,
        NoticeArea.Drops => "Accounts",
        NoticeArea.Update => "Settings",
        _ => area.ToString(),
    };

    /// <summary>The areas a page's notices are in: opening the page marks them read (Accounts also has the weekly drops').</summary>
    public static NoticeArea[] AreasOfPage(string page) =>
        Enum.GetValues<NoticeArea>().Where(a => a != NoticeArea.App && PageOf(a) == page).ToArray();

    /// <summary>
    /// A toast seen as it came, so it goes in read: one that says it went well or tells something, while the window is open on a page.
    /// A warning or an error stays unread (a toast fades in seconds), and so does what came while the window was in the notification
    /// area, or a reminder (the weekly drops).
    /// </summary>
    public static bool SeenAsItCame(NoticeLevel level, bool windowShown, bool reminder) =>
        windowShown && !reminder && level is NoticeLevel.Ok or NoticeLevel.Info;

    /// <summary>The line under a notice: where and when ("Connection · 14:02", "Accounts · yesterday 09:30"), and "×3" when it repeated.</summary>
    public static string WhereText(Notice n, DateTime now)
    {
        // App: what came while the window was in the notification area, from the app as a whole
        var where = n.Area switch { NoticeArea.Drops => Loc.T("Weekly drops"), NoticeArea.Update => Loc.T("Updates"), NoticeArea.App => "Pickroute", _ => Loc.T(n.Area.ToString()) };
        var when = n.At.Date == now.Date ? n.At.ToString("HH:mm") : n.At.Date == now.Date.AddDays(-1) ? Loc.F("yesterday {0}", n.At.ToString("HH:mm")) : Fmt.When(n.At);
        return where + " · " + when + (n.Times > 1 ? " · ×" + n.Times : "");
    }
}
