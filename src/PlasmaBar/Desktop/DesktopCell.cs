namespace PlasmaBar.Desktop;

/// <summary>One slot of the desktop icon grid.</summary>
public readonly record struct DesktopCell(int Column, int Row);

/// <summary>
/// Pure icon-grid layout. Icons fill columns top to bottom, left to right, like
/// Windows does; saved cells win when they still fit on the screen.
/// </summary>
public static class DesktopGrid
{
    public static Dictionary<string, DesktopCell> Arrange(
        IEnumerable<string> keys,
        IReadOnlyDictionary<string, DesktopCell> saved,
        int columns,
        int rows)
    {
        var result = new Dictionary<string, DesktopCell>(StringComparer.OrdinalIgnoreCase);
        var taken = new HashSet<DesktopCell>();
        var unplaced = new List<string>();

        foreach (string key in keys)
        {
            if (saved.TryGetValue(key, out DesktopCell cell) &&
                cell.Column >= 0 && cell.Column < columns &&
                cell.Row >= 0 && cell.Row < rows &&
                taken.Add(cell))
            {
                result[key] = cell;
            }
            else
            {
                unplaced.Add(key);
            }
        }

        foreach (string key in unplaced)
        {
            result[key] = TakeFree(taken, new DesktopCell(0, 0), columns, rows);
        }

        return result;
    }

    /// <summary>
    /// Claims the first free cell at or after <paramref name="start"/>, wrapping to
    /// the beginning. A full grid grows to the right rather than stacking icons.
    /// </summary>
    public static DesktopCell TakeFree(HashSet<DesktopCell> taken, DesktopCell start, int columns, int rows)
    {
        int count = columns * rows;
        int first = Math.Clamp(start.Column, 0, columns - 1) * rows + Math.Clamp(start.Row, 0, rows - 1);

        for (int i = 0; i < count; i++)
        {
            int index = (first + i) % count;
            var cell = new DesktopCell(index / rows, index % rows);
            if (taken.Add(cell))
            {
                return cell;
            }
        }

        for (int index = count; ; index++)
        {
            var cell = new DesktopCell(index / rows, index % rows);
            if (taken.Add(cell))
            {
                return cell;
            }
        }
    }
}
