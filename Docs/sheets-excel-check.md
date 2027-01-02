# Raffica Sheets: the check of saved files in Excel

What CI cannot answer for milestone 5.1: whether **Microsoft Excel opens a workbook that Sheets saved**, with no repair, and shows the values it should. CI proves that a saved file holds the same workbook and that every part a save does not write keeps its bytes; it runs no Excel. These checks were run by script on the Windows PC on 2026-12-23 with **Excel 16.0 build 20625** (Microsoft 365, signed in, German, Windows 11), hidden, with macros off and links not updated. Nobody looked at a rendered sheet for them, and nothing was checked on a Mac. The later sections hold what milestone 5.2a asked Excel; its last one is a look at rendered sheets.

## Tools

- `tools/excel-open-check.ps1` opens a copy of each file with `CorruptLoad = xlNormalLoad`, so Excel repairs nothing on its own: a damaged file fails to open. It also fails a file that Excel calls repaired or wrote a repair log for. `-Expect` compares cells with `Range.Value2` after Excel has calculated, `-Baseline` compares the used range and every formula (`Formula2`) and value with a file of the same name; a cell Excel does not give fails the file. The exit code is the number of files that failed, 101 for bad arguments or while another Excel is open.
- `tools/excel-recalculate.ps1` lets Excel calculate each file in full and saves a copy with its results, by default to `artifacts/sheets-corpus/recalculated`. Each file gets an Excel of its own: one that had a file with iterative calculation open wrote `iterate="1"` into the next one too. A copy names the user of Excel in its properties, so none is committed.
- `sheets-corpus calculate --in <file> --expect <copy>` calculates the file with the engine and compares every cell with the copy, numbers bit by bit. Volatile cells and what reads them are left out; a cell that has no result of the engine (its formula is refused, or it reads such a cell) is compared as it is, counted and marked, and a sheet with a formula that cannot be read is named. "0 differences" says something only about the others.
- `tools/excel-make-specimens.ps1` makes the corpus files `excel-formulas`, `excel-formats` and `excel-arrays`.
- `sheets-corpus run --keep <dir>` leaves both saved forms of every workbook of the corpus: `plain/` (nothing changed, so nothing is written anew) and `rewritten/` (every sheet, the styles and the workbook part written from the model, `RewriteAll`).
- `sheets-corpus edit` makes one change through the library; its sheets count from 0. `--insert-rows` and `--delete-rows` move everything that belongs to the rows. With `--calculate` the engine calculates what the change reaches before the save.

`$corpus` below stands for `dotnet run --project bench/sheets-corpus -c Release --`.

## Every workbook of the corpus

```
$corpus run --root testdata/sheets-corpus --keep artifacts/sheets-corpus/kept
pwsh tools/excel-open-check.ps1 artifacts/sheets-corpus/kept/plain/*.xls?
pwsh tools/excel-open-check.ps1 artifacts/sheets-corpus/kept/rewritten/*.xls? -Baseline artifacts/sheets-corpus/kept/plain
```

| Files | Result |
|---|---|
| 43 saved plain (the corpus without its 3 CSV files) | all open without repair, `failed: 0` |
| the same 43 saved with `RewriteAll` | all open without repair, `failed: 0`; Excel finds the same used ranges, formulas and values as in the plain ones: 79,085 formulas and values read and compared, one cell by its value only (below) |

Again on 2026-12-28, after the change of the writer below ("The engine and Excel"): 44 files (with `generated-unsupported`), both forms `failed: 0`, 79,135 formulas and values equal.

`generated-values` has a text of 32,767 characters, the longest a cell can hold (`A30` of the second sheet). Excel gives no `Formula2` for it, nor for its whole range, so that range is read row by row and this cell is compared by `HasFormula` (no) and its whole `Value2`. For a text a little over 8,192 characters `Formula2` is cut off without an error; `Value2` is not. The first run recorded 79,023: the script then took the missing table of that range (64 cells) for equal on both sides. Read properly, nothing differs.

The baseline compares formulas and values only. Formats, rules, tables, charts and pivot tables are covered by "opens without repair" here and by the comparison of the model in CI.

## What the check itself is proven to find

| Forced | Result |
|---|---|
| a damaged file (the control with the old calculation chain, below) | fails: Excel refuses to open it |
| a cell with another value, also the one with the long text; a wrong expected value | fails at that cell |
| a property that Excel does not give (a changed copy of the script) | fails: "cannot be read" |
| a failed search for the filled cells of a large sheet (a changed copy of the script) | fails: the cells found must be as many as `COUNTA` counts |

**Not proven:** the branch for a file that Excel opened and says it repaired (its name, its title or a repair log). With `xlNormalLoad` the damaged file was refused, and no file here made Excel take that branch.

## The calculation chain

`xl/calcChain.xml` lists the cells with a formula. A save that changed a value or a formula leaves the part out; Excel builds it again.

| File | Command | Result in Excel |
|---|---|---|
| `excel-formulas`, a plain formula replaced by its result | `$corpus edit --in <in> --out <out> --clear-formula 0!D2` | opens without repair; `Data!D2=2`, `D12=770` |
| the same with the master of a shared formula | `... --clear-formula 0!D3` | opens without repair; the followers keep their formula: `Data!D4=18`, `D11=200`, `D12=770` |
| **control:** the first one with the old chain left in | `... --clear-formula 0!D2 --keep-calc-chain` | **Excel does not open it** (error 0x800A03EC), as expected |

So a chain that names a cell without a formula is damage for Excel, and the check finds such damage.

## An input changed, with results that depend on it

Sheets calculates nothing in 5.1: the file still holds the old results, and `fullCalcOnLoad="1"` asks Excel for new ones.

| File and change | Expected in Excel | Result |
|---|---|---|
| `excel-formulas`, not changed | `Data!D2=2`, `D12=770`, `F2=770`; `Summary!B1=770`, `B2=low`, `B3=FALSE`, `B6=#N/A`, `B7=#DIV/0!`, `B8=Total: 770` | ok |
| `excel-formulas`, `--set 0!B2=100` | `Data!D2=100`, `E2=200` (array formula), `F2=868` (array formula), `D12=868`; `Summary!B1=868`, `B2=high`, `B3=TRUE`, `B8=Total: 868` | ok |
| **control:** the same file with the old result expected | `Summary!B1=770` | fails, as expected |
| **control:** the same file with the unchanged one as its baseline | | fails at the changed cell, as expected |
| `excel-arrays`, `--set 0!E2=7` (the length of a `SEQUENCE`) | the spill grows by two rows: `Spill!J8=7`, `L2=28` (sum of the spill); `A5=K12`, `F4=none`, `H4=South` | ok |
| `excel-arrays`, `--set 0!C4=31` | `Spill!C2=31` (inside a `FILTER` spill), `J6=5` | ok |
| `excel-formats`, `--set 0!C4=11.5` | `Report!I7=127` (over a name of the sheet), `I8=12065` (over a constant name), `C16=127` (total row of a table) | ok |

**When Excel keeps an old result.** The file with `B2=100` was changed by hand (a script that was thrown away edited `xl/workbook.xml`; no command of the repository makes these files) to see which of the two safeguards matters:

| `fullCalcOnLoad="1"` | `<fileVersion appName="xl" ...>` | `Summary!B1` in Excel |
|---|---|---|
| yes | no (what Sheets writes) | 868, calculated |
| yes | yes | 868, calculated |
| no | no | 868, calculated |
| no | yes | **770, the old result** |

Excel trusts the results of a file that says Excel wrote it. Either safeguard alone is enough, and Sheets has both: it writes the flag and never the `fileVersion`. (Spike 4 saw a file with `appName="xl"` recalculated as well; its other attributes were not the same, and why the two differ was not looked into.)

## A workbook of 1,000,000 rows

`formulas-1m.xlsx` (17 columns, one shared formula over all rows) is not in the corpus and never committed.

```
$corpus generate --out artifacts/sheets-corpus --large
$corpus add artifacts/sheets-corpus/formulas-1m.xlsx --root artifacts/sheets-corpus/large-root --id formulas-1m --source generated --license GPL-3.0-or-later --license-file LICENSE
$corpus run --root artifacts/sheets-corpus/large-root --keep artifacts/sheets-corpus/large-kept
$corpus edit --in artifacts/sheets-corpus/formulas-1m.xlsx --out artifacts/sheets-corpus/large-kept/edited.xlsx --set 0!M1000000=7
```

| File | Expected in Excel | Result |
|---|---|---|
| as generated, saved plain, saved with `RewriteAll` | `Rules!Q5=838824.75`, `Q1000000=392830`, `Q1000001=0`, `J1000001=25` | all three open without repair and hold the values (61 s for the three) |
| saved after the change of `M1000000` to 7 | `Rules!M1000000=7`, `Q1000000=7`; `Q5=838824.75`, `J1000001=25` | opens without repair, calculated (23 s) |

These cells were looked at, not all 17,000,000.

## The files made with Excel

```
pwsh tools/excel-make-specimens.ps1 -Out C:\Users\Public\raffica-specimens
```

- An Excel that is signed in writes the name of the account into `docProps/core.xml` as the one who saved last, even when `Application.UserName` is something else: the first files the script made held it, and the script's own search refused them. The script therefore also sets `RemovePersonalInformation`. The author and the last author in the files are **empty** (not "Raffica"), `workbookPr` has `filterPrivacy="1"`, and Excel does not write the folder into `xl/workbook.xml`.
- Every part of the three files was searched for the user name of Office and its words, the name of the Windows user, the name of the computer, a user folder and an e-mail address: nothing was found. The script keeps a file only after this search; what it finds or what an aborted run leaves is deleted, and it does not start when Excel gives no user name (each tried with a changed copy). The user name of Office was put back; the entries `UserInfo` of Office in the registry are the same as before.
- The file properties hold headings in German ("Arbeitsblätter", "Benannte Bereiche"), and the total row of the table has the label "Ergebnis" in the table part: the language of this Excel.

## Colour rules

Asked on 2026-12-24 (Excel 16.0 build 20625, German) through `Range.DisplayFormat` of made-up files; the cases are in `testdata/sheets-rules`.

- **Rules about texts, blanks and errors go by their formula alone.** The type and the `text` attribute do not matter, and without a formula the rule colours nothing. The formula is written for the first cell of the smallest range around all ranges of `sqref`, not for the first range. `timePeriod` is the other way round: the attribute counts and the formula does not.
- `SEARCH` knows `*`, `?` and `~`, takes no notice of a `~` in front of any other character and finds nothing in an empty cell. `notContainsText` colours errors and empty cells, and `notContainsBlanks` colours errors too, although its formula gives an error there. A number is searched in the form a formula gives it: 15 digits, plain up to 20 characters, else with an exponent.
- `cellIs`: an empty cell counts as 0, `""` or `FALSE`, whatever the operand is; number < text < logical value; an error never matches, not even `notEqual`; `between` takes its operands in either order. Numbers are compared with 15 digits (0.1+0.2 equals 0.3). Texts are equal without regard to case, and ß = ss, æ = ae, œ = oe, the ligature fi = fi, and a soft hyphen does not count. In the order of texts a hyphen or apostrophe counts only when nothing else differs.
- `duplicateValues` and `uniqueValues` count as `COUNTIF`: the text `1`, `01`, `50%`, `1E3` or a date equals its number, a text with `*` or `?` counts all texts it stands for (up to 255 characters), an empty text counts the empty cells too. Empty cells are neither.
- `top10`: ties are all coloured, a rank below 1 colours all numbers, a percentage is rounded down and takes at least one. Texts, logical values and errors do not count.
- `aboveAverage`: the deviation is that of the whole population and its limit is inside; an error in the range is left out of an average, but a rule with `stdDev` then colours nothing.
- Weeks begin on Sunday, whatever the regional settings.
- Between rules: the lower priority number wins for each property (each edge of a border and bold, italic, colour each on their own; `<b val="0"/>` counts as said), equal priorities go by the order of the file, and `stopIfTrue` ends the list also for a rule without a format.
- A `<fill/>` without a pattern in a `dxf` leaves the fill of the cell.

### Colour scales, data bars and icon sets

Asked on 2026-12-24 in the same Excel: colours through `Range.DisplayFormat`, bars and icons in the PDF Excel exports. The cases are in `scales.jsonl` and `bars.jsonl` of `testdata/sheets-rules`, those of the icons in `ScaleRuleTests`.

