# Raffica Write 4.6a: Tracked Changes Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A reviewer's tracked changes are visible in Write (insertions, deletions, change bars, author colours), listed in a pane, and can be accepted or rejected one at a time, all at once or by author, with the same text as Word's own "Accept all" and "Reject all".

**Architecture:** A read-only model view (`RevisionScanner`) finds every revision with a handle to its object; accept and reject are new `TextEditor` operations (one batch history step, attributed, guarded) that edit the kept structure in place. The layout draws deletions as ghost text that has no offset, the way it draws the input-method preedit, so no consumer of the accepted-text rule changes. The pane, the Review tab and the bar are app code on the existing right slot, ribbon and notification slot.

**Tech Stack:** .NET 10 Native AOT, Avalonia 12, Open XML SDK 3.x (package layer only), SkiaSharp and HarfBuzzSharp in the layout, xunit v3 on Microsoft Testing Platform.

**Spec:** `Docs/superpowers/specs/2026-12-03-raffica-write-4-6-review-and-proofing-design.md` (section 1; cited as "design"). Subproject spec: `Docs/superpowers/specs/2026-11-13-raffica-write-design.md` (section 6, "Review"). Branch: `feature/m46-review-and-proofing` (4.6a, 4.6b and 4.6c share it unless the owner asks for one branch each). Read the design before any task.

## Global Constraints

- Everything of `CLAUDE.md` for Write. Native AOT; English source, German in the "Sie" form, both `.resx` files with LF (convert after every Write-tool edit); no warning suppressed; `dotnet format Raffica.slnx --verify-no-changes` clean; **no document text, author name or excerpt in a log line or an exception message** (the pane may show them).
- Every new command: its own Lucide icon, a reason in every disabled state (`WriteCommandRules`), strings in both languages, a line in `WriteMacMenu`, no key and no macOS key. Cards through `CardFooter`, listed in `CardFooterTests.Entries` **and** the expected list of `CloseGuardTests.CardsAreBuiltByCardFooter`.
- Every mutating editor operation: passes the table-of-contents and field guard, raises, calls `result.Attribute(document)`, is **one** history step (several block changes use `EditHistory.RecordBatch`), has an undo and redo test ending in `LayoutOracle.AssertEqualToFull`, and a case in `SnapshotCacheOracleTests`; the file it saves, read again, gives the same model.
- Project references do not change: `Raffica.Write.Model` references nothing, `Raffica.Write.Editing` references only Model, `Raffica.Write.Layout` references Model (`ProjectGuardTests`). Shared code moves, never copied.
- Commands are disabled while a save runs, in a prefix document and in a Faulted session. Nothing of review exists before first use (`StartupCreatesNoReviewWork`); `WriteRibbon.HomeFullWidthAtLeast` is unchanged (no Home command).
- Out of scope: recording the user's own changes, comparing documents, accepting inside comments, "accept in selection", filtering the document by date, a change balloon in the margin, `cellIns`, `cellDel`, `cellMerge` and revisions around rows or cells (listed as unsupported).
- Set milestone 4.6.1 to `in-progress` in Task 1 and tick the roadmap (`Docs/roadmap.json`, then `dotnet run tools/roadmap.cs -- generate`) as tasks finish. Commit per task; no attribution lines.
- Tests of one class: `dotnet test tests/<project> -c Release --filter-class "*Name"` after `dotnet build Raffica.slnx -c Release`; check the count (a filter that matches nothing passes silently).

## Review Focus

1. A rejected insertion or an accepted deletion that holds a footnote reference, a bookmark, a comment anchor, a field or a hyperlink: the note goes with its reference, a comment anchor moves to the nearest place and is never deleted, a field is removed whole (Task 5, `RemovingTextTakesItsNoteAndKeepsAnchors`).
2. A table that ends up empty, last in a cell or last in the body after rows are accepted away; two tables meeting (Word repairs or reads one): an empty paragraph is left (Task 6, `AcceptingRowDeletionsNeverLeavesATableLastOrTwoTogether`).
3. A move whose other half is missing, renamed, or whose range markers are unpaired, a duplicate revision id, an author that is missing or empty: no crash, listed, "by author" groups them as "Unknown author" (Task 3, `OddRevisionsAreListedAndNeverThrow`).
4. A file with 20,000 revisions, and a revision inside a content control inside a table cell: the scan stays linear and finds it (Task 3, `AScanOfManyRevisionsIsLinear`).
5. Two panes or two windows: Accept all in one tab while the other tab is open; a stale list after typing: an item from an older stamp is refused, never applied to other text (Task 5, `AStaleItemIsRefusedAndChangesNothing`).

