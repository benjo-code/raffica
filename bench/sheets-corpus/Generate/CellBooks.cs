namespace SheetsCorpus.Generate;

/// <summary>The files about what a cell can hold.</summary>
internal static class CellBooks
{
    /// <summary>What a cell with <c>cm="1"</c> refers to: its formula spills.</summary>
    public const string DynamicMetadata = """
        <metadata xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:xda="http://schemas.microsoft.com/office/spreadsheetml/2017/dynamicarray"><metadataTypes count="1"><metadataType name="XLDAPR" minSupportedVersion="120000" copy="1" pasteAll="1" pasteValues="1" merge="1" splitFirst="1" rowColShift="1" clearFormats="1" clearComments="1" assign="1" coerce="1" cellMeta="1"/></metadataTypes><futureMetadata name="XLDAPR" count="1"><bk><extLst><ext uri="{bdbb8cdc-fa1e-496e-a857-3c3f30c029c3}"><xda:dynamicArrayProperties fDynamic="1" fCollapsed="0"/></ext></extLst></bk></futureMetadata><cellMetadata count="1"><bk><rc t="1" v="0"/></bk></cellMetadata></metadata>
        """;

    private static readonly string[] s_errors = ["#NULL!", "#DIV/0!", "#VALUE!", "#REF!", "#NAME?", "#NUM!", "#N/A"];

    // As Excel writes them, with up to 17 digits.
    private static readonly string[] s_numbers =
        ["0", "1", "-1", "0.1", "0.30000000000000004", "123456789012345", "1E+300", "-2.2250738585072014E-308", "1.7976931348623157E+308", "3.3333333333333335E-5", "1048576", "2.5"];

    private static readonly string[] s_texts =
    [
        "plain", "", " leading and trailing ", "two\nlines", "tab\there", "<tag> & \"quotes\" 'too'", "Grüße aus Köln", "日本語", "😀 emoji 👩‍👩‍👧", "=1+1", "0443", "1.10", "TRUE", "#N/A",
        "2026-01-01", "e\u0301 and é", "_x005F_x0041_ and _x000D_", "nbsp\u00A0here", "\u202Bעברית\u202C",
    ];

    public static BookBuilder Values()
    {
        var book = new BookBuilder();
        book.Sheet("Numbers", cells =>
        {
            cells.Row(1).Text("number", StyleSheets.Bold).Text("logical", StyleSheets.Bold).Text("error", StyleSheets.Bold).Text("date", StyleSheets.Bold).Text("style only", StyleSheets.Bold);
            for (var i = 0; i < s_numbers.Length; i++)
            {
                cells.Row(i + 2).Number(s_numbers[i]);
                if (i < 2)
                {
                    cells.Value("b", i == 0 ? "1" : "0");
                }

                if (i < s_errors.Length)
                {
                    cells.At('C').Value("e", s_errors[i]);
                }

                cells.At('D').Number(new[] { 1, 59, 60, 61, 45292, 45292.75, 2958465 }[i % 7], i % 2 == 0 ? StyleSheets.Date : StyleSheets.DateAndTime).Blank(StyleSheets.Bold);
            }

            // Far from the others, up to the last cell of a sheet's first 26 columns.
            cells.Row(5000).At('Z').Number(5000);
            cells.Row(1_048_576).Number(1_048_576);
        });
        book.Sheet("Texts", cells =>
        {
            for (var i = 0; i < s_texts.Length; i++)
            {
                cells.Row(i + 1).Text(s_texts[i]).Text(s_texts[(i * 7) % s_texts.Length]);
            }

            cells.Row(30).Text(new string('x', 32_767));
            cells.Row(31).Rich("""<r><t xml:space="preserve">plain, </t></r><r><rPr><b/><sz val="11"/><color rgb="FFC00000"/><rFont val="Calibri"/><family val="2"/></rPr><t>bold red</t></r><r><rPr><vertAlign val="superscript"/><sz val="11"/><rFont val="Calibri"/><family val="2"/></rPr><t xml:space="preserve"> raised</t></r>""");
            cells.Row(32).Rich("""<t>東京</t><rPh sb="0" eb="2"><t>トウキョウ</t></rPh><phoneticPr fontId="0"/>""");
        });
        return book;
    }

