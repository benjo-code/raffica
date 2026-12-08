# Raffica Write 4.7: Print and PDF Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Write prints itself on Windows, Linux and macOS (copies, range, duplex, orientation) and exports a PDF with real text and embedded font subsets.

**Architecture:** The PDF app's platform print services (Win32 dialog, GDI document, CUPS, the shell print card) move into `Raffica.Hosting` (`Raffica.Hosting.Printing`), and Core's `IPrintService` is split so Write uses only the dialog and printer part (`IPrintDestinations`). Write takes a **print snapshot** (fields settled, a complete pages layout with `Markup = false`, the immutable `LaidOutPage` list) and then draws it without the lease: on Windows with GDI (`ExtTextOutW` with glyph indices, route a of the print decision), on Linux and macOS as a Skia PDF in memory streamed to CUPS. "Export as PDF" writes the same Skia PDF to a file through `AtomicFile`. Glyph runs carry their text and clusters so the PDF has real text (ligatures included) and GDI can print the no-break space as a space.

**Tech Stack:** .NET 10 Native AOT, Avalonia 12, SkiaSharp 3.119.4 (`SKDocument.CreatePdf`, `SKTextBlobBuilder.AllocateHorizontalTextRun`), Win32 GDI and `PrintDlgEx`, libcups (`cupsCreateJob`, `cupsStartDocument`, `cupsWriteRequestData`, `cupsFinishDocument`, `cupsCancelJob2`), PDFium (tests only on the Write side), xunit v3.

**Spec:** `Docs/superpowers/specs/2026-11-13-raffica-write-design.md`: goal 13, section "Printing and PDF", goal 8 (fields current before print and export), "Shared code moves, it is not copied"; decision "Raffica Write: printing per operating system (M4)" in `Docs/DECISIONS.md`; the spike `spikes/write/print/` (read `GdiPagePrinter.cs`, `CupsJob.cs`, `Interop/CupsNative.cs`; spike code is never product code, rewrite it). Branch: `feature/m47-print-pdf`. Prerequisite 4.6.3 is done.

## Global Constraints

- Everything of `CLAUDE.md` for Write and the PDF app. Native AOT, no `IL[23][0-9]{3}` in any publish log; English source, German in the "Sie" form, both `.resx` files with LF; no warning suppressed; `dotnet format Raffica.slnx --verify-no-changes` clean.
- **Print and export lay out with `Markup = false`** (CLAUDE.md, Write review) and **fields are settled first** (`WriteTab.SettleFieldsAsync`, as a save does). Nothing drawn by an overlay (spelling marks, comment fill, section chips, selection) reaches paper or the PDF: only `LaidOutPage` items are drawn.
- **No document text in a log line, an exception message or a CUPS job option**; the job title is the file name (`CupsOptions.SanitizeTitle`).
- **The PDF tests stay green after the move** (spec): run the whole `Raffica.Pdf.Tests` project in Task 1 and Task 2.
- `Raffica.Hosting` still references only Core and Shell and never `Raffica.Pdfium` directly (`HostingReferencesOnlyCoreAndShell`); the Write publish still has no `pdfium.dll` (PDFium package references go into **test projects only**).
- Every new command: its own Lucide icon, a reason in every disabled state, strings in both languages, a line in `WriteMacMenu`; every new card through `CardFooter` and listed in `CardFooterTests.Entries` and in the expected list of `CloseGuardTests.CardsAreBuiltByCardFooter`. The Home band hint stays at or below the real width (`RibbonStartupTests`).
- Nothing of printing or export exists before first use (`StartupCreatesNoPrintOrExportWork`): no service, snapshot, font registration or CUPS call at start.
- Page ranges are **physical pages** 1 to N (as the PDF app and the spike); Word's section-aware `p1s2` ranges are out of scope (decision entry, backlog item).
- Out of scope: the native macOS print panel, tagged PDF, PDF/A, print preview, per-page paper changes on Windows (`ResetDC`), headers and footers in the writing view, a Write print limit in `measure.yml`.
- Set milestone 4.7 to `in-progress` in Task 1 and tick the roadmap as tasks finish (`dotnet run tools/roadmap.cs -- generate`). Commit per task, Conventional Commits, no attribution lines. One test class: `dotnet test tests/<project> -c Release --filter-class "*Name"`; check the count.

## Calls this plan makes (confirm with the owner before Task 1)

1. The print services move into **`Raffica.Hosting`** (the shared project of 4.2; CLAUDE.md lists them among what moves there), not into a new project.
2. **Physical page ranges**, as above.
3. Write prints at **actual size by default** (`WriteSettings.PrintScaling = ActualSize`; the PDF app keeps fit to paper); the card's scaling row stays.
4. On Windows a page whose orientation differs from the paper is **turned onto the paper** (`PrintPlacement` auto-rotate), no paper change per section.
5. CUPS gets a PDF of **only the chosen pages**; copies and collation go to CUPS as options.
6. The PDF app's CUPS submit also switches to the streaming calls, so **Cancel during a CUPS submit cancels the job** (`cupsCancelJob2`): the first half of the backlog item "Print follow-ups".
7. Print and export **reuse the view's pages layout when it is settled and shows no markup**, else they lay out a detached one.

## Review Focus

1. Print or export pressed while the document is still opening (a prefix model): the job waits for the whole document and never prints a truncated one (Task 5, `APrefixTabWaitsForTheWholeDocument`).
2. Typing while the snapshot is being taken: every key is queued and replayed, none lost, and none reaches the printed pages (Task 5, `TypingDuringTheSnapshotIsQueuedAndReplayed`).
3. A huge, corrupt, EMF or TIFF picture: a marked placeholder on paper and in the PDF, never a crash or an unbounded decode (Task 4, `AnOversizedOrBrokenPictureIsAPlaceholder`; Task 7, `ABrokenPictureIsAPlaceholderOnPaper`).
4. An installed font whose GDI version is not the file Write shaped with (same family name, other glyph ids): the right shapes on paper, never wrong letters (Task 7, `AFontWhoseInstalledVersionDiffersIsDrawnAsOutlines`).
5. The tab or the window closed during an export or a print, or a read-only target: the job stops, no partial or temporary PDF is left, an existing target stays as it was (Task 6, `ClosingTheTabDuringTheExportLeavesNoFile`, `AReadOnlyTargetShowsTheErrorCardAndKeepsTheOldFile`).