---

## File structure

| File | Responsibility |
|---|---|
| `tools/word-revision-probe.ps1`, `word-revisions.ps1`, `word-revisions-pdf.ps1`, `Docs/write-word-check.md` | what Word does; the text check; the PDFs of the corpus |
| `src/Raffica.Write.Model/Review/*` (new: `RevisionScanner`, `RevisionItem`, `RevisionSupport`) | every revision with its handle |
| `src/Raffica.Write.Layout/Pages/LayoutMarkup.cs` (new), `AuthorColors.cs` (new), `LayoutOptions` | ghost text, markup colours and change bars |
| `src/Raffica.Write.Editing/Review/*` (new: `RevisionOperations`, `RevisionSelector`, `RevisionOutcome`, `ParagraphMerge`, `PropertyRevisions`, `TableRevisions`), `TextEditor.Revisions.cs` (new) | accept and reject |
| `tests/Raffica.Write.Tests/Editing/Revision*`, `Layout/RevisionOracleTests`, `Layout/MarkupLayoutTests`, `WordCheckRevisionFilesTests` | proof |
| `bench/write-corpus`, `testdata/write-corpus` | accept and reject comparison, new files |
| `src/Raffica.Write/Panes/RightPane.cs` (new), `RevisionsPane.cs` (new), `WriteWindow.Revisions.cs` (new), `Commands/Review*`, `Editing/NoticeSlot.cs` (new) | right slot choice, pane, commands, bar |
| `bench/write-layout`, `src/Raffica.Write/Measurement.Review.cs`, `bench/shell-probe/measure.cs`, `.github/workflows/measure.yml` | measuring |

---

### Task 1: Ask Word

**Files:** Create `tools/word-revision-probe.ps1`. Modify `Docs/write-word-check.md` (new section "Tracked changes (milestone 4.6a)"), `Docs/roadmap.json` (4.6.1 `in-progress`). Create fixtures `tests/Raffica.Write.Tests/TestData/Word46a/*.xml` (body XML Word wrote, made-up text only).

**Interfaces:** Produces the recorded answers Tasks 5 and 6 follow.

- [ ] **Step 1:** Write the script (Word automation; follow `tools/word-open-check.ps1` for start and quit; never force-kill Word; open visible copies). For each case it builds a document with tracked changes, runs `AcceptAllRevisions` or `RejectAllRevisions` (and per revision `Accept` or `Reject`), saves and prints the body XML. Cases: a deleted paragraph mark between two paragraphs of different styles (which paragraph properties survive an accept; the same for a rejected inserted mark); an inserted and a deleted row; a deleted row that leaves the table empty and last in the body; a move accepted and rejected, then only one half; `rPrChange` and `pPrChange` rejected (what `w:rPr` or `w:pPr` becomes, which attributes stay); a deletion that holds a footnote reference, a bookmark, a comment range and a field; an insertion and a deletion inside a hyperlink; a table cell with a revision; `w:author` absent.
- [ ] **Step 2:** Run it on the Windows PC. Record each answer as a row (case, what Word writes, what Write must do) in the new section, save the XML fixtures. A row that contradicts the design's section 1.3 is raised to the owner before Task 5.
- [ ] **Step 3:** Set 4.6.1 to `in-progress` in `Docs/roadmap.json`; `dotnet run tools/roadmap.cs -- generate`; commit `docs(write): ask Word about tracked changes (M4.6a)`.

### Task 2: Corpus files with revisions and the Word PDFs

**Files:** Create `tools/word-revisions-pdf.ps1`, `tools/word-revisions.ps1`, `tests/Raffica.Write.Tests/Editing/WordCheckRevisionFilesTests.cs` (the corpus maker part), `testdata/write-corpus/generated-revisions/generated-revisions.docx`, a public file with licence under `testdata/write-corpus/`. Modify `testdata/write-corpus/corpus.json`, `README.md`, `Docs/write-corpus.md`.

**Interfaces:** Produces the corpus entries Tasks 7 and 14 compare.

