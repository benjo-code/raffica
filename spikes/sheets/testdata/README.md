# Test file generator

Writes every file the Sheets spikes read, deterministically: seed 4242, every number derived from text or from (seed, row) goes through FNV-1a (never `string.GetHashCode`), fixed package timestamps, a fixed part order. Two runs of the same build give the same SHA-256 for every file (checked 2026-12-21: all nine files equal).

```
dotnet run --project spikes/sheets/testdata -c Release -- generate --out artifacts/spikes/sheets
dotnet run --project spikes/sheets/testdata -c Release -- verify artifacts/spikes/sheets
```

`generate` takes about 20 s and writes about 340 MB (git-ignored under `artifacts/`; nothing here is committed, `rules.xlsx` is 4.7 MB). `verify` exits 0 when every file has the shape below and the SHA-256 of `manifest.json`, otherwise 1 with the first broken rule as `Rule: detail` (exit 2 for a bad command line or a crash). Its rules: `AwkwardValuesPresent`, `VariantsAgree`, `WorkbookShape`, `ManifestListsVolatileCone`, `EditCellsHaveTheirDependents`.

## Files

| File | What |
|---|---|
| `firewall-50k.csv` | 50,000 rules and a header, comma, UTF-8 without BOM, CRLF, a trailing empty 17th column on every record |
| `firewall-50k-de-1252.csv` | the same rows, semicolon, decimal comma (hit count), Windows-1252; a character it cannot hold (the emoji) is one `?` per code point, as Excel writes it |
| `firewall-50k-de-utf8bom.csv` | the same, semicolon, decimal comma, UTF-8 with BOM |
| `firewall-1m.csv` | 1,000,000 rules, same shape; starts with the bytes of `firewall-50k.csv` (row i is a pure function of (seed, i)) |
| `firewall-50k.values.tsv` | the exact text of every cell of the 50k export, the oracle of the CSV spike: 17 cells a line, tab-separated, `\t`, `\n` and `\\` escaped, LF line ends |
| `rules.xlsx` | the 50k rules as sheet `Rules`: frozen first row, autofilter, three conditional-formatting rules (action `deny` red, `any` in an address column amber, hit count 0 grey), column widths. Ids, ports and hit counts that are plain numbers are numbers; everything else (`0443`, `1-2`, a 17-digit id, dates) is text |
| `formulas.xlsx` | sheets `Rules` (as above), `Lookup` (1,000 ports to service names, settings in D:E) and `Calc` (510,225 formulas, listed below) |
| `formulas-1m.xlsx` | sheet `Rules` with 1,000,000 rules and one shared formula (`t="shared"`, master `Q2`, range `Q2:Q1000001`) in column Q |
| `manifest.json` | seed, SHA-256 of every file above, `editFew`, `editMany`, `viewport`, `volatileCone`, `awkward`, and `spills` (the size of each spill range) |

Every formula carries the placeholder cached value `0`, and there is no `calcChain` and no `calcPr` (Excel recalculates; the values come from a recalc, see spec section 4.2). The `_xlfn.` prefixes are written as Excel writes them: `XLOOKUP`, `XMATCH`, `UNIQUE`, `SORTBY`, `SEQUENCE`, `LET` (its names as `_xlpm.`), `ANCHORARRAY` (the `#` operator) with `_xlfn.`, and `FILTER` and `SORT` with `_xlfn._xlws.`. A spilling formula is `<c cm="1"><f t="array" ref="...">` with `xl/metadata.xml` (the `XLDAPR` type) and a placeholder `0` in each spilled cell.

## The columns (CSV and `Rules` sheet)

`rule id`, `name`, `enabled`, `action`, `source zone`, `source address`, `destination zone`, `destination address`, `service`, `port`, `protocol`, `schedule`, `hit count`, `last hit`, `created`, `comment`, and an unnamed empty 17th column (CSV only). Column `hit count` is the only decimal one (every 41st rule carries a fractional rate such as `48.5`), which gives the German variants a decimal comma. Version-like values (`1.10`) are in `comment`, which is not a decimal column, so they stay `1.10` in every variant.

## The awkward values