---

## File structure

| File | Responsibility |
|---|---|
| `src/Raffica.Core/Printing/IPrintService.cs` | split: `IPrintDestinations` (dialog, printers, duplex) and `IPrintService : IPrintDestinations` (the PDF job) |
| `src/Raffica.Hosting/Printing/*` (moved from `src/Raffica.Pdf/Platform` and `src/Raffica.Pdf/Printing`): `PlatformPrintServices`, `NoPrintService`, `PrintCard`, `PrintJobCard`, `PrintMessageCard`, `PrintPresenter`, `PrintErrors`; `Windows/` `WindowsPrintService`, `PrintDialogNative`, `DevMode`, `Gdi`, new `GdiPrintDocument`; `Cups/` `CupsNative`, `CupsOptions`, `CupsPrintService`, new `CupsSubmission`, `ICupsJobApi` | the shared platform layer |
| `src/Raffica.Shell/Resources/Strings.*.resx`, `ShellStrings` | the moved print strings |
| `src/Raffica.Write.Layout/Pages/PageItem.cs`, `Paragraphs/ParagraphLayouter.cs` | glyph run text and clusters |
| `src/Raffica.Write.Layout/Drawing/PageRenderer.cs`, `GlyphDrawing.cs`, new `PdfExport.cs`, `PdfImages.cs` | document drawing and the PDF writer |
| `src/Raffica.Write/Printing/*` (new): `PrintPages`, `PrintSnapshot`, `PdfExportFlow`, `ExportErrorCard`, `WritePrintFlow`, `Windows/GdiPageDrawer`, `Windows/GdiFonts`, `Windows/WindowsPagePrinter`, `GdiGlyphs`, `GdiColor`, `GdiBitmaps`, `CupsPagePrinter` | Write's jobs |
| `src/Raffica.Write/Editing/EditSession.cs`, `Viewing/LayoutRunner.cs`, `Commands/*`, `WriteWindow.Print.cs`, `Platform/MacOS/WriteMacMenu.cs`, `Settings/WriteSettings.cs` | scope, commands, wiring |
| `bench/write-layout` (`pdf` command), `.github/workflows/ci.yml` (CUPS queue on hosted Linux) | measuring and the CUPS proof |
| `Docs/DECISIONS.md`, `Docs/write-print-check.md` (new), `CLAUDE.md`, `Docs/roadmap.json`, `CHANGELOG.md` | record |

---

### Task 1: Move the print services into `Raffica.Hosting`

**Files:**
- Move (`git mv`, then fix namespaces): `src/Raffica.Pdf/Platform/PlatformPrintServices.cs` → `src/Raffica.Hosting/Printing/PlatformPrintServices.cs`; `src/Raffica.Pdf/Platform/Windows/{WindowsPrintService,PrintDialogNative,DevMode,Gdi}.cs` → `src/Raffica.Hosting/Printing/Windows/`; `src/Raffica.Pdf/Platform/Linux/{CupsNative,CupsOptions,CupsPrintService}.cs` → `src/Raffica.Hosting/Printing/Cups/`; `src/Raffica.Pdf/Printing/{PrintCard,PrintJobCard,PrintMessageCard,PrintPresenter}.cs` → `src/Raffica.Hosting/Printing/`. `PrintCommand.cs` stays in the PDF app.
- Modify: `src/Raffica.Core/Printing/IPrintService.cs`, `src/Raffica.Hosting/Raffica.Hosting.csproj` (`<AllowUnsafeBlocks>true</AllowUnsafeBlocks>`), `src/Raffica.Pdf/Printing/PrintCommand.cs`, `src/Raffica.Pdf/PdfWindow.axaml.cs`, `PdfWindow.Commands.cs`, PDF and Shell `Strings.*.resx`, `ShellStrings`, `PdfStrings`.
- Tests: move `tests/Raffica.Pdf.Tests/Platform/{CupsOptionsTests,PlatformPrintServicesTests,WindowsPrintNativeTests}.cs` and `Printing/PrintCardTests.cs` to `tests/Raffica.Hosting.Tests/Printing/`; `CupsPrintServiceTests`, `WindowsPrintToPdfTests`, `PrintCommandTests`, `FakePrintService`, `PrintHost` stay (they drive a PDF job). Create `tests/Raffica.Hosting.Tests/Printing/PrintMoveTests.cs`.

