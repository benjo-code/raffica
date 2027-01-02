# What adding, renaming, deleting and moving sheets does

What Raffica Sheets makes of a workbook whose sheets change is compared with Excel. Everything in the files is made up. The rules found with them are in `Docs/sheets-excel-check.md`, "Managing sheets (5.3.4)".

- `operations.tsv`: `kind<TAB>sheet<TAB>argument<TAB>sets<TAB>workbook`, one operation a line, each done in a workbook of its own.
  - Kinds: `add`, `rename`, `delete`, `move`. The argument is the new name, or `before X` or `after X`. `add` without one calls `Sheets.Add` alone, `again` adds a sheet, deletes it and adds another, `twice` adds two. `<U+0009>` in a name stands for that UTF-16 unit.
  - Sets: those of `formulas.tsv`, and `order` (what becomes of the order), `protected` and `shared` (the same in a workbook with a protected structure, and in a shared one), `names` (is the name taken?), `file` (what Excel saves), `macros` (the same for a copy of `sheets-corpus/poi-45431`) and `views` (the same with a saved custom view).
  - The workbook is the order the operation starts from, for the sets that need one: `/` between the sheets, `*` before the active one, `(hidden)`, `{chart sheet}`.
- `formulas.tsv`: `set<TAB>place<TAB>formula`. Places: `cell`, `array` (an array formula), `plain` (given through `Range.Formula`), `name` and `localname` (a name of the workbook, and one of the sheet `Home`) on or for the sheet `Home`, `self` for a cell of `Data` itself. The workbook has the sheets Data, Home, A, B, C, Last, My Sheet, O'Brien and 1999, whose cells A1 hold 1, 2, 4 and so on, so a sum says which sheets are in it; `Data!C5` spills, `Table_D` is a table on Data, `local_name` a name of Data and `global_name` one of the workbook.
- `excel.tsv`: `case<TAB>what<TAB>before<TAB>after`. Never edited by hand.
  - The case is `kind/sheet/argument/place`. The place is the set and the place of the formula (`refs cell`), the set alone (`order`), or the set and the part of the file (`file definedNames`).
  - `formula` and `name` are the texts **as a saved file has them** (`_xlfn.ANCHORARRAY(Data!C5)`, `#REF!`), which is what the model of Sheets holds. `shown` follows when Excel shows one of them another way (`Data!C5#`, `#REF!A1`), `value` for formulas whose text says too little (`n` number, `t` text, `e` error).
  - `rule`, `validation`, `link`, `series` and `xml` are summaries of what Excel saved, without the operation and with it: `element(attribute=value,...){children}`, a cache of a chart in braces behind its reference, `none` when it is not there.
  - `order` is the order before and after. `refused` has `refused` in the last field when Excel did not take the operation; in the set `names` the third field is the name that was asked for and the last one is the name the sheet has then, so there Excel took the name whenever the last field is not `refused`. Decode `<U+XXXX>` (a UTF-16 unit) before a name is used, and do not compare the two fields as text: `<U+FF2C>ast` was taken and came back as the character itself. An `xml` line behind it has the name as `workbook.xml` holds it.

`pwsh tools/excel-edit-probe.ps1 -Sheets` writes `excel.tsv` anew (Windows, Excel, one to three minutes). The current file has 1,970 answers of Excel 16.0 build 20625 with German regional settings, asked on 2027-01-01. Excel names a new workbook and a new sheet `Tabelle<n>` there.

## Lines a rewrite by the name of the sheet alone does not give

| Lines | Why |
|---|---|
| the sets `local` and `selflocal`, when Data is deleted | `Data!local_name` becomes `[0]!local_name`, a name of the workbook. `local_name` without anything in front means the same where the sheet of the formula has no name of its own like it |
| the set `table`, when Data is deleted | needs the tables of the deleted sheet. With them (`Table_D`) the `formula` and `name` lines are expected to equal Excel |
| the set `span`, and `Data:Last`, `'My Sheet:1999'` in the sets `quote` and `quoted` | references over several sheets. Excel rewrites their ends; Sheets refuses to rename, delete or move an end |
| the new names `XFE1`, `½` and `😀` | Excel writes no quotes, Sheets writes them (as in `testdata/sheets-shifts`) |
| `move` and `add` | change no formula but the references over several sheets |

Sheets also refuses some formulas that no line above has:

- a rename to a name that a formula holds already (`Plain!A1` in a workbook without a sheet `Plain`): it reads nothing so far and would silently read the renamed sheet from then on. Excel was not asked;
- `Data:'Last'!A1`, when one of the two is renamed or deleted: Sheets reads a name and a cell, Excel could read two sheets. Excel was not asked, and it writes the quotes around both. In `Q1:'Q4'!A1` this holds for a sheet `Q1` only, because the same text is a range from the cell Q1;
- a sheet or table whose name is the same only by the letter case of Excel or only by that of .NET (`µ`, the micro sign, and `μ`, the Greek letter): a workbook can have a sheet of each.

