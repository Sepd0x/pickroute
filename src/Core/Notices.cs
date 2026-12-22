namespace SRT.Core;

/// <summary>
/// Where a notice came from: the page or part of the app it is about. A page's area has the page's id (<see cref="PageRegistry"/>).
/// Kept in notices.json as a number: new areas only go at the end.
/// </summary>
// Replies (1.2.4): the developer's reply to a report you sent; its row opens the Log, where the reply is (MainWindow.Replies.cs)
public enum NoticeArea { App, Connection, Servers, Regions, Accounts, Configs, Profiles, Settings, Update, Drops, NetworkTest, Idle, Achievements, Cleanup, Crosshairs, Automations, Discord, Replies }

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
    /// <summary>
    /// 1.2.0. What kind of problem it is (<see cref="NoticeKind"/>), when the app can tell it is over: <see cref="NoticeCenter.Resolve"/>
    /// marks it. Null for every other notice.
    /// </summary>
    public string Kind { get; set; }
    /// <summary>1.2.0. When the problem was over (the phone came back): the row stays, read, with "Resolved" under it.</summary>
    public DateTime? Resolved { get; set; }
    /// <summary>1.2.0. The one account it is about (a SteamID64): its row opens Accounts on that account. Null for the rest.</summary>
    public string Account { get; set; }
}

/// <summary>The kinds of notice the app can see the end of.</summary>
public static class NoticeKind
{
    /// <summary>
    /// The phone connection dropped, or protection is on without a phone yet: resolved when protection is back. These always come as a
    /// Windows notification too, with the window in the notification area (Settings > General > Notifications can't turn them off).
    /// </summary>
    public const string Protection = "protection";

    /// <summary>
    /// The phone left while Change IP had its data off (or airplane mode on): resolved when the phone is back and the data is on
    /// again (Adb.ResendPendingOn).
    /// </summary>
    public const string PhoneData = "phone-data";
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
    /// <summary>How long a notice is kept by default (Settings > General > Notifications > Keep notifications for).</summary>
    public const int KeepDaysDefault = 14;
    /// <summary>The choices of Keep notifications for, in days.</summary>
    public static readonly int[] KeepDaysChoices = [7, 14, 30];
    public static readonly TimeSpan Merge = TimeSpan.FromMinutes(10);

    /// <summary>A saved number of days as one of <see cref="KeepDaysChoices"/> (anything else, from an old or edited file: the default).</summary>
    public static int KeepDaysOf(int days) => KeepDaysChoices.Contains(days) ? days : KeepDaysDefault;

    readonly object _lock = new();
    readonly string _path;
    List<Notice> _items;
    TimeSpan _keep = TimeSpan.FromDays(KeepDaysDefault);

    /// <summary>Something was added or read: the badge and the list redraw.</summary>
    public event Action Changed;

    /// <param name="path">notices.json, or null to keep the list in memory only (tests, a copy that writes nothing).</param>
    /// <param name="keepDays">How many days a notice is kept (<see cref="KeepDaysOf"/>).</param>
    public NoticeCenter(string path, int keepDays = KeepDaysDefault)
    {
        _path = path;
        _keep = TimeSpan.FromDays(KeepDaysOf(keepDays));
        _items = path == null ? new() : (Store.Load(path, () => new List<Notice>()) ?? new());
        _items.RemoveAll(n => n == null || string.IsNullOrWhiteSpace(n.Text));
        foreach (var n in _items) if (n.Account != null && !SteamIds.IsId64(n.Account)) n.Account = null;   // an edited file opens no other page
        Trim(AppClock.Now);
    }

    /// <summary>How many days a notice is kept. A shorter time takes the older ones away now.</summary>
    public int KeepDays
    {
        get => (int)_keep.TotalDays;
        set
        {
            var keep = TimeSpan.FromDays(KeepDaysOf(value));
            int before;
            lock (_lock) { if (keep == _keep) return; _keep = keep; before = _items.Count; Trim(AppClock.Now); if (_items.Count == before) return; }
            Save();
            Changed?.Invoke();
        }
    }

    /// <summary>Newest first.</summary>
    public IReadOnlyList<Notice> Items { get { lock (_lock) return _items.OrderByDescending(n => n.At).ToList(); } }

    /// <summary>
    /// The bell's number: unread notices, but never one that asks (the star request is not news: it keeps its row and dot, and never
    /// counts). Nothing that asks goes to Windows either: AddAsk shows no toast.
    /// </summary>
    public int Unread { get { lock (_lock) return _items.Count(n => !n.Read && n.Ask == null); } }

