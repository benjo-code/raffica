# Raffica Write 4.5c: Hyperlinks, Find and Replace, Line and Page Breaks Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A writer can add, edit, follow and remove links, find and replace text, and type line and page breaks in Write; a thesis made from scratch opens in Word with working fields.

**Architecture:** New link addresses live in a per-part store in the model that the save writes as external hyperlink relationships (the save guard accepts exactly those). Search is a model-only, steppable walk in `Raffica.Write.Editing` whose hits are anchored to run content, so they never depend on the layout; "Replace all" is one new batch step of the history. The link card, the launcher and the reserved Mac keys move out of `Raffica.Pdf`.

**Tech Stack:** .NET 10 Native AOT, Avalonia 12, Open XML SDK 3.x (package layer only), xunit v3 on Microsoft Testing Platform.

**Spec:** `Docs/superpowers/specs/2026-11-30-raffica-write-4-5c-links-find-and-breaks-design.md` (approved 2026-11-30; cited below as "design"). Subproject spec: `Docs/superpowers/specs/2026-11-13-raffica-write-design.md` (section 6). Branch: `feature/m453-hyperlinks-and-find`. Read the design before any task.

## Global Constraints

- Everything of `CLAUDE.md` for Write. Native AOT; English source, German in the "Sie" form, both `.resx` files with LF; no warning suppressed; `dotnet format Raffica.slnx --verify-no-changes` clean; no document text, address or search text in a log or exception message.
- Every new command: its own Lucide icon, a reason in every disabled state (`WriteCommandRules`), strings in both languages, a line in `WriteMacMenu`. Cards through `CardFooter`, listed in `CardFooterTests.Entries` **and** the expected list of `CloseGuardTests.CardsAreBuiltByCardFooter`.
- No key uses Ctrl together with Alt. Windows/Linux: Ctrl+K, Ctrl+F, Ctrl+H, F3, Shift+F3, Shift+Enter, Ctrl+Enter, command search Alt+Q (unchanged). macOS: ⌘K, ⌘F, ⌥⌘F, ⌘G, ⇧⌘G, ⇧↩, ⌘↩, command search ⇧⌘K. `Raffica.Pdf` keeps Ctrl+K and ⌘K.
- Every mutating editor operation: goes through the table-of-contents and field guard, raises, calls `result.Attribute(document)` (or `Attribute` with all changes), is one history step, has an undo and redo test ending in `LayoutOracle.AssertEqualToFull`, and a case in `SnapshotCacheOracleTests`; the file it saves, read again, gives the same model.
- Project references do not change: `Raffica.Write.Editing` references only Model (the address gate reaches it as a delegate); shared code **moves**, never copied.
- Commands, keys and Replace are disabled while a save runs, in a prefix document and in a Faulted session.
- Nothing of links or find exists before first use (`StartupCreatesNoLinkOrFindWork`); `WriteRibbon.HomeFullWidthAtLeast` is unchanged (no new Home command).
- Out of scope: automatic links, hover preview, context menu, click-following of cross-references and `HYPERLINK` fields, links on pictures, links kept across documents, regex or wildcards, search of headers, footers and comments, column breaks, break marks, header text from nothing, symbols, indents, bibliography.
- Set milestone 4.5.3 to `in-progress` in Task 1 and tick the roadmap (`Docs/roadmap.json`, then `dotnet run tools/roadmap.cs -- generate`) as its tasks finish. Commit per task; no attribution lines.
- Tests of one class: `dotnet test tests/<project> -c Release --filter-class "*Name"` after `dotnet build Raffica.slnx -c Release`; check the count (a filter that matches nothing passes silently).

## Review Focus

1. "Replace all" where the replacement contains the search text (`a` → `aa`), is empty, or matches overlap (`aa` in `aaaa`): each original non-overlapping hit is replaced exactly once (Task 9, `ReplaceAllReplacesEachOriginalHitOnce`).
2. A hit that went stale (typing, undo, a field refresh, a tab switch between search and Replace): nothing wrong is replaced, it is counted as skipped (Task 9, `AStaleHitIsNeverReplaced`).
3. A selection made by double or triple click that ends at offset 0 of the next paragraph, then Ctrl+K: treated as the one paragraph, not refused (Task 5, `ASelectionEndingAtTheNextParagraphStartIsOneParagraph`).
4. Typed addresses: leading and trailing spaces, an inner space, `www.` alone, `javascript:`, `file:`, 3,000 characters: refused with a hint and nothing written, or trimmed and accepted (Task 7, `TypedAddressesFollowTheGate`).
5. A file with a relationship id used by two links, one of which is edited or removed: the other keeps its address after save and reopen (Task 5, `EditingOneOfTwoLinksOnOneRelationshipLeavesTheOther`).

---

## File structure