- [ ] **Step 1:** `word-revisions-pdf.ps1 <docx> <outdir>` writes `word.pdf` (markup off, as saved), `word-accept.pdf` and `word-reject.pdf` (a visible copy, `AcceptAllRevisions` or `RejectAllRevisions`, revisions view Final, `ExportAsFixedFormat`). `word-revisions.ps1 <docx>` prints, per body paragraph, the text after Word's accept and after its reject (to compare with Write in Task 7).
- [ ] **Step 2:** In `WordCheckRevisionFilesTests`, `MakeGeneratedRevisionsFile` (runs only with `RAFFICA_WORD_CHECK_DIR`) writes a deterministic document (FNV-1a seed, three authors, made-up text, 40 paragraphs) with every supported kind: insertion, deletion, move pair, inserted and deleted paragraph marks, inserted and deleted rows, `rPrChange`, `pPrChange`, `tblPrChange`, a revision in a table cell, in a footnote and in a hyperlink, one unpaired move half. Test `TheGeneratedRevisionsFileIsByteIdenticalOnEveryRun`.
- [ ] **Step 3:** Add both files with `dotnet run --project bench/write-corpus -c Release -- add ...` (steps in `testdata/write-corpus/README.md`; a public file only with a clear content licence, else say so and use the generated one alone), then `check`; regenerate `Docs/write-corpus.md` with `table`. Run the PDF script for `poi-tika-792`, `generated-revisions` and the public file and commit the PDFs next to the entries (owner gate if Word is not on this machine: say so in the commit and the roadmap).
- [ ] **Step 4:** `dotnet run --project bench/write-corpus -c Release -- check --root testdata/write-corpus` exits 0; commit `test(write): corpus files with every kind of revision (M4.6a)`.

### Task 3: The revision scan

**Files:** Create `src/Raffica.Write.Model/Review/RevisionScanner.cs`, `RevisionItem.cs`, `RevisionSupport.cs`. Test: `tests/Raffica.Write.Tests/Model/RevisionScannerTests.cs`.

**Interfaces:** Produces for Tasks 4 to 11:
- `enum RevisionSupport { Supported, UnsupportedRowOrCell, UnsupportedCellChange, UnsupportedNumbering, UnsupportedInComment, UnpairedMove }`
- `sealed class RevisionItem` with `RevisionKind Kind`, `TrackedChangeKind? Change`, `string Author` ("" when missing; callers show "Unknown author"), `DateTimeOffset? Date`, `StoryRef Story`, `TextPosition Position` (where the revision starts, layout offset), `string Excerpt` (at most 60 characters, for the UI only), `RevisionSupport Support`, `EditStamp Stamp`; the object handle is internal.
- `static RevisionScan RevisionScanner.Scan(WordDocument document)` with `IReadOnlyList<RevisionItem> Items`, `int Count`, `IReadOnlyList<string> Authors`; the same stamp gives the same items.

