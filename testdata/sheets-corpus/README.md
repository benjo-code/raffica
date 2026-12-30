# Sheets compatibility corpus

XLSX, XLSM and CSV files that Raffica Sheets opens and saves, with the manifest that says where each file comes from. The file `corpus.json` lists every file; the tool `bench/sheets-corpus` checks it, runs the round trip and generates the files `generated-*`. Excel made the files `excel-*`. The other files come from permissively licensed test suites.

## Layout

```
testdata/sheets-corpus/
  corpus.json                      the manifest (schema 1)
  README.md                        this file
  licenses/<source>/               the licence text (and NOTICE) of each source
  <id>/<id>.xlsx|.xlsm|.csv        one folder per file
```

An entry of `corpus.json` has `id`, `path` (relative to the corpus root, forward slashes), `sha256`, `source` (URL or text), `license` (SPDX id), `licenseFile` (relative to the root), `retrieved` (`YYYY-MM-DD`) and `features` (tags). `.gitattributes` marks the files as binary or `-text`, so a clone never changes a byte.

## Licence and privacy rule

Allowed: `MIT`, `Apache-2.0`, `BSD-2-Clause`, `BSD-3-Clause`, `CC0-1.0`, `CC-BY-4.0`, and `GPL-3.0-or-later` for files made by this project (`generated-*`, `excel-*`). The source URL is the exact file at a commit, never a branch. A file is at most 1 MB, the whole corpus at most 15 MB (`CorpusRoundTripTests.TheCorpusIsSmall`).

**No personal data and nothing of a third party:** before a file is added, its document properties, comments, printer settings, link targets, macro project, pictures and cell text are read. A file that names a person, an e-mail address, a path with a user name or a real company, or that holds artwork or content taken from somewhere else, stays out.

## Commands

Exit codes: 0 ok, 1 findings, 2 usage or an input that cannot be read. The output names files by id or by path in the corpus, parts, sheet numbers and cells, never text of a file.

```
dotnet run --project bench/sheets-corpus -c Release -- check --root testdata/sheets-corpus
dotnet run --project bench/sheets-corpus -c Release -- run --root testdata/sheets-corpus [--out <csv>] [--keep <dir>]
dotnet run --project bench/sheets-corpus -c Release -- table --root testdata/sheets-corpus --out Docs/sheets-corpus.md
dotnet run --project bench/sheets-corpus -c Release -- add <file> --root testdata/sheets-corpus --id <id> --source <url|text> --license <spdx> --license-file <path>
dotnet run --project bench/sheets-corpus -c Release -- compare <a.xlsx> <b.xlsx>
dotnet run --project bench/sheets-corpus -c Release -- generate --out <dir> [--large]
dotnet run --project bench/sheets-corpus -c Release -- edit --in <xlsx> --out <xlsx> --set <sheet>!<cell>=<number>
dotnet run --project bench/sheets-corpus -c Release -- edit --in <xlsx> --out <xlsx> --clear-formula <sheet>!<cell> [--keep-calc-chain]
dotnet run --project bench/sheets-corpus -c Release -- edit --in <xlsx> --out <xlsx> --insert-rows|--delete-rows <sheet>!<first>:<last>
dotnet run --project bench/sheets-corpus -c Release -- edit ... --calculate
dotnet run --project bench/sheets-corpus -c Release -- calculate --in <xlsx> --expect <xlsx>
```

- `check` reports a file that is not in the manifest, an entry without its file, a hash mismatch, a licence outside the list or without its text, a feature tag that the file does not have, a required feature that no file covers and a missing source or date. `--allow-uncovered` leaves out the uncovered features.
- `run` prints `id,opens,saves,unloadedIdentical,rewriteEqual,ms`: the whole file is read; a save without a change gives the same entries in the same order with the same bytes (decompressed); when every worksheet, the styles and the workbook part are written from the model, every other entry has the bytes it had and none is added, removed or moved, and the file written that way holds the same workbook. The tool compares the packages itself; what the save reports must agree with that and excuses nothing. A CSV file passes when every cell prints back as an independent reader finds it in the file; it has nothing to save yet, so its other columns only repeat that. `--keep` leaves both saved forms of every workbook in `<dir>/plain` and `<dir>/rewritten`, for the check in Excel.
- `table` writes `Docs/sheets-corpus.md`. Regenerate it by hand and commit it with every change of the corpus or the round trip.
- `compare` prints up to 50 differences between two workbooks; sheets are counted from 1.
- `edit` makes one change through the library (for the check in Excel); its sheets are counted **from 0**, as in `XlsxSaveException.SheetIndex`. `--keep-calc-chain` leaves the calculation chain as it was, which damages the file on purpose: Excel must find it, or the check in Excel proves nothing. `--insert-rows` and `--delete-rows` do it as the app does, with everything that belongs to the rows (counted from 1, as Excel shows them); an edit that is refused, or a workbook that cannot be saved after it, is a line with the reason and exit code 1. `--calculate` lets the engine calculate what the change reaches; the file asks for a full calculation then only when a value in it is an old one.
- `calculate` calculates everything in a workbook and compares its cells with those of another file, the copy that Excel calculated (`tools/excel-recalculate.ps1`): up to 50 differences with sheet (from 1), cell and kind of value, never the value. Volatile cells and what reads them are left out; cells without a result of the engine are counted, and a sheet with a formula that cannot be read is named.
- `generate` gives the same bytes on every run and system. `--large` writes `firewall-1m.csv` and `formulas-1m.xlsx` (1,000,000 rows each) and `formulas-50k.xlsx` (50,000 rules and 510,225 formulas, with the results of the engine) instead; write them into `artifacts/`, they are never committed.

