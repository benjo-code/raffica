using System.Globalization;

namespace SheetsCorpus.Generate;

/// <summary>The firewall export as a file: its records, and a workbook with one formula that is shared by every row.</summary>
internal static class RuleBooks
{
    private const char ResultColumn = 'Q';

    private static readonly int[] s_widths = [12, 30, 9, 9, 12, 24, 12, 24, 14, 12, 10, 14, 10, 12, 12, 40, 12];

    /// <summary>The header and the rules, each with an empty field at its end as many exports have it.</summary>
    public static IEnumerable<IReadOnlyList<string>> Records(int rows)
    {
        yield return [.. RuleTable.Header, string.Empty];
        for (var i = 0; i < rows; i++)
        {
            yield return [.. RuleTable.Row(i), string.Empty];
        }
    }

    /// <summary>The records as a German Excel writes them: the hits with a comma.</summary>
    public static IEnumerable<IReadOnlyList<string>> GermanRecords(int rows) => Records(rows).Select((record, i) =>
    {
        var fields = record.ToArray();
        fields[RuleTable.Hits] = i == 0 ? fields[RuleTable.Hits] : fields[RuleTable.Hits].Replace('.', ',');
        return fields;
    });

    public static BookBuilder WithFormulas(int rows)
    {
        var last = (rows + 1).ToString(CultureInfo.InvariantCulture);
        var columns = string.Concat(s_widths.Select((width, i) => string.Create(CultureInfo.InvariantCulture, $"<col min=\"{i + 1}\" max=\"{i + 1}\" width=\"{width}\" customWidth=\"1\"/>")));
        var book = new BookBuilder();
        book.Sheet(
            "Rules",
            cells => WriteRules(cells, rows, last),
            before: $"""<dimension ref="A1:{ResultColumn}{last}"/><sheetViews><sheetView tabSelected="1" workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/><selection pane="bottomLeft" activeCell="A2" sqref="A2"/></sheetView></sheetViews><sheetFormatPr defaultRowHeight="15"/><cols>{columns}</cols>""",
            after: """<pageMargins left="0.7" right="0.7" top="0.75" bottom="0.75" header="0.3" footer="0.3"/>""");
        return book;
    }

    private static void WriteRules(CellWriter cells, int rows, string last)
    {
        cells.Row(1);
        foreach (var name in RuleTable.Header)
        {
            cells.Text(name, StyleSheets.Bold);
        }

        cells.Text("denied hits", StyleSheets.Bold);
        for (var i = 0; i < rows; i++)
        {
            var rule = RuleTable.Row(i);
            cells.Row(i + 2);
            for (var col = 0; col < rule.Length; col++)
            {
                if (rule[col].Length == 0)
                {
                    continue;
                }

                cells.At((char)('A' + col));
                _ = RuleTable.IsNumber(col, rule[col]) ? cells.Number(rule[col]) : cells.Text(rule[col]);
            }

            var hits = rule[3] == "deny" ? rule[RuleTable.Hits] : "0";
            cells.At(ResultColumn);
            _ = i == 0
                ? cells.Formula("IF(AND(D2=\"deny\",M2>0),M2,0)", hits, attributes: $" t=\"shared\" ref=\"{ResultColumn}2:{ResultColumn}{last}\" si=\"0\"")
                : cells.Formula(string.Empty, hits, attributes: " t=\"shared\" si=\"0\"");
        }
    }
}