| File | Responsibility |
|---|---|
| `Docs/write-word-check.md`, `tools/word-link-probe.ps1`, `tools/word-links.ps1` | what Word does; the Word check |
| `src/Raffica.Write.Editing/Fields/FieldRanges.cs` (new), `TocRanges.cs` | fields over several paragraphs |
| `src/Raffica.Write.Editing/TextEditor.Breaks.cs` (new) | line and page break |
| `src/Raffica.Write.Model/LinkTargets.cs` (new), `src/Raffica.Write.Docx/Xml/LinkPartWriter.cs` (new), `DocxFile.cs` | addresses read, added, written, guarded |
| `src/Raffica.Write.Editing/Links/*` (new), `TextEditor.Links.cs`, `TextEditor.cs`, `TextEditor.Clipboard.cs`, `FragmentCleaner.cs` | link operations, edges, paste |
| `src/Raffica.Hosting/LinkCard.cs`, `SystemLauncher.cs` (moved), `src/Raffica.Shell/Frame/ReservedShortcuts.cs` (moved), `FrameKeys.cs` | shared code, ⇧⌘K |
| `src/Raffica.Write/Links/LinkAddress.cs`, `Dialogs/LinkEditCard.cs`, `Commands/LinkCards.cs`, `Viewing/PageView.Links.cs`, `.Breaks.cs` | link UI and following |
| `src/Raffica.Write.Editing/Search/*` (new), `TextEditor.Replace.cs`, `EditHistory.cs`, `EditResult.cs` | search, replace, batch step |
| `src/Raffica.Write/Find/FindBar.cs`, `FindController.cs`, `Viewing/PageView.Find.cs`, `WriteWindow.Find.cs` | bar, marks, navigation |
| `bench/write-layout`, `src/Raffica.Write/Measurement.Find.cs`, `bench/shell-probe/measure.cs`, `.github/workflows/measure.yml` | measuring |

---

### Task 1: Ask Word

**Files:** Create `tools/word-link-probe.ps1`. Modify `Docs/write-word-check.md` (new section "Links, replace and breaks (milestone 4.5c)"). Create fixtures `tests/Raffica.Write.Tests/TestData/Word45c/*.xml` (body XML and relationship lines Word wrote, made-up text only).

**Interfaces:** Produces the recorded answers that Tasks 3, 5 and 9 follow.

- [ ] **Step 1:** Write the script (Word automation; follow `tools/word-open-check.ps1` for start and quit; never force-kill Word). It builds a document per case, saves it and prints `document.xml`'s body and the hyperlink relationships:
  - page break (`Selection.InsertBreak(7)`) in the middle, at the start and at the end of a paragraph, at the end of a Heading 1, in an empty paragraph, in a list item, in a table cell; then one `TypeParagraph` after each; page count each time;
  - line break (`InsertBreak(6)`);
  - `Hyperlinks.Add` for an `https` address, one with `#section`, a `mailto:`, and `SubAddress` of a bookmark;
  - `Selection.TypeText` with the caret at the start of a link, at its end (mid-paragraph and at the paragraph end) and inside it: which run and style the text gets;
  - `Find.Execute` replace of a hit that is wholly in a link, crosses a link's end, crosses a content control's edge, and has mixed formatting.
- [ ] **Step 2:** Run `pwsh tools/word-link-probe.ps1 -OutDir <scratch folder>`. Expected: exit 0, one block of output per case. Record each answer as a row (date, Word version, case, XML shape, page count) and save the fixtures. If a case cannot be driven by automation, say so in the row.
- [ ] **Step 3:** Where an answer contradicts a design rule marked "probe Word" (typing at link edges, the anchor shape, replace across a boundary), Word wins as the design says; note it in the row. Commit `docs(write): what Word does for links, replace and breaks (M4.5c)`.

### Task 2: Fields over several paragraphs

**Files:** Create `src/Raffica.Write.Editing/Fields/FieldRanges.cs`. Modify `Fields/TocRanges.cs`, `TextEditor.Toc.cs`. Test: `tests/Raffica.Write.Tests/Editing/FieldRangesTests.cs`, existing `TocRangesTests`.

**Interfaces:** Produces `internal sealed record FieldRange(int First, int Last, string Instruction)`, `FieldRanges.In(IList<Block> container): List<FieldRange>?` (every closed field that spans two or more paragraphs of one list); `TocRanges.In` becomes the `TOC`-named subset of it; on `TextEditor`, `internal bool IsInMultiParagraphField(IList<Block> container, int index)` (paragraph granularity, first and last included, cached like the TOC ranges).

- [ ] **Step 1:** Write `FieldRangesTests`: `ABibliographyOverThreeParagraphsIsOneRange`, `ATocIsAlsoARange`, `AFieldInOneParagraphIsNoRange`, `AnOrphanBeginDoesNotSwallowALaterField`, `ARangeInATableCellIsFoundForThatList`, `ParagraphsOutsideTheRangeAreNotInside`. Run; Expected: FAIL.
- [ ] **Step 2:** Move the walk from `TocRanges` into `FieldRanges` (one walk, one restart bound), keep `TocRanges`' API. Run `*FieldRangesTests` and `*Toc*Tests`; Expected: PASS. Typing inside such a field stays allowed (only breaks, links and replace ask). Commit `feat(write): recognize every field over several paragraphs (M4.5c)`.

