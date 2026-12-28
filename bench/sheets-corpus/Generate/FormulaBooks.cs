using System.Globalization;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Xlsx;

namespace SheetsCorpus.Generate;

/// <summary>The files about calculating.</summary>
internal static class FormulaBooks
{
    private const string Dynamic = " cm=\"1\"";
    private const int ChainLength = 10_000;

    // Of the clock when the file is made: Excel calculates what reads it anew whenever it opens the file.
    private static readonly DateTime s_now = new(2026, 1, 1, 12, 0, 0);

    /// <summary>
    /// Formulas that the engine does not calculate (an unknown function, another workbook, a structured reference), one that reads such a cell, and one it does
    /// calculate, with the results Excel gives.
    /// </summary>
    public static BookBuilder Unsupported()
    {
        const string External = "xl/externalLinks/externalLink1.xml";
        const string SheetType = "application/vnd.openxmlformats-officedocument.spreadsheetml.";
        var book = new BookBuilder();
        var link = book.Attach("xl/workbook.xml", External, SheetType + "externalLink+xml", "externalLink", $"""<externalLink xmlns="{BookBuilder.Main}"><externalBook xmlns:r="{BookBuilder.Rel}" r:id="rId1"><sheetNames><sheetName val="Sheet1"/></sheetNames><sheetDataSet><sheetData sheetId="0"><row r="1"><cell r="A1"><v>7</v></cell></row></sheetData></sheetDataSet></externalBook></externalLink>""");
        book.Package.Relate(External, BookBuilder.Rel + "/externalLinkPath", "not-there.xlsx", isExternal: true);
        book.After = $"""<externalReferences><externalReference r:id="{link}"/></externalReferences>""";
        var sheet = book.NextSheetPart;
        var table = book.Attach(sheet, "xl/tables/table1.xml", SheetType + "table+xml", "table", $"""<table xmlns="{BookBuilder.Main}" id="1" name="Items" displayName="Items" ref="D1:E4" totalsRowShown="0"><autoFilter ref="D1:E4"/><tableColumns count="2"><tableColumn id="1" name="Item"/><tableColumn id="2" name="Amount"/></tableColumns><tableStyleInfo name="TableStyleMedium2" showFirstColumn="0" showLastColumn="0" showRowStripes="1" showColumnStripes="0"/></table>""");
        book.Sheet(
            "Data",
            cells =>
            {
                cells.Row(1).Number(3).Formula("MEDIAN(A1:A5)", "3").At('D').Text("Item").Text("Amount");
                cells.Row(2).Number(1).Formula("B1*2", "6").At('D').Text("one").Number(10);
                cells.Row(3).Number(4).Formula("[1]Sheet1!A1", "7").At('D').Text("two").Number(20);
                cells.Row(4).Number(1).Formula("SUM(Items[Amount])", "60").At('D').Text("three").Number(30);
                cells.Row(5).Number(5).Formula("SUM(A1:A5)", "14");
            },
            after: $"""<tableParts count="1"><tablePart r:id="{table}"/></tableParts>""");
        return book;
    }

    /// <summary>
    /// The rules, a table of ports, and a sheet with ten formulas for each rule, a chain, volatile formulas, counts over the zones and six spills, saved with the
    /// results of the engine.
    /// </summary>
    public static void Write(string path, int rows)
    {
        var book = new BookBuilder();
        RuleBooks.AddRules(book, rows, hasResults: false);
        book.Sheet("Lookup", WriteLookup);
        book.Sheet("Calc", cells => WriteFormulas(cells, rows));
        book.Attach("xl/metadata.xml", "sheetMetadata+xml", "sheetMetadata", CellBooks.DynamicMetadata);

        using var file = XlsxFile.Open(book.Build());
        file.ReadAll();
        var calculator = new Calculator(file.Workbook, new CalcOptions(CultureInfo.InvariantCulture, () => s_now));
        calculator.MarkAll();
        calculator.Run(() => false);
        if (calculator.Failures > 0)
        {
            throw new InvalidOperationException("The engine failed in a formula of the book.");
        }

        file.SaveAsync(path, new XlsxSaveOptions(CachedValues: calculator.CachedValuesAreCurrent ? CachedValues.Current : CachedValues.NotCurrent)).GetAwaiter().GetResult();
    }

    private static void WriteLookup(CellWriter cells)
    {
        cells.Row(1).Text("Port", StyleSheets.Bold).Text("Service", StyleSheets.Bold).At('D').Text("Setting", StyleSheets.Bold).Text("Value", StyleSheets.Bold);
        for (var i = 0; i < RuleTable.Ports.Count; i++)
        {
            var (port, service) = RuleTable.Ports[i];
            cells.Row(i + 2).Number(port).Text(service).At('D');
            _ = i switch
            {
                0 => cells.Text("Default service").Text("unknown"),
                2 => cells.Text("Minimum hits").Number(100),
                4 => cells.Text("Chain start").Number(1),
                _ => cells,
            };
        }
    }