- Only numbers are coloured or decorated and only they count for the thresholds; texts, logical values, empty cells and errors are left out and disturb nothing. `percent` is `min + (max - min) * p / 100` in this order and may lie outside 0 to 100, `percentile` is `PERCENTILE.INC` and outside of 0 to 100 the rule shows nothing. `num` and `formula` take a constant with or without `=`.
- **Colour scale:** the thresholds are put in order, their colours are not. From the last threshold on it is the last colour, up to the first one the first, so equal thresholds show the last colour. Each channel changes by the whole part of its change, nothing is rounded; `gte` does not matter.
- **Data bar without the extension** (as Excel 2007 wrote it): from 10 to 90 percent of the cell unless `minLength` and `maxLength` say otherwise, always from the left, negative numbers too; the thresholds may be the other way round, then the lowest number has the longest bar; equal thresholds give half of the range.
- **Data bar with the extension** (as Excel writes it since 2010): from 0 to 100 percent, with an axis where 0 is and negative numbers to the left of it; the axis is at the edge when all numbers have one sign. Its automatic ends include 0: 10, 20, 50, 90 give 11, 22, 56 and 100 percent from the left, -5, -3, -1 give 100, 60 and 20 percent from the right, two equal numbers full bars and zeros none.
  - `min` and `max` in the main part stand for the automatic ends and for "lowest value" and "highest value" alike, and only the `x14` part, **which Sheets does not read**, tells them apart. Sheets takes them for automatic and draws negative bars in red (`FF0000`), the colour Excel's own presets write.
  - So a bar with settings of its own can differ: another negative colour, "lowest value" (10, 20, 50, 90 give 0, 13, 50 and 100 percent), another place of the axis or none, a minimum or maximum length, right to left, a border. A bar that a macro makes with `AddDatabar` and leaves as it is belongs here: Excel writes "lowest value", no axis and one colour for all. With automatic ends set by a macro the negative colour is that of the bar until the macro names another. Red could not be probed through automation, which cannot press the preset buttons; a file that names it was drawn in red.
- **Icon set:** the icon is that of the last threshold that is reached, whatever their order, compared with every digit (`0.3` does not reach `0.30000000000000004`); a number that has not reached the first threshold has none. Without a name the set is `3TrafficLights1`, and an unknown name shows that one too (Sheets skips it).
- Of several bars the first one shows, and so of icon sets and scales; a bar, an icon and a fill show together. `showValue` of the first bar or icon set decides about the value, also where its icon does not show.
- `stopIfTrue` holds for all three, on the numbers only. (`DisplayFormat` says otherwise for a colour scale; the picture counts.) `dxfId` is ignored.

### Rules with a formula (5.3c)

Asked on 2026-12-30 (Excel 16.0 build 20625, German) with `pwsh tools/excel-rule-probe.ps1`, which writes `testdata/sheets-rules/formulas.jsonl` (256 rules); `FormulaRuleTests.EveryProbedFormulaRuleEqualsExcel` compares each one that Sheets can calculate.

- The formula is written for the first cell of the smallest range around all ranges, and its references move with each cell. One that would leave the sheet goes on at the other end: `A1048576` in the formula of row 1 is `A1` in row 2. A leading `=` and spaces do not matter.
- It is calculated as an array formula whose first value counts. A cell is coloured for `TRUE` and for a number other than 0. An error, an empty cell and a text do not colour it, except the text of the logical word in the language of Excel: here `B1&""` coloured where B1 is `TRUE`, and the literal `"TRUE"` did not. **Sheets takes `TRUE` for that word**, as everywhere (5.3a); the test leaves out the case with the literal.
- Other sheets and names can be read, relative names too. An unknown name is an error: it colours nothing by itself, and `ISERROR` of it does.
- `cellIs` with a formula: the operand moves with each cell, an empty one counts as 0, and one that is an error never matches, not even `notEqual` and `notBetween`. `between` takes its operands in either order.
- Excel refuses a rule with an array constant.
- 14 of the cases use functions that Sheets does not have (`LARGE`, `SUMPRODUCT`, `WEEKDAY` and others). Such a rule colours nothing and is counted in the note about rules that are left out.

## The status bar

Asked on 2026-12-24 (Excel 16.0 build 20625, German): a throwaway script made the workbooks through COM, selected the cells in a visible Excel and read average, count and sum from the status bar through UI Automation. Column A holds a heading in row 1 and 1, 2, 4, 8, 16, 32 below it; columns B and C hold 100 and 10,000 times as much. The cases are in `SelectionStatsTests`.

| Selected | Average | Count | Sum |
| --- | --- | --- | --- |
| `A1:A7` | 10.5 | 7 | 63 |
| `A2:A5` and `A4:A7` (joined by `Union`) | 10.5 | 6 | 63 |
| `A1:A7` or the whole column, row 4 (the 4) hidden by hand | 11.8 | 6 | 59 |
| `A1:A7`, row 4 with the height 0 | 11.8 | 6 | 59 |
| `A1:A7`, row 4 filtered out | 11.8 | 6 | 59 |
| `A2:C7`, column B hidden | 35,353.5 | 18 | 636,363 |
| `A1:A7`, `#N/A` in A4 | not shown | 7 | not shown |
| `A1:A7`, `#N/A` in A4, row 4 hidden by hand or filtered out | 11.8 | 6 | 59 |
| `A2:C7`, `#DIV/0!` in B4, column B hidden | not shown | 18 | not shown |
| `TRUE`, the text `2`, 4, 8, 16, 32 | 15 | 6 | 60 |

- **Hidden rows do not count, however they were hidden; hidden columns do.** `SelectionStats.Of` does the same.
- **One error takes sum and average away** and leaves the count, unless its row is hidden. `SelectionStats.Errors` says it to the status bar.
- Not asked: numerical count, minimum and maximum, which this Excel does not show and whose setting was left alone, and ranges that overlap by clicking with Ctrl.

## The formula bar and the figures

Asked on 2026-12-25 (Excel 16.0 build 20625, German) with two throwaway scripts: they put values and formats into a visible Excel through COM, went to each cell and read the formula bar and the status bar through UI Automation. The cases are in `EditTextTests` and `StatusTests`.

**The formula bar** (`NumberFormat.EditText`):

| Value | Format | Formula bar |
| --- | --- | --- |
| 123456789012345 | General | `123456789012345` |
| 1234567890123456789 | General | `1234567890123460000` |
| 1E+20 | General | `100000000000000000000` |
| 1E+21 | General, `0.00` | `1E+21` |
| 1E-10 | General | `0,0000000001` |
| 1.23456789012345E-09 | General | `1,23456789012345E-09` |
| 1.5E-19 | General | `1,5E-19` |
| 1234.5 | `#,##0.00` | `1234,5` |
| 12345 | `0.00E+00` | `12345` |
| 0.123456789 | `0%` | `12,3456789%` |
| 45000 | `yyyy-mm-dd` | `15.03.2023` |
| 45000 | `yyyy-mm-dd hh:mm` | `15.03.2023  00:00:00` |
| 45000.25 | `yyyy-mm-dd` | `15.03.2023  06:00:00` |
| 0 | `yyyy-mm-dd` | `00.01.1900` |
| 60 | `yyyy-mm-dd` | `29.02.1900` |
| -1 | `yyyy-mm-dd` | `-1` |
| 0.5 | `hh:mm` | `12:00:00` |
| 1.5 | `hh:mm`, `[h]:mm` | `01.01.1900  12:00:00` |
| 45000.999999 | `yyyy-mm-dd hh:mm` | `15.03.2023  00:00:00` |
| 0, counted from 1904 | `yyyy-mm-dd` | `01.01.1904` |
| 0.5, counted from 1904 | `yyyy-mm-dd` | `01.01.1904  12:00:00` |
| 0.5, counted from 1904 | `hh:mm` | `12:00:00` |
| 1.5, counted from 1904 | `hh:mm` | `02.01.1904  12:00:00` |

- **Fifteen digits, plain up to 21 characters,** scientific beyond.
- **The time stands there when the value or the format has one, the date when the value has a day or the format shows one,** both with the seconds, in the form of the system and with two spaces between them.

**The status bar** (`NumberFormat.FigureText`), numbers selected in a column of one format:

| Format | Average | Sum |
| --- | --- | --- |
| `yyyy-mm-dd` | 2023-03-17 | 2392-11-05 |
| `0%` | 31% | 125% |
| `#,##0.00 "EUR"` | 3.086,25 EUR | 12.345,00 EUR |
| General | 3086419,728 | 12345678,91 |
| `0.0` | 833,3 | 3333,3 |
| `[h]:mm` | 18:00:00 | 72:00:00 |
| `hh:mm` | 18:00:00 | 36:00:00 |
| `[h]` | 48:00:00 | 96:00:00 |
| `mm:ss` | 0:21:36 | 0:43:12 |
| `@` | 1,875 | 3,75 |
| `0.0,` | 17,9 | 35,8 |
| `# ?/?` | ` 3/8` | ` 3/4` |
| `0.00E+00` | 6,17E+03 | 1,23E+04 |
| `0.00;(0.00)`, -100 and -23 | (61,50) | (123,00) |
| `0.00;[Red]-0.00`, -100 and -23 | -61,50 | -123,00 |
| `0.00;[Red]0.00`, -100 and -23 | 61,50 | 123,00 |
| `0;0` and `#,##0;[Red]#,##0`, -100 and -23 | 62 | 123 |
| `yyyy-mm-dd`, -100 and -23 | not shown | not shown |
| `0;;`, negative numbers, and `;;;` | not shown | not shown |
| `"x"` | x | x |
| `yyyy-mm-dd` and `0%`, the input in a date | 1961-08-08 | 2392-11-06 |
| `yyyy-mm-dd` and `0%`, the input in a percentage | 2250141% | 18001125% |

- **The figures have the number format of the cell that has the input.** With General there are no separators between the thousands, and the number has the digits of a cell in a wide column.
- **A format with a time and without a day gives every figure as `[h]:mm:ss`,** so a sum of times goes on beyond a day.
- **A cell without a value counts with its own format, or that of its column;** a heading with the format General gives General.
- **Texts have a count alone, one cell and empty cells have nothing.**

Different in Raffica Sheets:

- 45000.999999 is `16.03.2023  00:00:00`. Excel rounds the clock up to midnight and leaves the day, so its bar is a day too early.
- A line break in a text is a space. Excel's bar shows a second line, which UI Automation reads as nothing (`a`, line break, `b` as `ab`).
- Logical values and errors have the words of the grid, which are English (`TRUE`, `#N/A`); the German Excel shows `WAHR` and `#NV` in cell and bar.
- **A negative figure keeps its sign.** Under `0.00;[Red]0.00` the sum of -100 and -23 is `-123,00`, where Excel shows `123,00`: a cell says it with its colour, a figure has none. Raffica Sheets puts a minus sign in front unless the section for negative numbers has a word that the one for positive numbers lacks: `€ #,##0;[Red]#,##0` gives `-123`, `(123,00)` and `123 EUR` (`0;0 "EUR"`) stay. A figure that is rounded to zero has no sign.
- A figure that the format does not show (a negative date, `0;;`, `;;;`) or that would be a word alone (`"x"`) is written as General, which says more than nothing.
- A figure has no space in front of it, where Excel leaves the room of the format (` 3/8`), and no control characters or marks of direction from the words of its format.

Not asked: least and greatest, which this Excel does not show.

## The grid's look (5.2a)

Compared by eye on 2026-12-24 (Excel 16.0 build 20625, German, 96 dpi, dark theme around white cells; Claude looked, no person did): pictures of the Excel window beside `dotnet run --project bench/sheets-bench -c Release -- render --file <xlsx> --out <png> --sheet <n> --scale 1`, every sheet of four corpus files.

In all four the places of columns and rows, cut and overflowing texts, `####`, merges, frozen panes and colour scales agree to the pixel or nearly so. The headers, the look of the selection and the weight of the text are our own (light text on a dark fill looks bolder than in Excel), and texts and marks follow the culture of the caller, here English.

| File | The same | Differs |
|---|---|---|
| `excel-formats` | sizes, the hidden column, the merge, colours of the scale, number formats, the border of the note | The table has no built-in style (header fill, bands, bold total) and no filter buttons. A formula rule (bold, yellow) is not applied, only counted. The data bar is one colour from zero, with red negatives; Excel draws a gradient from "lowest value", which stands only in the `x14` part. Icons are about 13 pixels without an outline, in Excel 16 with one. Aptos Narrow is shown in Carlito when it is not installed. |
| `generated-styles` | fonts, fills, colours, thin and double borders, number formats, indents | A gradient fill shows its first colour, a pattern one mixed colour. Text turned by 45 degrees or stacked is drawn flat, the slanted and the diagonal borders are missing, a double underline is a single one, superscript is not smaller. No outline symbols. **Rows without a height in the file get their height from their content in Excel, here the default height.** Sheet `Split`: Excel shows it from right to left, as page breaks and with formulas instead of values; none of these views exists here. Fixed: the two bugs below marked with 1 and 2. |
| `generated-rules` | everything looked at (column P, texts with line breaks, was not) | the green error triangles |
| `generated-conditions` | colour scales, lengths of the bars, choice of the icons, text rules, duplicates, average rules | The formula rule, the gradient of the bars and the icons as above; no filter buttons. Columns are 64 pixels wide, in this Excel 80: the file has no `sheetFormatPr`, and German Excel takes 10 characters as the width then, not the 8 of ECMA-376. |

### What Excel does, asked with made-up files