### Task 3: Line and page breaks

**Files:** Create `src/Raffica.Write.Editing/TextEditor.Breaks.cs`, `src/Raffica.Write/Viewing/PageView.Breaks.cs`. Modify `Editing/EditingKeys.cs`, `Commands/WriteCommandIds.cs`, `WriteCommandCatalog.cs` (Insert tab, group `GroupBreaks`, digit 5), `WriteCommandRules.cs`, strings, resx, `WriteMacMenu.cs`, `Icons.axaml`, and the layout (`Pages/Band.cs`, `ParagraphFlow.cs` as the cause needs). Tests: `Editing/BreakEditingTests.cs`, `Layout/PageBreakLayoutTests.cs`, `Commands/BreakCommandTests.cs`, `EditingKeysTests`.

**Interfaces:** Consumes Task 1 shapes, Task 2 `IsInMultiParagraphField`. Produces `public EditResult? InsertLineBreak(TextRange selection)`, `public EditResult? InsertPageBreak(TextRange selection, bool prefixDocument = false)`, `public BreakRefusal? RefusalForPageBreak(TextRange selection, bool prefixDocument = false)`, `public BreakRefusal? LastBreakRefusal { get; }` (set when either insert returns null), `public enum BreakRefusal { NotInBody, InTableCell, SingleParagraphControl, InsideField, NoLineBreakHere, PrefixDocument }`, `EditActionKind.LineBreak`, command id `insert.pageBreak` (icon `SeparatorHorizontal`, field code `51`; keys through `EditingKeys`, so `WriteCommandCatalog.Find` skips it).

