using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using Foretop.App.Charts;

namespace Foretop.App.ViewModels;

/// <summary>What the view needs of a <see cref="SortedTable{T}"/>: the sort mark of the headers, a header click, the page arrows.</summary>
public interface ISortedTable
{
    /// <summary>The <c>SortMemberPath</c> of the sorted column; null while the rows are in the order they were handed over.</summary>
    string? SortKey { get; }
    bool SortDescending { get; }
    /// <summary>A click on a column header; false for a column the table does not sort by.</summary>
    bool SortBy(string key);
    ICommand NextCommand { get; }
    ICommand PreviousCommand { get; }
    event Action? SortChanged;
}

/// <summary>
/// A table of the Analytics page that does not scroll: as many rows as fit, the rest on further pages (<see cref="Pages"/>),
/// sorted by a click on a column header (the whole list, not the page in view). Until a header is clicked the rows keep
/// the order they were handed over in (a ranking, tiers in order). Rows that <c>pinnedLast</c> marks (a totals row) stay
/// at the bottom whatever the order.
/// </summary>
public sealed class SortedTable<T>(Func<string, Func<T, IComparable?>?> column, Func<string, bool>? descendingFirst = null, Func<T, bool>? pinnedLast = null)
    : ObservableObject, ISortedTable
{
    private IReadOnlyList<T> _rows = [];

    public PagedList<T> Pages { get; } = new();

    public string? SortKey { get; private set; }
    public bool SortDescending { get; private set; }

    public ICommand NextCommand => Pages.NextCommand;
    public ICommand PreviousCommand => Pages.PreviousCommand;

    public event Action? SortChanged;

    /// <summary>Every row in the order shown, all pages together.</summary>
    public IReadOnlyList<T> Sorted => Pages.Items;

    /// <summary>Takes a new list. <paramref name="firstPage"/>: start at its top; otherwise stay on the page in view.</summary>
    public void Set(IEnumerable<T> rows, bool firstPage = true)
    {
        _rows = rows.ToList();
        Pages.Set(Order(), firstPage);
    }

    public bool SortBy(string key)
    {
        if (column(key) is null) return false;
        SortDescending = key == SortKey ? !SortDescending : descendingFirst?.Invoke(key) ?? true;
        SortKey = key;
        Pages.Set(Order(), firstPage: true);
        OnPropertyChanged(nameof(SortKey));
        OnPropertyChanged(nameof(SortDescending));
        SortChanged?.Invoke();
        return true;
    }

    private List<T> Order()
    {
        var pinned = pinnedLast is null ? [] : _rows.Where(pinnedLast).ToList();
        var rest = pinnedLast is null ? _rows : _rows.Where(r => !pinnedLast(r)).ToList();
        if (SortKey is null || column(SortKey) is not { } by) return [.. rest, .. pinned];
        var indexed = rest.Select((row, index) => (row, index));
        return [.. RowSort.By(indexed, x => by(x.row), SortDescending, asListed: x => x.index).Select(x => x.row), .. pinned];
    }
}

/// <summary>
/// The bars of a bar chart that does not scroll: as many as fit (the view tells how many through <c>LineFit</c>), the
/// rest on further pages. Every page is drawn on the scale of the whole list (<see cref="Max"/>), so a bar is as long on
/// the second page as it would be on the first.
/// </summary>
public sealed partial class BarPages : ObservableObject
{
    public PagedList<ChartBar> Pages { get; } = new();

    /// <summary>The largest value of all the bars; the scale of every page.</summary>
    [ObservableProperty] private double _max = double.NaN;

    public void Set(IReadOnlyList<ChartBar>? bars)
    {
        bars ??= [];
        Max = bars.Count == 0 ? double.NaN : bars.Max(b => b.Value);
        Pages.Set(bars, firstPage: true);
    }
}
