using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Model;
using Xunit;

namespace Raffica.Sheets.Tests.Engine;

public sealed class CellBitsTests
{
    private const int Columns = 5;
    private const int Rows = 3_000;

    [Fact]
    public void ItIsTheSetOfItsCells()
    {
        var random = new Random(4242);
        var (bits, except) = (new CellBits(), new CellBits());
        var (expected, others) = (new SortedSet<(int Sheet, int Col, int Row)>(), new HashSet<(int, int, int)>());
        for (var step = 0; step < 3_000; step++)
        {
            var (sheet, col) = (random.Next(2), random.Next(Columns));
            var first = random.Next(4) == 0 ? random.Next(Rows / 64) * 64 : random.Next(Rows);
            var last = Math.Min(Rows - 1, first + (random.Next(3) switch { 0 => 0, 1 => random.Next(130), _ => random.Next(2_100) }));
            var range = new CellRange(new CellRef(first, col), new CellRef(last, Math.Min(Columns - 1, col + random.Next(3))));
            var cells = Enumerable.Range(first, last - first + 1).Select(row => (sheet, col, row)).ToList();
            switch (random.Next(5))
            {
                case 0:
                    var added = new List<FormulaCells>();
                    bits.AddRows(new FormulaCells(Nth(sheet), col, first, last), added);
                    Assert.Equal(cells.Where(expected.Add), added.SelectMany(CellsOf));
                    Assert.All(added.Zip(added.Skip(1)), pair => Assert.True(pair.First.LastRow + 1 < pair.Second.FirstRow));
                    break;
                case 1:
                    bits.RemoveRange(Nth(sheet), range);
                    except.RemoveRange(Nth(sheet), range);
                    expected.RemoveWhere(cell => cell.Sheet == sheet && range.Contains(new CellRef(cell.Row, cell.Col)));
                    others.RemoveWhere(cell => cell.Item1 == sheet && range.Contains(new CellRef(cell.Item3, cell.Item2)));
                    break;
                case 2:
                    bits.Remove(Nth(sheet), range.First);
                    except.Remove(Nth(sheet), range.First);
                    expected.Remove((sheet, col, first));
                    others.Remove((sheet, col, first));
                    break;
                case 3:
                    foreach (var cell in cells.Where(expected.Contains))
                    {
                        except.Add(Nth(sheet), new CellRef(cell.row, col));
                        others.Add(cell);
                    }

                    break;
                default:
                    var from = new CellRef(random.Next(first, last + 1), random.Next(col, range.Last.Col + 1));
                    (int Sheet, int Col, int Row)[] behind = [.. expected
                        .Where(cell => cell.Sheet == sheet && range.Contains(new CellRef(cell.Row, cell.Col)) && (cell.Col, cell.Row).CompareTo((from.Col, from.Row)) >= 0)];
                    Assert.Equal(behind.Length > 0, bits.TryFirst(Nth(sheet), range, from, null, out var found));
                    Assert.Equal(behind.Length > 0 ? new CellRef(behind[0].Row, behind[0].Col) : default, found);
                    behind = [.. behind.Where(cell => !others.Contains(cell))];
                    Assert.Equal(behind.Length > 0, bits.TryFirst(Nth(sheet), range, from, except, out found));
                    Assert.Equal(behind.Length > 0 ? new CellRef(behind[0].Row, behind[0].Col) : default, found);
                    break;
            }

            Assert.Equal(expected.Count, bits.Count);
            Assert.Equal(expected.Contains((sheet, col, last)), bits.Contains(Nth(sheet), new CellRef(last, col)));
        }

        Assert.Equal(expected, bits.Pieces().SelectMany(CellsOf));
        Assert.Equal(others.Count, except.Count);
        var clone = bits.Clone();
        bits.Clear();
        Assert.Equal(0, bits.Count);
        Assert.Equal(expected, clone.Pieces().SelectMany(CellsOf));
        var all = new CellRange(default, new CellRef(CellRef.MaxRows - 1, CellRef.MaxColumns - 1));
        Assert.Equal(expected.Where(cell => cell.Sheet == 1).Select(cell => new CellRef(cell.Row, cell.Col)), clone.In(Nth(1), all));
        Assert.InRange(expected.Count, 1_000, 2 * Columns * Rows);
    }

    [Fact]
    public void TheEdgesOfASheetFit()
    {
        var bits = new CellBits();
        var last = new CellRef(CellRef.MaxRows - 1, CellRef.MaxColumns - 1);
        bits.Add(Nth(1), last);
        bits.AddRows(new FormulaCells(Nth(0), 0, 0, CellRef.MaxRows - 1), null);

        Assert.Equal(CellRef.MaxRows + 1, bits.Count);
        Assert.True(bits.Contains(Nth(1), last));
        Assert.False(bits.Contains(Nth(2), last));
        Assert.Equal([last], bits.In(Nth(1), new CellRange(default, last)));
        Assert.Equal([new FormulaCells(Nth(0), 0, 0, CellRef.MaxRows - 1), new FormulaCells(Nth(1), last.Col, last.Row, last.Row)], bits.Pieces());
    }

    private static IEnumerable<(int Sheet, int Col, int Row)> CellsOf(FormulaCells cells) =>
        Enumerable.Range(cells.FirstRow, cells.LastRow - cells.FirstRow + 1).Select(row => (NumberOf(cells.Sheet), cells.Col, row));
}
