# What Excel shows for number formats

The number formats of Raffica Sheets (`src/Raffica.Sheets.Engine/Formats`) are checked against Excel: Excel is the rule where ECMA-376 is silent. All values and codes are made up.

- `cases.tsv`: one case a line, `value<TAB>code<TAB>date1904` (a number with a decimal point, a code in its file form, 0 or 1).
- `excel.tsv`: the same lines with the text Excel shows (`Range.Text`, column width 60, decimal point and thousands comma) as a fourth field. Never edited by hand.

`pwsh tools/excel-format-probe.ps1` writes `excel.tsv` anew (Windows, Excel; it fails when Excel refuses a code). `ExcelAgreementTests.EveryProbedCaseEqualsExcel` compares every line: a cell full of `#` is `IsOverflow`, and at a fill the character may stand as often as Excel repeats it. The current file is from Excel 16.0 build 20625 with German regional settings.

## How a case has to be written

Excel swaps a code that equals a built-in format for the one of the regional settings, so on a German Windows some codes do not come back as they were set:

- `$` and `"$"` become `€`, and the whole code its German form. The cases use `\$` or `[$$-409]`.
- `#,##0_);(#,##0)`, `_(* #,##0_);...` and `_(* #,##0.00_);...` become the German built-in formats. The cases have an empty text `""` in the first section, which changes nothing that is shown.

- `;[>5]0` and `;[>5]0;` are one name for Excel: whichever a workbook has first decides what both show. The cases have the first form only.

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
| `5,0`, `0.5,`, `0E+5`, `0 5/8` | A digit from 1 to 9 without quotation marks in a section with a comma or an E, or in a fraction before or behind its denominator: Excel takes it for a digit of the number (1234567 as `5,0` is `51,234,567`). |
| `General 5`, `General\ m2`, `5 General` | A digit beside `General` without quotation marks: Excel refuses it, and does not open a file that has it. `General" m2"` is supported. |
| `.E+0` | No place for a digit; Excel shows `.E+2` for 5. |
| More than 255 characters, `0E`, `0:0`, `0.0 ?/?`, `0@`, digits in the fourth section, two colours or conditions in a section | Excel refuses them. |

## What Excel does that looks like an error

Sheets does the same, because the sign or the number would differ otherwise:

- A third section that takes as many bytes in Excel as the first one with its condition is overlooked, when the second has no condition: `[=-5]_)?;0;\x#0 0x` of -10 is `-10`, with one character less behind it `10`. `SectionSize` counts the bytes.
- A section with a condition behind an empty first section shows no number, only `#`.
- A negative number that its section rounds to zero goes to the section of the number without its sign: `[>0.2]0.00;0` of -0.3 is `0.30`.
- The whole number before a fraction has 15 digits, the fraction is that of the number itself: 99999999999999.98 as `0 ??/60` is `100000000000000 59/60`.
- A section of nothing but an empty currency shows nothing: `[Red][$-409]` of 3 is empty and of -9 is `-`.

## Known differences

About 16,000 codes put together at random and 20,000 made to find the length of a section were compared as well (not kept here). One thing still differs:

- The rest of a number that lies a hair below the half between two numerators over a denominator that is a number: Excel shows 4.7665 as `4 767/1000` and 27.6495 as `27 649/1000`, and no rule was found for which way it goes. Sheets shows the General form of such a number (`4.7665`) instead of a fraction that may be another one than Excel's. A test (`AFractionThatExcelMayShowOtherwiseShowsTheGeneralForm`) holds this; the cases have no such number. Of 2,500 numbers chosen for this 1,949 are shown so and the others equal Excel. A code without a place for the whole number (`?/1000`) is not concerned: 2,000 such numbers equal Excel.
