using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Foretop.App.ViewModels;

/// <summary>
/// A long list shown a page at a time, for the tables that do not scroll: the view tells how many rows it has room
/// for (<see cref="PageSize"/>, through <c>RowFit.Capacity</c>), the arrows below the table turn the pages. The owner
/// filters and sorts and hands over the whole list with <see cref="Set"/>.
/// </summary>
public sealed partial class PagedList<T> : ObservableObject
{
    private IReadOnlyList<T> _items = [];

    /// <summary>The rows of the page on screen.</summary>
    public ObservableCollection<T> Rows { get; } = [];

    /// <summary>The whole list, as the owner handed it over.</summary>
    public IReadOnlyList<T> Items => _items;

    public int Count => _items.Count;
    public bool HasRows => _items.Count > 0;

    /// <summary>How many rows the table has room for; set by the view, so a page is as long as the window is high.</summary>
    [ObservableProperty] private int _pageSize = 18;

    /// <summary>The page on screen, from 0.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextCommand), nameof(PreviousCommand))]
    private int _pageIndex;

    private int Size => Math.Max(1, PageSize);

    public int PageCount => Math.Max(1, (_items.Count + Size - 1) / Size);

    /// <summary>The list is longer than one page: there is something for the arrows to turn.</summary>
    public bool HasPages => PageCount > 1;

    /// <summary>"1–18 of 96"; empty for an empty list.</summary>
    [ObservableProperty] private string _rangeText = "";

    /// <summary>Raised after a page was put on screen (also when it is the same page with other rows).</summary>
    public event Action? Shown;

    partial void OnPageSizeChanged(int oldValue, int newValue)
    {
        // The row at the top of the page stays on the page when the window is resized.
        var index = PageIndex * Math.Max(1, oldValue) / Math.Max(1, newValue);
        if (index != PageIndex) PageIndex = index; // shows the page
        else Show();
    }

    partial void OnPageIndexChanged(int value) => Show();

    private bool CanGoNext() => PageIndex < PageCount - 1;
    private bool CanGoPrevious() => PageIndex > 0;

    [RelayCommand(CanExecute = nameof(CanGoNext))]
    private void Next() => PageIndex++;

    [RelayCommand(CanExecute = nameof(CanGoPrevious))]
    private void Previous() => PageIndex--;

    /// <summary>Takes a new list. <paramref name="firstPage"/>: start at its top; otherwise stay on the page in view.</summary>
    public void Set(IReadOnlyList<T> items, bool firstPage)
    {
        _items = items;
        var index = firstPage ? 0 : Math.Clamp(PageIndex, 0, PageCount - 1);
        if (index != PageIndex) PageIndex = index; // shows the page
        else Show();
    }

    /// <summary>
    /// Puts the page on screen. Rows already there stay as they are, unless <paramref name="redraw"/> asks for them to be
    /// put in again (for rows that changed without saying so).
    /// </summary>
    public void Show(bool redraw = false)
    {
        if (PageIndex > PageCount - 1)
        {
            PageIndex = PageCount - 1; // comes back here
            return;
        }
        var page = _items.Skip(PageIndex * Size).Take(Size).ToList();
        if (redraw || !page.SequenceEqual(Rows))
        {
            Rows.Clear();
            foreach (var row in page) Rows.Add(row);
        }
        OnPropertyChanged(nameof(PageCount));
        OnPropertyChanged(nameof(HasPages));
        OnPropertyChanged(nameof(Count));
        OnPropertyChanged(nameof(HasRows));
        NextCommand.NotifyCanExecuteChanged();
        PreviousCommand.NotifyCanExecuteChanged();
        var c = CultureInfo.CurrentCulture;
        RangeText = _items.Count == 0
            ? ""
            : $"{(PageIndex * Size + 1).ToString("N0", c)}–{(PageIndex * Size + page.Count).ToString("N0", c)} of {_items.Count.ToString("N0", c)}";
        Shown?.Invoke();
    }
}

/// <summary>The sort order of the paged tables: a click on a column header sorts the whole list, not the page in view.</summary>
public static class RowSort
{
    /// <summary>
    /// The rows ordered by <paramref name="by"/>. Rows without a value there come last either way; rows with the same
    /// value keep the list's own order, which <paramref name="newestFirst"/> (the larger first) or
    /// <paramref name="asListed"/> (the smaller first) gives.
    /// </summary>
    public static List<T> By<T>(IEnumerable<T> rows, Func<T, IComparable?> by, bool descending,
        Func<T, IComparable>? newestFirst = null, Func<T, IComparable>? asListed = null)
    {
        var keyed = rows.Select(r => (Row: r, Key: by(r))).ToList();
        var with = keyed.Where(x => x.Key is not null);
        var compare = Comparer<IComparable?>.Create(Compare);
        var ordered = Tie(descending ? with.OrderByDescending(x => x.Key, compare) : with.OrderBy(x => x.Key, compare));
        var without = Tie(keyed.Where(x => x.Key is null).OrderBy(_ => 0));
        return ordered.Concat(without).Select(x => x.Row).ToList();

        IOrderedEnumerable<(T Row, IComparable? Key)> Tie(IOrderedEnumerable<(T Row, IComparable? Key)> list) =>
            newestFirst is not null ? list.ThenByDescending(x => newestFirst(x.Row))
            : asListed is not null ? list.ThenBy(x => asListed(x.Row))
            : list;

        static int Compare(IComparable? a, IComparable? b) =>
            a is string s && b is string t ? string.Compare(s, t, StringComparison.CurrentCultureIgnoreCase) : a!.CompareTo(b);
    }
}

/// <summary>
/// The sort order of a paged table: the key of a column (its <c>SortMemberPath</c>) and a direction. A click on a
/// column header sorts by that column, a second click the other way round.
/// </summary>
/// <param name="column">What a key sorts by; null for a key the table does not sort by.</param>
/// <param name="descendingFirst">The columns whose first click puts the largest value on top (figures); the others
/// start with the smallest (names).</param>
public sealed class TableSort<T>(string key, bool descending, Func<string, Func<T, IComparable?>?> column, Func<string, bool>? descendingFirst = null)
{
    private readonly string _startKey = key;
    private readonly bool _startDescending = descending;

    public string Key { get; private set; } = key;
    public bool Descending { get; private set; } = descending;

    /// <summary>A click on a column header. False for a key the table does not sort by: nothing changed.</summary>
    public bool Toggle(string key)
    {
        if (column(key) is null) return false;
        Descending = key == Key ? !Descending : descendingFirst?.Invoke(key) ?? false;
        Key = key;
        return true;
    }

    /// <summary>Back to the order the table starts with.</summary>
    public void Reset() => (Key, Descending) = (_startKey, _startDescending);

    /// <summary>The rows in this order; rows without a value in the column come last, equal ones stay as they were.</summary>
    public List<T> Apply(IEnumerable<T> rows)
    {
        var indexed = rows.Select((row, index) => (row, index)).ToList();
        return RowSort.By(indexed, x => column(Key)!(x.row), Descending, asListed: x => x.index).Select(x => x.row).ToList();
    }
}
