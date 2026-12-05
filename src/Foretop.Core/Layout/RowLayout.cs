namespace Foretop.Core.Layout;

/// <summary>
/// Row height for a table whose rows share the height there is (Live Battle teams): the rows of a team fill the table
/// without scrolling wherever that is possible. A row is never lower than its lines need and never higher than is
/// comfortable to read. A row holds one or two lines (in this ship, the account); a line is never dropped for lack of
/// height: the table scrolls then.
/// </summary>
public static class RowLayout
{
    /// <summary>The lowest row that holds this many lines.</summary>
    public static double Min(int lines) => lines <= 1 ? 24 : 32;

    /// <summary>The highest row for this many lines; taller rows only spread the table out.</summary>
    public static double Max(int lines) => lines <= 1 ? 34 : 46;

    /// <param name="area">Height the rows share.</param>
    /// <param name="rows">Rows of the fuller table; both teams get the same height.</param>
    /// <param name="lines">Lines a row holds, 1 or 2.</param>
    /// <param name="dense">Compact mode: rows as low as their lines allow.</param>
    /// <returns>The height of every row.</returns>
    public static double Solve(double area, int rows, int lines, bool dense)
    {
        if (dense || rows <= 0 || !(area > 0)) return Min(lines);
        return Math.Clamp(Math.Floor(area / rows), Min(lines), Max(lines));
    }
}
