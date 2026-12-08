# Raffica Write 4.6b: Comments Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Comments from Word files can be read, answered, resolved, edited and deleted in Write, and a writer can add new ones; the anchor is marked in the text and the resolved state goes back to the file.

**Architecture:** The file layer already reads and writes comments; this milestone adds the editor operations (add, reply, resolve, edit, delete) that place the range markers, the reference run and the `Comment` in one history step, an anchor view over the model, a comments pane in the right slot whose text boxes commit through the operations, and a soft fill in the edit overlay that marks the anchor.

**Tech Stack:** .NET 10 Native AOT, Avalonia 12, Open XML SDK 3.x (package layer only), xunit v3 on Microsoft Testing Platform.

**Spec:** `Docs/superpowers/specs/2026-12-03-raffica-write-4-6-review-and-proofing-design.md` (section 2; "design"). Subproject spec: `Docs/superpowers/specs/2026-11-13-raffica-write-design.md` (section 6, "Review"). Branch: `feature/m46-review-and-proofing`. Prerequisite: 4.6.1 is done (the `RightPane` choice, the Review tab, `AuthorColors`, the notification slot). Read the design before any task.

## Global Constraints

- Everything of `CLAUDE.md` for Write. Native AOT; English source, German in the "Sie" form, both `.resx` files with LF; no warning suppressed; `dotnet format Raffica.slnx --verify-no-changes` clean; **no comment text, author, initials or file name in a log line or an exception message**.
- Every new command: its own Lucide icon, a reason in every disabled state (`WriteCommandRules`), strings in both languages, a line in `WriteMacMenu`, no key, no macOS key. Cards through `CardFooter`, listed in `CardFooterTests.Entries` **and** the expected list of `CloseGuardTests.CardsAreBuiltByCardFooter`.
- Every mutating operation: passes the table-of-contents and field guard, raises, calls `result.Attribute(document)`, is one history step, has an undo and redo test ending in `LayoutOracle.AssertEqualToFull`, a case in `SnapshotCacheOracleTests`, and the saved file read again gives the same model. A text delete never removes a comment (unchanged); only `DeleteComment` does.
- Project references do not change (`ProjectGuardTests`). `ObjectChange` is extended, not replaced: it stays the one record of what an operation added to or removed from the document's side tables.
- Commands are disabled while a save runs, in a prefix document and in a Faulted session. Nothing of comments exists before first use (`StartupCreatesNoCommentWork`); the Home band's width hint is unchanged.
- Out of scope: a layout, caret or input-method client for a comment story, formatting inside a comment, pictures or links in a comment, comments in headers, footers, notes and comments, margin balloons, `@mentions`, search in comments, printing comments, a `commentsIds` or `commentsExtensible` part (kept untouched).
- Set milestone 4.6.2 to `in-progress` in Task 1 and tick the roadmap as tasks finish. Commit per task; no attribution lines. Tests of one class: `dotnet test tests/<project> -c Release --filter-class "*Name"`; check the count.

## Review Focus

1. A file with a comment that has no range markers, markers with no comment, an end marker before its start, a duplicate id, or a reply whose parent is missing: shown with a reason, never a crash, Delete removes what exists (Task 3, `OddCommentsAreListedWithAReason`).
2. Delete a parent: its replies go with it and undo brings all back, with the same `w14:paraId` values (Task 4, `DeletingAParentTakesItsRepliesAndUndoRestoresThemExactly`).
3. A comment over a range that crosses paragraphs, a table cell edge, a content control edge or a field: Add is refused or placed so the file opens in Word without repair (Task 4, `AddOverEdgesIsRefusedOrWellFormed`).
4. A thread of 5,000 comments in the pane, and 200 comments on one page: the pane is virtualized and the overlay draws only the boxes of the pages in view (Task 7, `AThousandsOfCommentsDoNotBuildThousandsOfControls`).
5. A text delete over a commented range, a paste and a Replace all over it, then undo: the markers survive and the thread is still found (Task 3, `AnchorsSurviveTextEditsAndUndo`).

