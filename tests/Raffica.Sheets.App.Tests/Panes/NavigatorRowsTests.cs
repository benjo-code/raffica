using System.Collections;
using System.Globalization;
using Raffica.Sheets;
using Raffica.Sheets.Bars;
using Raffica.Sheets.Model;
using Raffica.Sheets.Panes;
using Raffica.Sheets.Reading;
using Raffica.SheetsApp.Tests.Grid;
using Xunit;
using static Raffica.Sheets.Panes.NavigatorGroup;

namespace Raffica.SheetsApp.Tests.Panes;

/// <summary>What the navigator lists of a workbook, and where each row leads.</summary>
public sealed class NavigatorRowsTests
{
    private static SheetEntry Sheet(int index, string name, SheetVisibility visibility = SheetVisibility.Visible, SheetKind kind = SheetKind.Cells) =>
        new(Nth(index), index, name, kind, visibility, RightToLeft: false);

    private static GoToTarget Target(int sheet, string range = "A1") => new(Nth(sheet), SheetKit.Range(range));

    private static WorkbookOutline Outline(params SheetEntry[] sheets) => WorkbookOutline.Empty with { Sheets = sheets, IsComplete = true };

    [Fact]
    public void AGroupIsThereOnlyWithARow()
    {
        Assert.Empty(NavigatorRows.Of(WorkbookOutline.Empty));
        Assert.Equal([new NavigatorRow(NavigatorGroup.Sheets, "One", null, Target(0))], NavigatorRows.Of(Outline(Sheet(0, "One"))));
    }

    [Fact]
    public void EveryPartHasItsGroupInOrder()
    {
        var outline = Outline(Sheet(0, "One"), Sheet(1, "Secret", SheetVisibility.VeryHidden), Sheet(2, "Pie", kind: SheetKind.Chart), Sheet(3, "Last")) with
        {
            Names = [new("Rate", null, "Last!$C$9", IsHidden: false), new("Old", null, "One!$A$1", IsHidden: true), new("Area", Nth(3), "One!$B$2:$C$3", IsHidden: false)],
            Tables = [new(Nth(3), "Table1", SheetKit.Range("B2:D9"))],
            SheetsWithDrawings = [Nth(0)],
            ExternalLinks = 2,
        };
        Assert.Equal(
            [
                new NavigatorRow(NavigatorGroup.Sheets, "One", null, Target(0)),
                new NavigatorRow(NavigatorGroup.Sheets, "Pie", "Chart", Target(2)),
                new NavigatorRow(NavigatorGroup.Sheets, "Last", null, Target(3)),
                new NavigatorRow(Names, "Rate", "Last!$C$9", Target(3, "C9")),
                new NavigatorRow(Names, "Area (Last)", "One!$B$2:$C$3", Target(0, "B2:C3")),
                new NavigatorRow(Tables, "Table1", "Last!B2:D9", Target(3, "B2:D9")),
                new NavigatorRow(Drawings, "One", null, Target(0)),
                new NavigatorRow(Hidden, "Secret", "Sheet", null, "This is hidden in the workbook, so it is not shown."),
                new NavigatorRow(Hidden, "Old", "Name", null, "This is hidden in the workbook, so it is not shown."),
                new NavigatorRow(ExternalLinks, "2 workbooks", "never fetched", null, "There are no cells to show for this entry."),
            ],
            NavigatorRows.Of(outline));
    }