    /// <summary>Texts in the cells themselves, and formulas with a text as their result.</summary>
    public static BookBuilder InlineStrings()
    {
        var book = new BookBuilder();
        book.Sheet("Inline", cells =>
        {
            for (var i = 0; i < s_texts.Length; i++)
            {
                cells.Row(i + 1).Inline(CellWriter.TextXml(s_texts[i])).Number(i);
            }

            cells.Row(30).Inline("""<r><t xml:space="preserve">one </t></r><r><rPr><i/><sz val="11"/><rFont val="Calibri"/></rPr><t>two</t></r>""");
            cells.Row(31).Formula("\"a\"&\"b\"", "ab", "str").Formula("REPT(\"x\",3)", "xxx", "str");
        });
        return book;
    }

    public static BookBuilder Formulas()
    {
        var book = new BookBuilder
        {
            Before = """<workbookPr defaultThemeVersion="124226"/><bookViews><workbookView xWindow="0" yWindow="0" windowWidth="24000" windowHeight="12000" activeTab="1"/></bookViews>""",
            After = """<definedNames><definedName name="_xlnm.Print_Area" localSheetId="1">Formulas!$A$1:$H$30</definedName><definedName name="_xlnm.Print_Titles" localSheetId="1">Formulas!$1:$1</definedName><definedName name="Hidden_name" hidden="1">Data!$A$2</definedName><definedName name="Local_rate" localSheetId="0">Data!$C$2</definedName><definedName name="Rate" comment="A constant">0.19</definedName><definedName name="Values">Data!$A$2:$A$11</definedName></definedNames><calcPr calcId="191029" iterate="1" iterateCount="50" iterateDelta="1E-4"/>""",
        };
        book.Sheet("Data", cells =>
        {
            cells.Row(1).Text("value", StyleSheets.Bold).Text("factor", StyleSheets.Bold).Text("rate", StyleSheets.Bold);
            for (var i = 1; i <= 10; i++)
            {
                cells.Row(i + 1).Number(i).Number(i * i);
                if (i == 1)
                {
                    cells.Number(0.07);
                }
            }
        });
        var chain = new List<string>();
        book.Sheet(
            "Formulas",
            cells => WriteFormulas(cells, chain),
            before: """<sheetViews><sheetView tabSelected="1" workbookViewId="0"/></sheetViews>""");
        book.Sheet("It's a sheet, too", cells => cells.Row(1).Text("target").Number(42));

        // Its content is known when the sheets are written, which is before it is.
        const string Part = "xl/calcChain.xml";
        book.Package.Part(Part, "application/vnd.openxmlformats-officedocument.spreadsheetml.calcChain+xml", writer =>
            writer.Write($"<calcChain xmlns=\"{BookBuilder.Main}\">{string.Concat(chain.Select((cell, i) => i == 0 ? $"<c r=\"{cell}\" i=\"2\" l=\"1\"/>" : $"<c r=\"{cell}\"/>"))}</calcChain>"));
        book.Package.Relate("xl/workbook.xml", BookBuilder.Rel + "/calcChain", Part);
        return book;
    }

    /// <summary>Formulas that spill, with the values they fill the cells with, and one that uses such a range.</summary>
    public static BookBuilder DynamicArrays()
    {
        const string Dynamic = " cm=\"1\"";
        string[] zones = ["wan", "dmz", "wan", "lan", "dmz", "vpn"];
        string[] sorted = ["dmz", "lan", "vpn", "wan"];
        double[] hits = [12, 0, 7, 3, 9, 1];
        var filtered = zones.Zip(hits).Where(r => r.Second > 2).ToList();
        var book = new BookBuilder();
        book.Sheet("Spills", cells =>
        {
            cells.Row(1).Text("zone", StyleSheets.Bold).Text("hits", StyleSheets.Bold).At('D').Text("sorted", StyleSheets.Bold).At('F').Text("filtered", StyleSheets.Bold).At('I').Text("sequence", StyleSheets.Bold).At('M').Text("sum", StyleSheets.Bold);
            for (var i = 0; i < zones.Length; i++)
            {
                cells.Row(i + 2).Text(zones[i]).Number(hits[i]).At('D');
                if (i == 0)
                {
                    cells.Formula("_xlfn._xlws.SORT(_xlfn.UNIQUE(A2:A7))", sorted[0], "str", " t=\"array\" ref=\"D2:D5\"", Dynamic);
                    cells.At('F').Formula("_xlfn._xlws.FILTER(A2:B7,B2:B7>2)", filtered[0].First, "str", " t=\"array\" ref=\"F2:G5\"", Dynamic).Number(filtered[0].Second);
                    cells.At('I').Formula("_xlfn.SEQUENCE(4,3)", "1", attributes: " t=\"array\" ref=\"I2:K5\"", cell: Dynamic).Number(2).Number(3);
                    cells.At('M').Formula("SUM(_xlfn.ANCHORARRAY(I2))", "78");
                }
                else if (i < 4)
                {
                    cells.Value("str", sorted[i]).At('F').Value("str", filtered[i].First).Number(filtered[i].Second);
                    cells.At('I').Number((i * 3) + 1).Number((i * 3) + 2).Number((i * 3) + 3);
                }

                if (i == 1)
                {
                    cells.At('M').Formula("_xlfn.LET(_xlpm.x,B2,_xlpm.x*2)", "24");
                }
            }
        });
        book.Attach("xl/metadata.xml", "sheetMetadata+xml", "sheetMetadata", DynamicMetadata);
        return book;
    }

    public static BookBuilder Date1904()
    {
        var book = new BookBuilder { Before = """<workbookPr date1904="1"/><bookViews><workbookView/></bookViews>""" };
        book.Sheet("Dates", cells =>
        {
            cells.Row(1).Text("from 1904", StyleSheets.Bold);
            for (var i = 0; i < 5; i++)
            {
                cells.Row(i + 2).Number(new[] { 0, 1, 366, 43830, 43830.5 }[i], StyleSheets.DateAndTime);
            }
        });
        return book;
    }

    private static void WriteFormulas(CellWriter cells, List<string> chain)
    {
        chain.Clear();
        cells.Row(1).Text("plain", StyleSheets.Bold).Text("shared", StyleSheets.Bold).Text("array", StyleSheets.Bold).Text("relative", StyleSheets.Bold).Text("names", StyleSheets.Bold);
        for (var row = 2; row <= 11; row++)
        {
            var value = row - 1;
            cells.Row(row);
            switch (row)
            {
                case 2: cells.Formula("SUM(Data!A2:A11)", "55"); break;
                case 3: cells.Formula("Data!A2&\" & \"&Data!B4", "1 & 9", "str"); break;
                case 4: cells.Formula("Data!A2<Data!A3", "1", "b"); break;
                case 5: cells.Formula("1/0", "#DIV/0!", "e"); break;
                case 6: cells.Formula("'It''s a sheet, too'!B1", "42"); break;
                case 7: cells.Formula("IF(Data!A2=1,\"\",0)", "", "str"); break;
                case 8: cells.Formula("SUM(Data!A:A,Data!2:2)", "57.07"); break;
                case 9: cells.Formula("COUNTIF(Data!A2:A11,\">=5\")", "6"); break;
                case 10: cells.Formula("SUM({1,2;3,4})", "10"); break;
                default: cells.Formula("LEN(\"a\"\"b\")", "3"); break;
            }

            // Relative and fixed parts, all of the same sheet: Excel does not open a file whose shared formula names another one (probed 2026-12-23).
            cells.Formula(row == 2 ? "$A$2*ROW(A1)" : string.Empty, Shown(value * 55), attributes: row == 2 ? " t=\"shared\" ref=\"B2:B11\" si=\"0\"" : " t=\"shared\" si=\"0\"");
            cells.At('C');
            if (row == 2)
            {
                cells.Formula("SUM(Data!A2:A11*Data!B2:B11)", "3025", attributes: " t=\"array\" ref=\"C2\"");
            }
            else if (row == 4)
            {
                cells.Formula("Data!A2:A4+10", "11", attributes: " t=\"array\" ref=\"C4:C6\"");
            }
            else if (row is 5 or 6)
            {
                cells.Number(row + 7);
            }

            if (row is 2 or 4)
            {
                chain.Add($"C{row}");
            }

            cells.At('D').Formula(row == 2 ? "$A$2+$B2+D$1" : string.Empty, "#VALUE!", "e", row == 2 ? " t=\"shared\" ref=\"D2:D11\" si=\"1\"" : " t=\"shared\" si=\"1\"");
            cells.At('E');
            if (row == 2)
            {
                cells.Formula("SUM(Values)*Rate", "10.45");
                chain.Add("E2");
            }

            chain.Add($"A{row}");
            chain.Add($"B{row}");
            chain.Add($"D{row}");
        }

        static string Shown(int value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