1. **Two borders on one edge:** only the stronger one shows, never both. From weak to strong: `hair`, `dashDotDot`, `dashDot`, `dotted`, `dashed`, `thin`, `mediumDashDotDot`, `slantDashDot`, `mediumDashDot`, `mediumDashed`, `medium`, `thick`, `double`. Of two equal styles the one of the lower or right cell shows. All 169 pairs, across and down. *Was a bug (both were painted over each other), fixed:* `OfTwoBorderStylesOnOneEdgeOnlyTheStrongerShows`.
2. **A number with a code for texts only** (`@`, `"x"@`) stands at the left; with `0;0;0;@` it stands at the right. Logical values and errors stay in the middle. *Was a bug, fixed:* `ANumberWithATextFormatStandsAtTheLeft`.
3. **A wrapped text higher than its cell:** the cell takes the lines, from the first one on, that begin inside it, and then aligns these: at the bottom (the default) the first line is cut at the top, in the middle both ends are cut, at the top the last one. Of a long text the end never shows. *Was a bug (always the start), fixed:* `ACellTakesTheLinesThatBeginInsideItAndAlignsThose`.
4. **Wrapped lines** stand a whole number of pixels apart, `p`, and a cell of `h` pixels takes the lines that begin above its last pixel row: the third shows from `2p + 1` on. Read from pictures of 9 fonts in 8, 10, 11, 12 and 14 points with a colour for each line, in rows of 14 to 57 pixels. `p` is 20 for Calibri 11, 19 for Arial 11, 22 for Segoe UI 11, 17 for Arial 10. It is **the size in pixels + the descent + 1 + twice what the ascent is more than the size**, with the ascent and descent that Windows (GDI `TEXTMETRIC`) gives for that size: right for 208 of 216 fonts, sizes from 6 to 36 points and bold or italic faces, asked through the height of a fitted row. The other eight are 7 points of six fonts, and Segoe UI in 6 and 36 points. `ExcelLinePitch` has the values of these fonts in a table (the eight as Excel has them); other fonts go by their outlines and can be a pixel off, and so can a cut text in them have a line too many or too few. Not probed: zoom other than 100 percent (Sheets scales `p`), and Aptos, which is not installed here. *Before, the lines stood 1 and then 1.125 heights of the font apart, which gave Arial, Segoe UI and Times New Roman a line too many:* `ACutWrappedTextHasAsManyLinesAsInExcel`, `WrappedLinesStandAsFarApartAsInExcel`.
5. **A text that runs over its neighbours hides the borders it crosses.** Seen beside the first question; Sheets draws them through the text. Not fixed.
6. `distributed` from top to bottom begins with the first line when there is no room; Sheets centres the lines. Not fixed.

### Panes frozen while the sheet is scrolled

Asked on 2026-12-25 (the same Excel, by script): three workbooks scrolled to `C5`, then rows, columns or both frozen, saved and opened again.

| Frozen | What Excel writes | What Excel shows after opening |
|---|---|---|
| 1 row | `sheetView topLeftCell="C5"`, `pane ySplit="1" topLeftCell="A6" state="frozenSplit"` | Row 5 frozen, the first scrolling row is 6, the first column C (panes `C5:Z5` and `C6:Z41`). Columns A and B can be scrolled to. |
| 1 column | `sheetView topLeftCell="C5"`, `pane xSplit="1" topLeftCell="D1" state="frozenSplit"` | Column C frozen, the first scrolling column is D, the first row 5 (panes `C5:C41` and `D5:Z41`). Rows 1 to 4 can be scrolled to. |
| 2 rows and 2 columns | `sheetView topLeftCell="C5"`, `pane xSplit="2" ySplit="2" topLeftCell="E7" state="frozenSplit"` | Panes `C5:D6`, `E5:Z6`, `C7:D41` and `E7:Z41`. Asked for row 1 and column 1 it stays at row 7 and column E. |

