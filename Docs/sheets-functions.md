# Functions of Raffica Sheets

Generated, not edited by hand: `dotnet run --project bench/sheets-corpus -c Release -- functions --out Docs/sheets-functions.md`.

A volatile function is calculated again after every change. "Excel cases" is the number of formulas in `testdata/sheets-functions/cases.tsv` that name the function and are compared with Excel's answer.

65 functions.

| Function | Arguments | Volatile | Excel cases |
| --- | --- | --- | --- |
| ABS | 1 | no | 37 |
| AND | 1 to 255 | no | 66 |
| AVERAGE | 1 to 255 | no | 34 |
| COLUMN | 0 to 1 | no | 8 |
| COLUMNS | 1 | no | 34 |
| CONCAT | 1 to 254 | no | 16 |
| CONCATENATE | 1 to 255 | no | 12 |
| COUNT | 1 to 255 | no | 68 |
| COUNTA | 1 to 255 | no | 206 |
| COUNTIF | 2 | no | 193 |
| COUNTIFS | 2 to 254, in steps of 2 | no | 12 |
| DATE | 3 | no | 45 |
| DAY | 1 | no | 15 |
| FILTER | 2 to 3 | no | 113 |
| FIND | 2 to 3 | no | 20 |
| HEX2DEC | 1 | no | 27 |
| HOUR | 1 | no | 10 |
| IF | 2 to 3 | no | 170 |
| IFERROR | 2 | no | 64 |
| IFNA | 2 | no | 19 |
| INDEX | 2 to 4 | no | 229 |
| INDIRECT | 1 to 2 | yes | 98 |
| INT | 1 | no | 35 |
| ISBLANK | 1 | no | 56 |
| ISERROR | 1 | no | 16 |
| ISNUMBER | 1 | no | 33 |
| ISTEXT | 1 | no | 16 |
| LEFT | 1 to 2 | no | 25 |
| LEN | 1 | no | 84 |
| LET | 3 to 253, in steps of 2 | no | 39 |
| LOWER | 1 | no | 19 |
| MATCH | 2 to 3 | no | 357 |
| MAX | 1 to 255 | no | 33 |
| MID | 3 | no | 21 |
| MIN | 1 to 255 | no | 33 |
| MINUTE | 1 | no | 10 |
| MOD | 2 | no | 53 |
| MONTH | 1 | no | 10 |
| NOT | 1 | no | 22 |
| NOW | 0 | yes | 2 |
| OFFSET | 3 to 5 | yes | 122 |
| OR | 1 to 255 | no | 32 |
| REPT | 2 | no | 48 |
| RIGHT | 1 to 2 | no | 12 |
| ROUND | 2 | no | 53 |
| ROW | 0 to 1 | no | 25 |
| ROWS | 1 | no | 109 |
| SEARCH | 2 to 3 | no | 50 |
| SECOND | 1 | no | 13 |
| SEQUENCE | 1 to 4 | no | 65 |
| SORT | 1 to 4 | no | 152 |
| SORTBY | 2, 3, 5, 7, … 253 | no | 36 |
| SUBSTITUTE | 3 to 4 | no | 23 |
| SUBTOTAL | 2 to 255 | no | 50 |
| SUM | 1 to 255 | no | 565 |
| SUMIF | 2 to 3 | no | 90 |
| SUMIFS | 3 to 255, in steps of 2 | no | 12 |
| TODAY | 0 | yes | 1 |
| TRIM | 1 | no | 12 |
| UNIQUE | 1 to 3 | no | 41 |
| UPPER | 1 | no | 12 |
| VLOOKUP | 3 to 4 | no | 147 |
| XLOOKUP | 3 to 6 | no | 127 |
| XMATCH | 2 to 4 | no | 1195 |
| YEAR | 1 | no | 14 |