`manifest.awkward.<kind>` lists the first 200 cells of each kind as `"<row>:<col>"` (0-based; row 0 is the header, so rule k is row k; columns 0 to 16). `verify` recomputes every list from the values file and requires at least 20 cells of each kind:

| Kind | Where | Example |
|---|---|---|
| `ipv4`, `ipv6`, `subnet`, `addressRange`, `any`, `list` | cols 5 and 7 (`any` also 8 to 10) | `172.96.228.117`, `2001:db8:00ab::3f`, `10.7.0.0/24`, `10.0.1.5-10.0.2.9`, `any`, `10.0.0.1, 10.0.1.0/24` |
| `portRange`, `leadingZeroPort` | col 9 | `1-2`, `10-12`, `8080-8090`; `0443` |
| `versionLike` | col 15 | `1.10`, `1.0.10` |
| `longId` | col 0 | 16 to 19 digits |
| `leadingEquals`, `leadingPlus`, `leadingMinus`, `leadingAt` | col 15 | `=1+1`, `+49 170 5551234`, `-5 dB`, `@SUM(A1)` |
| `comma`, `quote`, `semicolon`, `umlaut`, `emoji` | col 1 (name) | `Web, DMZ access 4`, `Allow "legacy" app 6` |
| `multilineComment` | col 15 | three lines |
| `isoDate`, `germanDate` | cols 13 and 14 | `2026-03-14`, `21.12.2026` |
| `emptyCell`, `trailingEmptyColumn` | cols 0 to 15, col 16 | an unhit rule has no `last hit` |

No text of a real file is used: every value is synthetic.

## The formula workbook

`Lookup`: `E2` is the default service (read by the 50,000 `XLOOKUP` formulas: `editMany`), `E4` the minimum hits (read by the ten formulas of `Calc!O2:O11`: `editFew`), `E6` starts the chain. `Calc`, per rule (rows 2 to 50001): A `XLOOKUP`, B `VLOOKUP`, C `INDEX`/`MATCH`, D `LEFT`/`FIND`/`TRIM`/`IFERROR`, E `MID`, F `SUBSTITUTE`, G `LEN`/`TRIM`, H `IF`/`AND`/`OR`, I the running sum `SUM(Rules!$M$2:M<n>)`, J `XMATCH`; K the 10,000-cell chain; `L2:L9` the volatile cells (`NOW`, `TODAY`, `OFFSET`, `INDIRECT` and three cells that read them); `O2:O11` `COUNTIFS` per zone; `Q2:T101` `COUNTIFS` and `SUMIFS` per zone pair; the spilling formulas `V2` (`FILTER` of the deny rules), `AA2` (`UNIQUE` of the services), `AC2` (`SORT` of `UNIQUE`), `AE2` (`SORTBY`), `AG2` (`SEQUENCE`), `AK2` (`LET`) and `AM2` (`SUM` of the `#` of `AG2`).

`volatileCone` is every cell that holds a volatile function or depends on one, directly or through other formulas (`Calc!L2` to `Calc!L9`): an engine compares every other cell with Excel's saved value. `viewport` is 250 rows by 20 columns from `Calc` row 1000, column 0 (5,000 values). The dependents of `editFew` and `editMany` are counted over the transitive closure of the formulas' references (10 and 50,000).

## Excel check (2026-12-21, Windows PC, Excel 16.0 build 20625, by script)

`rules.xlsx`, `formulas.xlsx` and `formulas-1m.xlsx` open hidden with alerts off and with no repair: 3 conditional-formatting rules, the autofilter, 510,225 formula cells and 1,000,000 shared-formula cells present; after `CalculateFull` every function gives a value (no `#NAME?`), the six spill ranges have the sizes of `manifest.spills`, and `Calc!L2` and `L3` hold the date and time. The Open XML SDK validator (Office 2019) reports 0 errors for `rules.xlsx` and `formulas.xlsx`. Excel adds `@` to `INDIRECT` and writes `AG2#` for `_xlfn.ANCHORARRAY(AG2)`.

## Licence

`DocumentFormat.OpenXml 3.5.1`: MIT (used by `verify` only). No other package.
