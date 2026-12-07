using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SRT.Core;

namespace SRT;

// The notice center's bell, right of the search in the top bar (Core/Notices.cs keeps the list): the number of unread notices on it,
// and a click opens the list over the page (not a page of its own). A row opens the page it came from; opening a page marks that
// page's notices read. Mark all read and Clear at the top.
public partial class MainWindow
{
    /// <summary>The bell's number: unread notices, "99+" past 99, nothing at 0.</summary>
    public static string BellCount(int unread) => unread <= 0 ? "" : unread > 99 ? "99+" : unread.ToString();

    /// <summary>The bell's tip (and its name for a screen reader): how many are new.</summary>
    public static string BellTip(int unread) => unread <= 0 ? Loc.T("Notifications: nothing new") : unread == 1 ? Loc.T("Notifications: 1 new") : Loc.F("Notifications: {0} new", unread);

    /// <summary>A notice's icon and colour, as the toast shows it.</summary>
    static (string Glyph, Brush Brush) NoticeLook(NoticeLevel level) => level switch
    {
        NoticeLevel.Ok => ("", Ui.Good),
        NoticeLevel.Error => ("", Ui.Bad),
        NoticeLevel.Info => ("", Ui.Muted),
        _ => ("", Ui.Warn),
    };

    /// <summary>The number on the bell, and the list too while it is open.</summary>
    void ShowNoticeBell()
    {
        if (NoticeBell == null) return;
        var unread = Notices.Unread;
        NoticeBadgeText.Text = BellCount(unread);
        NoticeBadge.Visibility = unread > 0 ? Visibility.Visible : Visibility.Collapsed;
        NoticeBell.ToolTip = BellTip(unread);
        System.Windows.Automation.AutomationProperties.SetName(NoticeBell, BellTip(unread));
        if (NoticePop.IsOpen) ShowNoticeList();
    }

    void NoticeBell_Click(object sender, RoutedEventArgs e)
    {
        // not over a layer of the window (a screen reader's click, or the keyboard left on the bell): a notice opened its page
        // under the question, which then stayed open over the wrong page (MainWindow.Layers.cs)
        if (!TopBarActs(LayerOpen())) { FocusTopLayer(); return; }
        // one menu at a time
        QuickMenuBtn.IsChecked = false;
        SearchPop.IsOpen = false;
        ShowNoticeList();
        HookNoticeFade();
        NoticePop.IsOpen = true;
    }

    bool _noticeFadeHooked;
    /// <summary>Where the open list sits over the window (RootBorder's coordinates), for its fade out once it closed.</summary>
    Rect? _noticeAt;

    /// <summary>
    /// The list closes at once however it closes (a click outside, Esc, a row, another page), and a picture of it fades out where
    /// it was in 100 ms instead of vanishing in one frame. It takes no clicks: the click that closed it already went through.
    /// </summary>
    void HookNoticeFade()
    {
        if (_noticeFadeHooked) return;
        _noticeFadeHooked = true;
        void NoteAt()
        {
            try
            {
                if (!NoticePop.IsOpen || NoticePop.Child is not FrameworkElement list || PresentationSource.FromVisual(list) == null) return;
                var a = RootBorder.PointFromScreen(list.PointToScreen(new Point(0, 0)));
                var b = RootBorder.PointFromScreen(list.PointToScreen(new Point(list.ActualWidth, list.ActualHeight)));
                var at = new Rect(a, b);
                // Windows keeps a popup on a screen: with the window partly off every screen the list sits elsewhere than under the
                // bell, outside the window; then it is drawn where the bell puts it
                if (!new Rect(RootBorder.RenderSize).Contains(at.TopLeft))
                    at = new Rect(NoticeBell.TranslatePoint(new Point(NoticePop.HorizontalOffset, NoticeBell.ActualHeight + NoticePop.VerticalOffset), RootBorder), at.Size);
                _noticeAt = at;
            }
            catch { _noticeAt = null; }
        }
        NoticePop.Opened += (_, _) => Dispatcher.BeginInvoke(NoteAt, System.Windows.Threading.DispatcherPriority.Loaded);
        // the rows come in blocks after it opens (and a notice can come while it is open): the place follows the list's size
        if (NoticePop.Child is FrameworkElement child) child.SizeChanged += (_, _) => NoteAt();
        NoticePop.Closed += (_, _) =>
        {
            var at = _noticeAt;
            _noticeAt = null;
            if (at is not Rect r || NoticePop.Child is not FrameworkElement list) return;
            try { Motion.Ghost(RootBorder, list, r, Motion.BellOut); }
            catch (Exception ex) { Log.WarnOnce("bell-ghost", "The notice list's fade out was skipped (" + ex.Message + ")."); }
        };
    }