**Interfaces:**
- Produces: `Raffica.Core.Printing.IPrintDestinations { bool IsAvailable; bool HasSystemDialog; Task<PrintTicket?> ShowDialogAsync(PrintRequest, CancellationToken); Task<IReadOnlyList<PrinterInfo>> GetPrintersAsync(CancellationToken); Task<bool> SupportsDuplexAsync(string, CancellationToken); }`, `IPrintService : IPrintDestinations { Task PrintAsync(PrintJobRequest, IProgress<PrintProgress>, CancellationToken); }`.
- Produces: namespaces `Raffica.Hosting.Printing` (`PlatformPrintServices.Create() : IPrintService`, `PrintCard`, `PrintCardInput`, `PrintJobCard(string title, Action cancel)`, `PrintJobCard.TitleFor(string documentName) : string`, `PrintPresenter.ShowJob(string title, Action cancel)` (the caller formats the title), `PrintMessageCard`, `PrintPresenter`, `PrintErrors.Text(Exception) : string`), `Raffica.Hosting.Printing.Windows` (`WindowsPrintService`, `WindowsPrintTicket.DeviceContext`, `Gdi`), `Raffica.Hosting.Printing.Cups` (`CupsNative`, `CupsOptions`, `CupsPrintService`). All `internal` (Hosting's `InternalsVisibleTo` already lists both apps and their test projects).
- Produces: the print strings in `ShellStrings` under their old names: `PrintCardTitle`, `PrintCardPrinter`, `PrintCardPages`, `PrintCardCopies`, `PrintCardCollate`, `PrintCardScaling`, `PrintCardDuplex`, `PrintCardOrientation`, `PrintCopiesInvalid`, `PrintDuplexDefault`, `PrintDuplexLong`, `PrintDuplexOff`, `PrintDuplexShort`, `PrintErrorDialog`, `PrintErrorPage`, `PrintErrorStart`, `PrintJobCancelling`, `PrintJobPreparing`, `PrintJobProgressFormat`, `PrintJobTitleFormat`, `PrintLockedReason`, `PrintNoPrinter`, `PrintNoService`, `PrintOrientationDefault`, `PrintOrientationLandscape`, `PrintOrientationPortrait`, `PrintPagesAll`, `PrintPagesCurrent`, `PrintPagesRange`, `PrintRangeInvalidFormat`, `PrintRangeLabel`, `PrintScalingActual`, `PrintScalingFit`, and new `PrintCardConfirm` ("Print" / "Drucken", the card's button; `PdfStrings.CmdPrint` stays for the PDF command). They leave the PDF resx files.

- [ ] **Step 1:** Set 4.7 to `in-progress` in `Docs/roadmap.json` (plan link already set), regenerate, commit with the plan.
- [ ] **Step 2: Write the failing guard** `PrintMoveTests.ThePrintPlatformLivesInHosting`: `typeof(PrintCard).Assembly == typeof(AppFiles).Assembly`; under `src/Raffica.Pdf` no file named `PlatformPrintServices.cs`, `Gdi.cs`, `DevMode.cs`, `PrintDialogNative.cs`, `WindowsPrintService.cs`, `PrintCard.cs` or `Cups*.cs`; under `src/Raffica.Hosting/Printing` all of them. Run it: fails (types not found).
- [ ] **Step 3:** Split `IPrintService` as above (no behavior change). Move the files and tests, change namespaces, move the strings (both languages, LF), make `PrintCommand.ErrorText` call `PrintErrors.Text`, change `PrintJobCard` to take the formatted title (the PDF app passes `PrintJobCard.TitleFor(tab.Title)`). `NativeLibrary.SetDllImportResolver` of `CupsNative` now registers for the Hosting assembly; Hosting has no other native imports, so one registration stays one.
- [ ] **Step 4: Verify:** `dotnet build Raffica.slnx -c Release`, then `dotnet test tests/Raffica.Hosting.Tests -c Release --no-build`, then the **whole** `dotnet test tests/Raffica.Pdf.Tests -c Release --no-build` and `tests/Raffica.Shell.Tests` (`TranslationTests`): all green, the PDF test count equal to before minus the moved tests (write both counts into the commit message body).
- [ ] **Step 5: Commit** `refactor(print): move the platform print services into Raffica.Hosting (M4.7)`.

### Task 2: A GDI document and a streaming CUPS submit, shared

**Files:**
- Create: `src/Raffica.Hosting/Printing/Windows/GdiPrintDocument.cs`, `src/Raffica.Hosting/Printing/Cups/CupsSubmission.cs`, `src/Raffica.Hosting/Printing/Cups/ICupsJobApi.cs` (with `NativeCupsJobApi`).
- Modify: `CupsNative.cs` (add `cupsCreateJob`, `cupsStartDocument`, `cupsWriteRequestData`, `cupsFinishDocument`, `cupsCancelJob2`, `cupsLastError`; signatures from `spikes/write/print/Interop/CupsNative.cs`; drop `cupsPrintFile2`), `CupsPrintService.cs`, `WindowsPrintService.cs`.
- Test: `tests/Raffica.Hosting.Tests/Printing/CupsSubmissionTests.cs`, `GdiPrintDocumentTests.cs`, `CupsLiveTests.cs`.

**Interfaces:**
- Produces: `GdiPrintDocument : IDisposable` with `static GdiPrintDocument Start(nint deviceContext, string documentName, string? outputFile)`, `GdiPageArea Area` (`readonly record struct GdiPageArea(int DpiX, int DpiY, int WidthPixels, int HeightPixels)` with `PaperArea Points`), `void StartPage()`, `void EndPage()`, `void Finish()`; `Dispose` aborts a started, unfinished document. Failures are `PrintException(ShellStrings.PrintErrorStart | PrintErrorPage, Win32Exception)`. It never deletes the device context (the ticket owns it).
- Produces: `ICupsJobApi { int CreateJob(string printer, string title, IReadOnlyList<(string Name, string Value)> options); bool StartDocument(string printer, int job, string name); bool Write(ReadOnlySpan<byte> chunk); bool Finish(string printer); void Cancel(string printer, int job); }` and `CupsSubmission.SubmitAsync(string printer, string title, IReadOnlyList<(string Name, string Value)> options, Stream document, CancellationToken token, ICupsJobApi? api = null) : Task<int>` (job id; `ChunkSize = 65536`; runs on the pool; token checked before the create and before every chunk; a cancel after the create calls `Cancel` and throws `OperationCanceledException`; a failed call cancels a created job and throws `PrintException(ShellStrings.PrintErrorStart)`; the CUPS error text is never shown).

- [ ] **Step 1: Write the failing tests** (`CupsSubmissionTests`, fake `ICupsJobApi` recording calls):
  - `ADocumentIsSentInChunksOf64KiBAndFinished`: 204,800 bytes → writes of 65536, 65536, 65536, 8192, then `Finish`, returns the fake's job id.
  - `CancellingBeforeTheLastChunkCancelsTheCreatedJob`: the token is cancelled from inside the second `Write` → `Cancel(printer, id)` once, no `Finish`, `OperationCanceledException`.
  - `AFailedWriteCancelsTheJobAndThrowsAPrintException`: `Write` returns false → `Cancel` once, `PrintException` whose message is `ShellStrings.PrintErrorStart`.
  - `NoJobIsCreatedWhenCancelledBeforeTheStart`.
  - `GdiPrintDocumentTests` (Windows, "Microsoft Print to PDF", `Assert.Skip` when absent, as `WindowsPrintToPdfTests` does): `FinishWritesOnePagePerStartedPage` (3 pages → a PDF of 3 pages through `PdfEngine`), `DisposeWithoutFinishLeavesNoPrintedPdf`.
  - `CupsLiveTests.StreamsAPdfToARealQueue` (Linux and macOS; skips without `RAFFICA_TEST_CUPS_PRINTER`): a small PDF from `testdata` submits and returns a job id above 0.
- [ ] **Step 2:** Run them: fail (types missing).
- [ ] **Step 3:** Implement; `WindowsPrintService.Run` uses `GdiPrintDocument` (same order: start, pages, finish, abort on failure); `CupsPrintService.PrintAsync` opens the file (or the decrypted copy) as a `FileStream` and calls `SubmitAsync` with the job token.
- [ ] **Step 4: Verify:** the new classes green on Windows; the whole `Raffica.Pdf.Tests` green (`CupsPrintServiceTests`, `WindowsPrintToPdfTests`, `PrintCommandTests` unchanged).
- [ ] **Step 5: Commit** `feat(print): stream CUPS jobs with cancel and share the GDI document (M4.7)`.

### Task 3: Glyph runs carry their text and clusters

**Files:**
- Modify: `src/Raffica.Write.Layout/Pages/PageItem.cs`, `src/Raffica.Write.Layout/Paragraphs/ParagraphLayouter.cs` (where `GlyphRunItem` is made from a line `GlyphRun`), the equality of `tests/Raffica.Write.Tests/Layout/LayoutOracle.cs`.
- Test: `tests/Raffica.Write.Tests/Layout/GlyphRunTextTests.cs`.

**Interfaces:**
- Produces: `GlyphRunItem.Text : ReadOnlyMemory<char>` (the characters the run shows, a slice of the paragraph's text, no copy; a list label's text for a label run; empty for the hyphen run) and `GlyphRunItem.Clusters : ReadOnlyMemory<int>` (for each glyph the index into `Text` of its cluster's first character, non-decreasing; empty when `Text` is empty). `LayoutOracle.AssertEqualToFull` compares both.

- [ ] **Step 1: Write the failing tests:**
  - `EveryGlyphRunOfTheThesisHasItsText`: over every page of the thesis, every run that is not the hyphen has a non-empty `Text`, `Clusters.Length == Glyphs.Length`, clusters non-decreasing and below `Text.Length`.
  - `TheRunsOfAPageHoldTheLettersOfThePage`: for pages 0, 2 and the last, the multiset of letters and digits of all run texts equals that of `LaidOutPage.Text`.
  - `TheClustersRebuildTheTextOfARun`: slicing `Text` at each new cluster value and joining the slices gives `Text` for every run of a paragraph "office affluent fjord".
- [ ] **Step 2:** Run: fail (no such members).
- [ ] **Step 3:** Implement; the oracle compares the new members (`SequenceEqual`).
- [ ] **Step 4: Verify:** the new class, `CorpusIncrementalTests`, `StructureOracleTests` and the `Layout` namespace green (`--filter-namespace "*Layout*"`).
- [ ] **Step 5: Commit** `feat(write): glyph runs keep their text and clusters (M4.7)`.

### Task 4: The PDF writer

**Files:**
- Create: `src/Raffica.Write.Layout/Drawing/PdfExport.cs`, `PdfImages.cs`.
- Modify: `PageRenderer.cs`, `GlyphDrawing.cs`, `bench/write-layout` (command `pdf`).
- Test: `tests/Raffica.Write.Tests/Layout/PdfExportTests.cs`.

**Interfaces:**
- Consumes: `GlyphRunItem.Text`, `.Clusters` (Task 3).
- Produces: `public enum DrawTarget { Screen, Document }`; `PageRenderer.Draw(SKCanvas, LaidOutPage, float, ImageCache)` unchanged (Screen); `internal static void PageRenderer.Draw(SKCanvas canvas, LaidOutPage page, float scale, Func<ImageRef, SKImage?> image, DrawTarget target)`; `internal static (float X, float Y, float Width, float Height) PageRenderer.RuleRect(RuleItem rule, float scale, DrawTarget target)` (Screen widens and snaps as today, Document returns the rule unchanged). In `Document` a run with text is drawn with `AllocateHorizontalTextRun` (UTF-8 text, clusters converted to UTF-8 byte offsets), so Skia writes the text (ligatures as their letters); the screen path is unchanged.
- Produces: `public sealed record PdfExportInfo(string Title, string Author)` and `public static void PdfExport.Write(Stream output, IReadOnlyList<LaidOutPage> pages, Func<string, ReadOnlyMemory<byte>> imageBytes, PdfExportInfo info, IProgress<int>? progress, CancellationToken token)`: one PDF page per item at the page's own size, metadata `Title`, `Author`, `Creator` and `Producer` "Raffica Write", `PdfA = false`; `OperationCanceledException` between pages. `PdfImages`: a header probe first (the 32,000,000-pixel cap of `ImageCacheLimits.Default`), a JPEG as `SKImage.FromEncodedData` (Skia embeds it as `DCTDecode`), PNG, GIF and BMP decoded, everything else (EMF, WMF, TIFF, unreadable, over the cap) null, which draws the placeholder; one image per id per export, all disposed at the end.

- [ ] **Step 1: Write the failing tests** (PDFium through Core's `PdfEngine`):
  - `EveryPageOfTheExportedThesisHasText` (**the acceptance test**): the thesis laid out with `Markup = false`, exported; `PageCount` equals the layout's pages; the PDFium text of every page is non-empty after trimming.
  - `TheTextOfEachPageIsTheTextOfTheLaidOutPage`: for every page, the multiset of letters and digits of the PDFium text equals that of `LaidOutPage.Text` (this proves "1" on page 3 and "A-1" in the appendix too).
  - `TheExportEmbedsFontSubsets`: the bytes contain `/FontFile2` and a `/BaseFont /` name of six capitals and `+`.
  - `ALigatureExportsAsItsLetters`: "office affluent" comes back as that text.
  - `ANoBreakSpaceAfterAHeadingNumberIsNoReplacementCharacter`: a numbered heading (the 4.4a heading switch) exports with no U+FFFD.
  - `ADocumentRuleKeepsItsWidth`: `RuleRect` of a 0.5 pt rule at scale 1 in `Document` is 0.5 pt high, in `Screen` 1 pt.
  - `AJpegIsEmbeddedAsJpeg`: a 1500 × 1500 JPEG of N bytes → the PDF contains `/DCTDecode` and is smaller than N + 200 KiB.
  - `AnOversizedOrBrokenPictureIsAPlaceholder`: a PNG header claiming 20,000 × 20,000 pixels and garbage bytes as pictures → the export completes with the right page count.
  - `CancellingStopsBetweenPages`.
- [ ] **Step 2:** Run: fail.
- [ ] **Step 3:** Implement; then `write-layout-bench pdf --file <docx> --out <pdf> [--runs 10 --warmup 2]` (refuses a JIT build like `run`) prints the layout and write medians.
- [ ] **Step 4: Verify:** the class green; `write-layout-bench pdf` on an AOT publish of the bench exports the thesis; note the time (decision in Task 10; the spike made the whole thesis in 0.7 s).
- [ ] **Step 5: Commit** `feat(write): PDF export with real text and font subsets (M4.7)`.

### Task 5: The print snapshot

**Files:**
- Create: `src/Raffica.Write/Printing/PrintPages.cs`, `PrintSnapshot.cs`.
- Modify: `src/Raffica.Write/Editing/EditSession.cs`, `Viewing/LayoutRunner.cs`, `Commands/WriteCommandRules.cs`, `Commands/SaveCommandState.cs`, the `IsSaving` readers listed below, `WriteStrings` and resx.
- Test: `tests/Raffica.Write.App.Tests/Printing/PrintSnapshotTests.cs`.

**Interfaces:**
- Produces: `EditBlockedReason.Printing`; `EditSession.BeginPrint() : IDisposable` (the queue of `BeginSave`: input is queued and replayed when the last scope ends; `BlockedReason` is `Saving` while a save scope is open, else `Printing`); `EditSession.IsReadingModel` (any scope). `FieldRefreshRunner`, `WriteTabRecoverySubject`, `SpellRunner`, `PageView.Find`, `.Objects`, `.Pictures`, `.TableGestures` read `IsReadingModel`; `SaveCommandState` keeps `IsSaving` for "a save runs" and is disabled with `ReasonEditPrinting` while a print scope is open. Every `case EditBlockedReason.Saving:` of `WriteCommandRules` gets a `Printing` sibling worded by `WriteStrings.ReasonEditPrinting` ("Write is reading the document for printing. Try again in a moment." / "Write liest das Dokument für den Druck. Bitte versuchen Sie es gleich noch einmal.").
- Produces: `LayoutRunner.CreateDetachedPrintLayout() : DocumentLayout` (Pages mode, `Markup = false`, needs the caller's lease, like `CreateDetachedPageLayout`).
- Produces: `internal sealed record PrintPages(IReadOnlyList<LaidOutPage> Pages, int CurrentPage, string DocumentName, Func<string, ReadOnlyMemory<byte>> ImageBytes)` and `PrintSnapshot.TakeAsync(WriteTab tab, CancellationToken token) : Task<PrintPages?>` (null for a disposed tab, a cancelled token or a failed full open). Order: `await tab.Runner.FullModelTask`; `await tab.SettleFieldsAsync(token)`; **fast path** when the view's pages layout is not stale, `IsSettled` and `!Runner.MarkupShown`: read its pages under a UI-thread `PauseForEdit`; otherwise `BeginPrint()`, then on the pool: `PauseForEdit`, `CreateDetachedPrintLayout`, `await layout.LayOutRestAsync(null, token)` until `IsSettled`, read every page with `TryGetPage`, release the lease; end the scope on the UI thread. `CurrentPage` is `layout.Locate(caret's top-level body block)?.Page ?? 0`. Counters `PrintSnapshot.Taken` and `DetachedLayouts` (tests and the startup guard).

- [ ] **Step 1: Write the failing tests:**
  - `TheSnapshotEqualsAFreshLayoutWithMarkupOff`: on `generated-revisions` with markup shown in the view, the snapshot's page count and every `Text` equal a fresh `DocumentLayout` with `Markup = false`.
  - `ASettledViewLayoutWithoutMarkupIsReused`: the thesis after `LayOutRestAsync` → `DetachedLayouts` stays 0.
  - `TypingDuringTheSnapshotIsQueuedAndReplayed`: keys typed while the scope is open land in the document after it, in order, and are in no snapshot page.
  - `APrefixTabWaitsForTheWholeDocument`: the thesis opened by the prefix path, `TakeAsync` before the full open → the full page count.
  - `FieldsAreSettledBeforeTheSnapshot`: a document with a stale `PAGEREF` result → the snapshot shows the right page number.
  - `EveryCommandHasAReasonWhilePrinting`: every command id that is disabled with `Saving` has a non-empty reason with `Printing`.
- [ ] **Step 2:** Run: fail.
- [ ] **Step 3:** Implement.
- [ ] **Step 4: Verify:** the class, `SaveFlowTests`, `SaveSettleTests`, `RecoverySnapshotTests`, `SpellRunnerTests` and the `Editing` namespace of the App tests green.
- [ ] **Step 5: Commit** `feat(write): a print snapshot with fields settled and markup off (M4.7)`.

### Task 6: Export as PDF

**Files:**
- Create: `src/Raffica.Write/Printing/PdfExportFlow.cs`, `ExportErrorCard.cs`, `src/Raffica.Write/WriteWindow.Print.cs`.
- Modify: `Commands/WriteCommandIds.cs`, `WriteCommandCatalog.cs`, `WriteCommandRules.cs`, `Editing/NoticeKind.cs` (`Job = 2`), `Platform/MacOS/WriteMacMenu.cs`, `src/Raffica.Shell/Styles/Icons.axaml` (`Raffica.Icon.FileDown`, Lucide `file-down`), `WriteStrings` and resx, `tests/Raffica.Write.App.Tests/Raffica.Write.App.Tests.csproj` (`bblanchon.PDFium.Win32`, `.Linux`, `.macOS` package references, test project only).
- Test: `tests/Raffica.Write.App.Tests/Printing/PdfExportFlowTests.cs`, `CardFooterTests`, `CloseGuardTests`, `StartupCreatesNoPrintOrExportWorkTests.cs`.

**Interfaces:**
- Consumes: `PrintSnapshot.TakeAsync` (Task 5), `PdfExport.Write` (Task 4), `PrintJobCard` (Task 1), `AtomicFile` (Core).
- Produces: `WriteCommandIds.ExportPdf = "file.exportPdf"` in the Home file group after Save as: `.Add(WriteCommandIds.ExportPdf, "CmdExportPdf", "FileDown", "18", describe: true)`, no key; `PdfExportFlow.RunAsync(WriteTab tab) : Task<ExportOutcome>` with `ExportDone(string Path)`, `ExportCancelled`, `ExportFailed(ExportProblem Problem)` and `enum ExportProblem { TargetNotWritable, DiskFull, Unknown }`; the target picker is the seam `Func<WriteTab, Task<string?>> ExportPicker` on the window (default: the system save picker, `.pdf`, suggested `<file name>.pdf` next to the file, `<Title>.pdf` for an untitled tab); the write goes to `AtomicFile.NewTemporaryPath` and `MoveIntoPlace` (links resolved) on the pool; the job shows as a `PrintJobCard` in `NoticeKind.Job` with Cancel; closing the tab cancels and deletes the temporary file; done is the status hint `ExportDoneNoteFormat`.
- Strings (both languages): `CmdExportPdf` "Export as PDF" / "Als PDF exportieren", `DescExportPdf`, `ExportDialogTitle`, `ExportFilterPdf` "PDF document" / "PDF-Dokument", `ExportJobTitleFormat`, `ExportDoneNoteFormat`, one wording per `ExportProblem`, `ReasonPrintBusy` "A print or an export is running." / "Ein Druck oder Export läuft.".

- [ ] **Step 1: Write the failing tests:**
  - `ExportWritesAPdfWithEveryPageAndText`: the thesis exported through the flow with a picker seam → PDFium page count equals the layout's, page 3 has text.
  - `ClosingTheTabDuringTheExportLeavesNoFile`: the target and no temporary file exist afterwards; outcome `ExportCancelled`.
  - `AReadOnlyTargetShowsTheErrorCardAndKeepsTheOldFile`: an existing read-only `.pdf` → `ExportErrorCard` with the `TargetNotWritable` wording; the old bytes unchanged.
  - `ExportIsDisabledWithAReasonWhileASaveOrAnotherJobRuns`.
  - `StartupCreatesNoPrintOrExportWork`: after open and the first sharp page, `PrintSnapshot.Taken == 0` and `WriteWindow.ExportFlowIfCreated` is null (Task 9 adds `PrintFlowIfCreated` to the same test).
  - `ExportErrorCard.Create` listed in `CardFooterTests.Entries` and `CloseGuardTests.CardsAreBuiltByCardFooter`; the Write icon guard (see `NewDocumentCommandTests`) and the wording guards cover the new command.
- [ ] **Step 2:** Run: fail.
- [ ] **Step 3:** Implement.
- [ ] **Step 4: Verify:** the classes above, `RibbonStartupTests`, `WriteMacMenuTests` and the Shell icon tests green.
- [ ] **Step 5: Commit** `feat(write): export as PDF (M4.7)`.

### Task 7: Printing on Windows with GDI

**Files:**
- Create: `src/Raffica.Write/Printing/Windows/GdiPageDrawer.cs`, `GdiFonts.cs`, `WindowsPagePrinter.cs`; platform-neutral pure helpers `src/Raffica.Write/Printing/GdiGlyphs.cs`, `GdiColor.cs`, `GdiBitmaps.cs`.
- Test: `tests/Raffica.Write.App.Tests/Printing/GdiHelpersTests.cs` (all systems), `WindowsPagePrinterTests.cs` (Windows, "Microsoft Print to PDF", skips when absent).

**Interfaces:**
- Consumes: `GdiPrintDocument`, `Gdi`, `WindowsPrintTicket` (Tasks 1 and 2), `PrintPages` (Task 5), `PrintPlan`, `PrintPlacement` (Core).
- Produces: `WindowsPagePrinter.PrintAsync(WindowsPrintTicket ticket, PrintPages pages, IProgress<PrintProgress> progress, CancellationToken token) : Task` (one dedicated background thread "Raffica.Print" owns the device context for the job, as `WindowsPrintService` does; `PrintPlan.Create(pages.Pages.Count, pages.CurrentPage, ticket.Settings)`; per entry of `Sequence`: start page, draw, end page, report; a page that fails to draw is ended and reported in `FailedPages`).
- Produces: `GdiPageDrawer(nint deviceContext, ImageCache images, GdiFonts fonts)` with `void Draw(LaidOutPage page, DevicePlacement placement)`: `GM_ADVANCED` and `SetWorldTransform` from the placement (scale and quarter turns), logical units of 1/20 pt; fills and rules as solid rectangles of at least one device pixel; glyph runs with `ExtTextOutW(ETO_GLYPH_INDEX)` and `lpDx` from the run's positions; pictures through `StretchDIBits` of `GdiBitmaps.OnWhite`; placeholders as the screen draws them (frame and diagonals).
- Produces: `GdiFonts : IDisposable` with `bool TrySelect(FontFace face, float size, out nint font)`: each face's bytes (`face.Typeface.OpenStream`) are added once per process with `AddFontMemResourceEx`; the `LOGFONT` takes the typeface's family name, weight and slant; after `SelectObject` the `head` table of the selected font (`GetFontData`) must equal the face's (`Typeface.GetTableData`), else `TrySelect` is false and the drawer fills the glyph outlines (`SKFont.GetGlyphPath` into a GDI path). Seam: `Func<FontFace, bool>? ForceMismatch` for the test.
- Produces (pure): `GdiGlyphs.ForPrint(GlyphRunItem run, ushort spaceGlyph) : ushort[]` (a glyph whose cluster character is U+00A0 becomes `spaceGlyph` when it is not 0: the spike's replacement character); `GdiColor.OnWhite(uint argb) : uint` (COLORREF of the colour blended onto white by its alpha); `GdiBitmaps.OnWhite(SKImage image) : SKBitmap` (BGRA, composited onto white).

- [ ] **Step 1: Write the failing tests:**
  - `GdiHelpersTests`: `ANoBreakSpaceGlyphBecomesTheSpaceGlyph`, `ZeroKeepsTheGlyph`, `HalfTransparentGreyIsLightGreyOnWhite` (`OnWhite(0x80000000)` is `0x00808080` within 1), `ATransparentPixelPrintsWhite`.
  - `WindowsPagePrinterTests`: `PrintedPagesCarryTheTextOfTheLaidOutPages` (thesis, range `1-6`: 6 pages, letters and digits per page equal `LaidOutPage.Text`); `TheRange304To311PrintsTheAppendixPages` (8 pages, the same comparison); `ANoBreakSpaceComesBackAsASpace` (a numbered heading: no U+FFFD in the printed text); `UncollatedCopiesPrintEachPageTwiceInARow` (range `2-3`, copies 2, `Collate = false`: the text order 2, 2, 3, 3); `ALandscapeSectionIsTurnedOntoThePaper` (a document with a landscape section: every printed page has the paper size and text); `AFontWhoseInstalledVersionDiffersIsDrawnAsOutlines` (`ForceMismatch` for every face: the page prints, PDFium renders non-white pixels where the run is, no exception); `ABrokenPictureIsAPlaceholderOnPaper`.
- [ ] **Step 2:** Run: fail.
- [ ] **Step 3:** Implement (read the spike's `GdiPagePrinter.cs` for the GDI calls; rewrite, do not copy).
- [ ] **Step 4: Verify:** both classes green on the Windows PC; note the time of the thesis range `1-6` and of the whole thesis to "Microsoft Print to PDF" (decision in Task 10; the spike: 215 ms and 11.0 s).
- [ ] **Step 5: Commit** `feat(write): print on Windows with GDI glyph output (M4.7)`.

### Task 8: Printing through CUPS on Linux and macOS

**Files:**
- Create: `src/Raffica.Write/Printing/CupsPagePrinter.cs`.
- Modify: `src/Raffica.Hosting/Printing/Cups/CupsOptions.cs`, `CupsPrintService.cs` (`DefaultPrinterAsync` becomes `internal static`), `.github/workflows/ci.yml`.
- Test: `tests/Raffica.Write.App.Tests/Printing/CupsPagePrinterTests.cs`, `tests/Raffica.Hosting.Tests/Printing/CupsOptionsTests.cs`, `tests/Raffica.Write.App.Tests/Printing/CupsPrintLiveTests.cs`.

**Interfaces:**
- Consumes: `CupsSubmission`, `ICupsJobApi` (Task 2), `PdfExport.Write` (Task 4), `PrintPages` (Task 5).
- Produces: `CupsOptions.Build(PrintSettings settings, PrintPlan plan, bool rangesInDocument = false)` (with `true` no `page-ranges`; the PDF app's call is unchanged); `CupsPagePrinter.PrintAsync(PrintTicket ticket, PrintPages pages, IProgress<PrintProgress> progress, CancellationToken token, ICupsJobApi? api = null) : Task` (platform-neutral; only `NativeCupsJobApi` carries the platform attribute): the plan's `Pages` in order into a `MemoryStream` through `PdfExport.Write`, options with `rangesInDocument: true`, the printer from the ticket or the CUPS default, `SubmitAsync`; progress 0 of N before the submit and N of N after.

- [ ] **Step 1: Write the failing tests:**
  - `OnlyTheChosenPagesAreInTheDocument`: range `2-3` of a five-page document → the submitted bytes are a PDF of 2 pages (PDFium) whose texts are pages 2 and 3.
  - `CopiesAndCollationGoToCupsAndNoPageRanges`: copies 3, collate off → `copies=3`, `multiple-document-handling=separate-documents-uncollated-copies`, no `page-ranges`.
  - `CancellingDuringTheSubmitCancelsTheCupsJob`.
  - `CupsOptionsTests.RangesInTheDocumentLeaveOutPageRanges`.
  - `CupsPrintLiveTests.AWritePrintReachesTheQueueWithText` (Linux; skips without `RAFFICA_TEST_CUPS_PRINTER`): prints page 3 of the thesis to the queue; when `RAFFICA_TEST_CUPS_OUTPUT` names the `cups-pdf` output folder, waits up to 30 s for the new PDF and asserts it has text.
- [ ] **Step 2:** Run: fail.
- [ ] **Step 3:** Implement. CI: in `build-linux`, a step "Virtual CUPS queue (Linux, hosted runner)" (`if: runner.os == 'Linux' && needs.changes.outputs.hosted == 'true'`) installs `cups cups-pdf`, makes sure the queue `PDF` exists (`lpadmin -p PDF -E -v cups-pdf:/ -m lsb/usr/cups-pdf/CUPS-PDF_opt.ppd` when `lpstat -p PDF` fails) and exports `RAFFICA_TEST_CUPS_PRINTER=PDF` and `RAFFICA_TEST_CUPS_OUTPUT=$HOME/PDF` to `GITHUB_ENV`; this also runs the PDF app's `CupsPrintServiceTests` in CI.
- [ ] **Step 4: Verify:** the classes green on Windows (the live test skips); push the branch and check that `build-linux` runs `CupsPrintLiveTests` and `CupsLiveTests` (not skipped: the test log shows them passed).
- [ ] **Step 5: Commit** `feat(write): print through CUPS from a PDF in memory (M4.7)`.

### Task 9: The Print command

**Files:**
- Create: `src/Raffica.Write/Printing/WritePrintFlow.cs`.
- Modify: `WriteWindow.Print.cs`, `Commands/WriteCommandIds.cs`, `WriteCommandCatalog.cs`, `WriteCommandRules.cs`, `Platform/MacOS/WriteMacMenu.cs`, `Settings/WriteSettings.cs` (`LastPrinter = ""`, `PrintScaling = PrintScaling.ActualSize`, normalized), `WriteStrings` and resx, `CloseGuard` wiring (a closing tab or window cancels the job).
- Test: `tests/Raffica.Write.App.Tests/Printing/WritePrintFlowTests.cs`, `Settings/WriteSettingsTests.cs`, the wording, icon and footer guards.

**Interfaces:**
- Consumes: Tasks 1, 2, 5, 7 and 8.
- Produces: `WriteCommandIds.Print = "file.print"`: `.Add(WriteCommandIds.Print, "CmdPrint", "Printer", "17", Cmd(Key.P, "P"))` in the Home file group (⌘P on macOS through the same shortcut; check it against `ReservedShortcuts`); `WritePrintFlow(Func<IPrintDestinations> destinations, PrintPresenter presenter, Func<WriteSettings> settings, Action<string> rememberPrinter, Func<nint> owner)` with `Task RunAsync(WriteTab tab)` and `bool IsRunning`, `void Cancel()`: snapshot (Task 5), then the dialog (`ShowDialogAsync` with `PrintRequest(pages.Count, CurrentPage, tab.Title, owner, defaults)` when `HasSystemDialog`, else `GetPrintersAsync` and `PrintCard`; no printer: `ShellStrings.PrintNoPrinter`), then the job: `WindowsPagePrinter` for a `WindowsPrintTicket`, `CupsPagePrinter` otherwise, through a seam `Func<PrintTicket, PrintPages, IProgress<PrintProgress>, CancellationToken, Task> Job` for tests; the job card through `PrintPresenter.ShowJob(PrintJobCard.TitleFor(name), cancel)` in `NoticeKind.Job`; failed pages and errors as `PrintMessageCard` worded by `PrintErrors.Text`; the ticket disposed on every path; the snapshot's pages released when the flow ends.
- Rules: Print disabled with a reason when there is no tab, a save runs (`ReasonEditSaving`), a print or export runs (`ReasonPrintBusy`) or no print service exists on the system (`ReasonPrintUnavailable` "Printing is not available on this system (CUPS is missing)." / "Drucken ist auf diesem System nicht verfügbar (CUPS fehlt)."). Strings: `CmdPrint` "Print" / "Drucken", `DescPrint`.

- [ ] **Step 1: Write the failing tests:**
  - `PrintRunsTheJobWithTheChosenSettings`: a fake destinations with no system dialog, one printer, the card answered range `2-3` → the job seam gets a ticket with that range and the snapshot's pages; `LastPrinter` remembered.
  - `CancellingTheCardRunsNoJob`; `NoPrinterSaysSoAndRunsNoJob`.
  - `ClosingTheTabCancelsThePrint`: the job token is cancelled and no message card follows.
  - `AFailedJobShowsTheWordedMessageAndDisposesTheTicket`.
  - `PrintIsDisabledWithAReasonWhileASaveOrAnotherJobRuns`, `PrintIsUnavailableWithoutAPrintService`.
  - `TheDefaultScalingIsActualSize` and an unknown value normalizes to it (`WriteSettingsTests`).
  - The new command is in the Write icon guard, the wording guards, `WriteMacMenu` and `RibbonStartupTests` (hint unchanged).
- [ ] **Step 2:** Run: fail.
- [ ] **Step 3:** Implement.
- [ ] **Step 4: Verify:** the classes green; then a real check on the Windows PC with the Native AOT app (`dotnet publish src/Raffica.Write -c Release -r win-x64`, `Microsoft Visual Studio\Installer` on `PATH`, publish log searched for `IL[23][0-9]{3}`): Ctrl+P, the system dialog, "Microsoft Print to PDF", range `1-6` of the thesis, and Export as PDF, driven with real input as in the memory note on real-display checks; record what was seen.
- [ ] **Step 5: Commit** `feat(write): the Print command (M4.7)`.

### Task 10: Record, the owner's checklist, done

**Files:** `Docs/DECISIONS.md`, `Docs/write-print-check.md` (new), `CLAUDE.md`, `Docs/roadmap.json` (+ generated `Docs/ROADMAP.md`), `CHANGELOG.md`, `packaging/README.md` only if a packaging step changed.

- [ ] **Step 1:** Decision "Raffica Write: printing and PDF export (M4.7)": the seven calls above with the owner's answer, the measured times (snapshot of the thesis, export, the range `1-6` and the whole thesis on Windows), the memory row of the app (`measure.cs` case `memory` on the Windows PC against the budget, because runs now keep their text), what differs from Word (physical ranges, auto-rotation), known limits. Amend the spike entry's "Open" where this milestone answers it.
- [ ] **Step 2:** `Docs/write-print-check.md`: the owner's steps per machine (Windows PC, Linux laptop, Intel Mac): the Native AOT app, Ctrl+P (⌘P), the thesis ranges `1-6` and `304-311`, copies 2, duplex, landscape; on paper "1" on page 3 and "A-1" on the first page of the second range, sharp text, margins, tables, pictures; a results table to fill in. The acceptance "Real printers ..." stays open until the owner has filled it in.
- [ ] **Step 3:** `CLAUDE.md`: a section "Write print and PDF (M4.7)" (where, rules to remember, pitfalls found, known limits, owner gates) and the corrected locations in the macOS bullets ("Printing: `CupsPrintService` and `CupsNative` ... in `src/Raffica.Hosting/Printing/Cups`") and in the Write viewer bullet that lists what stayed in `Raffica.Pdf`.
- [ ] **Step 4:** Roadmap: tick the three tasks with evidence, tick "The exported PDF has text on every page" with `PdfExportTests.EveryPageOfTheExportedThesisHasText` and the run; shorten the backlog item "Print follow-ups" to what is left (failed pages lost on a later cancel); add backlog items "Write: print ranges by section page number (`p1s2`)" and "Write: a paper change per section on Windows". `CHANGELOG.md` `[Unreleased]`: Print and Export as PDF in Write; Cancel now stops a CUPS print in Raffica PDF.
- [ ] **Step 5: Verify "done":** `dotnet build Raffica.slnx -c Release` green; `dotnet run tools/native-fetch.cs -- --rid win-x64 --out artifacts/native/win-x64` once, then `RAFFICA_REQUIRE_OCR=1 dotnet test Raffica.slnx -c Release --no-build --max-parallel-test-modules 1` (count, passed, skipped, failed into the evidence); `dotnet format Raffica.slnx --verify-no-changes`; `dotnet run tools/roadmap.cs -- check`; `dotnet run tools/licenses.cs -- check`.
- [ ] **Step 6:** Commit `docs: print and PDF export recorded (M4.7)`, push, PR to `dev`; merge when every CI check is green (`build-windows`, `build-linux` with the CUPS queue, `build-macos`, `roadmap`). Milestone status stays `in-progress` until the owner's printer check; then `done` with the date.
