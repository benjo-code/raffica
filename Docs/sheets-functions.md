# Functions of Raffica Sheets

Generated, not edited by hand: `dotnet run --project bench/sheets-corpus -c Release -- functions --out Docs/sheets-functions.md`.

A volatile function is calculated again after every change. "Excel cases" is the number of formulas in `testdata/sheets-functions/cases.tsv` that name the function and are compared with Excel's answer.

65 functions.

| Function | Arguments | Volatile | Excel cases |
| --- | --- | --- | --- |
| ABS | 1 | no | 195 |
| AND | 1 to 255 | no | 78 |
| AVERAGE | 1 to 255 | no | 52 |
| COLUMN | 0 to 1 | no | 10 |
| COLUMNS | 1 | no | 40 |
| CONCAT | 1 to 254 | no | 30 |
| CONCATENATE | 1 to 255 | no | 22 |
| COUNT | 1 to 255 | no | 82 |
| COUNTA | 1 to 255 | no | 334 |
| COUNTIF | 2 | no | 207 |
| COUNTIFS | 2 to 254, in steps of 2 | no | 32 |
| DATE | 3 | no | 65 |
| DAY | 1 | no | 17 |
| FILTER | 2 to 3 | no | 297 |
| FIND | 2 to 3 | no | 49 |
| HEX2DEC | 1 | no | 49 |
| HOUR | 1 | no | 12 |
| IF | 2 to 3 | no | 834 |
| IFERROR | 2 | no | 419 |
| IFNA | 2 | no | 91 |
| INDEX | 2 to 4 | no | 636 |
| INDIRECT | 1 to 2 | yes | 108 |
| INT | 1 | no | 37 |
| ISBLANK | 1 | no | 181 |
| ISERROR | 1 | no | 126 |
| ISNUMBER | 1 | no | 37 |
| ISTEXT | 1 | no | 18 |
| LEFT | 1 to 2 | no | 40 |
| LEN | 1 | no | 86 |
| LET | 3 to 253, in steps of 2 | no | 51 |
| LOWER | 1 | no | 21 |
| MATCH | 2 to 3 | no | 738 |
| MAX | 1 to 255 | no | 45 |
| MID | 3 | no | 40 |
| MIN | 1 to 255 | no | 47 |
| MINUTE | 1 | no | 12 |
| MOD | 2 | no | 63 |
| MONTH | 1 | no | 12 |
| NOT | 1 | no | 23 |
| NOW | 0 | yes | 2 |
| OFFSET | 3 to 5 | yes | 156 |
| OR | 1 to 255 | no | 46 |
| REPT | 2 | no | 112 |
| RIGHT | 1 to 2 | no | 23 |
| ROUND | 2 | no | 63 |
| ROW | 0 to 1 | no | 27 |
| ROWS | 1 | no | 198 |
| SEARCH | 2 to 3 | no | 80 |
| SECOND | 1 | no | 15 |
| SEQUENCE | 1 to 4 | no | 181 |
| SORT | 1 to 4 | no | 260 |
| SORTBY | 2, 3, 5, 7, … 253 | no | 128 |
| SUBSTITUTE | 3 to 4 | no | 85 |
| SUBTOTAL | 2 to 255 | no | 66 |
| SUM | 1 to 255 | no | 899 |
| SUMIF | 2 to 3 | no | 110 |
| SUMIFS | 3 to 255, in steps of 2 | no | 20 |
| TODAY | 0 | yes | 1 |
| TRIM | 1 | no | 14 |
| UNIQUE | 1 to 3 | no | 119 |
| UPPER | 1 | no | 14 |
| VLOOKUP | 3 to 4 | no | 718 |
| XLOOKUP | 3 to 6 | no | 477 |
| XMATCH | 2 to 4 | no | 1477 |
| YEAR | 1 | no | 16 |