## Sources

| Source | Licence | Files | Licence text |
| --- | --- | --- | --- |
| `bench/sheets-corpus generate` | GPL-3.0-or-later | `generated-*` | `licenses/raffica/LICENSE` (the repository LICENSE) |
| Microsoft Excel through `tools/excel-make-specimens.ps1` | GPL-3.0-or-later | `excel-*` | `licenses/raffica/LICENSE` |
| Apache POI, `test-data/spreadsheet`, commit `e0658769cb7f` | Apache-2.0 | `poi-*` | `licenses/apache-poi/LICENSE` and `NOTICE` (the `legal` folder of the repository) |
| Open XML SDK, `test/DocumentFormat.OpenXml.Tests.Assets/assets/TestDataStorage`, commit `431ab05cf160` | MIT | `oxml-sdk-*` | `licenses/open-xml-sdk/LICENSE` |

- The licence of the public files is the **repository's**: neither repository states one per file, and no exception for its test files was found.
- `CorpusToolTests.TheCommittedGeneratedFilesEqualTheGenerators` pins the generated files to the generator. After a change of the generator, write them again with `generate`, replace the files and their hashes and run `check`.
- `excel-formulas`, `excel-formats` and `excel-arrays` cannot be made again byte for byte (Excel writes times and random ids). The script searches what it made for personal data; replace the files and their hashes together.
- `generated-excel-mac-view` holds the extension in which Excel for Mac keeps its page layout view (`mx:PLV`). It was written from what is known of that extension and not by Excel for Mac; a file that Excel for Mac saved is still missing here.
- `poi-45431` is the file for macros. Its author is the name of a program ("Thinstall Portable"); its macros were read, never run.
- Microsoft Excel (16.0, build 20625, macros off) opened every workbook here without repair on 2026-12-23, saved as it is and after a save that writes everything from the model, and gave the same formulas and values for both (one text of 32,767 characters was compared by its value only, Excel gives no formula text for it): `Docs/sheets-excel-check.md`. On 2026-12-28 it did so again for all 44 with the writer of 5.3a. On 2026-12-30 Excel opened `generated-excel-mac-view` without repair, in both forms and with two rows inserted by the library; only the value of one cell was compared. `generated-notes-chart-filter` (2026-12-29) was not opened in Excel yet. Run that check again after a change of the writer or the corpus.

## Files that were left out

Every other spreadsheet of the two folders was read by the tool as well (334 of Apache POI, 79 of the Open XML SDK). They are not here because of these reasons:

- **A person, a company or a path in the file:** most of them, in the document properties, comments, printer settings or absolute paths. Also real company, bank or market data, a time sheet, a location and heart rate track.
- **Measurements that look like real ones:** POI `59746_NoRowNums`, which seems to be the export of a laboratory.
- **Content of a third party:** clip art, a comic, photographs, company logos, templates and sample files of others.
- **Excel itself does not open them:** POI `bug67784` and `resize_compare`.
- **Raffica does not open them, on purpose:** encrypted files, Strict OOXML, a DTD, two parts whose names differ only in case, part names with backslashes, a sheet without a relationship, cell references outside the sheet, a namespace of a preview version, a damaged ZIP file. One more is a limit of the package library: POI `58760` has a namespace prefix on the elements of `[Content_Types].xml`.

What the files that stay out showed is tested with made files (`ReaderElementTests.FormatsInAnAlternativeKeepTheirPlace` comes from one of them).

## Adding a file

1. Check the licence and the content (rule above). Download the file into its own new folder; it is untrusted data.
2. `add` copies the file and its licence text, computes the hash and finds the features. For a source with several files keep the text once in `licenses/<source>/` and point `licenseFile` there.
3. Run `check`, `run`, `table` and the tests `*Corpus*`; commit the file, the licence text, `corpus.json` and `Docs/sheets-corpus.md` together. A file that does not pass is a fault of the library: it gets a test and a fix.

## Feature tags

Required: `values`, `shared-strings`, `rich-text`, `inline-strings`, `formulas`, `shared-formulas`, `array-formulas`, `dynamic-arrays`, `styles`, `number-formats`, `merged-cells`, `frozen-panes`, `column-widths`, `conditional-formats`, `data-validation`, `defined-names`, `tables`, `hyperlinks`, `comments`, `pictures`, `charts`, `pivot-tables`, `date1904`, `macros`, `calc-chain`, `csv`. `bench/sheets-corpus/FeatureDetector.cs` decides each one from the XML of the parts.
