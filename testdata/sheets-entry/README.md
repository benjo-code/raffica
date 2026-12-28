# What a typed text becomes

What Raffica Sheets makes of an entry (`src/Raffica.Sheets.Editing/Entry`) is compared with Excel. All entries are made up.

- `inputs.tsv`: one case a line, `typed<TAB>code<TAB>date1904` (what is typed; the number format of the cell before, in its file form; 0 or 1).
- `excel.tsv`: the same lines with four more fields: the kind (`number`, `text`, `bool`, `error`, `formula`, `empty`, or `refused`), the value, the number format of the cell afterwards and the text it shows. Never edited by hand.

`pwsh tools/excel-edit-probe.ps1 -Entry` writes `excel.tsv` anew (Windows, Excel). The current file is from Excel 16.0 build 20625 with German regional settings, asked on 2026-12-28. The script enters through `Range.FormulaLocal`, which stands in for the keyboard: what differs there is listed below.

`EntryTests.EveryProbedEntryIsExcelsOrKeptAsText` compares every line. An entry is a number or a date only when Excel has the same one, and when the cell then shows what was typed or the formula bar does. Everything else is the text that was typed, and has the note "kept as text" where Excel makes something else of it.

- **The year of the probe is in the answers.** A day without a year (`1-2`, `24.12`, `24. Dezember`) is one of the current year in Excel, so these lines change when the script runs in another year. Sheets keeps all of them as text.
- **Dates that begin with the year and have slashes** (`2026/12/24` in ja-JP, zh-CN and en-ZA) are inferred too. A short date with spaces or with a point at the end (hr-HR, hu-HU, ko-KR, sk-SK) and the Arabic one with marks of direction are not read and stay a text.
- **American forms are inferred.** The Excel that was asked has German settings. `EntryTests.AmericanFormsAreReadInTheirWay` holds the same forms with the separators, the currency and the order of the date of en-US, and no Excel has confirmed them.

## Where Sheets differs on purpose

| Typed | Excel | Sheets |
|---|---|---|
| `0443`, `+5`, `1,50`, ` 5`, `(5)`, more than 15 digits (also with zeros at the end, and in a cell with `0`) | a number | text with the note: it would be shown otherwise, or be no id any more |
| `1-2`, `3.4.10`, `24. Dez 2026`, `24/12/2026` | a date | text with the note; a date has a year of four digits and the form of the culture or of ISO 8601 |
| `1E5`, `1:2`, `1:30 pm` | a number or a time | text with the note; with a sign in the exponent (`1E+05`), two digits for the minutes and capitals it is one |
| `12,5%`, `5,5 €`, `1.234,5` | shown with two decimals | the format has the decimals that were typed |
| `€5`, `5 %` | shown as `5` and `5%` | shown as typed |
| `24.12.2026`, `9:05` | a built-in format, which follows the regional settings of whoever opens the file | a format with the form that was typed |
| `5` in a cell with `0%`, `0443` in one with `yyyy-mm-dd`, a date in one with `0%` | 500%, a day of 1901, the date with its format | text with the note; the format of a cell that has one stays |
| `TRUE`, `#N/A` and the other English words | text (German Excel) | the value: Sheets shows these words in every language |
| `WAHR`, `#NV` and the other German words | the value | text with the note |
| `=SUMME(1;2)`, `=1,5` | a formula (German Excel) | refused: formulas are typed with English names and commas |
| `=LAMBDA(x,x+1)(1)`, `=LET(f,LAMBDA(x,x),f(1))` | a formula | refused: a file marks the parameters, which Sheets does not read yet |

## Not in the cases

| What | Why |
|---|---|
| `+A1`, `-A1`, `@A1` and ` =1+1` as formulas | `FormulaLocal` gives a text. At the keyboard Excel makes formulas of them; Sheets keeps a text without a note. |
| `5` typed into a cell with `0%` | At the keyboard Excel adds the percent sign (an option), `FormulaLocal` does not. Sheets keeps a text. |
| Digits of other scripts | Excel reads Arabic and Bengali ones as numbers. Sheets keeps a text without a note. |
| Tabs and line breaks | The files have one case a line. |
