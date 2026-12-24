# What Excel shows for number formats

The number formats of Raffica Sheets (`src/Raffica.Sheets.Engine/Formats`) are checked against Excel: Excel is the rule where ECMA-376 is silent. All values and codes are made up.

- `cases.tsv`: one case a line, `value<TAB>code<TAB>date1904` (a number with a decimal point, or a text behind an apostrophe; a code in its file form; 0 or 1).
- `excel.tsv`: the same lines with the text Excel shows (`Range.Text`, column width 60, decimal point and thousands comma) as a fourth field. Never edited by hand.

`pwsh tools/excel-format-probe.ps1` writes `excel.tsv` anew (Windows, Excel; it fails when Excel refuses a code). `ExcelAgreementTests.EveryProbedCaseEqualsExcel` compares every line: a cell full of `#` is `IsOverflow`, and at a fill the character may stand as often as Excel repeats it. The current file is from Excel 16.0 build 20625 with German regional settings: names without `[$-409]` are German, `/` in a date is a dot, and `[$-F800]` and `[$-F400]` are `dddd, d. MMMM yyyy` and `HH:mm:ss`. The test sets a culture of the same form.

## How a case has to be written

Excel swaps a code that equals a built-in format for the one of the regional settings, so on a German Windows some codes do not come back as they were set:

- `$` and `"$"` become `€`, and the whole code its German form. The cases use `\$` or `[$$-409]`.
- `#,##0_);(#,##0)`, `_(* #,##0_);...` and `_(* #,##0.00_);...` become the German built-in formats. The cases have an empty text `""` in the first section, which changes nothing that is shown.
- `h:mm`, `h:mm:ss`, `m/d/yyyy`, `d-mmm-yy`, `d-mmm` and `mmm-yy` become the German built-in formats (`hh:mm`, `dd. mmm yy`). The cases have an empty text or `[$-409]`. For the format numbers 15 to 17 and 20 to 22 Sheets keeps the forms of the standard in every language, so a German Excel shows `01:09` where Sheets shows `1:09`.
- `;[>5]0` and `;[>5]0;` are one name for Excel: whichever a workbook has first decides what both show. The cases have the first form only.

A workbook takes about 200 custom formats and refuses every one after that; the script starts a new workbook in time.

## Not in the cases

| What | Why |
|---|---|
| Logical values and errors | German Excel shows `WAHR` and `#NV`; a file holds, and Sheets shows, `TRUE` and `#N/A`. Excel shows a logical value like a text and an error always plain. `DateFormatTests` holds it. |
| Colours | `Range.Text` has none. They were read once from a PDF Excel exported (a colour behind the digits counts, one before an `@` does not colour a number) and from `Workbook.Colors` (the 56 colours). A text without a section of its own has the colour of a first section that is nothing but `General`, a colour, or both. `NumberFormatTests` and `DateFormatTests` hold them. |
| `0.00` of 1E+300 | Too wide for the column, so Excel shows `#`. Sheets gives the digits and the grid decides whether they fit. The same holds for `[h]` of 1E+60, up to the 255 digits of the widest column. |

These are not supported, so Sheets shows the General form:

| Code | Why |
|---|---|
| `[DBNum1]0` and `[$-D000000]0` | Other digits than 0 to 9. |
| `[>]0`, `[>a]0`, `[=>5]0`, `[>=1,5]0` | Not a condition; what Excel makes of it follows no rule. |
| `# ?/?0`, `# ?0/?0`, `# ?/08` | A denominator of mixed places; Excel shows 0.5 as `1/20` or `4/0`. |
| `5,0`, `0.5,`, `0E+5`, `0 5/8` | A digit from 1 to 9 without quotation marks in a section with a comma or an E, or in a fraction before or behind its denominator: Excel takes it for a digit of the number (1234567 as `5,0` is `51,234,567`). |
| `General 5`, `General\ m2`, `5 General` | A digit beside `General` without quotation marks: Excel refuses it, and does not open a file that has it. `General" m2"` is supported. |
| `.E+0` | No place for a digit; Excel shows `.E+2` for 5. |
| More than 255 characters, `0E`, `0:0`, `0.0 ?/?`, `0@`, digits or a date in the fourth section, two colours, conditions or `[$...]` in a section | Excel refuses them. |
| `:.`, `x:.` | A colon before a dot without a digit: Excel takes the dot for that of a time and shows no number. |
| `[$-419]mmm`, `[$-411]dddd` | A language whose names are not in `DateNames` (English, German, French, Spanish, Italian, Dutch, Portuguese, Polish, Czech, Danish, Swedish, Norwegian, Finnish, Hungarian, Turkish). The same language with digits only, `[$-419]dd.mm.yyyy`, is supported. |
| `[$-1060409]d`, `[$-2000409]d`, `b`, `e`, `g`, `n` | Other calendars and digits. |
| `d [h]`, `[h] d h`, `[m] h`, `[s] m:ss`, `[h] AM/PM` | The time passed behind another part, or beside another part of the clock: Excel refuses some and shows numbers without a rule for the rest. |
| `AM/PMA/P` | Two of them side by side show one. |
| `ss.0000`, `/d`, `.d`, `yyyy 0`, `d5`, `d%`, `d@`, `General d` | Excel refuses them, or makes nothing of them that follows a rule. |
| `[>5]d;0;0` | Whether Excel overlooks a third section depends on the bytes of the first (see below), which are not known for a date. |
| `[$-F800]d;0;0;[$-409]@` | A form of the system and a text section with a `[$...]`: Excel's answer was not looked for. |

