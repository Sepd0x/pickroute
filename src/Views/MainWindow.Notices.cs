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
        // one menu at a time
        QuickMenuBtn.IsChecked = false;
        SearchPop.IsOpen = false;
        ShowNoticeList();
        NoticePop.IsOpen = true;
    }

    /// <summary>The list: newest first, each with its level's icon, the text (Muted once read), where and when under it.</summary>
    void ShowNoticeList()
    {
        var items = Notices.Items;
        var now = AppClock.Now;
        NoticeList.Children.Clear();
        foreach (var n in items)
        {
            var (glyph, brush) = NoticeLook(n.Level);
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var icon = new TextBlock { Text = glyph, Style = (Style)FindResource("Icon"), FontSize = 12, Foreground = brush, Margin = new Thickness(0, 2, 10, 0), VerticalAlignment = VerticalAlignment.Top };
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = Loc.T(n.Text), TextWrapping = TextWrapping.Wrap, FontSize = 12.5, LineHeight = 17.5, Foreground = n.Read ? Ui.Muted : Ui.Text });
            text.Children.Add(new TextBlock { Text = NoticeCenter.WhereText(n, now), FontSize = 11.5, Foreground = Ui.Muted, Margin = new Thickness(0, 3, 0, 0) });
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
                continue;
            }
            var page = NoticeCenter.PageOf(n.Area);
            var b = new Button { Style = (Style)((FrameworkElement)NoticePop.Child).FindResource("NoticeRow"), Content = row, Tag = n.Id };
            b.Cursor = NoticeOpens(page) ? Cursors.Hand : Cursors.Arrow;
            b.Click += (_, _) => NoticePicked(n.Id, page);
            b.ContextMenu = NoticeMenu(n);
            NoticeList.Children.Add(b);
        }
        NoticeNone.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        NoticeScroll.Visibility = items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        NoticeReadAll.IsEnabled = items.Any(n => !n.Read);
        NoticeClear.IsEnabled = items.Count > 0;
    }

    /// <summary>A row: read, and its page opens (the list closes) when it has one that shows.</summary>
    void NoticePicked(long id, string page)
    {
        Notices.MarkRead(id);
        if (!NoticeOpens(page)) return;
        NoticePop.IsOpen = false;
        ShowPage(page);
    }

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
            try { Clipboard.SetText(Loc.T(n.Text)); } catch { Toast(Loc.T("Couldn't copy. Try again."), false); }
        }));
        return m;
    }

    /// <summary>The list from the keyboard: Esc closes it, the arrows move from row to row (Enter opens one, as a click).</summary>
    void NoticePop_Key(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { NoticePop.IsOpen = false; NoticeBell.Focus(); e.Handled = true; return; }
        if (e.Key is not (Key.Down or Key.Up) || NoticeList.Children.Count == 0) return;
        var rows = NoticeList.Children.OfType<Button>().ToList();
        var at = rows.FindIndex(r => r.IsKeyboardFocusWithin);
        var next = at < 0 ? (e.Key == Key.Down ? 0 : rows.Count - 1) : Math.Clamp(at + (e.Key == Key.Down ? 1 : -1), 0, rows.Count - 1);
        rows[next].Focus();
        rows[next].BringIntoView();
        e.Handled = true;
    }

    void NoticeReadAll_Click(object sender, RoutedEventArgs e) => Notices.MarkAllRead();

    void NoticeClear_Click(object sender, RoutedEventArgs e) => Notices.Clear();

    /// <summary>A page opened: what the notice center has from it is read now (ShowPage).</summary>
    void NoticesSeen(string page)
    {
        foreach (var a in NoticeCenter.AreasOfPage(page)) Notices.MarkAllRead(a);
    }
}
