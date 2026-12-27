# What Excel gives for the functions of the engine

`ExcelFunctionTests` calculates every case with the engine of Raffica Sheets and compares it with what Microsoft Excel gave.

| File | Content |
| --- | --- |
| `inputs.tsv` | The sheet `Inputs`: `cell<TAB>value` per line. A number has a decimal point; `TRUE`, `FALSE` and error names are themselves; a text behind an apostrophe or any other text is a text; a value behind `=` is a formula; `hidden<TAB>row` hides a row. |
| `cases.tsv` | One formula per line, in its file form and without `=`. Each stands alone in `A1` of an empty sheet `Case`: as an array formula (what spills is compared), or as a normal formula when the line starts with `=`. |
| `excel.tsv` | Excel's answers: `line<TAB>row<TAB>col<TAB>kind<TAB>value<TAB>text`. Written by the script only, never edited. |

After a change of `inputs.tsv` or `cases.tsv`, on a Windows PC with Excel and no Excel open:

```
pwsh tools/excel-function-probe.ps1
```

Numbers are compared as Excel compares them and as the General format shows them; texts, logical values and errors exactly.
The words of logical values are those of the Excel that answers (`"WAHR"`, `"FALSCH"`); the test puts `"TRUE"` and `"FALSE"` in their place, in the formulas and in the inputs.
A function has at least five cases. There is no case whose result changes between two runs (`NOW` and `TODAY` are tested on their own).
The answers are those of Excel 16.0 build 20625 with a German user interface (2026-12-27).

## Where Raffica Sheets differs from Excel

These are not in `cases.tsv`.

| Formula | Excel | Raffica Sheets |
| --- | --- | --- |
| `TRUE&""`, `LEFT(TRUE,3)` and other texts of a logical value | `WAHR`, `WAH` (the language of the user interface) | `TRUE`, `TRU` |
| `IF("TRUE",1,2)`, `AND("TRUE")` | `#VALUE!` in a German Excel, which takes `"WAHR"` | 1 and TRUE; `"WAHR"` is no logical value |
| `(-1)^10000000000`, `(-1)^1000000000000`, `(-1)^1E+15`, `(-1)^2^50` | `#NUM!` | 1 |
| `(-1)^2^31`, `(-1)^2^40`, `(-1)^2^53` | 1 | 1 (the same; only the exponents above are refused by Excel) |
| Several areas, `(A1,A2)`, outside of a function that takes any number of values | calculated by some functions, such as `COUNT` | taken by the aggregate functions only, elsewhere refused |
| `LET`, `A1#` and functions that are not implemented yet | calculated | refused |
| `LEN`, `LEFT`, `RIGHT`, `MID`, `FIND`, `SEARCH` of a text with a character outside the Basic Multilingual Plane (an emoji), in a workbook with compatibility version 2 (new workbooks) | it counts as one character | refused (in a file without that setting both count two) |
| A text that names a date with the name of a month (`YEAR("4. März 2026")`, `"Mär 4"`), without a year (`"4/3"`, `"4.3"`), as month and year (`"3/2026"`) or with spaces (`"4. 3. 2026"`), where a number is wanted | the number of the date (which names it knows depends on its language) | refused |
| A text that only looks like one of those (`"Item 4 May"`, `"13/13"`, `"Mittwoch 4. März 2026"`) | `#VALUE!` in a German Excel | refused |
| `SEARCH("A","ᴬ")` and other compatibility forms of a letter (superscripts, modifier letters, Arabic presentation forms, CJK radicals) | found | `#VALUE!` |
| A formula that would hold more than 40,000,000 array values or make more than 100,000,000 characters of texts | calculated, or out of memory | refused |

Refused means that the engine gives no value of its own: the stored result of the file stays, and a formula without one shows `#NAME?`.
