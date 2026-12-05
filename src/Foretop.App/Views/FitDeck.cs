using System.Windows;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.Input;

namespace Foretop.App.Views;

/// <summary>
/// The blocks of a card that must not scroll, as pages of whole blocks. Where the card is high enough they stand one
/// under the other, as in a plain stack. Where it is not, the blocks that fit make the first page and the rest
/// follows on further pages: nothing is cut in half and nothing is out of reach. <see cref="HasPages"/> tells the
/// card's head to offer the two arrows (<see cref="PreviousCommand"/>, <see cref="NextCommand"/>; the PagerButtons
/// template binds to them when its content is this panel).
/// A block marked <see cref="FillProperty"/> counts with the least height it asks for (its MinHeight, for a drawing
/// or a chart) and takes the height its page has left; several on a page share it. The panel sets the visibility of its direct children itself: an
/// element that is shown or hidden by a binding goes inside one, not directly in it.
/// The sideways twin is <see cref="FitRow"/>; <see cref="FitStack"/> hides what does not fit instead of paging.
/// </summary>
public sealed class FitDeck : Panel
{
    /// <summary>The block takes the height the others on its page leave; what it asks for is the least it needs to be there.</summary>
    public static readonly DependencyProperty FillProperty =
        DependencyProperty.RegisterAttached("Fill", typeof(bool), typeof(FitDeck),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    public static bool GetFill(DependencyObject d) => (bool)d.GetValue(FillProperty);
    public static void SetFill(DependencyObject d, bool value) => d.SetValue(FillProperty, value);

    /// <summary>The page on screen, counted from 0. A page past the last one shows the last.</summary>
    public static readonly DependencyProperty PageProperty =
        DependencyProperty.Register(nameof(Page), typeof(int), typeof(FitDeck),
            new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public int Page { get => (int)GetValue(PageProperty); set => SetValue(PageProperty, value); }

    private static readonly DependencyPropertyKey HasPagesKey =
        DependencyProperty.RegisterReadOnly(nameof(HasPages), typeof(bool), typeof(FitDeck), new PropertyMetadata(false));

    public static readonly DependencyProperty HasPagesProperty = HasPagesKey.DependencyProperty;

    /// <summary>The blocks do not all fit: there is more than one page.</summary>
    public bool HasPages => (bool)GetValue(HasPagesProperty);

    private static readonly DependencyPropertyKey PageTextKey =
        DependencyProperty.RegisterReadOnly(nameof(PageText), typeof(string), typeof(FitDeck), new PropertyMetadata(""));

    public static readonly DependencyProperty PageTextProperty = PageTextKey.DependencyProperty;

    /// <summary>"2 / 3" where there are pages, else nothing.</summary>
    public string PageText => (string)GetValue(PageTextProperty);

    public RelayCommand NextCommand { get; }
    public RelayCommand PreviousCommand { get; }

    /// <summary>The first block of each page; one page at least.</summary>
    private readonly List<int> _starts = [0];
    private int _shownPage;
    private double[] _heights = [];
    private (int Page, int Count) _told = (0, 1);

    public int PageCount => _starts.Count;

    public FitDeck()
    {
        ClipToBounds = true;
        NextCommand = new RelayCommand(() => Page = _shownPage + 1, () => _shownPage < _starts.Count - 1);
        PreviousCommand = new RelayCommand(() => Page = _shownPage - 1, () => _shownPage > 0);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var count = InternalChildren.Count;
        var needs = new double[count];
        double width = 0;
        var free = new Size(availableSize.Width, double.PositiveInfinity);
        for (var i = 0; i < count; i++)
        {
            var child = InternalChildren[i];
            child.Measure(free); // hidden blocks measure too (collapsed ones would not), so one can come back
            needs[i] = child.DesiredSize.Height;
            width = Math.Max(width, child.DesiredSize.Width);
        }

        // Pages, filled from the top: a block starts a new page where it does not fit under the ones before it.
        _starts.Clear();
        _starts.Add(0);
        if (!double.IsInfinity(availableSize.Height))
        {
            double used = 0;
            for (var i = 0; i < count; i++)
            {
                if (i > _starts[^1] && used + needs[i] > availableSize.Height + 0.5)
                {
                    _starts.Add(i);
                    used = 0;
                }
                used += needs[i];
            }
        }

        _shownPage = Math.Clamp(Page, 0, _starts.Count - 1);
        var from = _starts[_shownPage];
        var to = _shownPage + 1 < _starts.Count ? _starts[_shownPage + 1] : count;

        double taken = 0;
        var fills = 0;
        for (var i = from; i < to; i++)
        {
            taken += needs[i];
            if (GetFill(InternalChildren[i])) fills++;
        }
        var extra = double.IsInfinity(availableSize.Height) || fills == 0 ? 0 : Math.Max(0, availableSize.Height - taken) / fills;

        _heights = needs;
        for (var i = 0; i < count; i++)
        {
            var child = InternalChildren[i];
            var shown = i >= from && i < to;
            var visibility = shown ? Visibility.Visible : Visibility.Hidden;
            if (child.Visibility != visibility) child.Visibility = visibility;
            if (!shown || !GetFill(child)) continue;
            _heights[i] = needs[i] + extra;
            child.Measure(new Size(availableSize.Width, _heights[i]));
        }

        var pages = _starts.Count > 1;
        if (HasPages != pages) SetValue(HasPagesKey, pages);
        var text = pages ? $"{_shownPage + 1} / {_starts.Count}" : "";
        if (PageText != text) SetValue(PageTextKey, text);
        if (_told != (_shownPage, _starts.Count))
        {
            _told = (_shownPage, _starts.Count);
            NextCommand.NotifyCanExecuteChanged();
            PreviousCommand.NotifyCanExecuteChanged();
        }

        var height = double.IsInfinity(availableSize.Height) ? taken : fills > 0 ? availableSize.Height : Math.Min(taken, availableSize.Height);
        return new Size(double.IsInfinity(availableSize.Width) ? width : Math.Min(width, availableSize.Width), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var from = _starts[_shownPage];
        var to = _shownPage + 1 < _starts.Count ? _starts[_shownPage + 1] : InternalChildren.Count;
        double y = 0;
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var child = InternalChildren[i];
            if (i < from || i >= to || i >= _heights.Length)
            {
                child.Arrange(new Rect(child.DesiredSize));
                continue;
            }
            child.Arrange(new Rect(0, y, finalSize.Width, _heights[i]));
            y += _heights[i];
        }
        return finalSize;
    }
}
