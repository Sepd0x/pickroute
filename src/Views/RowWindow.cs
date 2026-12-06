using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;

namespace SRT;

/// <summary>
/// A list of rows of one height that scrolls with a ScrollViewer around it (a page, a side panel), with other things above and
/// below it: a virtualizing panel can't tell which rows are in sight there (it gets all the room it asks for, and makes every row).
/// This keeps every row, puts in the list only the ones around the view, and leaves the rows above and below as empty room of the
/// same height (the list's padding): it looks and scrolls the same, and 1,000 rows make about 40. Library in Idle does the same
/// (MainWindow.Idle.cs, IdleRowsFit).
/// </summary>
public sealed class RowWindow<T>
{
    readonly ScrollViewer _scroll;
    readonly ItemsControl _list;
    readonly ObservableCollection<T> _shown = new();
    List<T> _all = new();
    int _first, _last;

    /// <summary>A row's height (the row template's Height).</summary>
    public double RowHeight { get; }

    /// <summary>Called with the rows that came into the list (to ask for their pictures, say).</summary>
    public Action<IEnumerable<T>> Came { get; init; }

    public RowWindow(ScrollViewer scroll, ItemsControl list, double rowHeight)
    {
        (_scroll, _list, RowHeight) = (scroll, list, rowHeight);
        list.ItemsSource = _shown;
        // the ScrollViewer's own scroll only: a text box inside scrolls too, and its event comes up here
        scroll.ScrollChanged += (_, e) => { if (e.OriginalSource == scroll) Fit(); };
    }

    /// <summary>Every row; the list holds rows [First, Last) of it.</summary>
    public IReadOnlyList<T> All => _all;
    public int First => _first;
    public int Last => _last;

    /// <summary>New rows: every one is put in again.</summary>
    public void Show(IEnumerable<T> rows)
    {
        _all = rows?.ToList() ?? new List<T>();
        Fit(reset: true);
    }

    /// <summary>The list holds the rows around the view now. Before it has a size, a screen's height of rows from the top.</summary>
    public void Fit(bool reset = false)
    {
        double top = 0, bottom = SystemParameters.VirtualScreenHeight;
        if (_list.IsVisible && _scroll.ViewportHeight > 0)
        {
            try
            {
                // null while the list isn't under the ScrollViewer in the visual tree yet (a panel being opened)
                if (_scroll.TransformToDescendant(_list) is System.Windows.Media.GeneralTransform to)
                {
                    var view = to.TransformBounds(new Rect(0, 0, _scroll.ViewportWidth, _scroll.ViewportHeight));
                    (top, bottom) = (view.Top, view.Bottom);
                }
            }
            catch (InvalidOperationException) { }   // not laid out together yet
        }
        var n = _all.Count;
        var (first, last) = MainWindow.IdleRowWindow(top, bottom, n, RowHeight);
        if (!reset && first == _first && last == _last) return;
        var came = new List<T>();
        if (reset || last <= _first || first >= _last || _shown.Count != _last - _first)
        {
            _shown.Clear();
            for (var i = first; i < last; i++) { _shown.Add(_all[i]); came.Add(_all[i]); }
        }
        else
        {
            // the rows that stay keep what was made for them; only the ones coming into the block are made
            for (; _first < first; _first++) _shown.RemoveAt(0);
            for (; _first > first; ) { _shown.Insert(0, _all[--_first]); came.Add(_all[_first]); }
            for (; _last > last; _last--) _shown.RemoveAt(_shown.Count - 1);
            for (; _last < last; _last++) { _shown.Add(_all[_last]); came.Add(_all[_last]); }
        }
        (_first, _last) = (first, last);
        _list.Padding = new Thickness(0, first * RowHeight, 0, (n - last) * RowHeight);
        if (came.Count > 0) Came?.Invoke(came);
    }
}