    // What the name box says of the same place, else that there are no cells.
    [Fact]
    public void ARowThatLeadsNowhereSaysWhy()
    {
        const string Hidden = "That sheet is hidden, so it is not shown.";
        const string NoCells = "There are no cells to show for this entry.";
        var outline = Outline(Sheet(0, "One"), Sheet(1, "Secret", SheetVisibility.Hidden), Sheet(2, "Pie", kind: SheetKind.Chart)) with
        {
            Names =
            [
                new("here", null, "One!$A$1", IsHidden: false), new("there", null, "Secret!$A$1", IsHidden: false), new("chart", null, "Pie!$A$1", IsHidden: false),
                new("tax", null, "0.19", IsHidden: false), new("old", null, "One!$A$1", IsHidden: true),
            ],
            Tables = [new(Nth(1), "Table1", SheetKit.Range("B2:D9"))],
            SheetsWithDrawings = [Nth(0), Nth(1)],
            ExternalLinks = 1,
        };
        Assert.Equal(
            [
                ("One", null), ("Pie", null), ("here", null), ("there", Hidden), ("chart", "This sheet has no cells to show."), ("tax", NoCells), ("Table1", Hidden), ("One", null), ("Secret", Hidden),
                ("Secret", "This is hidden in the workbook, so it is not shown."), ("old", "This is hidden in the workbook, so it is not shown."), ("1 workbook", NoCells),
            ],
            NavigatorRows.Of(outline).Select(r => (r.Text, r.Reason)));
        Assert.All(NavigatorRows.Of(outline), r => Assert.Equal(r.Target is null, r.Reason is not null));
    }

    [Fact]
    public void ASheetWithoutAReadableNameIsCalledByItsPlaceEverywhere()
    {
        var outline = Outline(Sheet(0, "One"), Sheet(1, "\u202E")) with
        {
            Names = [new("Area", Nth(1), "One!$A$1", IsHidden: false)],
            Tables = [new(Nth(1), "Table1", SheetKit.Range("B2:D9"))],
            SheetsWithDrawings = [Nth(1)],
        };
        Assert.Equal(["One", "Sheet 2", "Area (Sheet 2)", "Table1", "Sheet 2"], NavigatorRows.Of(outline).Select(r => r.Text));
        Assert.Equal("Sheet 2!B2:D9", NavigatorRows.Of(outline).Single(r => r.Group == Tables).Detail);
    }

    [Theory]
    [InlineData("SUM(One!$A$1:$A$3)")]
    [InlineData("0.19")]
    [InlineData("#REF!")]
    [InlineData("Gone!$A$1")]
    [InlineData("[1]One!$A$1")]
    [InlineData("OFFSET(One!$A$1,0,0)")]
    [InlineData("Other")]
    [InlineData("Table1")]
    [InlineData("$A$1")]
    [InlineData("Secret!$A$1")]
    [InlineData("Pie!$A$1")]
    public void ANameThatIsNoPlaceToShowHasNoTarget(string formula)
    {
        var outline = Outline(Sheet(0, "One"), Sheet(1, "Secret", SheetVisibility.Hidden), Sheet(2, "Pie", kind: SheetKind.Chart)) with
        {
            Names = [new("Rate", null, formula, IsHidden: false), new("Other", null, "One!$A$1", IsHidden: false)],
            Tables = [new(Nth(0), "Table1", SheetKit.Range("B2:D9"))],
        };
        var row = NavigatorRows.Of(outline).Single(r => r.Text == "Rate");
        Assert.Equal((Names, formula, (GoToTarget?)null), (row.Group, row.Detail, row.Target));
    }

    // Excel takes no such name, another program may: the row leads where the name does, never to a cell that is called like it.
    [Fact]
    public void ANameLikeACellLeadsToItsOwnRange()
    {
        var outline = Outline(Sheet(0, "One")) with { Names = [new("TAX2024", null, "One!$B$2", IsHidden: false), new("TAX2025", Nth(0), "One!$B$3", IsHidden: false)] };
        Assert.Equal([Target(0, "B2"), Target(0, "B3")], NavigatorRows.Of(outline).Where(r => r.Group == Names).Select(r => r.Target!.Value));
    }

    [Fact]
    public void HiddenPlacesOfTablesAndDrawingsHaveNoTarget()
    {
        var outline = Outline(Sheet(0, "Secret", SheetVisibility.Hidden)) with { Tables = [new(Nth(0), "Table1", SheetKit.Range("B2:D9"))], SheetsWithDrawings = [Nth(0)] };
        Assert.All(NavigatorRows.Of(outline), r => Assert.Null(r.Target));
        Assert.Equal([Tables, Drawings, Hidden], NavigatorRows.Of(outline).Select(r => r.Group));
    }