---

## File structure

| File | Responsibility |
|---|---|
| `tools/word-comment-probe.ps1`, `word-comments.ps1`, `Docs/write-word-check.md` | what Word does; the check of saved files |
| `src/Raffica.Write.Model/CommentParts.cs` (new), `CommentCollection.cs` | the comments part made on first use; next ids |
| `src/Raffica.Write.Editing/Comments/*` (new: `CommentOperations`, `CommentAnchors`, `CommentText`, `CommentRules`, `CommentRefusal`), `TextEditor.Comments.cs` (new), `ObjectChange.cs`, `EditHistory.cs` | operations, anchors, the history record |
| `tests/Raffica.Write.Tests/Editing/Comment*`, `Layout/CommentOracleTests`, `WordCheckCommentFilesTests` | proof |
| `src/Raffica.Write/Panes/CommentsPane*.cs` (new), `CommentsSource.cs` (new), `Commands/Comment*`, `Dialogs/AuthorNameCard.cs` (new), `Settings/WriteSettings.cs`, `Viewing/PageView.Comments.cs` (new) | pane, commands, author, overlay |
| `bench/write-layout`, `src/Raffica.Write/Measurement.Comments.cs`, `bench/shell-probe/measure.cs`, `.github/workflows/measure.yml` | measuring |

---

### Task 1: Ask Word

**Files:** Create `tools/word-comment-probe.ps1`. Modify `Docs/write-word-check.md` (section "Comments (milestone 4.6b)"), `Docs/roadmap.json` (4.6.2 `in-progress`). Create fixtures `tests/Raffica.Write.Tests/TestData/Word46b/*.xml`.

**Interfaces:** Produces the recorded shapes Tasks 3 and 4 follow.

- [ ] **Step 1:** Write the script (Word automation; start and quit as `tools/word-open-check.ps1`; never force-kill Word). Cases, each saved and printed as `comments.xml`, `commentsExtended.xml` and the body XML: a comment on a word, on a range across two paragraphs, on a table cell text, on an empty caret (what Word anchors), a reply (the markers of the reply, `paraIdParent`), a second reply, a resolved thread (is `done` set on the root only or on the replies too), reopened, a parent deleted (do replies go), a reply deleted, a comment on text that is then deleted, initials and date format Word writes (`w:date` with or without a zone).
- [ ] **Step 2:** Run on the Windows PC; record each shape as a row (case, what Word writes, what Write must do), save fixtures. A row that contradicts the design's section 2.3 is raised to the owner before Task 4.
- [ ] **Step 3:** Set 4.6.2 `in-progress`; `dotnet run tools/roadmap.cs -- generate`; commit `docs(write): ask Word about comments (M4.6b)`.

### Task 2: The comments part on first use and next ids

**Files:** Create `src/Raffica.Write.Model/CommentParts.cs`. Modify `CommentCollection.cs`. Test: `tests/Raffica.Write.Tests/Model/CommentPartsTests.cs`.