    // Without results: they are calculated before the file is saved, and the spills find their sizes then.
    private static void WriteFormulas(CellWriter cells, int rows)
    {
        var last = rows + 1;
        string[] names = ["xlookup", "vlookup", "index-match", "network", "prefix", "dashed", "length", "verdict", "running sum", "xmatch", "chain", "volatile"];
        cells.Row(1);
        foreach (var name in names)
        {
            cells.Text(name, StyleSheets.Bold);
        }

        cells.At('N').Text("zone", StyleSheets.Bold).Text("rules with hits", StyleSheets.Bold);
        cells.At('Q').Text("from", StyleSheets.Bold).Text("to", StyleSheets.Bold).Text("rules", StyleSheets.Bold).Text("hits", StyleSheets.Bold);
        for (var r = 2; r <= last; r++)
        {
            cells.Row(r);
            Add($"_xlfn.XLOOKUP(Rules!J{r},Lookup!$A$2:$A$1001,Lookup!$B$2:$B$1001,Lookup!$E$2)");
            Add($"IFERROR(VLOOKUP(Rules!J{r},Lookup!$A$2:$B$1001,2,FALSE),\"n/a\")");
            Add($"IFERROR(INDEX(Lookup!$B$2:$B$1001,MATCH(Rules!J{r},Lookup!$A$2:$A$1001,0)),\"n/a\")");
            Add($"IFERROR(LEFT(Rules!F{r},FIND(\"/\",Rules!F{r})-1),TRIM(Rules!F{r}))");
            Add($"IFERROR(MID(Rules!F{r},FIND(\"/\",Rules!F{r})+1,3),\"\")");
            Add($"SUBSTITUTE(Rules!F{r},\".\",\"-\")");
            Add($"LEN(TRIM(Rules!H{r}))");
            Add($"IF(AND(Rules!D{r}=\"deny\",Rules!M{r}>0),\"hit-deny\",IF(OR(Rules!D{r}=\"allow\",Rules!D{r}=\"drop\"),\"ok\",\"other\"))");
            Add($"SUM(Rules!$M$2:M{r})");
            Add($"IFERROR(_xlfn.XMATCH(Rules!J{r},Lookup!$A$2:$A$1001),0)");
            if (r <= ChainLength + 1)
            {
                Add(r == 2 ? "Lookup!$E$6" : $"K{r - 1}+1");
            }

            AddVolatile(r);
            if (r <= RuleTable.Zones.Count + 1)
            {
                cells.At('N').Text(RuleTable.Zones[r - 2]);
                Add($"COUNTIFS(Rules!$E$2:$E${last},N{r},Rules!$M$2:$M${last},\">=\"&Lookup!$E$4)");
            }

            if (r <= (RuleTable.Zones.Count * RuleTable.Zones.Count) + 1)
            {
                cells.At('Q').Text(RuleTable.Zones[(r - 2) / RuleTable.Zones.Count]).Text(RuleTable.Zones[(r - 2) % RuleTable.Zones.Count]);
                Add($"COUNTIFS(Rules!$E$2:$E${last},Q{r},Rules!$G$2:$G${last},R{r})");
                Add($"SUMIFS(Rules!$M$2:$M${last},Rules!$E$2:$E${last},Q{r},Rules!$G$2:$G${last},R{r})");
            }

            if (r == 2)
            {
                AddSpill("V", $"_xlfn._xlws.FILTER(Rules!$A$2:$D${last},Rules!$D$2:$D${last}=\"deny\")");
                AddSpill("AA", $"_xlfn.UNIQUE(Rules!$I$2:$I${last})");
                AddSpill("AC", $"_xlfn._xlws.SORT(_xlfn.UNIQUE(Rules!$E$2:$E${last}))");
                AddSpill("AE", "_xlfn.SORTBY(Rules!$A$2:$A$101,Rules!$M$2:$M$101,-1)");
                AddSpill("AG", "_xlfn.SEQUENCE(10,3,1,1)");
                AddSpill("AK", "_xlfn.LET(_xlpm.h,Rules!$M$2:$M$11,_xlpm.w,_xlpm.h*2,_xlpm.w)");
                cells.At("AM").Formula("SUM(_xlfn.ANCHORARRAY(AG2))", "0");
            }
        }

        void Add(string formula) => cells.Formula(formula, "0");

        void AddSpill(string column, string formula) => cells.At(column).Formula(formula, "0", attributes: $" t=\"array\" ref=\"{column}2\"", cell: Dynamic);

        void AddVolatile(int r)
        {
            cells.At('L');
            _ = r switch
            {
                2 => cells.Formula("NOW()", "0", style: StyleSheets.DateAndTime),
                3 => cells.Formula("TODAY()", "0", style: StyleSheets.Date),
                4 => cells.Formula("OFFSET(Rules!$M$1,1,0)", "0"),
                5 => cells.Formula("INDIRECT(\"Rules!M2\")", "0"),
                6 => cells.Formula("L2-L3", "0"),
                7 => cells.Formula("YEAR(L3)", "0"),
                8 => cells.Formula("OFFSET(Rules!$M$1,MOD(HOUR(L2),9)+1,0)", "0"),
                9 => cells.Formula("L4+L5", "0"),
                _ => cells,
            };
        }
    }
}
