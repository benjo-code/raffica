# What Excel gives for the functions of the engine

`ExcelFunctionTests` calculates every case with the engine of Raffica Sheets and compares it with what Microsoft Excel gave.

| File | Content |
| --- | --- |
| `inputs.tsv` | The sheet `Inputs`: `cell<TAB>value` per line. A number has a decimal point; `TRUE`, `FALSE` and error names are themselves; a text behind an apostrophe or any other text is a text; a value behind `=` is a formula; `hidden<TAB>row` hides a row. |
| `cases.tsv` | One formula per line, in its file form and without `=`. Each stands alone in `A1` of an empty sheet `Case`, as an array formula (what spills is compared). |
| `excel.tsv` | Excel's answers: `line<TAB>row<TAB>col<TAB>kind<TAB>value<TAB>text`. Written by the script only, never edited. |

After a change of `inputs.tsv` or `cases.tsv`, on a Windows PC with Excel and no Excel open:

```
pwsh tools/excel-function-probe.ps1
```

Numbers are compared as Excel compares them and as the General format shows them; texts, logical values and errors exactly.
A function has at least five cases. There is no case whose result changes between two runs (`NOW` and `TODAY` are tested on their own).
The answers are those of Excel 16.0 build 20625 with a German user interface (2026-12-27).

## Where Raffica Sheets differs from Excel

These are not in `cases.tsv`.

| Formula | Excel | Raffica Sheets |
| --- | --- | --- |
| `TRUE&""` | `WAHR` (the language of the user interface) | `TRUE` |
| `(-1)^10000000000`, `(-1)^1000000000000`, `(-1)^1E+15`, `(-1)^2^50` | `#NUM!` | 1 |
| `(-1)^2^31`, `(-1)^2^40`, `(-1)^2^53` | 1 | 1 (the same; only the exponents above are refused by Excel) |
| `2.2250738585072E-308` and other constants below the smallest normal number | 0 | the formula is not read and gives `#NAME?` |
| Several areas, `(A1,A2)`, outside of a function that takes any number of values | calculated by some functions, such as `COUNT` | taken by the aggregate functions only, elsewhere refused |
| `LET`, `A1#` and functions that are not implemented yet | calculated | refused |

Refused means that the engine gives no value of its own: the stored result of the file stays, and a formula without one shows `#NAME?`.