So in a direction with frozen cells the `topLeftCell` of the view is the first frozen one, and what is before it is out of reach; the one of the pane is where the rest was scrolled to. **In a direction without frozen cells the pane's does not count: the view's says where it was scrolled to**, and all of it can be reached. *Was a bug (the pane's was taken for both), fixed:* `ADirectionWithoutASplitStartsWhereTheViewDoes`. The active pane has a `selection` without an `activeCell` in all three files, and Excel then has `A1` active. Not probed: a pane without a `topLeftCell`. In a direction with frozen cells Sheets takes the first cell behind them; in a direction without them the view's `topLeftCell` counts here too, and without one the first row or column.

### Headers beside merged cells

Asked on 2026-12-25 (Excel 16.0 build 20625) with real mouse and keys, on a sheet with the merges `B2:D2` and `F5:F7`:

| Input | Selection | Active cell |
|---|---|---|
| click header D | D:D | D1 |
| click header D, then Shift+Right | B:E | D1 |
| click header C | C:C | C1 |
| click header C, then Shift+Left | A:D | C1 |
| click header B | B:B | B1 |
| drag header D to E | D:E | D1 |
| drag header A to B | A:B | A1 |
| click D, Shift+click E | D:E | D1 |
| click E, Ctrl+click C | E:E and C:C | C1 |
| click row header 6 | 6:6 | A6 |
| drag row header 6 to 8 | 6:8 | A6 |
| click D9, Ctrl+Space | B:D | D9 |
| D9, Ctrl+Space, then Shift+Right | B:E | D9 |
| click A6, Shift+Space | 5:7 | A6 |

**The pointer on a header takes exactly the lines it was on; the keys take in whole merges,** also when they go on from a header. *Was a bug (the pointer took them in too), fixed:* `HeadersBesideMergesAreTakenAsInExcel`. Not asked: where Enter and Tab go in a line that cuts a merge. In Sheets the part of the merge inside the selection has one turn, in its first cell (`EnterAndTabStayInALineThatCutsAMerge`).

## The engine (5.3a)

### The engine and Excel

Run on 2026-12-28 on the Windows PC (Excel 16.0 build 20625, German). `formulas-50k.xlsx` (written by `generate --large`, never committed) has 50,000 rules, ten formulas for each (`XLOOKUP`, `VLOOKUP`, `INDEX` with `MATCH`, text functions, a running sum, `XMATCH`), a chain of 10,000 cells, `COUNTIFS` and `SUMIFS` over all rules, eight volatile formulas and six spills.

```
$corpus generate --large --out artifacts/sheets-corpus/large
pwsh tools/excel-recalculate.ps1 artifacts/sheets-corpus/large/formulas-50k.xlsx
$corpus calculate --in artifacts/sheets-corpus/large/formulas-50k.xlsx --expect artifacts/sheets-corpus/recalculated/formulas-50k.xlsx
```

| File | Formulas | Not calculated by Sheets | Volatile, left out | Differences |
|---|---|---|---|---|
| `formulas-50k` | 510,225 | 0 | 8 | **0** |
| `formulas-1m` | 1,000,000 | 0 | 0 | **0** |
| `generated-formulas` | 33 | 0 | 0 | **0** |
| `generated-rules` | 400 | 0 | 0 | **0** |
| `generated-dynamic-arrays` | 5 | 0 | 0 | **0** |
| `generated-inline-strings` | 2 | 0 | 0 | **0** |
| `generated-objects` | 5 | 5 (structured references) | 0 | **0**, stored values |
| `generated-unsupported` | 5 | 4 (`MEDIAN` and the formula that reads it, another workbook, a structured reference) | 0 | **0**, stored values |

These are all generated workbooks with formulas. **That Excel really calculated:** the same files (but `formulas-1m` and `generated-unsupported`) with every stored result set to 0 (a script that was thrown away) gave the same results in Excel, 0 differences again. **Control:** the engine against `formulas-50k` with the zeros finds 504,902 differences; the others are 0 anyway.

Files that `edit --calculate` wrote, opened with `tools/excel-open-check.ps1`. "Of Excel" is a file that Excel had saved before: it says so in `fileVersion`, so Excel shows the results of Sheets and calculates nothing when the file does not ask for it.

| File and change | `fullCalcOnLoad` | Expected in Excel | Result |
|---|---|---|---|
| `generated-formulas`, as it is and of Excel, `--set 0!A2=2` | no | `Formulas!A2=56`, `A8=59.07`, `E2=10.64`, `C4=12` (array), `B11=560` (shared) | no repair, ok |
| `generated-unsupported`, as it is and of Excel, `--set 0!A1=9` | yes | `Data!B1=4` (`MEDIAN`, 3 in the file), `B2=8` (reads it, 6 in the file), `B3=7`, `B4=60`, `B5=20` | no repair, Excel calculated them |
| a workbook of Excel with `MEDIAN(A1:A5)`, `--set 0!A1=9`, and that file again with `--set 0!E1=1` | yes, both times | `Data!B1=9`, `C1=18` | no repair, ok (**fixed**, below) |
| `generated-dynamic-arrays`, `--set 0!D6=1`, then `--set 0!A2=5`: a spill without room | yes | `Spills!D2=#SPILL!`, `D6=1` | no repair, ok |
| `generated-dynamic-arrays`, as it is and of Excel, `--set 0!B3=50`: a spill of texts that grows | no | `Spills!F6=dmz`, `G6=9`, `D3=lan` | no repair, ok (**fixed**, below) |
| array formulas of the older kind that give texts, empty texts, errors and logical values, `--set 0!B1=5`, as they are (texts) and of Excel (all) | no | each value of Sheets | no repair, ok (**fixed**, below) |

What this found in Sheets, both fixed with a test:

- **A text that an array fills in has to be `t="str"`.** Written as `t="s"` or `t="inlineStr"` the file opens without repair, but in a file of Excel that asks for no calculation Excel shows `#VALUE!` in that cell. Any other file is calculated when it opens, which hides it. An "opens without repair" alone does not find this: expect a value of an array, in a file of Excel. The text cells of a data table are written as `str` too; that was not tried in Excel.
- **An old value stayed "current" after a save.** A formula that Sheets cannot calculate and that is out of date sets `fullCalcOnLoad`. When that file was opened again, its stored value counted as good, so the next save took the flag away and the old value was left. In a file that asks for a calculation such a formula and its readers are stale now, and the flag stays.

**When Excel calculates a file it opens.** Asked with a file of Excel (`fileVersion`, `calcId` of this Excel) whose stored results were changed by hand to wrong ones, each opened in an Excel of its own:

| `calcPr` | Excel shows |
|---|---|
| nothing, `calcCompleted="1"` | the old results |
| `calcCompleted="0"` (also `false`, and with `calcOnSave="0"`) | **the old results**: Excel takes no notice of it, and neither does Sheets |
| `fullCalcOnLoad="1"` | new results |
| `forceFullCalc="1"` | **new results, at every open**; Sheets treats it as `fullCalcOnLoad` since this check (`AFileIsCalculatedWhenItIsOpenedWhereExcelDoesSo`) |
| `calcMode="manual"`, alone or with `calcCompleted="0"` | the old results |
| `calcMode="manual"` with `fullCalcOnLoad="1"` or `forceFullCalc="1"` | the old results, with a calculation pending |

### Cycles, order and coercion

Asked on 2026-12-27 for the plan of the engine.

- **A cycle is what a formula really reads:** `A1 =IF(TRUE,1,A1)` is 1 and no circular reference. The value Excel shows in a cell of a real cycle is 0 or the last one, depending on what it calculated before; Raffica Sheets gives 0 and marks the cell.
- **Comparison:** numbers come before texts and texts before logical values; numbers are compared with 15 digits (0.1+0.2 equals 0.3).
- **Order of texts** (each is smaller than the next named): `a` < `B`, `ä` < `b`, `ä` < `z`, `ab` < `a-b`, `_` < `0`, `a b` < `ab`, `10` < `9`. `ß` equals `SS`; `é` does not equal `e`.
- **A number as a text:** 1/3 is `0.333333333333333`, `1E+20` stays `1E+20`, 0.00001 is written out, and a number typed with more than 15 digits is cut off (`123456789012345678` is `123456789012345000`).
- **A text as a number:** the table below.

### A text as a number

Asked on 2026-12-27 with `VALUE`, separators `.` and `,` set in Excel on a German system (dates and the currency stayed German), and again with the system's separators:

| Text | Excel |
|---|---|
| `1,2345`, `1234,567` | a number: a group behind a separator has three digits or more |
| `1,23`, `1,,234`, `1,234,56` | no number |
| `123456789012345678`, `0.1234567890123456789` | 15 digits, the rest cut off, not rounded |
| `1e308`, `1e-400` | no number |
| `(1)`, `( 1 )`, `(1%)` | negative; `(-1)` and `-(1)` are no numbers |
| `- 1`, `%5`, `5 %`, the currency before or behind, with or without a space | numbers; `$1` is none on a German system |
| `1 1/2`, `-1 1/2`, `1 3/2`, `1 0/2` | 1.5, -1.5, 2.5, 1 |
| `1 1/32767`, `1 32767/2` | numbers; `1 1/32768`, `1 32768/2`, `1 100000/7` are none: numerator and denominator go up to 32767 |
| `1 00001/2`, `1 000001/2`, `1 1/000002` | 1.5, none, none: they have five digits at most |
| `32768 1/2`, `2147483648 1/2`, `0000001 1/2`, `1.234 1/2` (German) | numbers: the whole part has no such limit and may have group separators; `1234567890123456789 1/2` is cut to 15 digits |
| `1  1/2`, `1 1 /2`, `1 1/ 2`, `1e2 1/2`, `1,5 1/2` (German) | no number |
| `25:00`, `12:99`, `1:60:00`, `1000:00` | numbers: one unit may be more than it holds; `99:99` and `10000:00` are none |
| `12:30,5` (decimal comma) | 12 minutes 30.5 seconds; `12:30,5 PM` is 12:12:30.5, with `AM` 0:12:30.5 |
| `12:30,`, `12:30:45,` | 12:30 and 12:30:45: a decimal mark with no digit behind it counts for nothing |
| `12:,`, `12:,5`, `1:,`, `12:30:,`, `12,:30`, `12:30,,5`, `12:30, PM` | no number |
| `12 :`, `12:30:`, `1:2:`, `1:2:3:` | 12:00, 12:30, 1:02, 1:02:03 |
| `12::`, `12::30`, `1::`, `:30`, `1:2:3::`, `12: PM`, `1:2: PM`, `12:30: PM` | no number |
| `12:`, `1 PM`, `12:30 a`, `0:30 PM` | numbers; `12:30PM` and `13:00 PM` are none |
| `2026-01-02 12:30`, `12:30 2026-01-02` | a date with a time; with a `T` it is none |
| `1900-01-01`, `1900-02-29`, `1900-03-01` | 1, 60, 61 |
| `2/1/30` (day, month, year) | a year of 1930 |
| a tab before or behind, ` true`, `0x1A` | no number |
| German `1.23` | a date (January 2023). **Not read by Sheets:** dates without a year or with the name of a month give `#VALUE!` |

What Sheets assumes beyond these answers:

- The en-US forms (month before day, `$`, the decimal point in a time, `TRUE` and `FALSE` as texts) are inferred from the answers of a German system; no English Excel was asked.
- A year of two digits is read as 1930 to 2029. Excel follows a setting of Windows.
- Formulas and colour rules read texts differently: a colour rule (`ExcelNumbers.TryRead`, "Colour rules" above) takes a plain number, a percentage or a date, and no group separators, times, fractions, currency or parentheses.

## Formulas as they are typed (5.3a)

Asked on 2026-12-27 (Excel 16, German) with a throwaway script: typed texts set through `Range.Formula2`, read back, and the saved file read. The cases are in `FormulaParserTests` and `FormulaTextTests`.

- **Binding:** `-2^2` is 4 and `2^3^2` is 64; the percent sign is taken before `^`. A range binds before the intersection (a space) and that before the union (a comma, also outside of parentheses).
- **Refused:** `SUM (A1)`, `$1` and `$A` alone, `1:B`, `#` behind a number or behind `SUM(...)`, anything but constants in `{}` and a sign with a space behind it there.
- **Rewritten:** `A01` to `A1`, `b2:a1` to `A1:B2`, `.5` to `0.5`, `1e5` to `100000`, spaces around `:` removed. Raffica Sheets keeps numbers, the order of a range and spaces as typed.
- **Length:** `=` with 8,191 characters behind it is taken, one more is refused.
- **Arguments:** `IF` takes 2 or 3, `INDEX` 2 to 4, `CONCAT` at most 254, `COUNTIFS` pairs, `SUMIFS` a range and pairs, `SORTBY` 2 or an odd number, `LET` an odd number from 3.
- **In the file:** `IFNA`, `CONCAT`, `XLOOKUP`, `XMATCH`, `UNIQUE`, `SORTBY`, `SEQUENCE` and `LET` get `_xlfn.`, `SORT` and `FILTER` `_xlfn._xlws.`, the names of a `LET` `_xlpm.`; `A1#` is `_xlfn.ANCHORARRAY(A1)`, `SUM(@A:A)` is `SUM(_xlfn.SINGLE(A:A))`, `ROWS(Print_Area)` is `ROWS(_xlnm.Print_Area)` (likewise `Print_Titles` and `_FilterDatabase`; `Criteria`, `Database` and the other built-in names are left as typed by Raffica Sheets). An `@` that only says what a formula without it does (`=@A1:A3`) is left out by Excel; Raffica Sheets writes `_xlfn.SINGLE` there too.
- **Names:** a relative reference of a defined name is stored as seen from `A1` and wraps around the sheet (`Sheet1!A1048576` is the cell above).
- **`@`:** takes the intersection that follows and ends at a union: `@A1 B1` is `SINGLE(A1 B1)`, `@A1,B1` is `SINGLE(A1),B1`. It may stand behind `:` and behind the space of an intersection (`A1:@B1:C1` is `A1:SINGLE(B1:C1)`), where a `-` or `+` is refused.
- **`#` behind an error:** only `#REF!#` is taken and saved as `ANCHORARRAY(#REF!)`.
- **`Range.Formula2` reads a text that is no A1 formula as R1C1:** `=R1C1` becomes `=$A$1`, and `=LET(a1,5,a1+C1)` becomes `LET(_xlpm.a1,5,_xlpm.a1+$A:$A)`, while `=LET(a1,5,a1+$B$1)` is refused. So a probe that Excel "takes" with such a result says nothing about typing in A1: a name of `LET` written like a cell is refused by Raffica Sheets. Whether the formula bar of a German Excel refuses it too was not tried by hand.
- **Names of `LET` in a file:** only the words with `_xlpm.` are names; `LET(_xlpm.q1,5,_xlpm.q1+Q1)` adds the cell `Q1`.
- **A typed name of `LET` like a column:** `x:y` is a range from the name when `x` is declared (`_xlpm.x:y`), and the columns when only `y` is; with `$` or a sheet it is always the columns.

## What formulas give (5.3a)

Asked on 2026-12-27 (Excel 16, German) with `tools/excel-function-probe.ps1`; the cases and answers are in `testdata/sheets-functions`, the differences in its README.

- **A sum or difference that cancels** is 0 only as the last step of a whole formula that is not in parentheses (also for each value of an array) and in the final addition of `SUM` and `AVERAGE`, also inside another formula. `(1+2^-50-1)*1` keeps what is left.
- **Texts:** `&` cuts a result at 32,767 characters without an error.
- **Logical values:** the words of the user interface are logical values where a value is given for one: `IF("WAHR",1,2)` is 1, `NOT("WAHR")` is FALSE, `IF("TRUE",1,2)` is `#VALUE!` in a German Excel (Raffica Sheets has the words TRUE and FALSE in every language). `AND` and `OR` take such a text when it is given for one value (`AND("x","WAHR")`, `AND(+A1)`) and leave out every other one and all texts of a range or array constant (`AND("WAHR")` is TRUE, `AND({"WAHR"})` and `AND(A1)` are `#VALUE!`). An empty value that a formula gives for one cell (`AND(+A8)`) is FALSE, the empty cells of a range or array are left out.
- **References:** `IF` and `@` give a reference on, `IFERROR` and a `+` in front give its values.
- **Normal formulas (`Range.Formula`):** ranges are intersected, but an `IF` with an array condition that a function such as `SUM` takes reads the ranges of its branches whole (`SUM(IF({1,0},C1:C3,D1:D3))` is 21), and so does an `IF` that is a branch of an `IF`. An `IF` that an operator or a function of single values takes gives the first value of an array only (`SUM(IF({1},C1:C3)*1)` is `C1`), and `IFERROR` and `IFNA` do so everywhere (`SUM(IFERROR({1,2},0))` is 1).
- **Numbers:** `MOD` gives 0 where its rest is too small to change the divisor; `INT` takes a number from 1E+15 as it is, a smaller one by its 15 digits; a constant below the smallest normal number is 0.
- **Arrays of different sizes:** where one has no value the result is `#N/A`, also when the other one holds an error. `IF`, `IFERROR` and `IFNA` give `#N/A` only when the missing value is the one they take; a missing value of `IFERROR` is an error and takes the fallback.
- **Counts and positions that are not whole:** `LEFT`, `RIGHT`, `FIND`, `SEARCH`, the instance of `SUBSTITUTE` and `DATE` take a number that is less than 2^-22 below a whole one for that one (`LEFT("abc",2.9999999)` has three characters); `MID` and `REPT` cut the number off as it is. A negative count is `#VALUE!`, however small.
- **Texts over 32,767 characters:** `REPT` and `SUBSTITUTE` give `#VALUE!`, `CONCAT` gives `#CALC!`, `CONCATENATE` and `&` cut the text.
- **`CONCAT`, `CONCATENATE`:** a union is `#VALUE!`. As in `SUM`, an error an argument of `CONCAT` gives on its own comes before what is in ranges and arrays.
- **`SEARCH`:** `?`, `*` and `~` (a `~` at the end counts for nothing); a text to find of more than 255 characters is `#VALUE!`, and so is a start behind the last character, also for an empty text (`FIND` takes one more). `SUBSTITUTE` with an instance number counts overlapping places too (`SUBSTITUTE("aaaa","aa","b",2)` is `aba`).
- **Case:** `UPPER` and `LOWER` know fewer letters than Unicode (the tables are in `ExcelCase`, asked for every character below U+10000), `UPPER` takes the accent off a Greek small letter, `LOWER` writes the final sigma (962) in front of the end and of these codes, asked for every one below U+10000: 9, 10, 13, 32 to 39, 43 to 47, 58 to 64, 91 to 93, 95, 123 to 125. `SEARCH` knows more letters than `UPPER`.
- **`HEX2DEC`:** a range of several cells is `#VALUE!`, also in a normal formula; `+` in front of it gives an array.
- **Dates:** the date functions round to the nearest second before they cut. A month of `DATE` beyond -32,767 to 32,766 is `#NUM!`, a day beyond what 16 bits hold counts as 32,767. In a 1904 workbook (asked with a script of its own) the numbers are 1,462 less and there is no date before 1904.
- **Compatibility version:** a new workbook (version 2) counts a character outside the Basic Multilingual Plane as one in `LEN`, `MID`, `FIND` and their like, a file without the setting as two; the setting is `xlwcv:version setVersion` in the `extLst` of `workbook.xml`. The limit of a text stays in UTF-16 units there too (`REPT` of 16,384 emoji is `#VALUE!`, `&` cuts at 32,767 units).
- **Texts as dates** (German Excel, `="text"+0` of a text cell): read are German month names and short names (also `Mrz`, `Septem`, `Dezemb`, not `Marz` or `Maerz`) as day month year (`4. März 2026`, `4März2026`), month year (`März 2026`, `Mär 4` is March 2004) and day month (`4. März`), with a time before or behind; numbers as day and month (`4/3`, `4-3`, `4 . 3`, `4.3`, not `4.3.` or `4 3`), month and year (`10/20`, `3/2026`, `4.13`), and `4. 3. 2026`. Not read: English names (`March 4, 2026`, `4-Mar-26`), weekdays, `2026 März`.
- **Criteria** (`COUNTIF`, `SUMIF` and their like): a number matches numbers and texts that read as it; `""` matches empty cells and empty texts, `"="` empty cells only, `"<>"` everything else; `"<>5"` leaves out only the number 5, the text `"5"` counts; an order (`">"`, `"<="`) compares only values of the kind of the operand, errors by their codes; `*`, `?`, `~` work in an operand that has `*` or `?`, else a text is equal as `=` compares it (`ß` is `ss`). A criterion of more than 255 characters is `#VALUE!`. `SUMIF` takes the shape of the range it looks at from the first cell of the sum range, clipped at the sheet edge, and does not cancel a sum to 0.
- **Lookups:** numbers come before texts, logical values, errors and empty cells. `MATCH` and `VLOOKUP` look for 0 when the value sought is empty or left out; `XMATCH` and `XLOOKUP` find it only in empty cells. A single text in place of the array of `MATCH` is `#VALUE!`, a number `#N/A`. `MATCH` with type 0 always reads wildcards and does not take `ß` for `ss`, `XMATCH` does. Halving (`MATCH` 1, the approximate `VLOOKUP`, search mode 2 and -2) runs over the whole range, empty cells included, and `MATCH` 1 skips values of another kind; `MATCH` -1 reads from the start until a value is smaller. `XLOOKUP` of several values takes the first value of an `if_not_found` array for each it does not find.
- **Normal formulas and arrays:** `ROWS`, `COLUMNS`, the first argument of `INDEX` and the arrays of `XMATCH`, `XLOOKUP`, `FILTER`, `SORT`, `UNIQUE` and `SORTBY` are calculated as arrays; `ROW` and `COLUMN` of a range give the first one.
- **Empty values:** what `VLOOKUP`, `FILTER`, `SORT`, `SORTBY` and `UNIQUE` take from an empty cell stays empty inside the formula (`&""` gives `""`, `ISBLANK` TRUE); the `if_empty` of `FILTER` is 0 when it is an empty cell. `INDEX` with one number on an array of several rows gives a row, which stays an array also as one value (`COUNT` leaves an empty one out; with row and column given it counts).
- **Arrays for single values in a normal formula:** `VLOOKUP` (value and range lookup), `INDEX` (row, column, area), `XLOOKUP` (value and modes), `SEQUENCE`, `UNIQUE` and `SORT` (the yes or no arguments), `SORTBY` (order) and `INDIRECT` take the first value of an array and intersect a range, wherever they stand. The column of `VLOOKUP` takes the first value too, but all of them under a function that takes arrays (`ROWS`, `FILTER`, `SORT`, `INDEX`). The functions of single values, `MATCH`, `XMATCH`, `COUNTIF`, `SUMIF` and their like and `SUBTOTAL` take all values.
- **Order of texts:** all signs come before digits and letters, in the order listed in `ExcelText` (space, `!`, `"`, `#`, ..., `~`, `€`, `+`, `<`, `=`, `>`, ...). Apostrophes, hyphens and dashes count only between texts that are equal without them, in the order `'`, fullwidth apostrophe, `-`, fullwidth hyphen, minus, U+2010 to U+2015.
- **Criteria with a currency:** in a German Excel `"€5"` in a criterion is a text, `"5 €"` the number 5; a formula reads both as 5.
- **`OFFSET` sizes:** 0 is `#REF!`; a height or width between 0 and 1 counts as -2, between -1 and 0 as 2.
- **`SORT`:** more sort columns than the array has, or more than one order but not as many as sort columns, is `#VALUE!`.
- **`INDIRECT`:** spaces behind `!` and around `:` are taken, a space in front of the text or before `!` is `#REF!`.
- **Spills:** `A1#` is the range of a spilling formula or of an array formula of the older kind, the cell itself for any other formula and `#REF!` without one (also behind another cell of an older array); a formula that could not spill gives its `#SPILL!`.
- **What is in the way of a spill** (`#SPILL!` in its cell, the others empty): any value and any formula, also `=""`; a merge that touches the range; a cell of a table, even an empty one; a cell of another array; the edge of the sheet. A cell with a format alone is not. A result of one cell fits into a merged cell and into a table. When the cell comes free, the merge is undone or the result gets smaller, the formula spills again. Clearing one cell of a spill changes nothing.
- **Two spills that want the same cells:** the one that has them keeps them, also in a full calculation, and the other shows `#SPILL!` until they come free. When both want free cells in the same calculation, the order of Excel's calculation decides; Raffica Sheets gives them to the formula that stands first by column and row.
- **A size that depends on the own spill:** Excel stops after one pass, with values that do not belong to each other (`D2 =SEQUENCE(IF(ISNUMBER(C4),1,4))` with `B4 =SEQUENCE(1,IF(ISNUMBER(D3),2,1))` leaves both spilled). Raffica Sheets shows `#SPILL!`, marked as not current, when the ranges come to no rest. A size that changes between the passes (`SEQUENCE(RANDBETWEEN(1,9))`) is `#SPILL!` in Excel. A formula that reads its own first cell is a circular reference.
- **Empty cells and errors in a spill:** `=A1:A3` of empty cells gives three 0, `SEQUENCE(3)/0` three `#DIV/0!`, `FILTER` without a hit one `#CALC!`.
- **Array formulas of the older kind** keep their range: a single value, row or column is repeated (an error too), a larger result is cut off, cells without a value are `#N/A`. One that reads its own range (`{=C1:C3+1}` in C1:C3) is a circular reference with 0 everywhere. `ROW()` and `COLUMN()` give there the rows or columns of the whole range as an array (`SUM(ROW())` over rows 2 to 4 is 9, `INDIRECT("A"&ROW()-1)` is `#VALUE!`), in a formula that spills one number.
- **`#SPILL!` and `#CALC!` in a file:** Excel does not open a file whose cell has one of them as its error value (`t="e"`, with and without a formula of an array, tried without repair). It writes `#VALUE!` itself, with value metadata (`vm`) and a record in `xl/richData`. Raffica Sheets writes `#VALUE!` without the record and asks for a full calculation; Excel shows `#SPILL!` and `#CALC!` then, and Raffica Sheets calculates everything too when it opens a file that asks for it. Excel's own files without that flag keep the stored `#VALUE!` until a change reaches the cell, because the rich value records are not read. Files saved after a spill had grown, shrunk to one cell, been blocked, and with an older array with repeated values and `#N/A` were opened by `tools/excel-open-check.ps1` with no repair and the expected values, and so were two files of Excel with blocked spills after a full calculation in Raffica Sheets.
- **`SUBTOTAL`** leaves out every cell whose formula holds `SUBTOTAL` or `AGGREGATE` anywhere, and with 101 to 111 hidden rows.
- **`INDEX`, `OFFSET`, `SEQUENCE`:** `INDEX` cuts numbers as `LEFT` does; `OFFSET` cuts towards zero; `SEQUENCE` of more than 1,048,576 rows or columns is `#VALUE!`, of 0 `#CALC!`, and empty cells sort last in either direction.

## What a typed text becomes (5.3b)

Asked on 2026-12-28 (Excel 16.0 build 20625, German) with `tools/excel-edit-probe.ps1 -Entry`; the 618 cases and answers are in `testdata/sheets-entry`, the differences in its README. English (en-US) forms are inferred from them.

- **Excel converts much more than it shows again:** 395 of the 618 entries become numbers there, 215 of them in Sheets, always with the same value; the others stay the text that was typed. `12.2026` is the number 122,026 in German Excel, `12.34` December 1934, `1.2` the first of February, `12:60` 13:00 and `Mai 5` May 2005.
- **More than 15 digits:** Excel makes a number of them all, `1234567890123450` too, which it shows as `1,23457E+15`. Sheets keeps them as text, whatever the last digits are.
- **`1,1%` is 0.011,** the nearest number, typed and as a text in a formula (`"1,1%"+0`, `VALUE`). `=1.1%` and `=1.1/100` are 0.011000000000000001.
- **Formats that Excel sets:** none for a plain number, `#,##0` or `#,##0.00` with group separators, `0%` or `0.00%`, the red currency formats 6 and 8 (only for the currency behind the number, `€5` gets none), 14 for every date of three numbers, `h:mm`, `h:mm:ss`, from 24 hours on `[h]:mm:ss`, `mm:ss.0`, `0.00E+00`, `# ?/?` and `# ??/??`. A cell with a format of its own keeps it, only a date typed into `0%` replaces it.
- **Not dates, not numbers:** a day before 1900 (1904 in a workbook with that date system), a day that is none (`31.04.2026`), `2026-12`, `1:30PM`, `-1:30`, English month names, `1E308`, `5 EUR`, `1 234`, `2026-12-24T12:30:45`.
- **Apostrophe:** the first one goes and the rest is a text, also in a cell with `@`; `'` alone is an empty text. `=` alone is a text. A number, a word or a formula typed over a text with an apostrophe has none any more, but Excel leaves `quotePrefix="1"` in the style it saves. Sheets takes it out for a value that is no text.
- **What Sheets writes was read by Excel:** the 447 entries that a General cell takes were saved through the editor, and Excel opened the file with no repair and shows them as they were typed, except numbers of more than 11 characters (the formula bar has them), words in its own language and formulas. A cell with the built-in formats 20 and 21 shows `09:05` for `9:05` in German Excel, so an entry never gets those two but a code of its own.

### References and names in a formula of a file

Asked the same day with files whose formula was changed by hand:

- **`Table1[@Qty]`** opens and is `#REF!`: the form of a file is `Table1[[#This Row],[Qty]]`. The same goes for `[@Qty]` and for a table that is not there. Sheets refuses to enter these, and a column that the table does not have.
- **`[1]Sheet1!A1`** without a first link: Excel does not open the file. `[Other.xlsx]Sheet1!A1` opens and is `#REF!`. Sheets takes only the number of a link that the workbook has.
- **`Missing!A1`** opens and is `#REF!`, in Sheets too.
- **Newer functions:** of 527 functions 167 have `_xlfn.` in a file (`FILTER` and `SORT` `_xlfn._xlws.`). `STDEV.S(B2:B3)` without it is `#NAME?`. Sheets writes the prefix for all of them, also for those it does not calculate.
- **`LAMBDA` and names of `LET`:** a file marks every parameter and every use of it (`_xlfn.LET(_xlpm.f,_xlfn.LAMBDA(_xlpm.x,_xlpm.x+1),_xlpm.f(1))`). Sheets does not read the parameters yet and refuses a typed `LAMBDA` and the call of a name of `LET`. One of a file stays as it is.
- **The word of a function with `(` behind it is always the function,** whatever name is written like it: `LET(sum,5,SUM(1,2)+sum)` is 8, and `MEDIAN(4)` stays 4 beside a defined name MEDIAN with a `LAMBDA`. Excel refuses `DAYS(4)` and `LET(days,LAMBDA(x,x),days(1))`, because DAYS takes two arguments.

## What a shift makes of references (5.3b)

Asked on 2026-12-28 (Excel 16.0 build 20625, German) with `tools/excel-edit-probe.ps1 -References`; the 14,273 answers and the differences are in `testdata/sheets-shifts`. The rules below were found with 86,634 more answers, most of them to random shifts and ranges, which are not in the repository. Sheets gives Excel's answer or refuses the shift, but for the differences listed there.

- **Inserting:** a range changes only when the inserted cells cover it across the direction in which cells move. A start at or behind the first inserted line moves, an end too, but never past the last line of the sheet. What is pushed out of the sheet is `#REF!`. A range from the first to the last line (`B:B`, `B1:B1048576`) never changes. One exception has no rule that was found: cells inserted beside a part of a range that begins at or behind them and whose end would leave the sheet change 58 of 248 such ranges (`B5:D1048576` becomes `B6:D1048576` when a cell comes in at `B3`). Sheets refuses these insertions.
- **Deleting:** the start or end inside the deleted lines goes to the nearest line that is left; all of it gone is `#REF!`. A range that goes to the last line of the sheet still does afterwards, a single cell there moves. Deleting cells beside a part of a range cuts off that part when they cover the whole length of the range at one of its edges: `C3:G6` becomes `F3:G6` when `A3:E7` goes.
- **Moving:** a range that is moved as a whole goes along, also to another sheet. A range that is covered as a whole is `#REF!`; whole rows or columns covered at its edge are cut off. When only a part of a range moves, along its rows or its columns and over its full width, the end that moves takes the range with it, but the range never loses lines that stayed. A move along both axes changes such a range only where it covers a whole edge of it.
- **A part that moves to another sheet** is cut off the range of a formula that stays. **A formula that moves too** keeps only the part that moved with it: `SUM(C5:L5)` becomes `SUM(D7:K7)` when `A1:J200` goes, `A:A` becomes `B$3:B$202`, and what stayed is not summed any more. Sheets does the same.
- **Sheet names:** a formula that goes to another sheet gets `Data!` in front of references to cells that stayed; references to cells that moved with it have none, and `Data!C5` becomes `'Other sheet'!D7`. `#REF!` keeps the sheet (`Data!#REF!`), and `C5#` becomes `#REF!#`.
- **Ranges that stand for one cell:** in a formula that is no array formula, `C5:C9*2` is the cell in the row of the formula; Excel shows `@C5:C9*2` and writes no `@` into the file. Inserted and deleted cells change such a range like any other. A move changes it only when the formula itself moves, is volatile or reads a moved cell in another way (`C5:C9*2+C6`, `COUNTIF(C5:C9,C5:C9)`); otherwise the text stays, on the same sheet too. About 1,130 formulas with some 150 functions were asked for this, and which arguments take a whole range is the table of `WholeRanges` in Sheets.
- **References to several sheets** (`Data:Last!C5`) never change, not even when cells are inserted on one of them.
- **Written another way:** cells that now fill whole columns or rows are written as those (`C2:C1048576` without row 1 is `C:C`). Excel also puts `C9:A1` into order and changes spaces and capitals; Sheets leaves them.
- **Names:** a part without a dollar sign is a distance and stays. When both ends have the same dollar signs, the range follows like one in a cell; otherwise each fixed end follows like a single cell, so `$C$3:C8` is `#REF!` when row 3 goes, where `$C$3:$C$8` gets smaller. With cells instead of whole rows or columns, inserted, deleted or moved, only an end with both dollar signs follows. Whole columns or rows that move take the parts with a dollar sign on their axis along (`$C5` becomes `$H5`). `$C:C` and `$3:5` become other cells or `#REF!` in many shifts, also `C:$C` when rows are deleted (`C$1:$C$1048574`).
- **Colour rules and data validation:** Excel follows the formula for each cell of the range with the rules for cells, and splits the range of a colour rule when its cells no longer agree. A validation goes by its top left cell.
- **Sheet names without quotes:** letters, digits, `_` and `.`, not beginning with a digit or a point. Quotes come around names like a cell (`A1`, `A01`), like the R1C1 form (`R`, `c`, `RC2`, `R12`, `R1C`) and `TRUE` and `false`. Many other signs need none either (`½`, `x–y`, `x²`, `°`, `“a”`), some do (`€`, `©`, `«`, a space that does not break), and so do names that begin like a cell (`C5–x`); Excel does not read those without quotes.
- **Excel crashed** three times in a hidden instance (access violation): moving `B:B` to `A1` and `C:F` to `B1`, `A:B` to another sheet while formulas had ranges such as `B2:XFD1048576`, and `A1:XFD1` to another sheet.

## What a shift makes of the rest of a sheet (5.3b)

Asked on 2026-12-28 (Excel 16.0 build 20625, German) with `tools/excel-edit-probe.ps1 -Structure`: 55 insertions and deletions on 36 sheets; the 2,016 answers and the differences are in `testdata/sheets-structure`.

- **New cells** look like the ones above them, or on their left in new columns: each cell takes the style of its neighbour, a new row the style, the height and the outline level of the row above, a new column the style, the width and the outline level of the one before it. Being hidden is not taken over. In front of the first row or column nothing is taken over.
- **Cells that are not there** look as their row or column does, and keep that look when they are moved to a place where the row or column has another: Excel writes them as empty cells with a style.
- **The end of the sheet:** columns that come in from behind the last one after a deletion look like the last one did.
- **Merged cells, links and tables** are cells: they go along, get bigger when cells are inserted inside of them, smaller when a part goes, and one merged cell that is left is none. A merge or a table at the end of the sheet moves, while a reference to it would stay there. Where a link leads to does not change.
- **Colour rules and validations** follow like the ranges in formulas, and a rule is split when its cells no longer agree. A rule for whole columns stays one.
- **A filter** goes along with whole rows and columns; without its header row it is gone, with the hidden name `_FilterDatabase`. A deleted column takes its criterion with it.
- **The sort state** of a sheet stays as it is when cells are moved that do not cover its whole width. The cells of a scenario move one by one, and a deleted one leaves the scenario.
- **Page breaks** move with whole rows and columns, and one on a deleted line goes. A break of a part of the sheet (from a print area) follows cells that cover that part.
- **Frozen panes** get bigger when lines are inserted among the frozen ones and smaller when some of these are deleted. The selections stay where they were.
- **Array formulas** are refused when the shift would cut their range; one whose whole range moves goes along.
- **Saved files:** 130 files that Sheets saved after shifts (every shift of the list on all 36 sheets, and some twenty random edits on each workbook of the corpus) opened in Excel without repair (`tools/excel-open-check.ps1`), among them files with a deleted table and with rules that were split and have the same priority.

## What the fill handle continues (5.3b)

Asked on 2026-12-28 (Excel 16.0 build 20625, German) with `tools/excel-edit-probe.ps1 -Series`; the 1,320 answers and the differences are in `testdata/sheets-series`.

- **Kinds:** numbers, dates, times, names of days and months, quarters, and texts with a number at one end. Cells of one kind that follow each other go on together, with empty ones between them or not; each group goes on by itself, and everything else is copied (formulas with their references shifted).
- **One number alone is copied;** beside another column with something else in it, or with an empty cell, it goes on by 1. One date goes on by days, one with the format `mmm-yy` or `mmm yyyy` by months (`mmm yy` and `mm/yyyy` by days), one time by an hour, one name or text by one.
- **Several numbers** go on along a line: the step when it is the same everywhere, otherwise the line closest to all of them (`1, 2, 4` gives 5.33, 6.83). In that case the gaps between them are filled too.
- **Dates** with the same day of the month go on by months or years, two last days of months by last days (`2026-01-31, 2026-02-28` gives 03-31, 04-30), others by days.
- **Names and quarters** that do not lie on a line are copied (`Q1, Q2, Q4`).
- **Names** go on in a circle and are written as the first one is: small, in capitals or as usual. The long names, the short ones and those of the two languages do not mix.
- **Quarters:** `Q4` is followed by `Q1`; `Q4 2026` by `Q4 2027`, because there the year is the number at the end, but `1. Quartal 2026` by `2. Quartal 2026`.
- **A number in a text** keeps its zeros (`Item 09`, `Item 10`) and never gets below 0: what comes before `Item 0` is `Item 1`.
- **Cells beside each other** that belong together, such as the heads `Q1` and `Q2` of two columns, are copied and not continued down. In whole columns or rows Excel looks at each one alone.

## What copied, filled and moved cells take along (5.3b)

Asked on 2026-12-28 (Excel 16.0 build 20625, German) with `tools/excel-edit-probe.ps1 -Copies`: 40 edits on 52 sheets; the 2,479 answers and the differences are in `testdata/sheets-copies`. What is marked with (once) was asked with single files that are not in the repository.

- **A copy** takes values, formulas, styles, merged cells, colour rules, validations, links and protected ranges; whole rows and columns take their size and style too. Values and formulas alone leave everything else of the target as it is; formats take styles, merged cells and colour rules. What the target had itself goes first, except where only a part of a link is written over. An error that the user has chosen to ignore is shown again in the target of a copy and of a move.
- **A target that is a multiple** of the copied cells in both directions is filled with copies, and one row or column of it stands for as many as are copied: `A1:C1` copied to `J30:J33` fills `J30:L33`, `A1:A3` to `J30:M30` fills `J30:M32`. When one direction does not fit (`A1:C1` to `J30:K33`), the target only says where the first cell of the one copy goes. The same for values, formulas and turned cells (asked on 2026-12-28; the cases are in `FillTests.OneRowOrColumnOfTheTargetStandsForAll`).
- **Merged cells in the target** (asked on 2026-12-29): one cell of them stands for all of them. Formulas and typed values are written under them and the cells stay merged. Everything, and formats alone, takes them apart. A copy that would cut them is refused. One cell, or merged cells of another shape, pasted onto exactly one merged range gives only its value; the range stays merged and keeps its look. Values alone are refused by Excel when the target has merged cells; Sheets refuses them too (`SplitsMerge`), a single one as well, except from cells that are merged in the same way, where none is lost. A fill down, to the right or with the handle does nothing when the target would have other merged cells afterwards.
- **Rows that a filter hides** (asked on 2026-12-29): Excel copies only the rows that are seen, closes them up and writes values for formulas. Cells that are placed once go into the rows one after the other, hidden ones too. Several copies, and fills down, to the right and as a series, pass over hidden rows; the handle with one cell does not. Cut cells go with the hidden rows. Clearing and formatting change only what is seen, except when all of the chosen rows are hidden. Deleting rows or cells deletes only what is seen, inserting whole rows is as usual, and inserting single cells is refused. Deleting the column of the filter takes the filter away and shows the rows. Sheets does the same where it does it at all: it refuses (`HiddenByFilter`) to copy or fill from such rows, to put several copies over them and to delete them. It inserts single cells, which Excel does not.
- **Names of one sheet** (asked on 2026-12-29): the text of a copied formula, rule or validation stays the same, so it means the name of its new sheet, or that of the workbook. When there is neither, Excel gives the other sheet a copy of the name; Sheets refuses that (`CannotMove`).
- **Colour rules:** filled cells, and copies that touch the cells of the rule, belong to the rule afterwards. Other copies get a rule of their own behind all others, so a colour scale compares only the copied cells. A copied reference that would leave the sheet goes on at its other end in Excel; Sheets refuses that.
- **Turned cells:** a reference with a relative part, and every reference to the copied cells, fixed ones too, is turned; a fixed one to other cells stays (once).
- **A move** takes the same along and leaves empty cells without a style. The cells that are moved onto lose everything, and references to them become `#REF!`.
- **Rules and validations when cells move:** each cell of a rule follows what it reads. For `A1:A30` with `C1>1`, the move of `C5:E9` to `J12` gives `A5:A9` the formula `J12>1`; with `J1>1` it gives `A12:A16` the formula `#REF!>1`, and with `$J$12>1` all of them (once). A rule for `J1:K30` keeps the cells that are moved onto when its formula reads nothing of either place, and loses them when its formula changes (once). Whole rows and columns that are moved always take the target out of the rules that are there (once).
- **To another sheet:** a rule keeps its text there, `$E$7` too, which then is a cell of the other sheet. The rules that the other sheet has for the target stay as they are.
- **Links** go with all of their cells. When a part of them moves on the same sheet, the link stays, except with whole rows or columns. Where a link leads to never changes.
- **A filter, a table and a sort state** move only with all of their cells. A filter that stays keeps its range. A print area cannot go to another sheet (once).
- **Page breaks** move only with whole rows or columns; those of the target go (once). The changing cells of a scenario move with their cells (once).
- **Merged cells** that are copied from the first cell on are merged in the copy, also when only a part of them is copied.
- **Crash:** Excel ends itself when a script moves a formula that fills other cells to another sheet.
- **Saved files:** the 41 files that Sheets saved after the edits of the list opened in Excel without repair (`tools/excel-open-check.ps1`, 2026-12-28), and so did the 180 files after random shifts, moves, copies and fills in every workbook of the corpus (`StructureOracleTests` with `RAFFICA_EXCEL_CHECK_DIR`, 2026-12-29). Before that, `shifted-moves10-poi-47889.xlsx` had made the script wait without an end: a workbook that iterates and has a circle never says in Excel that it is calculated, although it is. The script now goes on after ten seconds of that.

## What is pasted (5.3b)

Asked on 2026-12-29 (Excel 16.0 build 20625, German) with single workbooks through the clipboard, which was empty before; the scripts are not in the repository.

- **Copied text:** the text has what the cells show. A field with a tab, a line break or a quotation mark in it stands in quotation marks. **A deliberate difference:** Excel does not do that for a field that only begins with a quotation mark, and then reads it back as something else; Sheets does.
- **Pasted text:** each field is read as if it was typed, an apostrophe at the start stays, an empty field empties its cell, and cells beside the end of a shorter line stay as they are. Rows that a filter hides are written too, one after the other.
- **Differences on purpose:** after a quotation mark that has no end, Excel puts all the rest of the text into one cell; Sheets keeps the mark as a character and goes on with the next field. `+abc`, `-abc`, `+1+1` and `-A1` become formulas in Excel, as when they are typed; in Sheets they stay text.
- **Text under merged cells:** a text of exactly the size of the merged cells, or a single value, is refused by a script; a larger text takes the cells apart. Sheets refuses a text of which a field with something in it would come under merged cells (`SplitsMerge`), because that field would be lost without a word. An empty field there is no reason.
- **Colour rules, links and protected ranges** of cells that go through Sheets' own format of the clipboard are left out, and so are the formats inside of a text in another workbook. The outcome of the paste names them (`EditOutcome.LeftOut`), also when nothing else was to be pasted. `Copy` within a workbook takes the first two along. Excel takes rules, links, validations, formats inside of texts and named styles to another workbook too.
- **Cells from another workbook:** formulas that read other sheets, names, tables or other workbooks, results that spill, and dates between workbooks that count from 1900 and 1904 are refused (`CannotMove`). Excel makes links to the other workbook of references to other sheets (`[Book]Second!E5`), which Sheets cannot write, and takes a name along. Between 1900 and 1904 it keeps the number, so another day is shown.
- **Styles from another workbook:** a cell without a format gets the font of its new workbook, as in Excel, but keeps the number format, fill and border that its own workbook gives to such cells: a 0.5 that was shown as 50% still is. Colours of the theme stay colours of the theme, so they are those of the new one. The name of a named style is not taken along, only what it looks like.
- **Known limit:** a copy, fill or paste whose formulas would have more than 134,217,728 characters (128 Mi) in texts of their own is refused (`TooLarge`). A formula has a text of its own in each cell when it names another sheet, is turned, or is an array formula.
- **In a file:** `pasted-from-another-workbook.xlsx` opened without repair on 2026-12-29 (`RAFFICA_EXCEL_CHECK_DIR=<folder> dotnet test tests/Raffica.Sheets.Tests -c Release --filter-class "*ClipboardTests"`, then `pwsh tools/excel-open-check.ps1`).

## New workbooks and text files saved as workbooks (5.3b)

- **Compatibility version:** 2, as in a workbook Excel made: `testdata/sheets-corpus/excel-formulas/excel-formulas.xlsx` (Excel 16.0 build 20625, read from the file, 2026-12-23). `ANewWorkbookHasTheCompatibilityVersionOfExcel` compares the two. What the version does is under "Compatibility version" above.
- **Paper:** `paperSize` 9 is A4 and 1 is Letter.
- **Font, a deliberate difference:** a new workbook has Calibri 11 and the theme of Office 2013 to 2022. Today's Excel gives a new one Aptos Narrow 11 (known from its use, not asked here). Raffica draws Calibri with Carlito, which has the same widths, on every system; for Aptos Narrow it has no such font.
- **A column entry without a width** hides the column in Excel (asked on 2026-12-29 with a made-up file). Sheets writes a width with every entry it makes, for the date columns of a text file too (9.140625, the usual 64 pixels).
- **In Excel:** the nine files opened without repair on 2026-12-29: new workbooks, a text file with every type, one that was edited and saved again, one with hidden sheets, and a file that got its first styles. Excel counts the emoji of `new-version.xlsx` as one character, as the version asks. **Dates of a text file show `########`** in Excel until the column is made wider (`2024-03-15` in a column of 8.43 characters): the values are right. The same happens in Sheets, and widths come with milestone 5.6.

```
RAFFICA_EXCEL_CHECK_DIR=<folder> dotnet test tests/Raffica.Sheets.Tests -c Release --filter-class "*NewWorkbookTests"
pwsh tools/excel-open-check.ps1 <folder>/*.xlsx
pwsh tools/excel-open-check.ps1 <folder>/new-version.xlsx -Expect 'Sheet1!A1=1'
```

## Notes, pictures and charts of moved cells (5.3b)

Asked on 2026-12-29 (Excel 16.0 build 20625, German) with single workbooks; the scripts are not in the repository. What Sheets cannot do as Excel does, it refuses (`EditRefusal.CannotMove`). The edit is refused and not the save, because work that cannot be saved is lost; a save refuses too (`XlsxSaveProblem.CellsMoved`), for cells that were moved without the question.

| Object | What Excel does | Sheets |
|---|---|---|
| Note, its thread and its box | go with their cell, and go with a deleted one | the same; refuses a note that would leave the sheet or end on another sheet, and one on a cell that other cells are moved onto |
| Picture, shape or chart, rows or columns in front of it | moves | the same |
| One that grows with its cells, rows or columns between its edges | grows or shrinks; an edge on a deleted row goes to the place of the deletion | the same |
| Any of them, rows or columns exactly at one of its edges | stays as it is: what comes in at its lower or right edge does not make it larger | the same (was refused before) |
| One that keeps its size (`editAs="oneCell"`, Excel's default for a picture), a change between its edges | keeps its size; the lower edge is found again from the heights of the rows | refuses |
| One that keeps its size, all of its rows or columns deleted | stays at the place of the deletion with its size | refuses |
| One that grows with its cells, all of its rows or columns deleted | goes | refuses |
| A block of single cells that covers it from its first cell on, or lies before it over its whole width or height | moves it with the block | the same for one that grows with its cells (was refused before) |
| A block that meets only a part of it | no rule was found: the answers did not agree | refuses |
| All the cells it stands on are cut and pasted on the same sheet | one that grows with its cells goes with them; others were not asked | the same (was refused before); refuses any other, and all of them to another sheet, which was not asked |
| The values or the name of a series, all of their cells deleted | the series stays with `Data!#REF!` and keeps the values it has drawn | the same (was refused before) |
| The categories of a series, all of their cells deleted | drops them | refuses |
| Cell that a shape shows (`textlink`), deleted | not asked | refuses |
| Form control, ActiveX control, web extension | not asked | refuses every move of cells in such a workbook |

**A cell in the row of totals of a table** has to be what the table part says of its column, or Excel does not open the file. Asked with 65 made-up files and 29 edits in Excel (2026-12-29):

| The part says of the column | Excel opens the file when the cell has |
|---|---|
| nothing | nothing, or a text; no number, logical value, error or formula |
| `totalsRowLabel` | nothing, or exactly this text, with the same case |
| `totalsRowFunction="sum"` or another function | nothing, a constant of any kind, or exactly its formula, `SUBTOTAL(109,Table[Column])`; no other formula |
| `totalsRowFunction="custom"` | a formula, also another one than `totalsRowFormula` says; no constant and not nothing |

Excel makes a text of a number, date or logical value that is typed there and writes it as the label; a formula becomes `custom`, or the function when it is exactly that `SUBTOTAL`. A label may have 8,192 characters and not 16,384. *Was a bug, fixed:* Sheets wrote the cell and left the table as it was, so typing over "Total" made a file that Excel does not open. Now every edit brings the table in line (`TotalsRow`, `TotalsRowTests`), and a number, logical value or error where the column has no function is refused (`EditRefusal.TableTotals`), because Excel would make a text of it. Found by `shifted-moves1-generated-objects.xlsx`. The 22 files that `TotalsRowTests` keeps opened without repair.

**Names of columns in formulas** (asked on 2026-12-29): Excel writes an apostrophe in front of `[`, `]`, `#` and `'` and all other signs as they are; a name with a space at one of its ends has brackets of its own (`Table1[[ a ]]`); a line break stands in the formula as it is and as `_x000a_` in the name of the column; a name that has `_x000A_` in it is written as `_x005F_x000A_`. A renamed header is written like that. The formulas that a table keeps itself (`calculatedColumnFormula`, `totalsRowFormula`) have the same escapes as those of cells: in the files of a column named `_x0041_` and of a total `"a…"` with U+0001 and U+FFFF, Excel read both as they were meant, gave a new row the formula of its column, and wrote the same text again when it saved them. A name that begins with `@`, or with white space other than a blank at an end, was not asked and is refused when a formula reads the column.

**Files to open in Excel:** the eight of `sheets-corpus edit`, those of the tests, and the workbook they come from. All opened without repair on 2026-12-29 (19 files: `chart-moved-with-its-cells.xlsx`, `series-without-cells.xlsx` and `header-with-signs.xlsx`, `-space` and `-lines`, whose sum is right, are among them):

```
G=testdata/sheets-corpus/generated-notes-chart-filter/generated-notes-chart-filter.xlsx
J=testdata/sheets-corpus/generated-objects/generated-objects.xlsx
O=artifacts/excel-check-9
$corpus edit --in $G --out $O/list-insert-3-4.xlsx --insert-rows 0!3:4 --calculate
$corpus edit --in $G --out $O/list-insert-18.xlsx --insert-rows 0!18:18
$corpus edit --in $G --out $O/list-delete-2.xlsx --delete-rows 0!2:2 --calculate
$corpus edit --in $G --out $O/list-delete-13.xlsx --delete-rows 0!13:13 --calculate
$corpus edit --in $G --out $O/list-delete-18-25.xlsx --delete-rows 0!18:25
$corpus edit --in $J --out $O/objects-insert-3.xlsx --insert-rows 0!3:3 --calculate
$corpus edit --in $J --out $O/objects-delete-2.xlsx --delete-rows 0!2:2 --calculate
$corpus edit --in $J --out $O/objects-delete-7.xlsx --delete-rows 0!7:7
RAFFICA_EXCEL_CHECK_DIR=$O dotnet test tests/Raffica.Sheets.Tests -c Release --filter-class "*ShiftedSaveTests"
pwsh tools/excel-open-check.ps1 $G $O/*.xlsx
```

Read out through a script beside `$G`: in `list-insert-3-4.xlsx` the note of `B4` stands at `B6`, the picture at `H5`, the filter covers `A1:C15`, and both charts have two gaps. `threads-insert-3-4.xlsx` has a thread of two comments at `B6`. In `notes-all-deleted.xlsx` and `threads-all-deleted.xlsx` every note, box and thread is gone.

## Editing (5.3b)

The same edits are made in Excel and in Sheets, and all values, formulas and merged ranges are compared after each. **On 2026-12-29 (Excel 16.0 build 20625): 24 workbooks, 720 of 720 edits the same, 0 differences, none left out;** 208,086 values were the same and 3,323 are not compared (see below). The first run had stopped in 4 workbooks (654 of 720 edits the same), each time at a copy or paste onto merged cells, which is fixed (see "What copied, filled and moved cells take along"). The 24 files that Sheets saved after the edits opened without repair.

- **The workbooks:** `ExcelEditFilesTests` makes 24 of them for this, always the same (it makes 12 more for changes of the sheets, see "Managing sheets (5.3.4)"): two sheets with numbers, texts, formulas and merged cells that read each other, one with a table, and two names. Each gets 30 edits in Sheets, 720 in all, of 24 kinds: typed values and formulas, clearing, the four ways to insert and to delete, hidden and shown rows, hidden columns, fills down, to the right and with the handle, copies, moves on a sheet and to another one, a renamed table header, and through the clipboard values, formulas, turned cells and text.
- **What is compared:** each cell with its formula and its value, numbers with all their digits, and the merged ranges. A value that Sheets does not calculate (circles, `Sales[Amount]`) is not compared, its formula is. Which rows and columns are hidden is not compared either: those edits are in the lists for what they do to the edits after them. A workbook ends at its first edit with a difference.
- **The clipboard** belongs to the user, so the edits that need it are in six workbooks of their own. The script leaves these out, says so and does not end with 0 when there is something in it.
- **Not in the lists:** edits that Sheets refuses (66 choices, all but one because they change nothing or cut merged cells), formats, undo, filters, formulas that fill several cells, and cells beside the table. For what Excel does with most of them see `testdata/sheets-copies` and `testdata/sheets-structure`; the undo is checked in CI (`EditOracleTests`).

```
RAFFICA_EXCEL_CHECK_DIR=<folder> dotnet test tests/Raffica.Sheets.Tests -c Release --filter-class "*ExcelEditFilesTests"
pwsh tools/excel-edit-probe.ps1 -Compare -Files <folder>
pwsh tools/excel-open-check.ps1 <folder>/*-after.xlsx
```

Every difference is to be explained here or fixed. The deliberate ones that are known are in the tables of `testdata/sheets-copies/README.md`, `sheets-structure`, `sheets-shifts`, `sheets-series` and `sheets-manage`. Since 5.3.4 there are 12 workbooks more, and the order of the sheets is compared too: "Managing sheets (5.3.4)", at its end.

## The clipboard (5.3c)

What programs put on the clipboard for copied cells, and what Excel takes. Asked on 2026-12-30 on the Windows PC with a script that drives Excel 16.0 (build 20625, German) and reads the clipboard; the clipboard was empty before and was emptied afterwards. LibreOffice, Linux and macOS were asked on hosted machines on 2026-12-31 (below).

**What Excel offers for a copied range:** a picture (`EnhancedMetafile`, `MetaFilePict`, `Bitmap`), its own forms (`Biff12`, `Biff8`, `Biff5`, `XML Spreadsheet`, `SymbolicLink`, `DataInterchangeFormat`), `HTML Format`, `Rich Text Format`, `Csv`, text (`UnicodeText`, `Text`) and links to the file. Sheets reads the text only.

| The text of a copied range | Excel |
|---|---|
| Between two cells, and at the end of a row | a tab; CR LF, behind the last row too, so one cell is `plain` and CR LF |
| A cell | what it shows (`50%`, `1234,5`, `WAHR`, `#DIV/0!`); an empty one is an empty field |
| A cell with a tab or a line break | in quotation marks, with the break it has itself (LF or CR LF) |
| A quotation mark inside of a cell (`say "hi"`) | as it is, and the field gets no quotation marks |
| A no-break space, an emoji | as they are; `Csv` loses the emoji, as it has the code page of the system |
| Cells that were cut | the same text |
| After an edit elsewhere in the workbook, made by the script | the text is still there, and Excel is still in its copy mode |
| After an entry that is typed with real keys (2026-12-31) | nothing is there: the entry ends the copy mode and empties the clipboard; moving to another cell does not |
| After the copy mode has ended (Esc) | nothing is there |

| A text that is pasted into Excel | What becomes of it |
|---|---|
| Rows that end with CR LF, with LF or with CR, with and without one behind the last | the same cells |
| LF or CR LF inside of quotation marks | stays in the cell as it is |
| A tab inside of quotation marks, doubled quotation marks | a character of the cell; one quotation mark |

**One text that is pasted into several selected cells** goes to the first cell only (`x` into B2:C4 gives B2, and B2 is selected afterwards), and two cells of a row are not repeated either (B2:E5, B2:D4). Asked with the script (`Worksheet.Paste`) and, for B2:C4, with a real Ctrl+V (2026-12-31). Sheets does the same with a text.

**The text boxes of Windows** stand for a text editor here (the plain and the rich one of Windows Forms, not Notepad): both take the tabs. The plain one offers `UnicodeText` and `Text` with the line ends as they were given, LF too; the rich one makes CR LF of them and offers `Rich Text Format` besides.

So Sheets writes CR LF behind every row and reads all three line ends (`TabText`). What is different on purpose:

- **Esc** ends the dashed outline, and a cut with it, but the cells stay on the clipboard, as with a text editor.
- **An edit** ends the outline too, a paste among them. Excel keeps its copy mode after a paste and after an edit by a script, and ends it, with an empty clipboard, at an entry that is typed. In Sheets what was copied can be pasted again in every case: it is what stood there at the copy, also when the cells have changed since.
- **Cut cells** that are pasted into another workbook or program are copies, and the source stays. Excel moves them to another workbook that it has open. Sheets says so.

**What Sheets offers** beside the text are two formats of its own: `application/x-raffica-sheets-cells` and `application/x-raffica-sheets-source`, on macOS `io.github.benjo-code.raffica.sheets.cells` and `.source`. *Was a bug, fixed:* with the first names macOS gave another Sheets formats without content, so only values arrived there; it takes none but type identifiers (`ClipboardTests.TheFormatsHaveANameThatTheSystemTakes`). Tried with real keys on 2026-12-31, the cells read back from the saved files:

| From, to | What arrives |
|---|---|
| Sheets to a second Sheets, Windows, Ubuntu and macOS (Apple silicon) | formulas, with their references moved (`=G1*2` is `=I1*2` two columns further) |
| The same after the first Sheets has ended | on Windows (ended hard) and macOS (ended with Command+Q) the formulas; on Ubuntu nothing, and Sheets says that there is nothing to paste. X11 keeps a clipboard only as long as its program runs unless a clipboard manager takes it over; the hosted machine has none |
| Excel to Sheets, Windows | texts, two lines in a cell, quotation marks, umlauts, `1234,5`, `50%`, `#DIV/0!` and the results of formulas as values. `WAHR` stays a text, and Sheets says that some of it did |
| Sheets to Excel, Windows | the same kinds and a date; formulas as their values. Cells that were cut stay in Sheets |
| Sheets to LibreOffice 24.2 and back, Ubuntu | the text, through the import dialog of LibreOffice; its cells arrive in Sheets as text that is converted as always |

## The state of the calculation (5.3c)

Asked on 2026-12-30 in the same Excel with `pwsh tools/excel-rule-probe.ps1 -Manual`, in a workbook that is calculated by hand (`calcMode="manual"`).

- **A formula that is typed is calculated at once**, from the values that its cells have at that moment: a cell that waits is not calculated for it, and its old value is read. What reads the new formula stays old. Several formulas that are entered at once are all calculated, and one that spills fills its cells. Sheets does the same (`EnteredFormulaTests`).
- **Filling and pasting calculate nothing**: the new cells show the value of the cell they come from until F9. Sheets calculates them as if they had been typed, on purpose: a value of another cell would be a wrong one.
- F9 calculates everything that waits.
- **A colour rule with a formula** reads the old values of cells that wait. In Sheets such a rule colours nothing until they are calculated, on purpose, and holds back the rules below a `stopIfTrue`.
- Not asked here, but known: Excel says "Calculate" in the status bar while cells wait for F9. It has no word for a formula that it cannot calculate, because it has none; "N cells not up to date" and the mark in the corner are of Sheets alone.

## Files the app saved (5.3c)

2026-12-31. The published (Native AOT) app was driven with real keys and mouse on the Windows PC, on hosted Ubuntu 24.04 and on hosted macOS 15; how it looked is in [sheets-app-look.md](sheets-app-look.md), "Editing (5.3c)". The files it saved were then checked by script in Excel 16.0 (build 20625, German) with `tools/excel-open-check.ps1`, `tools/excel-recalculate.ps1` and `sheets-corpus calculate --expect`.

**29 of 29 workbooks and templates of these runs open without repair.** Most of them were saved by the app; a few are the originals that lay beside them, and how many was not written down. Excel calculated 22 of them anew and Sheets has the same values in all but two cells: `=MEDIAN(B2:B13)` and the formula that reads it, which Sheets cannot calculate, marks as not up to date and says so at the save.

| What was done | Files |
|---|---|
| A new workbook: texts, numbers, dates, formulas typed and pointed at with keys and mouse, a filled series, inserted rows, cells copied, cut and moved, undo and redo | one from each system, a shorter one from the hosted machines |
| A workbook that Excel made, with a filter and an array that spills, edited and saved over; a workbook of the corpus the same way | Windows, Ubuntu, macOS |
| A CSV file, edited and saved as a workbook (the CSV stays as it was) | one from each system |
| An app that was killed 35 s after an edit: the copy it offers at the next start, restored and saved | Windows (on the other two it was restored and not saved) |
| Cells pasted from a second Sheets; from the text of another program | one from each system; Ubuntu and macOS |
| Save as of a template and of an add-in | Ubuntu, macOS |

**Add-ins:** `excel-open-check.ps1` fails with every `.xlam`, also with the original, because it looks at the window and an add-in has none. The one saved on Ubuntu was opened by a script of its own: Excel takes it as an add-in, with its three sheets and the values that were looked at. An add-in saved on macOS was not opened in Excel.

**Keys of an entry.** Asked with real keys in the same Excel, the cells read back afterwards. `TypingTests.TheWayWithTabEndsWhereExcelEndsIt` holds these answers, some from another cell; the arrow key of the last row is in `EnterAfterTabsGoesBackToTheFirstColumn`. *Was a bug, fixed:* after Shift+Tab, Enter went back to a column that Excel does not go to, and Shift+Enter ended the way.

| Keys, from the cell | Excel ends at |
|---|---|
| C5: `a` Tab `b` Tab `c` Enter | C6: Enter goes to the column where the way with Tab began |
| E8: `x` Shift+Tab `y` Shift+Tab `z` Enter | C9: Shift+Tab begins no way |
| E20: Shift+Tab, Enter | D21 |
| E11: `x` Tab `y` Shift+Tab `z` Shift+Tab `w` Enter | E12: Shift+Tab does not change where the way began, also to the left of it |
| E5: Tab, Shift+Tab, Shift+Tab, Tab, Tab, Enter | E6 |
| E5: Tab, Tab, Shift+Enter; then Enter | G4, then G5: Shift+Enter stays in its column and ends the way |
| E5: Tab, Tab, Enter, Tab, Enter | E7: the way goes on in the next row |
| E23: `x` Tab, Right, `y` Enter | G24: an arrow key ends the way |

- **F4** changes only the corner at the caret when a range was typed (`=SUM(A1:B2` becomes `=SUM(A1:$B$2`), and the whole range when it was pointed at (`$I$42:$I$43`). Sheets does the same.
- **`=SUM(1` and Enter:** Excel adds the parenthesis. **Difference:** Sheets refuses the formula and says why.
- **Ctrl+Enter over several cells** leaves out the rows that a filter hides and fills rows that were hidden by hand. While the sheet is filtered Excel leaves those out as well, also below the range of the filter. Sheets does the same.

## Managing sheets (5.3.4)

Asked on 2027-01-01 (Excel 16.0 build 20625, German) with `tools/excel-edit-probe.ps1 -Sheets`: 216 operations; the 1,970 answers are in `testdata/sheets-manage`. What is marked (real input) was done once with real keys and mouse in a visible Excel and is in no file.

- **Delete, references:** `#REF!` in the file for the whole reference, its sheet and its cells: `Data!A1:B2`, `Data!A:A` and `Data!#REF!` are all `#REF!`, `SUM(Data!A1:INDEX(Data!A:A,3))` is `SUM(#REF!:INDEX(#REF!,3))`, `Data!C5#` is `_xlfn.ANCHORARRAY(#REF!)`. Right after the delete Excel shows `#REF!A1` for a cell and saves `#REF!` (what it shows when that file is opened again was not asked). The same in cells, array formulas, names of the workbook and of another sheet, colour rules, validations and calculated columns; a name for two areas keeps the other one (`#REF!,Last!$B$1`). Texts stay (`INDIRECT("Data!A1")`, `HYPERLINK("#Data!A1","x")`), and so do other workbooks (`[1]Data!A1`).
- **Delete, tables:** a reference to a table of the deleted sheet is `#REF!` as a whole (`SUM(Table_D[h1])`, `ROWS(Table_D)`, `Table_D[[#Headers],[h1]]`).
- **Delete, names of the sheet:** they go, with the print area and titles. One that another sheet reads becomes a name of the workbook, with `#REF!`, and the formula reads `[0]!l_data`. When the workbook has a name like it already, the formula reads that one from then on: `Data!both` was 2 and is 16, without a word.
- **Rename:** every reference follows, on the sheet itself and for `#REF!` too (`'My data'!#REF!`), also when only the case changes. Texts stay, so `INDIRECT("Data!A1")` is `#REF!` afterwards; after a change of case it still works.
- **Quotes after a rename:** as in "What a shift makes of references (5.3b)"; `'` is doubled, and quotes that are not needed any more go. The German R1C1 form (`Z1S1`) and `WAHR` need none. The sheet `C` is always `'C'`, and a reference over several sheets has quotes around both names when one needs them (`'A:C'!A1`).
- **Links inside the workbook do not follow**, neither a rename nor a delete: place and text stay (`Data!A1`). The same after a rename by double-click (real input).
- **Colour rules and validations that name another sheet** are saved by Excel in the extension list of the sheet (`x14:conditionalFormatting`, `x14:dataValidation` with `xm:f`), also when the file had them in the old form.
- **Charts and shapes:** after a rename the references follow. After a delete a series is `#REF!`, with one point in its cache: `#BEZUG!` (the error in the language of Excel) for its name, 1 for its values; `(#REF!,Last!$A$1)` keeps the part that is left. A series that reads through a name of the workbook keeps the name (`[0]!g_data`; the name itself is `#REF!`), and its cache is emptied: no point at all. No text of the deleted sheet stays in the chart. A shape with a linked text gets `textlink="#REF!"` and **keeps the text**.
- **References over several sheets (`A:C!A1`):** a rename of an end is written into them. When an end is deleted, the sheet next to it inside takes its place (`'A:C'` is `'B:C'`, `A:B` is `B`). The same when an end is moved past the **other end**: `A` behind `C` or `Last` makes `'B:C'` of `'A:C'`, and `A` behind `B` makes `B` of `A:B`. Any other move of an end leaves the text, outwards (`A` before `Data`) or over sheets in the middle (`A` behind `B` in `'A:C'`), and the sum is over the sheets that lie between the ends then: `B` is out of `'A:C'` after the last one. A sheet that is added, moved in, moved out or deleted between the ends changes only the value.
- **Names that are refused:** none at all, more than 31 characters (UTF-16, so 16 emoji are too many), one of `: \ / ? * [ ]`, `'` at either end, and the name of another sheet in any case (`ÜBER` beside `Über`; but `STRASSE` beside `Straße` is taken). The box on the tab leaves out forbidden characters as they are typed, a `'` at the start and what is behind the 31st; the rest brings a message (real input). Spaces alone are taken and saved as they are. Control characters, U+FFFF and half of an emoji are taken too; only these are escaped in the file (`a_x0001_b`, `a_xffff_b`, `a_xd800_b`), and a name that looks like an escape is saved with its `_` escaped (`a_x0041_b` as `a_x005f_x0041_b`).
- **`History` and `Verlauf` are taken** by this Excel, by script, by typing (real input) and in a shared workbook. Older versions are known to refuse `History`; none was asked.
- **New sheets:** `Sheets.Add` and Shift+F11 put the sheet directly before the active one, "+" directly behind it, also when a hidden one comes next (both keys and mouse: real input). It becomes the active one. Its name has the lowest number that no sheet has and that was not given before in this session: add, delete, add gives `Tabelle2`. Hidden sheets and chart sheets count, and case does not.
- **Moved sheets:** a move that leaves the order of the visible sheets as it is moves nothing, also not past a hidden one: `C` behind `B` or before `H` in `A B (H) C` stays `A B (H) C`. Any other move puts the sheet directly before the next visible one to the right of the place asked for, so hidden sheets in between stay on its left: `A` behind `B` gives `B (H) A C`. With no visible sheet to the right of that place it stands exactly there: `A` behind `B` in `A B (H)` gives `B A (H)`. Chart sheets count as visible ones. Dragging does the same (real input). The moved sheet is the active one. A hidden sheet, which only a script can move, goes exactly where it is asked to, also when the order of the visible ones stays. It does not become active: the next visible sheet to its right is, else the next to its left (`H` behind `C` in `*A B (H) C` gives `A B *C (H)`, `H` before `A` gives `(H) *A B C`; two cases asked).
- **After a delete** the next visible sheet to the right is active, else the next to the left. A delete of another sheet leaves the active one. The last visible sheet cannot be deleted, also with hidden ones left; the last one with cells can, when a chart sheet stays.
- **Protected structure:** all four are refused. **Shared workbook:** only the delete is.
- **Saved file:** a sheet keeps its `sheetId`, a new one gets the highest one ever given plus 1 (add, delete, add: 14 after 12). Excel numbers parts and relationships anew in the order of the sheets. `localSheetId` and `activeTab` follow the sheets. `app.xml` has the sheets in order and then the names, those of a sheet as `Data!l_data`. Two kinds are not in it: names with `#REF!` and ordinary names for several areas (`Data!$A$1:$A$2,Last!$B$1`). Print titles are in it, also with two areas (`Data!$A:$B,Data!$1:$1`), and so is the print area (one with several areas was not asked); both have the name in the language of Excel (`Data!Drucktitel`). `customWorkbookViews` stays as it is, also its `activeSheetId`; the `customSheetView` goes with the sheet. `firstSheet` was asked in a hidden window only, where Excel makes it the active sheet; that says nothing.
- **Macros:** the module of a deleted sheet goes from the macro project. A rename leaves module and `codeName`, a new sheet has neither. A copy of `poi-45431` without its second sheet but with the whole macro project opens without repair (macros off; whether the project itself opens was not asked).

### The same changes of the sheets in Excel and in Sheets

`ExcelEditFilesTests` makes 12 workbooks more for this (`edit-25-sheets` to `edit-36-sheets`): those of "Editing (5.3b)" with a hidden sheet before the one with the table. Each gets 30 edits, about half of them sheets that are added, renamed, deleted and moved at random places, the hidden one too, the others edits of cells as in the other workbooks, now on every visible sheet without a table, with formulas that read any other sheet. Some of the new names need quotes in a formula (`It's 894`, `Q839`, `323`, `Straße 378`). After each edit the order of the sheets with the active and the hidden ones is compared besides the cells.

**On 2027-01-02 (Excel 16.0 build 20625, German): 36 workbooks, 1,080 of 1,080 edits the same, 0 differences, none left out** (57 sheets added, 50 renamed, 35 deleted, 40 moved); 311,664 values were the same and 4,415 are not compared. Excel shows a formula that lost its sheet as `#REF!A1` until the file is opened again; the script takes that for `#REF!`, which is what Excel saves. That the script sees a difference was tried with two changed lists: one `*` left out of an order, and one `#REF!` changed in a formula.

**The saved files:**
- 119 files open without repair (`tools/excel-open-check.ps1`): 65 of `SheetSaveTests` (every operation on a made-up workbook and on files of the corpus with notes, charts, pictures, tables, a chart sheet and a macro project, each added to, renamed, with a sheet removed and after the undo), 18 of `RemovedTextTests`, and the 36 workbooks after all their edits.
- The 36 were compared with Sheets too, as Excel has them after the open: order, formulas, merged ranges and values are those of Sheets (9,020 values the same, 130 not compared). This was done by hand: the last state of each list as a list of its own, beside the saved file, and `-Compare`.
- The values in the other 83 files were not compared, and nobody looked at any of them.

Not in the lists: what Sheets refuses (10 moves that change nothing), undo, names of a single sheet, references over several sheets, charts and shapes. The formulas of the names of the workbook (`Block`, `Rate`) are never compared either, only the values of formulas that read them. For these see `testdata/sheets-manage` and the tests that compare Sheets with it.

### Files the app saved (5.3.4)

2027-01-02, Excel 16.0 (build 20625, German). The published (Native AOT) app changed the sheets of a small workbook with real keys and mouse on the Windows PC and saved it; how that looked is in [sheets-app-look.md](sheets-app-look.md), "Managing sheets (5.3.4)".

**4 of 4 files open without repair** (`pwsh -STA tools/excel-open-check.ps1`), and the order and names of the sheets, the hidden sheet, the formulas and the values are those Sheets shows for the same files, read by script sheet by sheet:

| What was done | What was compared besides |
|---|---|
| Two sheets added, two renamed, one of them to `Budget & Plan`, and the order changed | The name of the workbook and the series of the chart follow the new names |
| The sheet that another one reads deleted | The formula is `=#REF!+1` in both |
| The same file after undo and another save | The workbook as it was, with its chart |
| A sheet added in the German app in high contrast, and an entry | The new sheet is `Tabelle1` |