**Interfaces:**
- `static CommentCollection CommentParts.Ensure(WordDocument document)` returns `document.Comments` or makes it (root `w:comments` with the namespaces Word writes, declares `w14` and `w15` where `EnsureParaId` needs them).
- `int CommentCollection.NextId()` (one above the highest id of the collection and of every `commentRangeStart`, `commentRangeEnd` and `commentReference` id of the document's stories handed in: `NextId(IEnumerable<int> idsInUse)`).
- `void CommentCollection.Add(Comment)` and `bool Remove(Comment)` keep `Comments` and the extended part's kept children consistent.

- [ ] **Step 1:** Write failing tests: `EnsureMakesTheCollectionOnceAndKeepsAnExistingOne`, `NextIdAvoidsEveryIdInUse`, `AMadeCollectionIsSavedAndReadAgain` (`DocxFile.SaveAsync` makes the parts, the second save keeps them), `RemoveTakesTheExtendedEntryOfTheComment`.
- [ ] **Step 2:** Run them; expect FAIL.
- [ ] **Step 3:** Implement following `NotesParts.Ensure` (no separators, no settings entry).
- [ ] **Step 4:** Run the class and `DocxSaveTests`; expect PASS; commit `feat(write): the comments part is made on first use (M4.6b)`.

### Task 3: The anchor view and the text of a comment

**Files:** Create `src/Raffica.Write.Editing/Comments/CommentAnchors.cs`, `CommentText.cs`. Test: `tests/Raffica.Write.Tests/Editing/CommentAnchorsTests.cs`.

**Interfaces:** Produces for Tasks 4 to 8:
- `enum CommentProblem { None, NoMarkers, MarkersWithoutComment, EndBeforeStart, DuplicateId, MissingParent }`
- `sealed record CommentThread(Comment Root, IReadOnlyList<Comment> Replies)`
- `sealed record CommentAnchor(int Id, StoryRef Story, TextPosition Start, TextPosition End, CommentProblem Problem)` (layout offsets of the projection; `Start == End` for a collapsed anchor)
- `static CommentAnchors.Read(WordDocument document, IProjectionHost host) : IReadOnlyList<CommentAnchor>` and `Threads(WordDocument) : IReadOnlyList<CommentThread>` (document order of the root's anchor; threads with no anchor last)
- `static CommentText`: `string PlainText(Comment)` (paragraphs joined by `\n`), `bool IsPlain(Comment)` (only text runs, tabs and line breaks; anything else makes it read-only), `IReadOnlyList<string> Paragraphs(Comment)`.

- [ ] **Step 1:** Write failing tests: `TheAnchorOfAWordCommentIsItsRange` (`poi-comment`), `ARangeAcrossParagraphsHasTwoPositions`, `OddCommentsAreListedWithAReason`, `AnchorsSurviveTextEditsAndUndo` (type, delete over, paste over, Replace all over, undo), `IsPlainIsFalseForALinkAFieldAPictureOrFormattedRuns` (formatting means anything Write's own text edit would lose), `ThreadsGroupRepliesUnderTheirParentAndOrphansLast`.
- [ ] **Step 2:** Run them; expect FAIL.
- [ ] **Step 3:** Implement with the `ParagraphMap` walk (the range markers are zero-width inlines); one pass per story, no per-comment search (`AThousandAnchorsAreReadInOnePass`, bound 2 s on 5,000).
- [ ] **Step 4:** Run the class; expect PASS; commit `feat(write): read the anchors and threads of comments (M4.6b)`.

### Task 4: Add, reply, resolve, edit and delete

**Files:** Create `src/Raffica.Write.Editing/Comments/CommentOperations.cs`, `CommentRules.cs`, `CommentRefusal.cs`, `TextEditor.Comments.cs`. Modify `ObjectChange.cs` (comment lists), `EditHistory.cs` (`SizeOf`, the step kind for a state-only change), `EditResult.cs`. Test: `tests/Raffica.Write.Tests/Editing/CommentEditingTests.cs`.

**Interfaces:**
- `ObjectChange` gains `IReadOnlyList<CommentSnapshot> CommentsAdded` and `CommentsRemoved` (clone of the `Comment`, its `ParaId`, its extended state, its index); `Inverse`, `CanApply`, `Apply` and `SizeOf` handle them.
- `enum CommentRefusal { None, NoRange, InHeaderOrFooter, InNote, InComment, CrossesField, CrossesControlEdge, PrefixDocument, NotPlain, UnknownComment, EmptyText }`
- `CommentRefusal TextEditor.RefusalForComment(TextRange selection)`
- `EditResult? TextEditor.AddComment(TextRange selection, string text, CommentAuthor author)` (`record CommentAuthor(string Name, string Initials)`; the selection collapsed means the word at the caret, none means refused `NoRange`)
- `EditResult? TextEditor.ReplyToComment(int parentId, string text, CommentAuthor author)`
- `EditResult? TextEditor.SetCommentResolved(int rootId, bool done)`
- `EditResult? TextEditor.SetCommentText(int id, string text)` (refused `NotPlain` unless `CommentText.IsPlain`)
- `EditResult? TextEditor.DeleteComment(int id)` (a root takes its replies, as Task 1 recorded)
- All behave as the Task 1 rows say (markers of a reply, where `done` is set, the date).

- [ ] **Step 1:** Write failing tests: `AddWritesTheMarkersTheReferenceAndTheComment`, `AddMakesTheCommentsPartWhenTheFileHasNone`, `AddOverEdgesIsRefusedOrWellFormed`, `AReplyHasTheMarkersWordWritesForAReply` (serialized XML equals the fixture), `ResolveSetsDoneAsRecorded`, `EditingTextIsOneStepAndKeepsTheParaId`, `DeletingAParentTakesItsRepliesAndUndoRestoresThemExactly`, `UndoOfAddLeavesNoCommentNoMarkerNoReferenceRun`, `ARefusedAddChangesNothing`, `EveryRefusalHasAReason`, `ATextDeleteNeverRemovesAComment`.
- [ ] **Step 2:** Run them; expect FAIL.
- [ ] **Step 3:** Implement on clones of the touched paragraphs, one `BlockChange` per touched paragraph (several use `RecordBatch`), `CommentParts.Ensure`, `EnsureParaId` for replies and resolved comments, `result.Attribute(document)`. A state-only change (resolve) is a step through `RecordStyleOnly` with `Objects`.
- [ ] **Step 4:** Run the class; expect PASS; commit `feat(write): add, reply, resolve, edit and delete comments (M4.6b)`.

### Task 5: The oracles and the Word check

**Files:** Create `tests/Raffica.Write.Tests/Layout/CommentSteps.cs`, `CommentOracleTests.cs`, `Editing/WordCheckCommentFilesTests.cs`, `tools/word-comments.ps1`. Modify `SnapshotCacheOracleTests.cs`, `Docs/write-word-check.md`.

**Interfaces:** `tools/word-comments.ps1 <docx>` prints, per comment, author, initials, scope text, `Done` and the ancestor's index from Word's automation, and exits 1 when the model's list (passed as JSON by the test) differs.

- [ ] **Step 1:** `CommentSteps` runs every operation in fixed order and then seeded random steps over every corpus file and the generated documents, each with undo and redo ending in `LayoutOracle.AssertEqualToFull`, plus a kinds-ran guard and the equality of `CommentAnchors.Read` after undo; add the kinds to `SnapshotCacheOracleTests`.
- [ ] **Step 2:** `WordCheckCommentFilesTests` (with `RAFFICA_WORD_CHECK_DIR`) writes files for add, reply, resolve, reopen, edit, delete a reply, delete a parent, on a document with and without a comments part; `pwsh tools/word-open-check.ps1 <files>` (exit 0, no repair) and `pwsh tools/word-comments.ps1` (exit 0). Record rows in `Docs/write-word-check.md`.
- [ ] **Step 3:** Run the whole `Raffica.Write.Tests`; commit `test(write): oracles and the Word check for comments (M4.6b)`.

### Task 6: The author

**Files:** Create `src/Raffica.Write/Dialogs/AuthorNameCard.cs`. Modify `Settings/WriteSettings.cs` (`AuthorName`, `AuthorInitials`, default empty), `WriteStrings.cs`, both `.resx` files, `CardFooterTests.cs`, `CloseGuardTests.cs`. Tests: `Dialogs/AuthorNameCardTests.cs`, `Settings/WriteSettingsTests.cs`.

**Interfaces:** `Dialog AuthorNameCard.Create(CardContext context, string name, string initials, Action<(string Name, string Initials)?> done)`; `WriteSettings.AuthorName` and `AuthorInitials` (read and saved through the existing store; empty means "ask"). Initials default to the first letters of the words of the name, upper case, at most three.

- [ ] **Step 1:** Write failing tests: `TheCardAsksForANameAndRefusesAnEmptyOne` (`ValidationHint.Mark`), `InitialsAreOfferedFromTheName`, `TheNameIsSavedInTheSettings`, `NoNameIsTakenFromTheSystemSilently`, `TheCardIsBuiltByCardFooter`, `CancelWritesNothing`.
- [ ] **Step 2:** Run them; expect FAIL; implement; run; expect PASS.
- [ ] **Step 3:** Commit `feat(write): the author name card (M4.6b)`.

### Task 7: The comments pane

**Files:** Create `src/Raffica.Write/Panes/CommentsPane.cs`, `CommentsPane.Rows.cs`, `CommentsPane.Composer.cs`, `CommentsSource.cs`, `Styles/CommentsPane.axaml`, `WriteWindow.Comments.cs`. Modify `WriteWindow.View.cs` (`RightPane.Comments` factory). Tests: `Panes/CommentsPaneTests.cs`.

**Interfaces:** Consumes `CommentAnchors`, `CommentText`, `AuthorColors`, `RightPane`. `CommentsPane : UserControl, IRightSlotPane`: threads in document order (virtualized), author, date, text, Reply, Resolve or Reopen, Edit, Delete; a composer (text box, Post, Cancel, Esc cancels, Ctrl or ⌘ Enter posts); a "Show resolved" filter (resolved dimmed, on by default); a row with a problem shows its reason; a read-only comment shows why; it reads nothing while hidden or during a save, acts by comment id and identity at action time, refreshes 200 ms after the last edit; the first Add or Reply with no author name asks through `AuthorNameCard`.

- [ ] **Step 1:** Write failing tests: `TheThreadsFollowAnAddAndItsUndo`, `AReplyIsShownUnderItsParent`, `ResolveDimsAndTheFilterHidesIt`, `PostingCommitsThroughTheOperationAndOneUndoRemovesIt`, `EscCancelsTheComposerAndKeepsTheText`, `ACommentWithFormattedTextIsReadOnlyWithAReason`, `AThousandsOfCommentsDoNotBuildThousandsOfControls`, `SelectingAThreadSelectsAndScrollsToItsRange`, `ACaretInsideARangeSelectsItsThread`, `TheFirstReplyAsksForTheAuthorOnce`, `AHiddenPaneReadsNothing`, `TypingWithThePaneOpenDoesNotRebuildTheRows`, `ThePaneHasAccessibleNamesAndReachesF6`.
- [ ] **Step 2:** Run them; expect FAIL.
- [ ] **Step 3:** Implement with the lifecycle of `SectionsPane` and `RevisionsPane` (a `Dictionary<WriteTab, CommentsPane>`, `ForgetComments` on tab close, lazy creation); a posted text goes to `TextEditor` through `EditSession.Apply` and `ApplyGuarded`, never straight into the model.
- [ ] **Step 4:** Run the class and the pane tests of 4.6a; expect PASS; commit `feat(write): the comments pane (M4.6b)`.

### Task 8: The commands and the anchor mark

**Files:** Create `src/Raffica.Write/Commands/CommentFacts.cs`, `CommentFactsSource.cs`, `Viewing/PageView.Comments.cs`. Modify `WriteCommandCatalog.cs` (group "Comments", digit 2 of the Review tab), `WriteCommandIds.cs`, `WriteCommandRules.cs`, `WriteMacMenu.cs`, `WriteStrings.cs`, both `.resx` files, `Icons.axaml`, `PageView.Editing.cs` (`DrawComments` in the overlay). Tests: `Commands/CommentCommandTests.cs`, `Viewing/PageViewCommentTests.cs`.

**Interfaces:** Eight entries, Review tab: `comment.add`, `comment.reply`, `comment.resolve`, `comment.delete`, `comment.next`, `comment.previous`, `comment.pane` (toggle) and `comment.authorName` ("Change my name"). Overlay: `DrawComments` fills the anchors of the pages in view with the author colour at 25 percent, the selected thread at 40 percent, through `DocumentLayout.AddRangeBoxes` (a pointer move and a frame read no model; the boxes are cached by layout revision and the anchors' revision).

- [ ] **Step 1:** Write failing tests: `EveryCommentCommandHasItsOwnIconAndAReasonInEveryDisabledState`, `AddIsDisabledInAHeaderAndWithAReasonDuringASave`, `AddOnTheWordAtTheCaretWhenNothingIsSelected`, `NextAndPreviousMoveAcrossThreads`, `TheAnchorFillIsDrawnForThePagesInViewOnly`, `ResolvedThreadsDrawNoFill`, `APointerMoveReadsNoModel`, `PrintAndExportSeeNoFill` (a `LaidOutPage` holds none), `StartupCreatesNoCommentWork`.
- [ ] **Step 2:** Run them; expect FAIL; implement; run; expect PASS.
- [ ] **Step 3:** Commit `feat(write): the comment commands and the anchor mark (M4.6b)`.

### Task 9: Measuring

**Files:** Create `src/Raffica.Write/Measurement.Comments.cs`. Modify `bench/write-layout` (`edit` comment rows), `bench/shell-probe/measure.cs` (`CommentsNames`, case `comments`), `Program.cs` switches `--measure-comments` and `--measure-typing-comments`, `.github/workflows/measure.yml`.

**Interfaces:** `--measure-comments` on the generated thesis with 300 comments (a measurement-only seeder, deterministic): `add`, `reply`, `resolve`, `delete-thread`, `open-pane` (the first build of the pane), each undone outside the timing; the metric `comments` is the worst median, a fixed limit set from the first measurement (aim 100 ms for the commands, 150 ms for `open-pane`, recorded in the decision; a change is a new `Docs/DECISIONS.md` entry); `typing-comments` (pane open, 300 comments, fill drawn) counts into `typing` (16 ms).

- [ ] **Step 1:** Add the run, the bench rows and the pinned case lists (`CommentPlaces`, the bench cases and `CommentsNames` change together; a test pins them).
- [ ] **Step 2:** Measure on the Windows PC (three launches), set the limits and write "Raffica Write: the comments limit (M4.6b)" in `Docs/DECISIONS.md`; run `measure.yml` target `write` on the Linux laptop (mains power) and the Intel Mac after merging to `dev`.
- [ ] **Step 3:** Commit `feat(write): measure the comment commands (M4.6b)`.

### Task 10: Records and gates

**Files:** Modify `Docs/DECISIONS.md` ("Raffica Write: comments (M4.6b)"), `Docs/write-word-check.md`, `Docs/roadmap.json`, `Docs/ROADMAP.md` (generated), `CLAUDE.md` (a section "Write comments (M4.6b)"), `CHANGELOG.md`.

- [ ] **Step 1:** Full verification: `dotnet build Raffica.slnx -c Release` (0 warnings), `RAFFICA_REQUIRE_OCR=1 dotnet test Raffica.slnx -c Release --no-build --max-parallel-test-modules 1`, `dotnet format Raffica.slnx --verify-no-changes`, `dotnet run tools/roadmap.cs -- check`, the AOT publishes with the `IL[23][0-9]{3}` search. Record counts.
- [ ] **Step 2:** A look at the Native AOT app with real input on the Windows PC (open `poi-comment`, add, reply, resolve, delete, the author card, the fill, German and English); hosted Linux and macOS if the owner wants it.
- [ ] **Step 3:** Tick the roadmap with evidence; open gates (the owner's laptop and Mac, IME in the composer) stay unticked with their commands. `dotnet run tools/roadmap.cs -- generate` and `check`; commit `docs: close milestone 4.6.2 (comments)`; PR to `dev`.