## Refused where Excel does it

- adding, renaming and moving sheets in a shared workbook (Excel refuses the delete only): Sheets does not write the record of the changes;
- deleting the last visible sheet with cells when a chart sheet stays: Sheets needs cells to show;
- deleting a sheet with a name of its own that another sheet reads, when the workbook or the reading sheet has a name like it, or a table on another sheet has that name. Excel reads such a name of the workbook or sheet from then on, without a word;
- adding a sheet whose name a formula holds already, as for a rename (above);
- a 5,001st sheet. Each sheet is an entry of the file, which has others too, and the reader takes 10,000 entries. Excel has no limit but memory.

## Charts, shapes and other parts of the file

What the model does not hold follows a rename or a delete as the `file` lines say: a chart and a shape get the new name; a series of a deleted sheet keeps `#REF!` and one point in its cache, one that reads it through a name keeps the name and gets an empty cache, and a shape keeps its text. Different on purpose:

- the error in a cache is `#REF!` and not the word of Excel's language (`#BEZUG!` in `excel.tsv`);
- the cache is also emptied for a name with `INDIRECT`, because nobody can say which cells it reads;
- only the name and the values of a series can lose their cells. A delete is refused when the categories, the x or y values of a point (`c:xVal`, `c:yVal`), the sizes of bubbles (`c:bubbleSize`), an error bar, a label or the full range behind a filtered series read the sheet, when a chart or a shape has a name by the sheet (`Data!rate`), and when a picture of cells (the camera) shows it. Excel takes some of these out of the chart and was not asked about the others;
- a rename or a delete of any sheet is refused when the file has a form control, an ActiveX control or an add-in, a sparkline or another extension with a formula that is no rule and no validation, a pivot table whose source is a name, cells of other programs (`volatileDependencies`), a connection that reads cells, or a part on any sheet that Sheets does not know;
- a rename or a delete of any sheet is refused as long as the workbook has an Excel 4 macro sheet, or a sheet of a kind that Sheets does not know: its formulas are not read, and could name the sheet. Deleting the only such sheet is possible. A dialog sheet has no formulas but those of its controls. Adding and moving sheets does not look at macro sheets, and neither does inserting and deleting rows and columns (unchanged since 5.3b);
- a rename or a delete of one sheet is refused when a pivot table stands on it or reads it, or when cells were consolidated from it. That also holds for a new name that such a part says already.

## The saved file

A save after one of the operations gives what the `file` lines say: a new sheet gets the highest `sheetId` ever given plus 1, `localSheetId` and `activeTab` follow, a custom view stays as it is, the part of a removed sheet goes with everything that only it leads to, and `docProps/app.xml` lists the sheets and names in Excel's order. Different on purpose:

- Excel numbers the parts and relationships of every sheet anew with each save. Sheets keeps those a sheet has, gives a new sheet the first free ones, and copies every part that did not change byte for byte;
- `firstSheet`, the first tab that is shown, stays with its sheet when sheets change before it. Excel was asked in a hidden window only, which says little about it;
- the headings in `app.xml` and the names of the print areas there are words of the language of the Excel that saved last. Sheets keeps the headings that are there. It knows the other words in English and German: in a file in another language a print area is listed with its English name, and a kind of sheet that had no heading so far is left out;
- a name that reads another workbook is left out of `app.xml`, and the lists stay untouched when they do not have the form Excel gives them. Excel writes them anew with its next save. Nothing else reads them;
- a name with a character that XML cannot hold is escaped in `app.xml` as it is in the list of sheets (`a_x0001_b`, and `a_x005F_x0041_b` for the name `a_x0041_b`), as Excel does (asked on 2027-01-01). Sheets writes the digits large and Excel small, both read both, and Sheets escapes half of a surrogate pair too, which Excel writes into `app.xml` as it is;
- the texts of a deleted sheet are emptied in the table of shared strings, and so is every other entry that no cell uses; the entries stay in their places. Excel writes the table anew with each save;
- a formula that read the deleted sheet keeps its old result in the file until it is calculated, as with Excel in manual mode. The file asks for a calculation then;
- a macro project is copied as it is, also without the sheet that one of its modules belongs to. Excel takes the module of a deleted sheet out of it.

## Not asked

Pivot tables, slicers, form controls and connections that read a renamed or deleted sheet; the caches of links to other workbooks; the preview picture; revisions of a shared workbook; a macro that runs after its sheet is gone; older versions of Excel; Excel for Mac.