    // The name Excel writes in front of its own names is shown as Excel shows it.
    [Fact]
    public void ANameOfExcelIsShownWithoutItsPrefix()
    {
        var outline = Outline(Sheet(0, "One")) with { Names = [new("_xlnm.Print_Area", Nth(0), "One!$A$1:$B$9", IsHidden: false)] };
        Assert.Equal(new NavigatorRow(Names, "Print_Area (One)", "One!$A$1:$B$9", Target(0, "A1:B9")), NavigatorRows.Of(outline)[1]);
    }

    [Theory]
    [InlineData(1_000, null)]
    [InlineData(1_001, "1 more")]
    [InlineData(3_500, "2,500 more")]
    public void MoreThanAThousandNamesAreCounted(int count, string? expected)
    {
        foreach (var isHidden in new[] { false, true })
        {
            var outline = Outline(Sheet(0, "One")) with
            {
                Names = [.. Enumerable.Range(1, count).Select(i => new NameEntry(string.Create(CultureInfo.InvariantCulture, $"n{i}"), null, "One!$A$1", isHidden))],
            };
            var rows = NavigatorRows.Of(outline).Where(r => r.Group != NavigatorGroup.Sheets).ToList();
            Assert.Equal(1_000 + (expected is null ? 0 : 1), rows.Count);
            Assert.Equal((isHidden ? Hidden : Names, "n1000"), (rows[999].Group, rows[999].Text));
            Assert.Equal((expected, expected is null ? null : "not listed"), (rows.ElementAtOrDefault(1_000)?.Text, rows.ElementAtOrDefault(1_000)?.Detail));
        }
    }

    [Theory]
    [InlineData("en", 1, "1 workbook", "never fetched")]
    [InlineData("en", 1_200, "1,200 workbooks", "never fetched")]
    [InlineData("de", 1, "1 Arbeitsmappe", "nie abgerufen")]
    [InlineData("de", 3, "3 Arbeitsmappen", "nie abgerufen")]
    public void ExternalLinksAreCountedAndNeverFetched(string language, int count, string text, string detail)
    {
        TestCulture.Use(language);
        var row = NavigatorRows.Of(Outline(Sheet(0, "One")) with { ExternalLinks = count })[^1];
        Assert.Equal(new NavigatorRow(ExternalLinks, text, detail, null, SheetsStrings.NoteEntryWithoutCells), row);
    }

    // Text of a file: in one line, without the marks that turn it round, and never megabytes of it.
    [Fact]
    public void WhatTheFileSaysIsPlainAndNotTooLong()
    {
        var outline = Outline(Sheet(0, "O\u202En\ne")) with { Names = [new("n\u0007" + new string('x', 100_000), Nth(0), "One!\n" + new string('9', 100_000), IsHidden: false)] };
        var rows = NavigatorRows.Of(outline);
        Assert.Equal("On e", rows[0].Text);
        Assert.All(rows, r => Assert.InRange(r.Text.Length + (r.Detail?.Length ?? 0), 1, 1_000));
        Assert.All(rows, r => Assert.DoesNotContain(r.Text + r.Detail, char.IsControl));
    }

    // As many as a file can have. The rows are made on the UI thread, so no name may be looked for among the others.
    [Fact]
    public void TheNamesOfALargeWorkbookAreReadOnlyAFewTimes()
    {
        var names = new CountedList<NameEntry>([.. Enumerable.Range(0, 60_000).Select(i =>
            new NameEntry(string.Create(CultureInfo.InvariantCulture, $"n{i}"), null, i % 4 == 1 ? "gone" : "S9999!$A$1", i % 2 == 0))]);
        var outline = Outline([.. Enumerable.Range(0, 10_000).Select(i => Sheet(i, string.Create(CultureInfo.InvariantCulture, $"S{i}")))]) with { Names = names };
        Assert.Equal(12_002, NavigatorRows.Of(outline).Count);
        Assert.InRange(names.Reads, 60_000, 4 * 60_000);
    }

    private sealed class CountedList<T>(IReadOnlyList<T> items) : IReadOnlyList<T>
    {
        public int Reads { get; private set; }

        public int Count => items.Count;

        public T this[int index]
        {
            get
            {
                Reads++;
                return items[index];
            }
        }

        public IEnumerator<T> GetEnumerator()
        {
            for (var i = 0; i < Count; i++)
            {
                yield return this[i];
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