- [ ] **Step 1:** Write failing tests: `TheScanFindsEveryKindInDocumentOrder` (the generated file: counts per kind equal the maker's), `ARevisionInsideATableCellAContentControlAndANoteIsFound`, `OddRevisionsAreListedAndNeverThrow`, `AScanOfManyRevisionsIsLinear` (20,000 revisions, bound 2 s), `TheScanOfTheOldListIsEqualToTrackedChangesList` (kinds, ids, authors equal `TrackedChanges.List` for body paragraphs).
- [ ] **Step 2:** Run them; expect FAIL (types missing).
- [ ] **Step 3:** Implement `RevisionScanner.Scan`: one walk over every story (body, table cells, content controls, footnotes, endnotes, headers, footers; a comment story is listed as `UnsupportedInComment`), reading what `TrackedChanges` reads plus paragraph marks, `*PrChange`, row `trPr` ins and del, move pairs by `w:name` of the range markers; an unknown row item holding `w:ins` or `w:del` is `UnsupportedRowOrCell`. Walk with an explicit stack (no recursion beyond depth 64).
- [ ] **Step 4:** Run the tests; expect PASS; commit `feat(write): list every revision of a document with a handle (M4.6a)`.

### Task 4: Markup in the layout

**Files:** Create `src/Raffica.Write.Layout/Pages/LayoutMarkup.cs`, `Styles/AuthorColors.cs`. Modify `Pages/DocumentLayout.cs` (`LayoutOptions` gets `bool Markup = false`), `Pages/LayoutEdits.cs` (`SetMarkup`), `Paragraphs/ParagraphLayouter.cs`, `Pages/LayoutPreedit.cs` (shared ghost insertion), `Drawing/PageRenderer.cs` only if a new item kind is needed (prefer none). Test: `tests/Raffica.Write.Tests/Layout/MarkupLayoutTests.cs`.

**Interfaces:**
- `static class AuthorColors { static uint For(string? author); static IReadOnlyList<uint> Palette }` (eight 0xAARRGGBB colours, each at least 4.5:1 against 0xFFFFFFFF, chosen by FNV-1a of the author's name; null or empty is the "Unknown author" colour)
- `LayoutOptions(..., bool Markup = false)`; `bool DocumentLayout.Markup`; `bool DocumentLayout.SetMarkup(bool on, int throughPage = 0)` restarts the engine like `Restyle` does and returns true when the pages changed.
- In Markup: an insertion's glyph runs get the author colour and an underline rule, a deletion is ghost text (strike rule, author colour, no offset), a deleted paragraph mark is a ghost pilcrow, a `RuleItem` change bar stands at the left margin for each line that holds a revision. Without revisions or with `Markup == false` the pages are exactly those of today.

- [ ] **Step 1:** Write failing tests: `AuthorColorsPassContrastAndAreStable` (palette contrast ≥ 4.5, same name same colour, FNV-1a values pinned), `WithMarkupOffTheThesisWithRevisionsIsUnchanged` (pages equal today's), `AGhostTakesRoomAndHasNoOffset` (line width grows, `Text` of the page and `HitTest` and `Caret` offsets are those of the accepted text), `CaretMovesSkipGhostText`, `InsertionsAreUnderlinedInTheAuthorColour`, `ChangeBarsStandOnLinesWithRevisions`, `IncrementalEqualsFullWithMarkup` (`LayoutOracle.AssertEqualToFull` over typing, undo and a restyle on the generated file, markup on).
- [ ] **Step 2:** Run them; expect FAIL.
- [ ] **Step 3:** First read how `SetPreedit` lays the preedit inside a paragraph (`LayoutPreedit`, `ParagraphLayouter`, `OffsetMap`, `TextLine`) and **generalize it to a list of ghosts per paragraph** (text, run format, kind, anchor offset); the preedit becomes one more ghost. A ghost is drawn and measured, has an empty text range like a hyphen (hit test, caret, text comparison and search skip it) and breaks lines by UAX #14 like text. `ParagraphProjection.Build` is **not** changed; the ghosts come from a new `LayoutMarkup.GhostsOf(paragraph, host)`.
- [ ] **Step 4:** **Stop condition:** run `write-layout-bench run` on the generated file with markup on and off; if the full layout of the thesis with 200 revisions is more than 10 percent slower than without markup, or ghost text cannot be laid out without changing `ParagraphProjection`, stop and ask the owner for the fallback (a marker chip in place of deleted text). Record the numbers in the commit message.
- [ ] **Step 5:** Run the tests and `CorpusIncrementalTests`; expect PASS; commit `feat(write): show insertions, deletions and change bars in the layout (M4.6a)`.

### Task 5: Accept and reject text revisions

**Files:** Create `src/Raffica.Write.Editing/Review/RevisionOperations.cs`, `RevisionSelector.cs`, `RevisionOutcome.cs`, `ParagraphMerge.cs`, `TextEditor.Revisions.cs`. Modify `EditHistory.cs` only if `RecordBatch` needs a new kind. Test: `tests/Raffica.Write.Tests/Editing/RevisionEditingTests.cs`.

**Interfaces:**
- `abstract record RevisionSelector { sealed record One(RevisionItem Item); sealed record All; sealed record ByAuthor(string Author); }` (`All` is every supported revision, formatting changes included, as Word's "Accept all changes")
- `enum RevisionAction { Accept, Reject }`; `sealed record RevisionOutcome(int Changed, int Left)`
- `EditResult? TextEditor.ResolveRevisions(RevisionAction action, RevisionSelector selector)` and `RevisionOutcome TextEditor.LastRevisionOutcome`; null (no change) when nothing is supported or the item is stale (`StalePositionException` for a stale item, thrown before anything changes).
- Behaviour of this task: insert, delete, move pairs, paragraph-mark insert and delete (merge as Task 1 recorded), in every story the scan lists as supported.

- [ ] **Step 1:** Write failing tests from the rows of Task 1: `AcceptingAnInsertionUnwrapsItAndRejectingRemovesIt`, `AcceptingADeletionRemovesItAndRejectingTurnsDelTextBackToText`, `AMovePairIsResolvedTogether`, `ADeletedParagraphMarkMergesOnAcceptWithTheRecordedProperties`, `AnInsertedParagraphMarkMergesOnReject`, `RemovingTextTakesItsNoteAndKeepsAnchors`, `ByAuthorTouchesOnlyThatAuthor`, `AStaleItemIsRefusedAndChangesNothing`, `AllIsOneUndoStepAndTheRedoGivesTheSameBytes`, `TheOutcomeCountsWhatWasLeft`.
- [ ] **Step 2:** Run them; expect FAIL.
- [ ] **Step 3:** Implement the operations on clones of the touched blocks, replace them, raise, `Attribute` (a note removed with its reference follows `NoteOperations.RemoveNotesOf` and `ObjectChange.NotesRemoved`; a comment anchor moves by the existing `EditRules.AnchorsOfBlocks` rule). Use `EditHistory.RecordBatch`; the caret goes to the start of the first resolved revision, else stays. A field removed with a deletion is removed whole.
- [ ] **Step 4:** Run the class; expect PASS; commit `feat(write): accept and reject text revisions (M4.6a)`.

### Task 6: Accept and reject property and table revisions

**Files:** Create `src/Raffica.Write.Editing/Review/PropertyRevisions.cs`, `TableRevisions.cs`. Modify `RevisionOperations.cs`. Test: `RevisionPropertyAndTableTests.cs`.

**Interfaces:** Extends `ResolveRevisions` of Task 5 to `rPrChange`, `pPrChange`, `sectPrChange`, `tblPrChange`, `trPrChange`, `tcPrChange` and row `trPr` ins and del. Produces `RevisionSupport` answers unchanged.

- [ ] **Step 1:** Write failing tests: `AcceptingAPropertyChangeDropsTheChangeElementOnly`, `RejectingAPropertyChangePutsTheOldPropertiesBackExactly` (serialized XML equals the fixture of Task 1), `AcceptingAndRejectingARowRevisionKeepsOrRemovesTheRow`, `AcceptingRowDeletionsNeverLeavesATableLastOrTwoTogether`, `AnUnsupportedRevisionIsLeftAloneAndCounted`, `ASectionPropertyChangeIsResolvedWithItsSection` (the section list and `Resection` give a layout equal to a full one).
- [ ] **Step 2:** Run them; expect FAIL.
- [ ] **Step 3:** Implement: a property change restores the `w:rPr`, `w:pPr`, `w:tblPr`, `w:trPr`, `w:tcPr` content held in the change element (children placed by `SchemaOrder`), a table is edited on a **clone** and replaced (`ReplaceTableBlock`), a table left empty is removed, a removal that would leave a table last in a cell or the body, or two tables together, leaves an empty paragraph (the `LeavesATableOpen` rule of `RemoveToc`). A section property change goes through the sections result (`EditResult.Sections`, `result.Attribute(document)`, `Resection`).
- [ ] **Step 4:** Run the class and `RevisionEditingTests`; expect PASS; commit `feat(write): accept and reject property, row and section revisions (M4.6a)`.

### Task 7: The oracles and the corpus comparison

**Files:** Create `tests/Raffica.Write.Tests/Layout/RevisionSteps.cs`, `RevisionOracleTests.cs`, `Support/ReferenceRevisions.cs`. Modify `SnapshotCacheOracleTests.cs`, `CorpusLayoutTests.cs`, `bench/write-corpus/Program.cs`, `CorpusTable.cs`, `WordCheckRevisionFilesTests.cs`.

**Interfaces:** `ReferenceRevisions.Resolved(WordDocument, RevisionAction) : IReadOnlyList<string>` (independent: paragraph texts after resolving, from the model alone, no editor and no layout). CLI: `compare --id <id> --revisions accept|reject` (applies `ResolveRevisions(action, All)` to the opened model, lays it out, compares with `word-accept.pdf` or `word-reject.pdf`).

- [ ] **Step 1:** Write the oracle: `RevisionSteps` runs every kind in a fixed order (accept one, reject one, accept all, reject all, by author, each with undo and redo) and then seeded random steps over every corpus file and generated documents, each ending in `LayoutOracle.AssertEqualToFull` (markup off and on) and `ReferenceRevisions` equality of the paragraph texts; a kinds-ran guard fails when a kind never changed anything. Add the kinds to `SnapshotCacheOracleTests` (cache bytes equal a full write). `AcceptAllAndRejectAllMatchWordsPdfsOnTheCorpus` (replaces the skipping `AcceptViewMatchesWordAcceptForTrackedChanges` for entries with the PDFs: page count equal and mean text similarity at least the existing 0.9, per file; a missing PDF skips with its name).
- [ ] **Step 2:** Run; expect FAIL where the code of Tasks 5 and 6 is wrong or a PDF is missing; fix the code (not the tolerance).
- [ ] **Step 3:** Add `compare --revisions` and the "Accept text" and "Reject text" columns to `table`; regenerate `Docs/write-corpus.md`.
- [ ] **Step 4:** `WordCheckRevisionFilesTests` (with `RAFFICA_WORD_CHECK_DIR`) writes every operation's result over the generated file (accept, reject, one, all, by author, undone, redone); then `pwsh tools/word-open-check.ps1 <files>` (exit 0) and `pwsh tools/word-revisions.ps1` on the original: the paragraph texts after Word's accept and reject equal Write's (record rows in `Docs/write-word-check.md`).
- [ ] **Step 5:** Run the whole `Raffica.Write.Tests` project; commit `test(write): oracles and the Word comparison for accept and reject (M4.6a)`.

### Task 8: One choice for the right slot

**Files:** Create `src/Raffica.Write/Panes/RightPane.cs`. Modify `WriteWindow.Formatting.cs`, `WriteWindow.SectionsPane.cs`, `WriteWindow.View.cs`, `Commands/WriteCommandCatalog.cs` (no new command here). Test: `tests/Raffica.Write.App.Tests/Panes/RightPaneTests.cs`.

**Interfaces:** Produces `enum RightPane { None, Formatting, Sections, Revisions, Comments, }` and `WriteWindow` members `RightPane Current`, `void ShowRightPane(RightPane)`, `void ToggleRightPane(RightPane)` replacing `_formattingWanted` and `_sectionsWanted`; `IsOn` reads `Current`. **No behaviour change for formatting and sections.**

- [ ] **Step 1:** Write the tests first against the old behaviour so they pass before and after: `TheFormattingAndSectionsToggleExcludeEachOther`, `TogglingTheShownPaneHidesTheSlot`, `AClosedTabForgetsItsPane`, `TheTitleFollowsThePane`, `F6VisitsThePaneOnlyWhileItIsShown`. Run them on the old code; expect PASS.
- [ ] **Step 2:** Replace the two flags by `RightPane` (the enum already names Revisions and Comments; their pane factories throw `NotSupportedException` until Tasks 10 and 4.6b).
- [ ] **Step 3:** Run the new tests, `WriteWindowFormattingTests`, `SectionsPaneTests` and the F6 tests; expect PASS; commit `refactor(write): one choice for the right slot (M4.6a)`.

### Task 9: The Review tab and the commands

**Files:** Create `src/Raffica.Write/Commands/ReviewFacts.cs`, `ReviewFactsSource.cs`, `WriteWindow.Review.cs`. Modify `WriteRibbon.cs` (`ReviewLetter = "E"`), `Commands/WriteCommandCatalog.cs` (`Tabs`: the Review tab before View), `WriteCommandIds.cs`, `WriteCommandRules.cs`, `Platform/MacOS/WriteMacMenu.cs`, `WriteStrings.cs`, both `.resx` files, `Icons.axaml`. Tests: `Commands/ReviewCommandTests.cs`, `WriteCommandTests.cs` (tab pins), `StartupCreatesNoReviewWork`.

**Interfaces:** Ten catalog entries, group "Changes" (digit 1), tab key tip **E**: `review.showMarkup` (toggle), `review.revisionsPane` (toggle), `review.accept`, `review.reject` (the revision at the caret or the pane's selected row), `review.acceptAll`, `review.rejectAll`, `review.acceptAuthor`, `review.rejectAuthor` (the author of that revision), `review.next`, `review.previous`. `ReviewFactsSource.Read(tab, id)` fills only what the asked command needs and memoizes by model, `Edits.Stamp` and selection; nothing is read before an editing session exists. `WriteWindow.RunCommand(id)` for each.

- [ ] **Step 1:** Write failing tests: `TheReviewTabIsBetweenReferencesAndViewWithKeyTipE`, `EveryReviewCommandHasItsOwnIconAndAReasonInEveryDisabledState` (`ReviewCommandTests` walks every id in every state), `AcceptAndRejectAreDisabledWithoutARevisionAtTheCaret`, `AcceptAllIsDisabledWhileASaveRuns`, `NextAndPreviousMoveTheCaretAcrossStoriesInDocumentOrder`, `TheTitleShowsHowManyChangesWereLeft` (a note after Accept all that names `Left`), `StartupCreatesNoReviewWork`, `TheHintOfTheHomeBandIsNoWiderThanTheRealBand`.
- [ ] **Step 2:** Run them; expect FAIL.
- [ ] **Step 3:** Add the tab, the commands, rules and strings in both languages ("Sie"), icons, `WriteMacMenu` lines; `review.showMarkup` only flips the window's `MarkupOn` state here (Task 12 makes the layout follow it); the operations run through `EditSession.Apply` with `ApplyGuarded` and the in-view page rule of the outline moves (`ThroughPageInView`).
- [ ] **Step 4:** Run `ReviewCommandTests`, `WriteCommandTests`, the translation and wording tests; expect PASS; commit `feat(write): the Review tab with the change commands (M4.6a)`.

### Task 10: The revisions pane

**Files:** Create `src/Raffica.Write/Panes/RevisionsPane.cs`, `RevisionsPane.Rows.cs`, `RevisionsSource.cs`, `Styles/RevisionsPane.axaml`. Modify `WriteWindow.Revisions.cs`. Tests: `Panes/RevisionsPaneTests.cs`.

**Interfaces:** Consumes `RevisionScanner`, `RightPane`. `RevisionsPane : UserControl, IRightSlotPane`; rows compared by value (no rebuild per revision), author filter, kind filter with **formatting changes off by default**, buttons Accept, Reject, Next, Previous; acts by index and identity at action time (a stale row is refused); reads nothing during a save, nothing while hidden (`Hidden`, `Shown`), a notice above 2,000 rows (the list is limited, the count is shown); refreshes 200 ms after the last edit (`WriteTab.ModelEdited`, no timer before the pane exists).

- [ ] **Step 1:** Write failing tests: `TheListFollowsAnAcceptAndItsUndo`, `FormattingChangesAreHiddenByDefaultAndShownByTheFilter`, `TheAuthorFilterListsOnlyThatAuthor`, `SelectingARowMovesTheCaretAndScrolls`, `AStaleRowIsRefused`, `ADisabledButtonShowsItsReason`, `AHiddenPaneReadsNothing`, `TypingWithThePaneOpenDoesNotRebuildTheRows`, `ThePaneHasAccessibleNamesAndReachesF6`.
- [ ] **Step 2:** Run them; expect FAIL.
- [ ] **Step 3:** Implement with the lifecycle of `SectionsPane` (a `Dictionary<WriteTab, RevisionsPane>`, `ForgetRevisions` on tab close, lazy creation); an unsupported row shows its reason as a tooltip (`ToolTip.SetShowOnDisabled`) and the pane says "n formatting changes hidden".
- [ ] **Step 4:** Run the class and the pane tests of Task 8; expect PASS; commit `feat(write): the revisions pane (M4.6a)`.

### Task 11: The bar and the notification slot

**Files:** Create `src/Raffica.Write/Editing/NoticeSlot.cs`, `TrackingBar.cs`. Modify `WriteWindow.Fields.cs` (`SyncFieldsBar` goes through the slot), `WriteStrings.cs`, both `.resx` files. Tests: `Editing/TrackingBarTests.cs`, `FieldsBarTests` unchanged.

**Interfaces:** `NoticeSlot.Offer(WriteTab tab, NoticeKind kind, Control control)`, `Clear(tab, kind)`, `Sync(activeTab)` (one control in `Frame.Notification` at a time; the fields bar has priority, the tracking bar follows when it is dismissed). `TrackingBar` is the once-per-document model like `FieldsBar` (`Offer`, `Dismiss`, `IsShown`, `Build(Action dismissed)`).

- [ ] **Step 1:** Write failing tests: `TheBarShowsOnceForADocumentWithTrackRevisionsOn`, `TheBarNamesThatEditsAreNotTracked` (text pinned in both languages), `DismissingTheBarKeepsItDismissedForThatDocument`, `AFieldsBarAndTheTrackingBarShareTheSlotInOrder`, `ASwitchOfTabShowsThatTabsBar`, `NoBarWithoutTrackRevisions`, `OpeningADocumentCreatesNoBarWorkBeforeTheFirstSharpPage`.
- [ ] **Step 2:** Run them; expect FAIL.
- [ ] **Step 3:** Implement; the offer is made after `Opened` and the first sharp page, reading `Model.Settings.TrackRevisions` once.
- [ ] **Step 4:** Run the class and `FieldsBarTests`; expect PASS; commit `feat(write): the "edits are not tracked" bar (M4.6a)`.

### Task 12: Markup in the page view

**Files:** Modify `src/Raffica.Write/Viewing/PageView.cs`, `PageView.Review.cs` (new), `LayoutRunner.cs`, `Settings/WriteSettings.cs` (nothing saved), `PageView.Editing.cs` (overlay: no new drawing, the layout draws markup). Tests: `Viewing/PageViewReviewTests.cs`.

**Interfaces:** Consumes `DocumentLayout.SetMarkup`, `ReviewFactsSource`. A document with revisions opens in All markup; the toggle rebuilds through the runner like a view-mode change (`Revision` rises, `Page(i)` re-read, never held across frames); the writing view shows ghost text too.

- [ ] **Step 1:** Write failing tests: `ADocumentWithRevisionsOpensWithMarkupAndOneWithoutDoesNot`, `TogglingMarkupKeepsTheCaretAndTheScroll`, `TypingNextToAGhostGoesIntoTheVisibleText`, `ClickingOnAGhostPlacesTheCaretAtItsOffset`, `TheFirstPageIsNotSlowerWithMarkup` (the first sharp page counts only the prefix pages; no full layout), `StartupCreatesNoReviewWork`.
- [ ] **Step 2:** Run them; expect FAIL; implement; run; expect PASS.
- [ ] **Step 3:** Commit `feat(write): All markup and Final in the page view (M4.6a)`.

### Task 13: Measuring

**Files:** Create `src/Raffica.Write/Measurement.Review.cs`. Modify `bench/write-layout` (`edit` review rows), `bench/shell-probe/measure.cs` (`ReviewNames`, case `review`, limits), `.github/workflows/measure.yml`, `Program.cs` switch `--measure-review`, `--measure-typing-review`.

**Interfaces:** `--measure-review` runs on the generated thesis with 200 revisions seeded by a measurement-only helper (wraps runs of random paragraphs, deterministic): cases `accept-one`, `reject-one`, `accept-all`, `reject-all`, `toggle-markup`, `next-change`, each undone outside the timing; the metric `review` is the worst median, judged against a fixed limit set from the first measurement (aim 100 ms; the limit is budget × 1.25 and a change is a new `Docs/DECISIONS.md` entry); `typing-review` (typing with the pane open and markup on) counts into `typing` (16 ms).

- [ ] **Step 1:** Add the run, the bench rows and the pinned case lists (`ReviewPlaces`, the bench cases and `ReviewNames` change together; a test pins them against each other).
- [ ] **Step 2:** Measure on the Windows PC (three launches), record the numbers, set the limits in `measure.cs` and `Docs/DECISIONS.md` ("Raffica Write: the review limit (M4.6a)"); run `measure.yml` target `write` on the Linux laptop (mains power) and the Intel Mac **after merging to `dev`** (the workflow builds only `main` and `dev`).
- [ ] **Step 3:** Commit `feat(write): measure the review commands (M4.6a)`.

### Task 14: Word check, records and gates

**Files:** Modify `Docs/write-word-check.md`, `Docs/DECISIONS.md` ("Raffica Write: tracked changes (M4.6a)": the design as built, the Word rows, the numbers, every known limit), `Docs/roadmap.json`, `Docs/ROADMAP.md` (generated), `CLAUDE.md` (a section "Write review (M4.6a)": where, rules to remember, pitfalls, limits), `CHANGELOG.md` (`[Unreleased]`).

- [ ] **Step 1:** Run the full verification: `dotnet build Raffica.slnx -c Release` (0 warnings), `RAFFICA_REQUIRE_OCR=1 dotnet test Raffica.slnx -c Release --no-build --max-parallel-test-modules 1`, `dotnet format Raffica.slnx --verify-no-changes`, `dotnet run tools/roadmap.cs -- check`, the Native AOT publishes of the app and the corpus tool with the `IL[23][0-9]{3}` log search. Record counts.
- [ ] **Step 2:** Word check (Task 7 Step 4 for the final tree) and a look at the Native AOT app with real input on the Windows PC: open `poi-tika-792` and `generated-revisions`, All markup and Final, the pane, Accept and Reject, Accept all, undo, the bar, English and German. Linux, macOS Apple silicon and Intel on hosted runners by a throwaway workflow if the owner wants it (delete the branch with the owner's yes).
- [ ] **Step 3:** Tick the roadmap tasks and criteria with evidence, set 4.6.1 `done` only when the criteria are checked; open gates (the owner's laptop and Mac, the Word PDFs if made by hand) stay unticked with their commands.
- [ ] **Step 4:** `dotnet run tools/roadmap.cs -- generate` and `check`; commit `docs: close milestone 4.6.1 (tracked changes)`; PR to `dev` (squash allowed once CI is green).