    /// <summary>Rows made at once when the list opens, and in each block after.</summary>
    public const int NoticeRowsAtOnce = 25;
    int _noticeGen;

    /// <summary>The list: newest first, each with its level's icon, the text (Muted once read), where and when under it.</summary>
    void ShowNoticeList()
    {
        var items = Notices.Items;
        var now = AppClock.Now;
        NoticeList.Children.Clear();
        // A full list (200, long texts) took about 0.4 s before it showed: the first rows now, the rest just after, a block at a time
        var gen = ++_noticeGen;
        var first = Math.Min(items.Count, NoticeRowsAtOnce);
        for (var i = 0; i < first; i++) Add(items[i]);
        if (items.Count > first) AddFrom(first);
        void AddFrom(int from) => Dispatcher.BeginInvoke(() =>
        {
            if (gen != _noticeGen) return;   // the list was drawn again meanwhile
            var to = Math.Min(items.Count, from + NoticeRowsAtOnce);
            for (var i = from; i < to; i++) Add(items[i]);
            if (to < items.Count) AddFrom(to);
        }, System.Windows.Threading.DispatcherPriority.Background);
        void Add(Notice n)
        {
            var (glyph, brush) = NoticeLook(n.Level);
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var icon = new TextBlock { Text = glyph, Style = (Style)FindResource("Icon"), FontSize = 12, Foreground = brush, Margin = new Thickness(0, 2, 10, 0), VerticalAlignment = VerticalAlignment.Top };
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = Screen(Loc.T(n.Text)), TextWrapping = TextWrapping.Wrap, FontSize = 12.5, LineHeight = 17.5, Foreground = n.Read ? Ui.Muted : Ui.Text });
            text.Children.Add(new TextBlock { Text = NoticeCenter.WhereText(n, now), FontSize = 11.5, Foreground = Ui.Muted, Margin = new Thickness(0, 3, 0, 0) });
            // the problem is over (the phone came back): said under it, the row stays
            if (NoticeCenter.ResolvedText(n, now) is string resolved)
                text.Children.Add(new TextBlock { Text = "✓ " + resolved, FontSize = 11.5, Foreground = Ui.Good, Margin = new Thickness(0, 2, 0, 0) });
            Grid.SetColumn(text, 1);
            row.Children.Add(icon);
            row.Children.Add(text);
            if (!n.Read)
            {
                var dot = new System.Windows.Shapes.Ellipse { Width = 6, Height = 6, Fill = Ui.Accent, Margin = new Thickness(10, 6, 0, 0), VerticalAlignment = VerticalAlignment.Top, ToolTip = Loc.T("New") };
                Grid.SetColumn(dot, 2);
                row.Children.Add(dot);
            }
            if (n.Ask != null)
            {
                // A notice that asks (the star request): its own buttons, and the row itself does nothing on a click
                if (NoticeAskButtons(n) is FrameworkElement buttons) text.Children.Add(buttons);
                NoticeList.Children.Add(new Border { Padding = new Thickness(12, 9, 12, 9), Child = row, Tag = n.Id });
                return;
            }
            var page = NoticeCenter.PageOf(n.Area);
            var b = new Button { Style = (Style)((FrameworkElement)NoticePop.Child).FindResource("NoticeRow"), Content = row, Tag = n.Id };
            b.Cursor = NoticeOpens(page) ? Cursors.Hand : Cursors.Arrow;
            b.Click += (_, _) => NoticePicked(n.Id, page, n.Account);
            if (n.Account != null && NoticeOpens(page)) b.ToolTip = Loc.T("Opens Accounts on this account");
            b.ContextMenu = NoticeMenu(n);
            NoticeList.Children.Add(b);
        }
        NoticeNone.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        NoticeScroll.Visibility = items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        NoticeReadAll.IsEnabled = items.Any(n => !n.Read);
        NoticeClear.IsEnabled = items.Count > 0;
    }

    /// <summary>
    /// A row: read, and its page opens (the list closes) when it has one that shows. A notice about one account opens Accounts
    /// searched to it (by its SteamID, so only that one shows; clearing the search shows the rest).
    /// </summary>
    void NoticePicked(long id, string page, string account = null)
    {
        Notices.MarkRead(id);
        if (!NoticeOpens(page)) return;
        NoticePop.IsOpen = false;
        ShowPage(page);
        if (NoticeAccountSearch(page, account, _accounts.Select(a => a.SteamId)) is string q)
            Dispatcher.BeginInvoke(() => { AccSearch.Text = q; AccSearch.Focus(); AccSearch.SelectAll(); }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>
    /// 1.2.0. What Accounts' search gets when a notice about one account opens it: its SteamID, only when the page is Accounts and the
    /// account is still in the list (not hidden); null otherwise (the page opens as it was).
    /// </summary>
    public static string NoticeAccountSearch(string page, string account, IEnumerable<string> accounts) =>
        page == "Accounts" && account != null && SteamIds.IsId64(account) && accounts.Contains(account) ? account : null;

    /// <summary>The page is there to open (a part turned off has no page).</summary>
    bool NoticeOpens(string page) => page != null && PageRegistry.Find(page) is PageEntry p && PageOn(p);

    /// <summary>A row's right-click: Mark as read or unread, Dismiss (only this row goes) and Copy message.</summary>
    ContextMenu NoticeMenu(Notice n)
    {
        var m = new ContextMenu { LayoutTransform = ZoomTransform(_zoom) };
        MenuItem Item(string text, string glyph, Action run)
        {
            var i = new MenuItem { Header = Loc.T(text), Tag = glyph };
            i.Click += (_, _) => run();
            return i;
        }
        m.Items.Add(n.Read ? Item("Mark as unread", "", () => Notices.MarkUnread(n.Id)) : Item("Mark as read", "", () => Notices.MarkRead(n.Id)));
        m.Items.Add(Item("Dismiss", "", () => Notices.Remove(n.Id)));
        m.Items.Add(Item("Copy message", "", () =>
        {
            try { Clipboard.SetText(Screen(Loc.T(n.Text))); Toast(Loc.T("Message copied."), true); } catch { Toast(Loc.T("Couldn't copy. Try again."), false); }
        }));
        return m;
    }

    /// <summary>
    /// Esc closes the open list wherever the keyboard is: a click on the bell leaves the focus on the bell, outside the list, so the
    /// list's own key handler never sees it (the window's OnPreviewKeyDown asks this first).
    /// </summary>
    public static bool NoticePopEsc(bool open, Key key) => open && key == Key.Escape;

    /// <summary>The list closes when another page opens (the sidebar, Ctrl+K, a shortcut, a notice) or the search opens: it is not a page's.</summary>
    void CloseNoticePop()
    {
        if (NoticePop != null) NoticePop.IsOpen = false;
    }

    /// <summary>The list from the keyboard: Esc closes it, the arrows move from row to row (Enter opens one, as a click).</summary>
    void NoticePop_Key(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { NoticePop.IsOpen = false; NoticeBell.Focus(); e.Handled = true; return; }
        if (e.Key is not (Key.Down or Key.Up) || NoticeList.Children.Count == 0) return;
        var rows = NoticeList.Children.OfType<Button>().ToList();
        var next = NoticeNextRow(rows.Count, rows.FindIndex(r => r.IsKeyboardFocusWithin), e.Key == Key.Down);
        if (next < 0) return;
        rows[next].Focus();
        rows[next].BringIntoView();
        e.Handled = true;
    }

    /// <summary>
    /// The row the arrows go to: the first (Down) or the last (Up) when none has the keyboard, else the next or the one before, stopping
    /// at the ends. -1 with no rows to go to: a list with only the star request has its own buttons, not rows.
    /// </summary>
    public static int NoticeNextRow(int count, int at, bool down) =>
        count <= 0 ? -1 : at < 0 || at >= count ? (down ? 0 : count - 1) : Math.Clamp(at + (down ? 1 : -1), 0, count - 1);

    void NoticeReadAll_Click(object sender, RoutedEventArgs e) => Notices.MarkAllRead();

    void NoticeClear_Click(object sender, RoutedEventArgs e) => Notices.Clear();

    /// <summary>Settings > General > Notifications > Windows notifications (problems and protection come either way).</summary>
    void WindowsNotices_Click(object sender, RoutedEventArgs e)
    {
        _s.WindowsNotices = WindowsNoticesBox.IsChecked == true;
        SaveSettings();
    }

    /// <summary>Settings > General > Notifications > Keep notifications for: a shorter time takes the older ones away now.</summary>
    void NoticeKeep_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_uiLock || NoticeKeepBox.SelectedItem is not ComboBoxItem { Tag: string tag } || !int.TryParse(tag, out var days)) return;
        _s.NoticeKeepDays = NoticeCenter.KeepDaysOf(days);
        SaveSettings();
        Notices.KeepDays = _s.NoticeKeepDays;
    }

    /// <summary>A page opened: what the notice center has from it is read now (ShowPage).</summary>
    void NoticesSeen(string page)
    {
        foreach (var a in NoticeCenter.AreasOfPage(page)) Notices.MarkAllRead(a);
    }
}