    /// <summary>
    /// Adds a notice, or counts it on the same unread-or-read row from the last <see cref="Merge"/> (same area, level and text). Returns
    /// the row. Empty text adds nothing. <paramref name="read"/>: it was seen as it came (a toast that said OK on the page you're on),
    /// so it doesn't count on the bell. <paramref name="kind"/>: a problem the app can see the end of (<see cref="NoticeKind"/>);
    /// <paramref name="account"/>: the one account it is about (a SteamID64, else left out). A resolved row is never counted on again:
    /// the same problem after it is a new row.
    /// </summary>
    public Notice Add(NoticeArea area, NoticeLevel level, string text, DateTime? at = null, bool read = false, string kind = null, string account = null)
    {
        text = Clean(text);
        if (text == null) return null;
        var now = at ?? AppClock.Now;
        if (account != null && !SteamIds.IsId64(account)) account = null;
        Notice n;
        lock (_lock)
        {
            n = _items.FirstOrDefault(x => x.Ask == null && x.Resolved == null && x.Area == area && x.Level == level && x.Text == text && x.Account == account && now - x.At < Merge && now >= x.At);
            if (n != null)
            {
                n.Times++;
                n.At = now;
                n.Read = read;
                n.Kind = kind;
                _items.Remove(n);
                _items.Insert(0, n);
            }
            else
            {
                n = new Notice { Id = (_items.Count == 0 ? 0 : _items.Max(x => x.Id)) + 1, At = now, Area = area, Level = level, Text = text, Read = read, Kind = kind, Account = account };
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


    /// <summary>
    /// 1.2.0. The problem of <paramref name="kind"/> is over (protection is back): each of its rows not resolved yet gets the time,
    /// and is read. Nothing is taken away: the row stays, with "Resolved" under it. Returns how many.
    /// </summary>
    public int Resolve(string kind, DateTime? at = null)
    {
        if (string.IsNullOrEmpty(kind)) return 0;
        var now = at ?? AppClock.Now;
        int count;
        lock (_lock)
        {
            var open = _items.Where(n => n.Kind == kind && n.Resolved == null && n.At <= now).ToList();
            foreach (var n in open) { n.Resolved = now; n.Read = true; }
            count = open.Count;
        }
        if (count == 0) return 0;
        Save();
        Changed?.Invoke();
        return count;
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
        // invisible ones, the tags above U+FFFF too) are left out: these texts can come from someone else (a backup, a name in it)
        var t = PlainText.Strip(text).Trim();
        while (t.Contains("  ")) t = t.Replace("  ", " ");
        if (t.Length > MaxText) t = PlainText.Cut(t, MaxText - 1).TrimEnd() + "…";
        return t.Length == 0 ? null : t;
    }

    void Trim(DateTime now)
    {
        _items.RemoveAll(n => now - n.At > _keep);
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

    /// <summary>The area of a page, by its id in the sidebar ("Connection", "NetworkTest"…); App for anything else (the Log, a module's page).</summary>
    public static NoticeArea AreaOf(string page) =>
        page != null && !page.Any(char.IsDigit) && Enum.TryParse<NoticeArea>(page, true, out var a) && a != NoticeArea.Drops && a != NoticeArea.Update && a != NoticeArea.Replies ? a : NoticeArea.App;

    /// <summary>The page a notice's row opens (the weekly drops live in Accounts, an update in Settings), or null for the app as a whole.</summary>
    public static string PageOf(NoticeArea area) => area switch
    {
        NoticeArea.App => null,
        NoticeArea.Drops => "Accounts",
        NoticeArea.Update => "Settings",
        NoticeArea.Replies => "Log",
        _ => area.ToString(),
    };

    /// <summary>The areas a page's notices are in: opening the page marks them read (Accounts also has the weekly drops').</summary>
    public static NoticeArea[] AreasOfPage(string page) =>
        Enum.GetValues<NoticeArea>().Where(a => a != NoticeArea.App && PageOf(a) == page).ToArray();

    /// <summary>
    /// A toast seen as it came, so it goes in read: one that says it went well or tells something, while the window is open on a page.
    /// A warning or an error stays unread (a toast fades in seconds), and so does what came while the window was in the notification
    /// area, or a reminder (the weekly drops). What is said once only stays unread whatever its level (MainWindow.ToastUnread).
    /// </summary>
    public static bool SeenAsItCame(NoticeLevel level, bool windowShown, bool reminder) =>
        windowShown && !reminder && level is NoticeLevel.Ok or NoticeLevel.Info;

    /// <summary>
    /// 1.2.0. With the window in the notification area, a toast also comes as a Windows notification (still at most a few an hour):
    /// a problem (an error) and a protection notice always, the rest only with Settings > General > Notifications > Windows
    /// notifications on. An information never had one of its own.
    /// </summary>
    public static bool WindowsNotice(NoticeLevel level, string kind, bool windowsNotices) =>
        level == NoticeLevel.Error || kind == NoticeKind.Protection || (windowsNotices && level != NoticeLevel.Info);

    /// <summary>1.2.0. The line under a resolved notice: "Resolved · 14:05", "Resolved · yesterday 14:05"; null while it isn't.</summary>
    public static string ResolvedText(Notice n, DateTime now)
    {
        if (n?.Resolved is not DateTime r) return null;
        var when = r.Date == now.Date ? r.ToString("HH:mm") : r.Date == now.Date.AddDays(-1) ? Loc.F("yesterday {0}", r.ToString("HH:mm")) : Fmt.When(r);
        return Loc.T("Resolved") + " · " + when;
    }

    /// <summary>The line under a notice: where and when ("Connection · 14:02", "Accounts · yesterday 09:30"), and "×3" when it repeated.</summary>
    public static string WhereText(Notice n, DateTime now)
    {
        // App: what came while the window was in the notification area, from the app as a whole
        // A page's area: the page's name as the sidebar shows it ("Network test", "Steam cleanup"); an area this version doesn't know: the app
        var where = n.Area switch
        {
            NoticeArea.Drops => Loc.T("Weekly drops"), NoticeArea.Update => Loc.T("Updates"),
            _ => PageRegistry.Find(PageOf(n.Area)) is PageEntry p ? Loc.T(p.Name) : "Pickroute",
        };
        var when = n.At.Date == now.Date ? n.At.ToString("HH:mm") : n.At.Date == now.Date.AddDays(-1) ? Loc.F("yesterday {0}", n.At.ToString("HH:mm")) : Fmt.When(n.At);
        return where + " · " + when + (n.Times > 1 ? " · ×" + n.Times : "");
    }
}
