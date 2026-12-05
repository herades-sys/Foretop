using System.Windows;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.Input;

namespace Foretop.App.Views;

/// <summary>
/// Cards in a grid that never scrolls: as many columns as the width has room for at <see cref="MinItemWidth"/>, as many
/// rows as the height has room for at <see cref="MinItemHeight"/>, and the cards that do not fit on further pages of
/// whole cards. A wide window shows every card at once; a small one shows one or two with the two arrows
/// (<see cref="PreviousCommand"/>, <see cref="NextCommand"/>; the PagerButtons template binds to them when its content is
/// this panel), so nothing steps out of reach. The cards of a row share its width by their <see cref="SpanProperty"/>
/// (a row with fewer cards than columns gives them the whole width); the rows share the height. The panel sets the
/// visibility of its direct children itself: an element shown or hidden by a binding goes inside one.
/// The vertical twin is <see cref="FitDeck"/>, the sideways one <see cref="FitRow"/>.
/// </summary>
public sealed class CardDeck : Panel
{
    public static readonly DependencyProperty MinItemWidthProperty =
        DependencyProperty.Register(nameof(MinItemWidth), typeof(double), typeof(CardDeck), new FrameworkPropertyMetadata(300.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty MinItemHeightProperty =
        DependencyProperty.Register(nameof(MinItemHeight), typeof(double), typeof(CardDeck), new FrameworkPropertyMetadata(180.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty GapProperty =
        DependencyProperty.Register(nameof(Gap), typeof(double), typeof(CardDeck), new FrameworkPropertyMetadata(10.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>The page on screen, counted from 0. A page past the last one shows the last.</summary>
    public static readonly DependencyProperty PageProperty =
        DependencyProperty.Register(nameof(Page), typeof(int), typeof(CardDeck),
            new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    /// <summary>The columns a card takes where there are that many (default 1); a large number: always a row of its own.</summary>
    public static readonly DependencyProperty SpanProperty =
        DependencyProperty.RegisterAttached("Span", typeof(int), typeof(CardDeck), new FrameworkPropertyMetadata(1, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    public static int GetSpan(DependencyObject d) => (int)d.GetValue(SpanProperty);
    public static void SetSpan(DependencyObject d, int value) => d.SetValue(SpanProperty, value);

    /// <summary>
    /// A wide card leaves room for one card of span 1 beside it (its span is at most the columns less one): a table
    /// with the chart that goes with it stays side by side in two columns instead of two rows of half the height.
    /// </summary>
    public static readonly DependencyProperty SpanLeavesRoomProperty =
        DependencyProperty.Register(nameof(SpanLeavesRoom), typeof(bool), typeof(CardDeck), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsMeasure));

    private static readonly DependencyPropertyKey HasPagesKey =
        DependencyProperty.RegisterReadOnly(nameof(HasPages), typeof(bool), typeof(CardDeck), new PropertyMetadata(false));

    public static readonly DependencyProperty HasPagesProperty = HasPagesKey.DependencyProperty;

    private static readonly DependencyPropertyKey PageTextKey =
        DependencyProperty.RegisterReadOnly(nameof(PageText), typeof(string), typeof(CardDeck), new PropertyMetadata(""));

    public static readonly DependencyProperty PageTextProperty = PageTextKey.DependencyProperty;

    /// <summary>The least width of a card of span 1.</summary>
    public double MinItemWidth { get => (double)GetValue(MinItemWidthProperty); set => SetValue(MinItemWidthProperty, value); }

    /// <summary>The least height of a row of cards.</summary>
    public double MinItemHeight { get => (double)GetValue(MinItemHeightProperty); set => SetValue(MinItemHeightProperty, value); }

    /// <summary>The space between two cards, across and down.</summary>
    public double Gap { get => (double)GetValue(GapProperty); set => SetValue(GapProperty, value); }

    public int Page { get => (int)GetValue(PageProperty); set => SetValue(PageProperty, value); }

    public bool SpanLeavesRoom { get => (bool)GetValue(SpanLeavesRoomProperty); set => SetValue(SpanLeavesRoomProperty, value); }

    /// <summary>The cards do not all fit: there is more than one page.</summary>
    public bool HasPages => (bool)GetValue(HasPagesProperty);

    /// <summary>"2 / 3" where there are pages, else nothing.</summary>
    public string PageText => (string)GetValue(PageTextProperty);

    public RelayCommand NextCommand { get; }
    public RelayCommand PreviousCommand { get; }

    /// <summary>The cards of each row, by index.</summary>
    private readonly List<List<int>> _rows = [];
    private int _rowsPerPage = 1;
    private int _shownPage;
    private int _columns = 1;
    private (int Page, int Count) _told = (0, 1);

    public int PageCount => Math.Max(1, (_rows.Count + _rowsPerPage - 1) / _rowsPerPage);

    /// <summary>How many columns the width has room for.</summary>
    public int Columns => _columns;

    public CardDeck()
    {
        ClipToBounds = true;
        NextCommand = new RelayCommand(() => Page = _shownPage + 1, () => _shownPage < PageCount - 1);
        PreviousCommand = new RelayCommand(() => Page = _shownPage - 1, () => _shownPage > 0);
    }

    private int SpanOf(UIElement child) => Math.Clamp(GetSpan(child), 1, SpanLeavesRoom ? Math.Max(1, _columns - 1) : _columns);

    protected override Size MeasureOverride(Size availableSize)
    {
        var count = InternalChildren.Count;
        var openWidth = double.IsInfinity(availableSize.Width);
        var openHeight = double.IsInfinity(availableSize.Height);
        _columns = openWidth ? Math.Max(1, count) : Math.Max(1, (int)Math.Floor((availableSize.Width + Gap + 0.5) / (MinItemWidth + Gap)));

        // Rows, filled from the left: a card starts a new row where its columns are not left in this one.
        _rows.Clear();
        var used = 0;
        for (var i = 0; i < count; i++)
        {
            var span = SpanOf(InternalChildren[i]);
            if (_rows.Count == 0 || used + span > _columns)
            {
                _rows.Add([]);
                used = 0;
            }
            _rows[^1].Add(i);
            used += span;
        }

        _rowsPerPage = openHeight ? Math.Max(1, _rows.Count) : Math.Max(1, (int)Math.Floor((availableSize.Height + Gap + 0.5) / (MinItemHeight + Gap)));
        _shownPage = Math.Clamp(Page, 0, PageCount - 1);
        var rowsOnPage = PageCount == 1 ? Math.Max(1, _rows.Count) : _rowsPerPage;
        var rowHeight = openHeight ? MinItemHeight : Math.Max(0, (availableSize.Height - Gap * (rowsOnPage - 1)) / rowsOnPage);
        var width = openWidth ? MinItemWidth * _columns + Gap * (_columns - 1) : availableSize.Width;

        var shown = ShownCards();
        for (var r = 0; r < _rows.Count; r++)
        {
            var row = _rows[r];
            var spans = row.Sum(i => SpanOf(InternalChildren[i]));
            var room = Math.Max(0, width - Gap * (row.Count - 1));
            foreach (var i in row)
            {
                var child = InternalChildren[i];
                var visibility = shown.Contains(i) ? Visibility.Visible : Visibility.Hidden;
                if (child.Visibility != visibility) child.Visibility = visibility;
                child.Measure(new Size(room * SpanOf(child) / spans, rowHeight)); // hidden cards measure too, so one can come back
            }
        }

        var pages = PageCount > 1;
        if (HasPages != pages) SetValue(HasPagesKey, pages);
        var text = pages ? $"{_shownPage + 1} / {PageCount}" : "";
        if (PageText != text) SetValue(PageTextKey, text);
        if (_told != (_shownPage, PageCount))
        {
            _told = (_shownPage, PageCount);
            NextCommand.NotifyCanExecuteChanged();
            PreviousCommand.NotifyCanExecuteChanged();
        }

        return new Size(width, openHeight ? rowsOnPage * MinItemHeight + Gap * (rowsOnPage - 1) : availableSize.Height);
    }

    /// <summary>The cards of the page on screen.</summary>
    private HashSet<int> ShownCards() =>
        _rows.Skip(_shownPage * _rowsPerPage).Take(_rowsPerPage).SelectMany(r => r).ToHashSet();

    protected override Size ArrangeOverride(Size finalSize)
    {
        var shownRows = _rows.Skip(_shownPage * _rowsPerPage).Take(_rowsPerPage).ToList();
        var rowsOnPage = PageCount == 1 ? Math.Max(1, _rows.Count) : _rowsPerPage;
        var rowHeight = Math.Max(0, (finalSize.Height - Gap * (rowsOnPage - 1)) / rowsOnPage);
        var shown = ShownCards();
        foreach (UIElement child in InternalChildren)
            if (!shown.Contains(InternalChildren.IndexOf(child))) child.Arrange(new Rect(child.DesiredSize));
        for (var r = 0; r < shownRows.Count; r++)
        {
            var row = shownRows[r];
            var spans = row.Sum(i => SpanOf(InternalChildren[i]));
            var room = Math.Max(0, finalSize.Width - Gap * (row.Count - 1));
            var x = 0.0;
            var y = r * (rowHeight + Gap);
            foreach (var i in row)
            {
                var child = InternalChildren[i];
                var w = room * SpanOf(child) / spans;
                child.Arrange(new Rect(x, y, w, rowHeight));
                x += w + Gap;
            }
        }
        return finalSize;
    }
}
