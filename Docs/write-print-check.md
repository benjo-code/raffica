# Raffica Write: printer check

The owner's checklist for printing in Raffica Write (milestone 4.7). CI and the Windows PC prove the print paths without paper: on Windows the GDI path prints to "Microsoft Print to PDF" and PDFium reads the text of every printed page back (`WindowsPagePrinterTests`), on Linux the CUPS path prints to a virtual `cups-pdf` queue (`CupsPrintLiveTests` in the `build-linux` job). What only a real printer answers (sharp text on paper, margins, duplex, the printer's own handling of copies and orientation) is listed here. **Nothing in this file has been checked yet**: the result tables are empty on purpose, and the roadmap ticks the acceptance "Real printers on Windows, Linux and the Intel Mac print the test document's ranges with the right page numbers" only after every table below is filled in.

## What Write does (so that you know what to expect)

- **Ctrl+P** (⌘P on a Mac) or Home > "Print" first prepares the job: the fields are brought up to date and the pages are laid out with the markup of tracked changes off. A card "Printing <file name>" with Cancel shows while it prepares.
- Then the print dialog opens: on **Windows** the system's own dialog (on Windows 11 the modern one), on **Linux and macOS** Raffica's print card with the CUPS printers (the native macOS print panel is not part of 4.7).
- **Page ranges are physical pages**, counted from 1 on the first page of the file, whatever number is printed on the page (Word's `p1s2` section ranges do not exist in Write).
- Write prints at **actual size** by default (the card has a scaling row; the PDF app keeps "fit to paper").
- **Margins on Windows:** actual size is centred on the printable area of the sheet, not placed at the physical offset of the paper. A printer whose unprintable margins differ between left and right (or top and bottom) can therefore shift the page by a millimetre or two against Word; that is expected, more is a finding.
- On **Windows** a page whose orientation differs from the paper (a landscape section on portrait paper) is **turned onto the paper**; there is no paper change per section. On **Linux and macOS** CUPS gets a PDF of only the chosen pages, each page at its own size, and copies, collation, duplex and orientation go to CUPS as options.
- On paper a ligature of Latin, Greek or Cyrillic letters (for example "ti" or "ffi" in Carlito) prints as its separate letters on Windows; Word draws no ligatures by default either. A cluster of another script (Arabic, Hangul, an Indic conjunct) prints as its shaped glyph.
- Nothing drawn over the page on screen reaches paper: no spelling marks, no comment fill, no section chips, no selection.
- Cancel on the job card stops the job between pages (Windows) or cancels the CUPS job (Linux, macOS).

## Before you start

1. Build the Native AOT app of the commit under test (look at the AOT build, not a JIT one):
   - Windows: `dotnet publish src/Raffica.Write -c Release -r win-x64 -o <folder>` (with the folder `Microsoft Visual Studio\Installer` on `PATH`).
   - Linux laptop: `dotnet publish src/Raffica.Write -c Release -r linux-x64 -o <folder>`.
   - Intel Mac: `dotnet publish src/Raffica.Write -c Release -r osx-x64 -o <folder>`.
2. Start it with a settings folder of its own, so that the real settings stay untouched: `<folder>/RafficaWrite --settings-file <scratch>/s.json testdata/write-corpus/thesis/thesis.docx` (`RafficaWrite.exe` on Windows).
3. Let the document open (a print started earlier waits for the whole document). **In Write's layout the thesis has 309 pages:** the body numbers start with "1" on page 3, and the appendix is the last eight pages, **302 to 309**, numbered "A-1" to "A-8". If your build shows another page count, use the pages that print "1" and "A-1" (read them on screen in the page view) and note the count in the table.
4. Note the system, its version, the printer, its driver and the connection (USB, network) in the result table.

## The checks (on every machine)

1. **Range 1-6.** Ctrl+P (⌘P), choose the printer, pages `1-6`, one copy, one-sided, portrait. On paper:
   - six sheets; the title page, the contents page, then the first body pages (in Write's layout of the thesis, page 1 is the title page, page 2 the contents and page 3 the first body page, checked with `write-layout-bench render`);
   - **"1" in the footer of page 3** (the third sheet), "2" on page 4 and so on;
   - sharp text (no blurred or pixelated letters at normal reading distance), letters complete, no stray characters;
   - margins as on screen (no text cut at an edge, nothing shifted by more than a few millimetres; on Windows a shift of a millimetre or two from asymmetric unprintable margins is expected, see above);
   - the tables of these pages with their rules and shading;
   - headers and footers where the screen shows them.
2. **Appendix range.** Pages `302-309` (or the appendix pages of step 3 above). On paper: eight sheets, **"A-1" on the first sheet**, "A-8" on the last; the appendix heading; pictures (if any) where the screen shows them, never a blank hole (a picture Write cannot draw is a grey box with diagonals, on screen too).
3. **Copies.** Pages `1-2`, **2 copies**, collated: the sheets come out 1, 2, 1, 2. Then uncollated, if the dialog offers it: 1, 1, 2, 2.
4. **Duplex.** Pages `3-6`, two-sided (long edge), if the printer can: two sheets, page 4 on the back of page 3, the same margins front and back.
5. **Landscape.** Pages `3-4`, orientation landscape in the dialog (or card). Note what comes out: on Windows a portrait page on a landscape sheet is turned onto the sheet (the text runs along the long edge, at actual size); on Linux and macOS CUPS turns the job as the printer does it. Nothing may be cut silently without the dialog having said so.
6. **Cancel.** Print the whole document (all pages) and press Cancel on the job card after a few pages are sent. The job stops: on Windows the spooler shows the job deleted or only the pages before Cancel come out; on Linux and macOS the CUPS queue shows the job cancelled (`lpstat -W completed` or the printer's queue window). Write shows no error card for a cancel.
7. **Export as PDF** (Home > "Export as PDF"), the whole document, then open the file in another PDF viewer: 309 pages, text selectable and searchable on every page, the same page numbers as on paper.

## Results

Fill in one row per check and machine: ok, or what was wrong (with the page and a photo name if useful). A row that is not ok is a finding for Claude to fix or record.

### Windows PC

System, printer, driver, connection:

| Check | Result | Notes |
| --- | --- | --- |
| 1. Range 1-6: "1" on page 3, sharp text, margins, tables | | |
| 2. Appendix range: "A-1" on the first sheet, pictures | | |
| 3. Copies 2, collated and uncollated | | |
| 4. Duplex | | |
| 5. Landscape | | |
| 6. Cancel | | |
| 7. Export as PDF in another viewer | | |

### Linux laptop

System, printer, driver, connection, CUPS version (`lpstat -r`, `cups-config --version`):

| Check | Result | Notes |
| --- | --- | --- |
| 1. Range 1-6: "1" on page 3, sharp text, margins, tables | | |
| 2. Appendix range: "A-1" on the first sheet, pictures | | |
| 3. Copies 2, collated and uncollated | | |
| 4. Duplex | | |
| 5. Landscape | | |
| 6. Cancel | | |
| 7. Export as PDF in another viewer | | |

### Intel Mac

System, printer, driver, connection:

| Check | Result | Notes |
| --- | --- | --- |
| 1. Range 1-6: "1" on page 3, sharp text, margins, tables | | |
| 2. Appendix range: "A-1" on the first sheet, pictures | | |
| 3. Copies 2, collated and uncollated | | |
| 4. Duplex | | |
| 5. Landscape | | |
| 6. Cancel | | |
| 7. Export as PDF in another viewer | | |
