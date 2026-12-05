using Foretop.Core.Layout;

namespace Foretop.Tests;

/// <summary>The rows of the Live Battle team tables share the height of the table.</summary>
public class RowLayoutTests
{
    [Theory]
    [InlineData(600, 12, 46)]  // a tall window: no higher than is comfortable
    [InlineData(480, 12, 40)]  // the rows fill the table exactly
    [InlineData(384, 12, 32)]  // Full HD at a text size of 150 %: the lowest two-line row, still without scrolling
    [InlineData(300, 12, 32)]  // too little height: never lower than two lines need; the table scrolls
    [InlineData(480, 7, 46)]   // few players: the rows do not spread out over the table
    public void Twelve_two_line_rows_share_the_height(double area, int rows, double expected)
    {
        Assert.Equal(expected, RowLayout.Solve(area, rows, lines: 2, dense: false));
    }

    [Fact]
    public void Rows_are_never_lower_than_their_lines_need_nor_higher_than_is_comfortable()
    {
        Assert.Equal(24, RowLayout.Solve(100, 12, lines: 1, dense: false));
        Assert.Equal(34, RowLayout.Solve(1000, 12, lines: 1, dense: false));
        Assert.Equal(32, RowLayout.Solve(100, 12, lines: 2, dense: false));
        Assert.Equal(46, RowLayout.Solve(1000, 12, lines: 2, dense: false));
    }

    [Fact]
    public void Compact_mode_keeps_rows_as_low_as_their_lines_allow()
    {
        Assert.Equal(24, RowLayout.Solve(1000, 12, lines: 1, dense: true));
        Assert.Equal(32, RowLayout.Solve(1000, 12, lines: 2, dense: true));
    }

    [Fact]
    public void Without_rows_or_a_measured_height_the_lowest_row_is_used()
    {
        Assert.Equal(32, RowLayout.Solve(500, 0, lines: 2, dense: false));
        Assert.Equal(32, RowLayout.Solve(0, 12, lines: 2, dense: false));
        Assert.Equal(32, RowLayout.Solve(double.NaN, 12, lines: 2, dense: false));
    }
}