## What Excel does that looks like an error

Sheets does the same, because the sign or the number would differ otherwise:

- A third section that takes as many bytes in Excel as the first one with its condition is overlooked, when the second has no condition: `[=-5]_)?;0;\x#0 0x` of -10 is `-10`, with one character less behind it `10`. `SectionSize` counts the bytes.
- A section with a condition behind an empty first section shows no number, only `#`.
- A negative number that its section rounds to zero goes to the section of the number without its sign: `[>0.2]0.00;0` of -0.3 is `0.30`.
- The whole number before a fraction has 15 digits, the fraction is that of the number itself: 99999999999999.98 as `0 ??/60` is `100000000000000 59/60`.
- 1900 has a 29 February (60), 1 January 1900 is a Sunday, and 0 is the 0 January 1900, a Saturday.
- In the 1904 system a negative date is shown: that of the number without its sign, with a minus sign before it (`-1904-01-02` for -1). In the 1900 system it cannot be shown, but the time passed alone can (`[h]` of -1.5 is `-36`).
- An `m` or `mm` is the minutes only once behind each `h` (or the first `s`) and right before an `s`: `h m m` is hour, minutes, month. AM/PM and literals between them do not count.
- With AM/PM only the hour right before it and the last hour of the section count to twelve: `h h AM/PM` of 0.75 is `18 6 PM`.
- `A/P` shows the letters as the code writes them; with a language it is AM/PM of that language.
- The language of the first section is the one of all sections, whatever the others name. The same goes for `[$-F800]` and `[$-F400]`: they count only in the first section, and then also stand in for every other section that has a `[$...]` of any kind.
- A time is rounded to the smallest unit the section shows, hours to whole seconds. Half a unit is added first and the parts are taken from the sum one after the other; the order of the multiplications decides the numbers right between two seconds (`DateRenderer`).
- The hours or minutes passed can be a whole one too many or too few where the smaller part is rounded over: 4.083327546296296 (97:59:59.5) as `[h]:mm:ss` is `98:59:59`, 0.0006886574074074074 (59.5 seconds) as `[m]:ss` is `1:59`, and 0.006244212962962963 (8:59.5) is `8:00`. Excel rounds the two parts apart from each other; the cases have about 200 such values.
- A text whose section adds anything to it is shown only up to 255 characters in all, then as `#`.
- A section of nothing but an empty currency shows nothing: `[Red][$-409]` of 3 is empty and of -9 is `-`.

## Known differences

About 16,000 codes put together at random and 20,000 made to find the length of a section were compared as well, and for the dates about 25,000 random codes with 110,000 values and 14,000 numbers right between two seconds (not kept here). One thing still differs:

- The rest of a number that lies a hair below the half between two numerators over a denominator that is a number: Excel shows 4.7665 as `4 767/1000` and 27.6495 as `27 649/1000`, and no rule was found for which way it goes. Sheets shows the General form of such a number (`4.7665`) instead of a fraction that may be another one than Excel's. A test (`AFractionThatExcelMayShowOtherwiseShowsTheGeneralForm`) holds this; the cases have no such number. Of 2,500 numbers chosen for this 1,949 are shown so and the others equal Excel. A code without a place for the whole number (`?/1000`) is not concerned: 2,000 such numbers equal Excel.

A code without a language in a culture that is not in `DateNames` has the names of .NET, which can differ from Excel's (the German `Mär` for `Mrz`); no Excel with such settings was asked.
