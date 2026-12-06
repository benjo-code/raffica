# Raffica Write: printer check

The owner's checklist for printing in Raffica Write (milestone 4.7). CI and the Windows PC prove the print paths without paper: on Windows the GDI path prints to "Microsoft Print to PDF" and PDFium reads the text of every printed page back (`WindowsPagePrinterTests`), on Linux the CUPS path prints to a virtual `cups-pdf` queue (`CupsPrintLiveTests` in the `build-linux` job). What only a real printer answers (sharp text on paper, margins, duplex, the printer's own handling of copies and orientation) is listed here. **Checked on 2026-12-06 by Claude, on the owner's instruction, with virtual printers and no paper:** "Microsoft Print to PDF" on the Windows PC, a `cups-pdf` queue on a hosted Ubuntu runner and a raw AppSocket queue on hosted macOS runners (Apple silicon and Intel), all driven with real key and mouse events in the Native AOT app (see "Results"). These were not the owner's Linux laptop or Intel Mac, and no sheet of paper came out: sharp text on paper, a real driver's duplex and a real driver's handling of copies and orientation are still open (backlog item "Write: print the thesis on paper on each machine").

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

Checked on 2026-12-06 by Claude in the Native AOT app, with real key and mouse events, the thesis at 309 pages. The printed files were read back with PDFium on Windows, poppler (`pdfinfo`, `pdftotext`) on Linux and Apple's PDFKit on macOS. Virtual printers only: a row that says "ok" means the file the printer made is right, not that a sheet of paper is.

### Windows PC

System, printer, driver, connection: Windows 11 Pro 10.0.26300, "Microsoft Print to PDF" (Microsoft's driver, port `PORTPROMPT:`, local), the modern Windows 11 print dialog in German.

| Check | Result | Notes |
| --- | --- | --- |
| 1. Range 1-6: "1" on page 3, sharp text, margins, tables | ok | 6 A4 pages, "1" in the footer of page 3 and "2" on page 4, margins as in Write's layout, headers and footers present, text on every page; the tables of page 141 (printed alone) with rules, shading and a footnote. The whole document also printed: 309 A4 pages, all with text. |
| 2. Appendix range: "A-1" on the first sheet, pictures | ok | 8 pages, "A-1" to "A-8"; the picture of page 212 (printed alone) equal to Write's own render. |
| 3. Copies 2, collated and uncollated | not offered | The modern dialog offers no copies for "Microsoft Print to PDF". The GDI job is proven by `WindowsPagePrinterTests` through the real driver: `UncollatedCopiesPrintEachPageTwiceInARow` (2, 2, 3, 3) and `CollatedCopiesPrintTheWholeRangeTwiceInOrder` (2, 3, 2, 3). |
| 4. Duplex | not offered | The driver has no duplex. |
| 5. Landscape | ok | Pages 3-4 came out as 842 x 595 pt pages, the portrait page turned onto the landscape sheet at actual size, nothing cut. |
| 6. Cancel | ok | The whole document, Cancel on the job card: the card was gone within 0.1 s, no error card, the spooler queue empty, the driver left a 0-byte file. |
| 7. Export as PDF in another viewer | ok | 309 pages in 1.5 s, text on every page (PDFium); poppler and PDFKit read the export of the same document on Linux and macOS (below). |

### Linux laptop

System, printer, driver, connection, CUPS version: **not the owner's laptop**: a GitHub-hosted Ubuntu 24.04 runner under `xvfb` and `openbox`, CUPS 2.4.7, a `cups-pdf` queue (`cups-pdf:/`, local). The queue has no duplex option.

| Check | Result | Notes |
| --- | --- | --- |
| 1. Range 1-6: "1" on page 3, sharp text, margins, tables | ok | 6 A4 pages, "1" on page 3 to "4" on page 6. |
| 2. Appendix range: "A-1" on the first sheet, pictures | ok | 8 pages, "A-1" to "A-8". |
| 3. Copies 2, collated and uncollated | ok (Write), queue limit | CUPS got `copies=2` with `multiple-document-handling` collated or uncollated as chosen (`ipptool` Get-Job-Attributes). Collated came out as 4 pages (1, 2, 1, 2); uncollated as 2 pages, because `cups-pdf` leaves uncollated copies to the printer's hardware. An `lp` job with the same options gives the same 4 and 2 pages. |
| 4. Duplex | not offered | The queue has no duplex; the card hides the row, as it should. |
| 5. Landscape | ok | CUPS got `orientation-requested=landscape`; the two pages came out turned (rotation 90). |
| 6. Cancel | ok | The whole document, Cancel on the job card while it showed "Page 0 of 309": no file from the queue, the job never completed and was not active afterwards, no error card. The cancel between two chunks of a real queue is also proven by `CupsLiveTests.ACancelBetweenTwoChunksCancelsTheJobOfARealQueue` in `build-linux`. |
| 7. Export as PDF in another viewer | ok | 309 pages, text on every page in poppler, "1" on page 3, "A-1" to "A-8" on pages 302 to 309, the title's ligature word reads "fiafia". In the printed `cups-pdf` files the same word reads "aa" in the text layer: Ghostscript in `cups-pdf` drops the text of a ligature; the drawn page is right. |

### Intel Mac

System, printer, driver, connection: **not the owner's Intel Mac**: GitHub-hosted `macos-15-intel` (x64 build) and `macos-15` (Apple silicon, arm64 build) runners, a raw AppSocket queue (`socket://127.0.0.1:9100`, `-m raw`) feeding a small listener that stores each job; both runners gave the same results.

| Check | Result | Notes |
| --- | --- | --- |
| 1. Range 1-6: "1" on page 3, sharp text, margins, tables | ok | 6 A4 pages, "1" on page 3 to "4" on page 6 (PDFKit). |
| 2. Appendix range: "A-1" on the first sheet, pictures | ok | 8 pages, "A-1" to "A-8". |
| 3. Copies 2, collated and uncollated | ok (Write), queue limit | CUPS got `copies=2` with collated or uncollated as chosen. A raw queue applies no option: its backend sent the 2-page file once per copy in both cases, so collation cannot be seen on it. |
| 4. Duplex | not offered | The raw queue has no duplex. |
| 5. Landscape | ok (Write), queue limit | CUPS got `orientation-requested=landscape`; a raw queue does not turn pages, so they came out portrait. |
| 6. Cancel | not shown | The job card showed "Page 0 of 309" and Cancel was pressed, no error card followed and the job did not complete, but the whole document (2.56 MB) had already reached the listener: the 309 pages went to CUPS faster than the click. A cancel on a Mac with a real, slower printer is open. |
| 7. Export as PDF in another viewer | ok | 309 pages, text on every page in PDFKit, the same page numbers. |

The keys found a bug on the way: on the print card of Linux and macOS, Enter on the pages choice ("All pages", "Current page", "Range") left the card open, because the segmented choice took Enter for itself. Fixed in `Dialog` (Enter on a segmented choice presses the default button, as on a check box), tests `PrintCardTests.EnterOnThePagesChoicePrints` and `DialogListTests.EnterOnASegmentedChoicePressesTheDefaultButtonAndKeepsTheChoice`; confirmed on a hosted Mac.
