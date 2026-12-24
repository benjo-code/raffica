# What Excel shows for number formats

The number formats of Raffica Sheets (`src/Raffica.Sheets.Engine/Formats`) are checked against Excel: Excel is the rule where ECMA-376 is silent. All values and codes are made up.

- `cases.tsv`: one case a line, `value<TAB>code<TAB>date1904` (a number with a decimal point, a code in its file form, 0 or 1).
- `excel.tsv`: the same lines with the text Excel shows (`Range.Text`, column width 60, decimal point and thousands comma) as a fourth field. Never edited by hand.

`pwsh tools/excel-format-probe.ps1` writes `excel.tsv` anew (Windows, Excel; it fails when Excel refuses a code). `ExcelAgreementTests.EveryProbedCaseEqualsExcel` compares every line: a cell full of `#` is `IsOverflow`, and at a fill the character may stand as often as Excel repeats it. The current file is from Excel 16.0 build 20625 with German regional settings.

## How a case has to be written

Excel swaps a code that equals a built-in format for the one of the regional settings, so on a German Windows some codes do not come back as they were set:

- `$` and `"$"` become `€`, and the whole code its German form. The cases use `\$` or `[$$-409]`.
- `#,##0_);(#,##0)`, `_(* #,##0_);...` and `_(* #,##0.00_);...` become the German built-in formats. The cases have an empty text `""` in the first section, which changes nothing that is shown.

A workbook takes about 200 custom formats and refuses every one after that; the script starts a new workbook in time.

## Not in the cases

| What | Why |
|---|---|
| Dates, times, `[$-F800]` and the built-in formats 14 to 22 and 45 to 47 | They come with the date formats. |
| Texts, logical values and errors | The probe takes numbers. German Excel shows `WAHR` and `#NV`; a file holds, and Sheets shows, `TRUE` and `#N/A`. |
| Colours | `Range.Text` has none. They were read once from a PDF Excel exported (a colour behind the digits counts, one before an `@` does not colour a number) and from `Workbook.Colors` (the 56 colours). `NumberFormatTests` holds them. |
| `0.00` of 1E+300 | Too wide for the column, so Excel shows `#`. Sheets gives the digits and the grid decides whether they fit. |

These are not supported, so Sheets shows the General form:

| Code | Why |
|---|---|
| `[DBNum1]0` and `[$-D000000]0` | Other digits than 0 to 9. |
| `[>]0`, `[>a]0`, `[=>5]0`, `[>=1,5]0` | Not a condition; what Excel makes of it follows no rule. |
| `# ?/?0`, `# ?0/?0`, `# ?/08` | A denominator of mixed places; Excel shows 0.5 as `1/20` or `4/0`. |
| `.E+0` | No place for a digit; Excel shows `.E+2` for 5. |
| More than 255 characters, `0E`, `0:0`, `0.0 ?/?`, `0@`, digits in the fourth section, two colours or conditions in a section | Excel refuses them. |

## Known differences

About 6,000 codes put together at random were compared as well (not kept here). What still differs:

- A section for negative numbers shows its sign in a few codes of several sections, for example `[=-5]_)?;0;\x#0 0x` of -10 (Excel `-10`, Sheets `10`). No rule was found: with a small change of another section the sign is gone.
- A number of 1E+13 or more with a whole number and a fraction: Excel rounds the whole number to 15 digits and still shows the rest (55895492133007.98 as `55895492133008 and 59/60`); Sheets shows `55895492133007 and 59/60`.
- `?/?` near the largest numerator (2,147,483,647): Excel shows 1000000000.33 as `3000000001/3`, Sheets as `2000000001/2`.
- One code of a percent sign with a fraction and a whole number of 13 digits, which Excel does not show.