- [ ] **Step 1:** Write `BreakEditingTests`: `ShiftEnterPutsOneTextWrappingBreakAndReplacesTheSelection`, `ALineBreakInAPlainTextControlWithoutMultiLineIsRefused`, `ThePageBreakHasWordsShape` (theory over the Task 1 cases: the saved XML equals the fixture's shape, the caret is where Word's is, the next style as Word's), `PageBreakIsRefusedInACellHeaderNoteControlAndField` (each its `BreakRefusal`), `BackspaceAfterABreakRemovesIt`, `OneUndoPerBreak`, `RedoGivesTheSameBytes`. Write `PageBreakLayoutTests`: for each Task 1 case, break then Enter gives Word's page count (this includes `trailing-page-break-split`, today 3 pages against Word's 2), and `ASplitAfterATrailingPageBreakAddsNoBlankPage`; keep the corpus page counts unchanged (`CorpusToolTests`).
- [ ] **Step 2:** Run both classes; Expected: FAIL. Implement the operations, then the layout fix. Add the break kinds to the oracle steps (`StructureSteps` or a new step file run by it) and the snapshot cache oracle. Run; Expected: PASS, and `*OracleTests` PASS.
- [ ] **Step 3:** Wire keys (`Shift+Enter` → `LineBreak`, `Ctrl/⌘+Enter` → `Run("insert.pageBreak")`; update the two `null` rows of `EditingKeysTests`), the command, a wording per `BreakRefusal` in both languages with a guard test. `BreakCommandTests`: `EveryRefusalHasAReason`, `TheKeysInsertAndDoNotMoveTheFocus`, `ABreakDuringASaveIsQueued` or disabled as the other structure keys are. Run; Expected: PASS. Commit `feat(write): line and page breaks (M4.5c)`.

### Task 4: Link addresses in the model and the file

**Files:** Create `src/Raffica.Write.Model/LinkTargets.cs`, `src/Raffica.Write.Docx/Xml/LinkPartWriter.cs`. Modify `WordDocument.cs`, `DocxFile.cs` (`Load`, `Serialise`, `WritePackage`, `Guard`, `StructureKept`). Tests: `Docx/LinkPartTests.cs`, `DocxSnapshotGuardTests`, `CorpusRoundTripTests`.

**Interfaces:** Produces on `WordDocument`: `public LinkTargets Links { get; }` and `public bool HasNewLinks`. `LinkTargets`: `string? TargetOf(StoryRef story, string relationshipId)` (new ones, then the file's hyperlink relationships, read lazily per part through `Func<StoryRef, IReadOnlyDictionary<string, string>>? Existing`), `string Add(StoryRef story, string target)` (id `rLink<n>`, above any `rLink<n>` of that part so it cannot collide with `rId<n>` or the media store; the same target added twice to one part returns one id; footnotes share one part, as do endnotes), `IReadOnlyList<NewLink> Added` with `sealed record NewLink(StoryRef Story, string RelationshipId, string Target)`. Entries are never removed; undo never touches the store.

- [ ] **Step 1:** Write `LinkPartTests`: `AFilesAddressesAreReadPerPart` (body and footnote), `ANewLinkIsWrittenAsAnExternalHyperlinkRelationshipAndReadBack` (theory: body, a footnotes part without a `.rels`, a created footnotes part, a header, a created footer), `ALinkNothingUsesWritesNothing`, `ExistingRelationshipsStayByteForByteWhenNoLinkIsNew`, `TwoSavesGiveTheSameRelationships`, `ARecoverySnapshotHoldsTheNewLink`. Guard (break the package through `AfterPackageWritten`): `AnExtraExternalRelationshipIsRefused`, `AChangedExistingRelationshipIsRefused`, `ANewLinkWithAnotherTargetIsRefused`, `ANonHyperlinkExternalRelationshipIsRefused`, `ATargetTheGateRefusesIsRefused` (`file:`), each `DocxSaveException` with `PartsChanged`. Run; Expected: FAIL.
- [ ] **Step 2:** Implement: snapshot `Added` with the model (under the lease, like the media entries); after the SDK package is closed add the relationships as zip edits for ids the serialized part refers to (reuse `MediaPartWriter.Used`'s scan); `CheckLinks` beside `CheckMedia` demands exactly one relationship per written link (id, hyperlink type, target, `TargetMode="External"`, accepted by `ExternalLink.TryParse`) and `StructureKept` and the new-entry loop allow exactly those. Run `*LinkPartTests`, `*DocxSnapshotGuardTests`, `*CorpusRoundTripTests`, `*MediaPartTests`; Expected: PASS. Commit `feat(write): new hyperlink addresses are saved (M4.5c)`.

### Task 5: Link operations in the editor

**Files:** Create `src/Raffica.Write.Editing/Links/LinkTypes.cs`, `Links/LinkStyle.cs`, `TextEditor.Links.cs`. Modify `TextEditor.cs` (`ResolvePoint` edges), `TextEditor.CrossReferences.cs` (extract the hidden-bookmark step), `TextEditor.Clipboard.cs`, `FragmentCleaner.cs`. Tests: `Editing/LinkEditingTests.cs`, `LinkEdgeTests.cs`, `ClipboardTests`.

**Interfaces:** Consumes `LinkTargets`, `IsInMultiParagraphField`, `CrossReferences.Targets`. Produces:

```csharp
public Func<string, bool>? AcceptsAddress { get; init; }                      // on TextEditor; null accepts nothing
public enum LinkPlaceKind { Heading, Bookmark }
public sealed record LinkPlace(LinkPlaceKind Kind, TextPosition? Position, string? Bookmark, string Display);
public sealed record LinkDestination(string? Address, LinkPlace? Place);     // exactly one set
public sealed record LinkInfo(StoryRef Story, Paragraph Paragraph, int Start, int End, string? Address, string? Anchor, bool Openable);
public enum LinkRefusal { SeveralParagraphs, CutsField, CutsLink, CutsTrackedChange, InsideField, AddressNotAccepted, NoText, PrefixDocument }
public LinkInfo? LinkAt(TextPosition at);
public IReadOnlyList<LinkPlace> LinkPlaces(IFieldHost host);
public LinkRefusal? RefusalForLink(TextRange selection, bool prefixDocument = false);
public LinkRefusal? LastLinkRefusal { get; }
public EditResult? InsertLink(TextRange selection, string text, LinkDestination to, bool prefixDocument = false);
public EditResult? EditLink(TextPosition at, string text, LinkDestination to, bool prefixDocument = false);
public EditResult? RemoveLink(TextPosition at, bool prefixDocument = false);
public int LastPasteDroppedLinks { get; }
```

`Address` is the relationship's target, plus `#` and the anchor when both exist; `Anchor` is set only for a link without a relationship id (a place in the document). `Openable` is `AcceptsAddress(Address)` or an anchor.

- [ ] **Step 1:** Write `LinkEditingTests`: `LinkingASelectionWrapsItAndKeepsItsFormatting`, `AChangedTextTakesTheFormattingOfTheFirstCharacter`, `ACollapsedCaretInsertsTheText`, `ANewLinkTakesTheStyleNamedHyperlinkAndMakesItWhenMissing` (also a file whose style id differs; the result carries `Style`), `EveryRefusalIsReturnedBeforeAnythingChanges` (theory over `LinkRefusal`), `ASelectionEndingAtTheNextParagraphStartIsOneParagraph`, `EditingTheDestinationReplacesRelationshipAndAnchor`, `AnAddressWithAHashIsWrittenAsWordWritesIt` (Task 1 fixture), `AHeadingPlaceMakesAHiddenRefBookmarkAndReusesIt`, `RemoveKeepsTheTextAndTakesTheLinkStyleOff`, `EditingOneOfTwoLinksOnOneRelationshipLeavesTheOther`, `AForeignFileLinkWithAFileTargetIsNotOpenableAndStaysByteForByte`, `LinksWorkInACellANoteAndAHeader`, `OneUndoAndRedoPerOperation`. `LinkEdgeTests` (rules from Task 1): `TypingAtTheStartAndEndStaysOutsideAndPlain`, `TypingInsideStaysInside`, `EnterAfterALinkStartsPlainText`, `AnImeCommitAtTheEndStaysOutside`. `ClipboardTests`: `APasteInTheSamePartKeepsTheRelationship`, `APasteIntoAnotherStoryMakesANewRelationshipForAnAcceptedAddress`, `ARefusedAddressPastedIntoAnotherStoryBecomesTextAndIsCounted`, `APasteIntoAnotherDocumentBecomesText`. Run; Expected: FAIL.
- [ ] **Step 2:** Implement. One block change per operation, the `_Ref` markers attached as a derived record exactly as `InsertCrossReference` does. Add link kinds to the oracle steps and `SnapshotCacheOracleTests`. Run the three classes, `*CrossReferenceEditingTests`, `*TocGuardTests`, `*OracleTests`; Expected: PASS. Commit `feat(write): insert, edit and remove hyperlinks (M4.5c)`.

### Task 6: Shared code and the Mac search key

**Files:** Move `src/Raffica.Pdf/Dialogs/LinkCard.cs` and `Text/SystemLauncher.cs` to `src/Raffica.Hosting/` (namespace `Raffica.Hosting`; `LinkTitle`, `LinkMessage`, `LinkAddressName`, `LinkOpen`, `LinkWarningUserInfo`, `LinkWarningPunycodeFormat` move from the PDF resx to the shell's, both languages). Move the list to `src/Raffica.Shell/Frame/ReservedShortcuts.cs`. Modify `FrameKeys.cs`, `PdfCommandCatalog`/`ReservedShortcutTests` (`ClashesIn` stays in the PDF project), `WriteCommandCatalog.cs`, `LinkController.cs`, and the tests that name ⌘K.

**Interfaces:** Produces `LinkCard.Create(ExternalLink link, Action open, Action cancel, TimeProvider? time = null): Dialog` and `SystemLauncher.Open(Uri uri)` in Hosting (unchanged signatures); `public static class ReservedShortcuts { IReadOnlyList<ReservedShortcut> MacOs; bool IsReserved(Key key, KeyModifiers modifiers); }` in the shell; `FrameKeys.GestureOf(SearchShortcut.AltQ, command, macOs: true)` = `new KeyGesture(Key.K, command | KeyModifiers.Shift)`, `TextOf(AltQ, macOs: true)` = `"Meta+Shift+K"`; catalog `app.search` `macShortcut: new WriteShortcut(Key.K, "K", Shift: true)`.

- [ ] **Step 1:** Change the tests first: `SearchFieldTests` (⇧⌘K on a Mac, Ctrl+K and ⌘K unchanged for `CtrlK`), `WriteCommandTests`, `WriteWindowTests`, `TypingTests`; add `NoWriteShortcutIsReservedOnMacOs` (Write catalog and the search gesture against `ReservedShortcuts`; replace the copied lists of `EditingKeysTests` and `EditCommandTests` by it). Run; Expected: FAIL.
- [ ] **Step 2:** Move and implement. `AppProjectTests.TheAppReferencesOnlyCoreShellAndHosting` stays green. Run the whole `Raffica.Shell.Tests`, `Raffica.Pdf.Tests`, `Raffica.Hosting.Tests` and `Raffica.Write.App.Tests`; Expected: PASS. Commit `refactor: share the link card and the reserved keys; the Mac command search moves to ⇧⌘K (M4.5c)`.

### Task 7: Links in the app

**Files:** Create `src/Raffica.Write/Links/LinkAddress.cs`, `Dialogs/LinkEditCard.cs`, `Commands/LinkCards.cs`, `Commands/LinkFactsSource.cs`, `Viewing/PageView.Links.cs`, `WriteWindow.Links.cs`. Modify catalog (Insert tab group `GroupLinks`, digit 4), rules, strings, resx, `WriteMacMenu.cs`, `Icons.axaml`, `PageView.Editing.cs` (`HandlePress`, `UpdateCursor`), `EditSession` (set `AcceptsAddress`), the shell's `DialogHost` (a card's own initial focus wins). Tests: `Links/LinkAddressTests.cs`, `Dialogs/LinkEditCardTests.cs`, `Commands/LinkCommandTests.cs`, `Viewing/PageViewLinkTests.cs`.

**Interfaces:** Consumes Tasks 5 and 6. Produces `LinkAddress.Normalize(string typed): ExternalLink?` (trim; `www.x` → `https://www.x`; an `@` address without a scheme → `mailto:`; then `ExternalLink.TryParse`); `enum LinkEditAction { Apply, Remove }`, `record LinkEditRequest(LinkEditAction Action, string Text, string? Address, LinkPlace? Place)`, `record LinkEditContext(string Text, string Address, string? Anchor, bool Editing, IReadOnlyList<LinkPlace> Places)`, `interface ILinkCards { Task<LinkEditRequest?> AskLinkAsync(LinkEditContext context); Task<bool> ConfirmOpenAsync(ExternalLink link); }`; commands `link.insert` (`Cmd(Key.K, "K")`, icon `Link`, code `41`), `link.open` (`SquareArrowOutUpRight`, `42`), `link.remove` (`Unlink`, `43`); `PageView.LinkLauncher: Action<Uri>` (default `SystemLauncher.Open`, replaced in tests).

- [ ] **Step 1:** Write the tests: `TypedAddressesFollowTheGate` (the Review Focus cases plus `www.example.org`, `a@b.org`); card: `TheTextBoxHasTheFocus` (through a real `DialogHost`), `ARefusedAddressShowsAHintAndStaysOpen`, `EditingShowsTheAddressAndRemove`, `PlacesListHeadingsAndBookmarks`; commands: `CtrlKOpensTheCardAndInsertsOneStep`, `CtrlKInALinkEditsIt`, `EveryRefusalHasAReason`, `OpenLinkAsksBeforeAWebAddressAndGoesToAPlace`, `StartupCreatesNoLinkOrFindWork`; view: `APlainClickOnlyPlacesTheCaret`, `CtrlClickOnAWebLinkShowsTheCardAndLaunchesOnlyAfterOpen`, `CtrlClickOnATocEntryGoesToTheHeading`, `CtrlClickBesideTheLinkTextFollowsNothing` (check the point against `SelectionBoxes`, because the hit test snaps), `ARefusedTargetShowsANoteAndLaunchesNothing`, `TheHandCursorNeedsTheCommandKey`, `APointerMoveWithoutTheKeyReadsNoModel`, `ASecondClickQueuesNoSecondCard`. Run; Expected: FAIL.
- [ ] **Step 2:** Implement. Following runs in `HandlePress` before the caret is placed or snapped, with the platform command modifier; a place is reached as `GoToBookmark` does; the paste note for dropped links joins the existing paste notes. Run; Expected: PASS, with `*CardFooterTests`, `*CloseGuardTests`, `*RibbonStartupTests`, `*CommandIconTests`. Commit `feat(write): links in Write, Ctrl+K and Ctrl+click (M4.5c)`.

### Task 8: The search

**Files:** Create `src/Raffica.Write.Editing/Search/SearchTypes.cs`, `DocumentSearch.cs`, `SearchText.cs`, `TextEditor.Search.cs`. Modify `Model/Formatting/EffectiveRun.cs` (add `bool Hidden = false`), `LayoutEffectiveFormat.cs`. Tests: `Editing/SearchTests.cs`, `EffectiveFormatTests`.

**Interfaces:** Consumes `IEffectiveFormat`, `FieldRanges`, `TextBoundaries`. Produces:

```csharp
public sealed record SearchQuery(string Text, bool MatchCase = false, bool WholeWord = false);
public enum SearchScope { Body, BodyAndNotes }
public sealed record SearchHit(StoryRef Story, Paragraph Paragraph, RunContent StartContent, int StartOffset, RunContent EndContent, int EndOffset, bool Replaceable);
public sealed class SearchRun { IReadOnlyList<SearchHit> Hits; bool IsDone; bool IsStale; void Step(int paragraphs); }
public SearchRun TextEditor.Search(SearchQuery query, SearchScope scope);
public TextRange? TextEditor.RangeOf(SearchHit hit);   // in the editor's own offsets now; null when gone
```

`SearchText` builds a paragraph's searchable string from the plain projection, hidden runs decided by `IEffectiveFormat.ForRun(...).Hidden` and never by a layout host; notes, pictures, placeholders and breaks become one separator (U+FFFC) that matches nothing and ends a word; every character remembers its content and offset. Comparison is `Ordinal` or `OrdinalIgnoreCase`; hits do not overlap. `Replaceable` is false inside a field result, inside a multi-paragraph field and when a field with an empty result or unknown content lies inside the hit. Stale = `DocumentEdits.Stamp` moved. Per-paragraph strings are cached for one stamp.

- [ ] **Step 1:** Write `SearchTests`: `ExactTextWithinOneParagraph`, `MatchCaseOffIgnoresCaseWithoutACulture` (also under a Turkish `CultureInfo`), `WholeWordUsesTheEditorsRule`, `AWordFollowedByAFootnoteMarkIsAWholeWord`, `TheNumberOfANoteMarkIsNeverFound`, `DeletedAndHiddenTextAreNotFound` (hidden by a style), `TablesAndContentControlsInBodyOrderThenFootnotesThenEndnotes`, `HeadersFootersAndCommentsAreNotSearched`, `OverlappingOccurrencesGiveNonOverlappingHits`, `FieldResultsAndLaterParagraphsOfABibliographyAreFoundButNotReplaceable`, `RangesAreTheSameBeforeAndAfterLayout` (a paragraph with a note mark before the hit, laid out or not), `SteppingGivesTheSameHitsAsOneStep`, `AnEditMakesTheRunStale`, `ASeparatorInTheQueryFindsNothing`; corpus: every hit's `RangeOf` text equals the query. Run; Expected: FAIL.
- [ ] **Step 2:** Implement; add `Hidden` to the effective-format equality test over the corpus. Run `*SearchTests`, `*EffectiveFormatTests`; Expected: PASS. Commit `feat(write): search the document text (M4.5c)`.

### Task 9: Replace

**Files:** Create `src/Raffica.Write.Editing/TextEditor.Replace.cs`. Modify `EditHistory.cs`, `EditResult.cs` (doc comment only if no member is needed), `src/Raffica.Write/Editing/EditSession.cs`. Tests: `Editing/ReplaceTests.cs`, `BatchHistoryTests.cs`, `Layout/ReplaceOracleTests.cs`.

**Interfaces:** Consumes Task 8, Task 1 boundary answers. Produces `public sealed record ReplaceAllResult(EditResult? Result, int Replaced, int Skipped)`, `public EditResult? Replace(SearchHit hit, string replacement)` (null when stale or not replaceable), `public ReplaceAllResult ReplaceAll(IReadOnlyList<SearchHit> hits, string replacement)`, `internal void EditHistory.RecordBatch(EditResult result, Point before, int revisionBefore)` (one step holding story, path, index and old and new clone of every changed paragraph; undo reverts all, redo replays; never coalesces; counted against `HistoryLimits`; a block it cannot place clears the history). A batch `EditResult` has one `BlockChange` (1 for 1) per changed paragraph.

- [ ] **Step 1:** Write `ReplaceTests`: `TheNewTextTakesTheFormattingOfTheFirstReplacedCharacter`, `AHitInsideALinkOrControlStaysInside`, `HitsAcrossABoundaryDoAsWordDoes` (Task 1 fixtures), `BookmarksAndCommentMarksSurvive`, `AReplaceInsideATrackedInsertionStaysInside`, `ReplaceAllReplacesEachOriginalHitOnce` (the Review Focus cases), `AStaleHitIsNeverReplaced`, `FieldHitsAreSkippedAndCounted`, `AnEmptyReplacementDeletesAndKeepsAnEmptiedParagraph`, `AReplacementWithTabsBecomesTabContent`, `ReplaceAllOfNothingRecordsNoStep`. `BatchHistoryTests`: `OneUndoRestoresBodyCellAndFootnoteBytes`, `Redo`, `OlderStepsStillUndoAfterABatch`, `AStepLargerThanTheByteLimitIsStillKept`, `ADerivedRefreshAttachedToABatchUndoesWithIt`. Oracle: `ReplaceAllEqualsAFullLayoutAndUndoAndRedoDo` over the corpus; snapshot cache case. Run; Expected: FAIL.
- [ ] **Step 2:** Implement (hits of one paragraph from last to first). In `EditSession`, time change-by-change `ApplyEdit` against `Restyle` for 10, 100 and 1,000 changed paragraphs on the thesis, keep the cheaper by a named constant `EditSession.BatchRestartThreshold`, and cover both sides of it in the oracle. Record the timings in the decision draft. Run; Expected: PASS, plus `*EditHistoryTests`, `*DerivedHistoryTests`, `*FieldOracleTests`. Commit `feat(write): replace and replace all as one undo step (M4.5c)`.

### Task 10: The find bar

**Files:** Create `src/Raffica.Write/Find/FindBar.cs`, `FindController.cs`, `Styles/FindBar.axaml`, `Viewing/PageView.Find.cs`, `WriteWindow.Find.cs`. Modify `WriteWindow.View.cs` (the bar is a row above the page view of the tab), catalog (View tab group `GroupSearch`, digit 4), `WriteShortcut` (`WriteShortcutBase.None` for F3; a `bool Option` that adds ⌥ to a macOS command shortcut), rules, strings, resx, `WriteMacMenu.cs`, `Icons.axaml`. Tests: `Find/FindBarTests.cs`, `FindControllerTests.cs`, `Commands/FindCommandTests.cs`.

**Interfaces:** Consumes Tasks 8 and 9. Produces commands `find.open` (Ctrl/⌘+F, icon `TextSearch`, `41`), `find.replace` (Ctrl+H, mac ⌥⌘F, `Replace`, `42`), `find.next` (F3, mac ⌘G, `ChevronDown`, `43`), `find.previous` (Shift+F3, mac ⇧⌘G, `ChevronUp`, `44`); `FindController` (one per tab, made on first use: query, `SearchRun`, current index, debounce 150 ms after typing or an edit, `Step` in slices of at most 8 ms per dispatcher turn); `PageView.SetFindMarks(IReadOnlyList<TextRange> marks, TextRange? current)`; `PageView.ShowRange(TextRange range, bool select)` (waits for the layout of an unlaid page, never lays out the whole document on the UI thread).

- [ ] **Step 1:** Write the tests: `CtrlFOpensWithTheSelectedTextAndFocus`, `CtrlHShowsTheReplaceRow`, `EnterShiftEnterAndF3WalkAndWrapAround`, `EscClosesFocusesThePageAndLeavesTheHitSelected`, `TheCountReadsThreeOfSeventeen` (and German "3 von 17"), `NoResultSaysWhatIsNotSearched`, `TheWritingViewSearchesTheBodyAndSaysSo`, `MarksFollowEditsViewSwitchAndTabSwitch`, `MarksAreNotPartOfALaidOutPage`, `AHitOnAFarPageScrollsWhenItsPageExists`, `AHitInATableOfContentsIsMarkedNotSelected`, `ReplaceReplacesTheCurrentHitAndGoesOn`, `ReplaceAllReportsReplacedAndSkipped` ("17 replaced, 2 not replaced (inside fields or tables of contents)"), `ReplaceIsDisabledWithAReasonDuringASaveAndWhenReadOnly`, `ClosingTheTabMidSearchThrowsNothing`, `TypingInTheBoxIsNeverBlockedBySearch` (a run steps in slices), `APrefixDocumentWaitsForTheFullModel`, `KeysTypedInTheBarStayInIt`, shortcut tests (no Ctrl with Alt on Windows and Linux; nothing reserved on a Mac). Run; Expected: FAIL.
- [ ] **Step 2:** Implement; never use the fields bar's `Frame.Notification` slot; draw marks in the editing overlay and touch no visual in a render pass. Run the new classes, `*RibbonStartupTests`, `StartupCreatesNoLinkOrFindWork`; Expected: PASS. Commit `feat(write): the find and replace bar (M4.5c)`.

### Task 11: Measuring

**Files:** Create `src/Raffica.Write/Measurement.Find.cs`. Modify `Measurement.cs`, `WriteOptions`, `bench/write-layout` (edit rows), `bench/shell-probe/measure.cs`, `.github/workflows/measure.yml`. Tests: `MeasurementTests`, the `measure.cs` self-tests.

**Interfaces:** Produces switches `--measure-find` and `--measure-typing-find`; rows `find case=<case> view=page n=… median-ms=… p95-ms=…` for the cases `first-hit` (query changed to a first marked hit), `next-far`, `replace-all` (a frequent word of the thesis, undone outside the timing), `link-insert`; `typing` rows `find-<place>` (bar open, recount running) that count into `typing`; `measure.cs` cases `find` and `typing-find`, metrics `find-first`, `find-next`, `find-replace-all`, `find-link`, each with a `CheckCommand` budget. The case lists of app, bench and `measure.cs` are pinned against each other by a test.

- [ ] **Step 1:** Write the parser and case-list tests; implement the switches; a run fails when a replace is not undone exactly. Run `--measure-find` and `--measure-typing-find` on a Native AOT publish on the Windows PC, three launches (publish log searched for `IL[23][0-9]{3}`). Expected: all rows; typing worst p95 ≤ 16 ms.
- [ ] **Step 2:** Set each limit as budget × 1.25 from that measurement (as in 4.5b), name the 100 ms aim and claim it only where met; compare `--measure-startup` with the commit before 4.5c. If typing misses 16 ms, fix the cause (slice size, mark computation) before going on. Commit `chore(write): measure find, replace all and links (M4.5c)`. After the merge to `dev`: `gh workflow run measure.yml --ref dev -f platform=<linux|macos> -f target=write -f note="<machine>"` (the Linux laptop on mains; read `machine.txt`).

### Task 12: Word check, records and gates

**Files:** Create `tests/Raffica.Write.Tests/Editing/WordCheckLinkFilesTests.cs`, `tools/word-links.ps1`. Modify `Docs/write-word-check.md`, `Docs/DECISIONS.md`, `CLAUDE.md` (section "Write links and find (M4.5c)"; correct the Alt+Q and ⌘K sentences of the Viewer section), `CHANGELOG.md` (`[Unreleased]`), `Docs/roadmap.json`, `Docs/ROADMAP.md`.

**Interfaces:** Consumes every operation above. `WordCheckLinkFilesTests` (with `RAFFICA_WORD_CHECK_DIR`) writes link files (body, cell, note, header, place, `#` address, undone and redone), break files (every Task 1 case through the editor), replace files, and `thesis-from-scratch.docx` made only with editor commands on a blank document (title page, contents, three chapters, a figure, a table, captions, cross-references, footnotes, web and heading links, page breaks, page numbers, one "Replace all"), each with `<name>.expected.json` (links: address, anchor, text; page count; body text). `word-links.ps1 <files>` opens each in Word and exits 1 on any difference.

- [ ] **Step 1:** Write the generator, run it, then `pwsh tools/word-open-check.ps1`, `tools/word-links.ps1` and `tools/word-field-results.ps1` on the files; export the thesis to PDF and look at the pages beside `write-layout-bench render`. A deliberately wrong `.expected.json` must make the script exit 1. Fix or record every difference.
- [ ] **Step 2:** Drive the Native AOT app on the Windows PC (scripted real input and screenshots, English and German): the link card, Ctrl+click, the find bar and marks, replace all and undo, both breaks; make a short thesis by hand and open it in Word. Screenshots on hosted Linux and macOS machines for ⌘click, ⌘F, ⌥⌘F and ⇧⌘K if the owner asks for it (a throwaway branch, deleted only with the owner's yes).
- [ ] **Step 3:** Full proof: `dotnet build Raffica.slnx -c Release` (0 warnings), the test command of `CLAUDE.md` with `RAFFICA_REQUIRE_OCR=1`, `dotnet format Raffica.slnx --verify-no-changes`, `dotnet run tools/roadmap.cs -- check`. Write the records, tick only what was checked with its proof, leave the owner gates open (acceptance 5 and 7, the `measure.yml` runs). Commit `docs(write): record the checks of 4.5c`.
