# Raffica Write 4.6c: Spelling Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Write marks misspelled words in English (US, UK) and German, offline, offers suggestions, "Ignore all" and "Add to dictionary", and never slows typing.

**Architecture:** A new UI-free project `Raffica.Write.Proofing` holds the Hunspell engine (`WeCantSpell.Hunspell`), the shipped dictionaries as embedded resources, the language mapping, the user dictionary and a tokenizer over `ParagraphProjection`. The app runs the check in dispatcher turns below the input: the UI thread reads paragraph text, the pool looks words up, a result is used only if the text is unchanged. Marks are drawn in the edit overlay, the menu opens from `ContextRequested`.

**Tech Stack:** .NET 10 Native AOT, Avalonia 12, WeCantSpell.Hunspell, xunit v3 on Microsoft Testing Platform.

**Spec:** `Docs/superpowers/specs/2026-12-03-raffica-write-4-6-review-and-proofing-design.md` (section 3; "design"). Subproject spec: `Docs/superpowers/specs/2026-11-13-raffica-write-design.md` (section 6, "Proofing"). Branch: `feature/m46-review-and-proofing`. Prerequisite: 4.6.1 is done (the Review tab, the `RightPane` choice). 4.6.2 is not required. Read the design before any task.

## Global Constraints

- Everything of `CLAUDE.md` for Write. Native AOT; English source, German in the "Sie" form, both `.resx` files with LF; no warning suppressed; `dotnet format Raffica.slnx --verify-no-changes` clean; **no document text, word or user-dictionary content in a log line or an exception message** (the menu and the marks show words).
- Every new command: its own Lucide icon, a reason in every disabled state, strings in both languages, a line in `WriteMacMenu`. No new context menu other than the spelling one. Keys: only Shift+F10 and the menu key (the platform's context menu keys), checked against `ReservedShortcuts` for macOS (none added there).
- `Raffica.Write.Proofing` references **Model only** (and the Hunspell package); `Raffica.Write` references it; `Raffica.Write.Editing` and `Layout` do not (`ProjectGuardTests` pins it, the compiler drops unused references so the guard needs a real use).
- Dictionaries ship **unchanged** with their licence texts and a README with source commit and SHA-256 (the rule of `third-party/hyph-utf8`); `dotnet run tools/licenses.cs -- check` is green with the new entries; the size and the memory of the published app are measured and entered in `Docs/DECISIONS.md` as new entries, never silently, never by loosening a limit.
- The model is read on the UI thread only; a pool thread gets plain strings. Nothing of spelling exists before the first sharp page, and no dictionary loads until the first word of its language (`StartupCreatesNoSpellingWork`); measurement runs keep spelling off except the spelling cases; the Home band's width hint is unchanged.
- Out of scope: grammar, a spelling pane or dialog, a context menu elsewhere, spelling in notes, headers, footers and comments, languages other than the three dictionaries, autocorrect, per-document ignore lists in the file, `w:proofState`, a thesaurus.
- Set milestone 4.6.3 to `in-progress` in Task 1 and tick the roadmap as tasks finish. Commit per task; no attribution lines. Tests of one class: `dotnet test tests/<project> -c Release --filter-class "*Name"`; check the count.

## Review Focus

1. A word split over runs of different formatting ("Hel" bold, "lo" plain), over a bookmark, a comment marker or a tracked-deletion ghost, with a curly apostrophe (`don’t`), a soft hyphen, a no-break space, German `ß`, a hyphenated compound: one word, checked once, marked over its whole range (Task 4, `AWordSplitOverRunsIsOneWord`).
2. The paragraph changes while its lookups run: the old result is dropped, never drawn on new text (Task 6, `AResultForOldTextIsDropped`).
3. German text in an English document, and French text: German is marked until the user sets the language (the command exists), French is not checked and the status says so (Task 7, `AnUnsupportedLanguageIsNotMarkedAndSaysSo`).
4. The user dictionary file missing, empty, locked, in a read-only folder, with a million lines or invalid UTF-8: no crash, the session keeps the word in memory, the user is told once (Task 3, `ABrokenUserDictionaryNeverBreaksSpelling`).
5. A 10,000-character word, an emoji, right-to-left text, a one-letter word, digits only: no hang (a suggest timeout), no mark for non-words (Task 4, `HostileWordsDoNotHangOrMark`).

---

## File structure

| File | Responsibility |
|---|---|
| `spikes/write/spell/*` (throwaway) | the go or no-go spike |
| `third-party/dictionaries/*` (new: README, licence texts, `en_US`, `en_GB`, `de_DE_frami` files), `third-party/licenses.json`, `Directory.Packages.props` | shipped data and the licence record |
| `src/Raffica.Write.Proofing/*` (new: `SpellDictionaries`, `SpellLanguages`, `SpellChecker`, `UserDictionary`, `IgnoreList`, `WordTokenizer`, `ParagraphSpelling`) | the engine |
| `tests/Raffica.Write.Tests/Proofing/*` | proof |
| `src/Raffica.Write.Editing/Formatting/*` (language), `src/Raffica.Write.Model/Formatting/EffectiveRun.cs` | the run language and the set-language command |
| `src/Raffica.Write/Spelling/*` (new: `SpellRunner`, `SpellMarks`, `SpellMenu`, `SpellFacts`), `Viewing/PageView.Spelling.cs`, `Commands/Spell*`, `WriteWindow.Spelling.cs` | the check, the marks, the menu, the commands |
| `bench/write-layout`, `src/Raffica.Write/Measurement.Spelling.cs`, `bench/shell-probe/measure.cs`, `.github/workflows/measure.yml` | measuring |

---

### Task 1: The spike, the licences and the go or no-go

**Files:** Create `spikes/write/spell/` (own csproj, pinned versions, outside `Raffica.slnx`, per `spikes/Directory.Build.props`), `spikes/write/spell/README.md`. Modify `Docs/DECISIONS.md` ("Raffica Write: the Hunspell engine (M4.6c)"), `Docs/roadmap.json` (4.6.3 `in-progress`).

**Interfaces:** Produces the decision that Tasks 2 to 11 stand on.

- [ ] **Step 1:** Fetch the three dictionaries from the LibreOffice dictionaries repository at one commit (record commit and SHA-256 of each `.dic` and `.aff`) and read their licence files; settle the `en_GB` LGPL version, which file covers `en_US` and the German choice (GPL v3 text); write the answer as a table in the spike README.
- [ ] **Step 2:** The spike console loads each dictionary with `WordList.CreateFromStreams`, runs `Check` on 7,000 words and `Suggest` on 300 misspelled ones per language, and prints load time, working set after load and the times. Run it as a JIT build and as a **Native AOT publish** (Windows PC; the Linux laptop and the Intel Mac through `measure.yml`-style runs or hosted runners; `Microsoft Visual Studio\Installer` on `PATH`) with the `IL[23][0-9]{3}` log search. Check the ISO-8859-1 affix file (`SET ISO8859-1`) loads without `CodePagesEncodingProvider`.
- [ ] **Step 3:** **Go criteria:** the AOT publish has no `IL2xxx` or `IL3xxx` warning from the package, every dictionary loads and answers correctly on the AOT build, `Check` of 7,000 words under 50 ms per language after load, a German load under 1 s and under 150 MiB working set on the Windows PC, a `Suggest` under 100 ms median. **No-go:** stop here, write the numbers in the decision and ask the owner (the fallback, native Hunspell by P/Invoke, is a different plan).
- [ ] **Step 4:** Write the decision entry (numbers, licences, the go or no-go), set 4.6.3 `in-progress`, `dotnet run tools/roadmap.cs -- generate`; commit `docs(write): the Hunspell spike and its decision (M4.6c)`.

### Task 2: The shipped dictionaries and the project

**Files:** Create `src/Raffica.Write.Proofing/Raffica.Write.Proofing.csproj` (`IsAotCompatible`, embeds `Dictionaries\*`), `third-party/dictionaries/README.md`, the dictionary and licence files, `src/Raffica.Write.Proofing/SpellDictionaries.cs`. Modify `Raffica.slnx`, `Directory.Packages.props` (`WeCantSpell.Hunspell` pinned), `third-party/licenses.json`, `src/Raffica.Write/Raffica.Write.csproj`, `tests/Raffica.Write.Tests/ProjectGuardTests.cs`. Test: `Proofing/SpellDictionariesTests.cs`.

**Interfaces:** Produces `enum SpellDictionaryId { EnglishUs, EnglishGb, German }` and `static class SpellDictionaries { static Stream OpenDic(SpellDictionaryId id); static Stream OpenAff(SpellDictionaryId id); static string DisplayName(SpellDictionaryId id) }` (English names; the UI localizes).

- [ ] **Step 1:** Write failing tests: `EveryDictionaryIsEmbeddedAndItsHashMatchesTheReadme`, `TheProofingProjectReferencesOnlyModel` (and the guard that Editing and Layout do not reference it), `TheLicenceRecordHasAnEntryPerDictionaryAndThePackage` (reads `licenses.json`), `NothingIsLoadedBeforeTheFirstOpen`.
- [ ] **Step 2:** Run them; expect FAIL.
- [ ] **Step 3:** Add the files unchanged with the README and licence texts, the `licenses.json` entries (the package under GPL-2.0-or-later of its tri-licence, the dictionaries with their verified licences), the package version and the project; `dotnet run tools/licenses.cs -- check` exits 0.
- [ ] **Step 4:** Run the class and `tools/licenses.cs -- selftest`; expect PASS; commit `feat(write): ship the English and German dictionaries (M4.6c)`.

### Task 3: Language, checker, user dictionary, ignore list

**Files:** Create `src/Raffica.Write.Proofing/SpellLanguages.cs`, `SpellChecker.cs`, `UserDictionary.cs`, `IgnoreList.cs`. Test: `Proofing/SpellCheckerTests.cs`, `SpellLanguagesTests.cs`, `UserDictionaryTests.cs`.

**Interfaces:**
- `static class SpellLanguages { static SpellDictionaryId? For(string? runLanguage, CultureInfo ui) }` — design 3.3: `en-GB`, `en-AU`, `en-NZ`, `en-IE`, `en-ZA`, `en-IN` British; other `en` and bare `en` American; `de`, `de-DE`, `de-AT`, `de-CH` German; a run language `zxx` or another language gives null; null or empty uses `ui` (`de` German, `en` American, any other UI language null).
- `sealed class SpellChecker(UserDictionary user, IgnoreList ignore)`: `bool IsCorrect(string word, SpellDictionaryId id)`, `IReadOnlyList<string> Suggest(string word, SpellDictionaryId id, int max, CancellationToken token)` (a timeout of 250 ms per call, the result then is what was found), `int Generation` (rises when the user dictionary or ignore list changes), thread-safe for concurrent `IsCorrect` and `Suggest`; a dictionary loads on first use, under a lock, once.
- `sealed class UserDictionary(string path)`: `bool Contains(string word)`, `bool Add(string word)` (false and a note flag when the file cannot be written; the word stays in memory), `bool TryTakeNote()` (true once), `int Generation`; the file is UTF-8, one word per line, read once on first use, written atomically through `AtomicFile`, a line over 100 characters or an invalid sequence is skipped, at most 100,000 words are kept; a lower-case entry also matches a capitalized word.
- `sealed class IgnoreList`: `void Add(string word)` (case-insensitive), `bool Contains(string word)`, `Generation`.

- [ ] **Step 1:** Write failing tests: `AnEnglishWordIsRightInOneVarietyAndWrongInTheOther` (color and colour, honour and honor), `GermanWordsRightAndWrongWithTheExpectedSuggestion` (Hauptstadt right, Hauptstat wrong with Hauptstadt suggested; Bundesregierung and Bundesregirung), `TheMappingFollowsTheDesign` (a table of tags, including `zxx`, `fr-FR`, empty and the UI fallback), `ASuggestionIsBoundedInTimeAndCount`, `AddedWordsAreAcceptedInEveryLanguageAndSurviveRestart`, `ABrokenUserDictionaryNeverBreaksSpelling`, `IgnoreAllIsCaseInsensitiveAndSessionOnly`, `ConcurrentChecksAgree`.
- [ ] **Step 2:** Run them; expect FAIL.
- [ ] **Step 3:** Implement `SpellChecker` over `WordList` (one list per dictionary, loaded lazily; the user dictionary and ignore list are consulted before and after Hunspell as described).
- [ ] **Step 4:** Run the three classes; expect PASS; commit `feat(write): the spelling engine (M4.6c)`.

### Task 4: Words from a paragraph

**Files:** Create `src/Raffica.Write.Proofing/WordTokenizer.cs`, `ParagraphSpelling.cs`. Test: `Proofing/WordTokenizerTests.cs`, `ParagraphSpellingTests.cs`.

**Interfaces:** Consumes `ParagraphProjection` (Model). Produces:
- `sealed record SpellWord(int Start, int End, string Text, string? Language)` (projection offsets; `Text` is NFC-normalized for the lookup)
- `static IReadOnlyList<SpellWord> WordTokenizer.Words(ParagraphProjection projection, Func<Run, string?> languageOf, Func<Run, bool> noProof)` — words are assembled across neighbouring text pieces of equal effective language; skipped: field results, pieces of runs with `noProof`, words with digits, all-capital words of two or more letters, addresses (`://`, `www.`, `@`), words of one character; an apostrophe (`'` and `’`) and a hyphen between letters stay inside the word; a soft hyphen and a zero-width character are removed from `Text` and kept in the range.
- `sealed record SpellMark(int Start, int End, SpellDictionaryId Dictionary)`; `static IReadOnlyList<SpellMark> ParagraphSpelling.Marks(IReadOnlyList<SpellWord> words, SpellChecker checker, CultureInfo ui)`.

- [ ] **Step 1:** Write failing tests: `AWordSplitOverRunsIsOneWord`, `ApostrophesAndHyphensStayInsideWords`, `FieldResultsNoProofAndAddressesAreSkipped`, `DigitsAndAllCapitalsAreSkipped`, `HostileWordsDoNotHangOrMark` (10,000 characters under 50 ms, emoji, right-to-left, one letter, digits only), `OffsetsAreProjectionOffsetsWithHiddenTextAndAtomicPieces`, `TheLanguageOfEachRunDecidesItsDictionary`.
- [ ] **Step 2:** Run them; expect FAIL; implement; run; expect PASS.
- [ ] **Step 3:** Commit `feat(write): find the words of a paragraph (M4.6c)`.

### Task 5: The language of a run and the "set language" command

**Files:** Modify `src/Raffica.Write.Model/Formatting/EffectiveRun.cs` (`Language` if absent), `Raffica.Write.Layout/Styles/LayoutEffectiveFormat.cs`, `Raffica.Write.Editing/FormatChanges.cs`, `TextEditor.CharacterFormat.cs` (`SetLanguage`), `FormatFacts.cs`. Test: `Editing/LanguageFormattingTests.cs`, `Layout/EffectiveFormatTests.cs`.

**Interfaces:** `string? EffectiveRun.Language` (the `w:lang` `w:val` through the cascade, document defaults included, as `ResolvedRun.Language`); `EditResult? TextEditor.SetLanguage(TextRange selection, string tag)` (writes `w:lang w:val`, keeps `w:eastAsia` and `w:bidi`, one history step like the other character commands; a caret means the word at the caret); `FormatFacts` reports the language of the selection or "mixed".

- [ ] **Step 1:** Write failing tests: `TheEffectiveLanguageEqualsTheLayoutsForEveryRunOfTheCorpus` (as `EffectiveFormatTests` compares `BlockPlanner.PlanFor`), `SetLanguageWritesOnlyTheValAttribute`, `SetLanguageIsOneUndoStepAndTheLayoutEqualsAFullOne` (the hyphenation may change: `LayoutOracle.AssertEqualToFull`), `AMixedSelectionReportsMixed`, `SetLanguageOnAWordAtTheCaret`.
- [ ] **Step 2:** Run them; expect FAIL; implement; run; expect PASS.
- [ ] **Step 3:** Commit `feat(write): the language of a run and the set-language operation (M4.6c)`.

### Task 6: The check in the app

**Files:** Create `src/Raffica.Write/Spelling/SpellRunner.cs`, `SpellCache.cs`, `Settings` entry `WriteSettings.Spelling` (default true; a measurement run forces false). Modify `WriteTab.cs`, `WriteWindow.cs`. Test: `Spelling/SpellRunnerTests.cs`, `StartupCreatesNoSpellingWork`.

**Interfaces:** `SpellRunner(WriteTab tab, SpellChecker checker, Dispatcher dispatcher)` made on the first sharp page of a tab with spelling on (never at start): `IReadOnlyList<SpellMark> MarksOf(StoryRef story, Paragraph paragraph)` (UI thread; empty until checked), `event Action<StoryRef> Changed`, `int Generation`, `void Pause()`, `void Resume()`, `string? UnsupportedLanguageNote` (set when text in the view has a language with no dictionary). The check is **turns on the UI thread** (4 ms each, one kind of work per turn, below input priority): read a few paragraphs' projection and word lists (view first, then outward), hand `(paragraph id, text, words)` to the pool for `ParagraphSpelling.Marks`, post back, and **use the result only if the paragraph's current projection text equals the text checked and the checker's `Generation` is the same**. The cache is a `ConditionalWeakTable<Paragraph, Entry>` valid for equal text and generation. After an edit the paragraph at the caret is queued 300 ms after the last key (a timer made on the first edit, never per key), and the word the caret touches is not marked.

- [ ] **Step 1:** Write failing tests: `AResultForOldTextIsDropped`, `TheViewIsCheckedBeforeTheRest`, `ATurnTakesAtMostFourMilliseconds` (a long document, fake clock), `TypingQueuesNoWorkInTheKeyHandler` (the key handler adds nothing to the queue; the debounce does), `TheWordAtTheCaretIsNotMarkedWhileTyping`, `AGenerationChangeRechecksOnlyWhatIsVisibleFirst`, `PauseStopsTheWorkDuringASave`, `StartupCreatesNoSpellingWork`, `NoDictionaryLoadsForADocumentWithoutText`.
- [ ] **Step 2:** Run them; expect FAIL.
- [ ] **Step 3:** Implement; the model is read only inside UI-thread turns; the pool gets strings; an exception in a lookup is counted and retried once, never shown.
- [ ] **Step 4:** Run the class; expect PASS; commit `feat(write): check spelling in the background (M4.6c)`.

### Task 7: Marks, menu and commands

**Files:** Create `src/Raffica.Write/Spelling/SpellMarks.cs` (overlay drawing), `SpellMenu.cs`, `SpellFacts.cs`, `Viewing/PageView.Spelling.cs`, `Commands/SpellFactsSource.cs`, `WriteWindow.Spelling.cs`. Modify `Viewing/PageView.Editing.cs` (`DrawSpelling` in the overlay), `WriteCommandCatalog.cs` (group "Proofing", digit 3 of the Review tab), `WriteCommandIds.cs`, `WriteCommandRules.cs`, `WriteMacMenu.cs`, `WriteStrings.cs`, both `.resx` files, `Icons.axaml`. Tests: `Viewing/PageViewSpellingTests.cs`, `Spelling/SpellMenuTests.cs`, `Commands/SpellCommandTests.cs`.

**Interfaces:** Marks: a wavy line in the shell's danger colour under each mark of the pages in view, drawn in the overlay through `DocumentLayout.AddRangeBoxes` (never in a `LaidOutPage`, a pointer move and a frame read no model, boxes cached by layout revision and runner generation). Menu: `ContextRequested` of the page view (right click, Shift+F10 and the menu key) on a marked word selects the word and opens a `MenuFlyout` (the shell's context menu style) with up to five suggestions (replace through `EditSession.Apply`, one step), "Ignore all", "Add to dictionary"; on anything else nothing opens. Commands, Review tab: `spell.on` (toggle, also stored in `WriteSettings.Spelling`), `spell.language` (a picker with the three dictionaries, runs `TextEditor.SetLanguage`), `spell.next`, `spell.suggestions` (opens the menu at the caret's word), `spell.ignoreAll`, `spell.add`. The status line says "No dictionary for <language>" through `UnsupportedLanguageNote`.

- [ ] **Step 1:** Write failing tests: `MarksAreDrawnForThePagesInViewOnly`, `TheMarkIsInTheOverlayAndNotInALaidOutPage`, `ContextRequestedOnAMarkedWordOpensTheMenuWithSuggestions`, `ContextRequestedElsewhereOpensNothing`, `ChoosingASuggestionReplacesTheWordInOneUndoStep`, `IgnoreAllClearsEveryMarkOfThatWord`, `AddToDictionaryClearsTheMarkAndSurvivesARestart`, `TheMenuKeyAndShiftF10ReachTheMenu`, `AnUnsupportedLanguageIsNotMarkedAndSaysSo`, `SetLanguageChangesTheMarksOfTheSelection`, `EveryCommandHasItsOwnIconAndAReasonInEveryDisabledState`, `SpellingOffClearsMarksAndStopsWork`, `TheSuggestionsAreGermanForGermanText`.
- [ ] **Step 2:** Run them; expect FAIL; implement; run; expect PASS.
- [ ] **Step 3:** Commit `feat(write): spelling marks, the suggestions menu and the commands (M4.6c)`.

### Task 8: Typing and the corpus

**Files:** Create `tests/Raffica.Write.Tests/Proofing/CorpusSpellingTests.cs`, `tests/Raffica.Write.App.Tests/Spelling/TypingWithSpellingTests.cs`. Modify nothing else unless a test finds a bug.

- [ ] **Step 1:** Write tests: `EveryCorpusFileIsCheckedWithoutAnExceptionAndWithOffsetsInRange`, `ThePagesAreTheSameWithSpellingOnAndOff` (`LayoutOracle.AssertEqualToFull` and `LaidOutPage` equality, so marks never reach a page), `TypingWithSpellingOnStaysInTheKeyBudgetOnTheThesis` (wall-clock collection `WallClockGroup`, p95 of 200 keys under 16 ms), `ASaveAndARecoveryCopyAreUnchangedBySpelling`.
- [ ] **Step 2:** Run them; fix any finding in the code, not the bound; commit `test(write): spelling over the corpus and while typing (M4.6c)`.

### Task 9: Measuring, size and memory

**Files:** Create `src/Raffica.Write/Measurement.Spelling.cs`. Modify `bench/write-layout` (`edit` spelling rows), `bench/shell-probe/measure.cs` (`SpellNames`, case `spell`), `Program.cs` switches `--measure-spell` and `--measure-typing-spell`, `.github/workflows/measure.yml`, `Docs/DECISIONS.md`.

**Interfaces:** `--measure-spell` on the generated thesis: `load-german`, `load-english`, `first-pass` (time from the first sharp page until the view is checked), `full-pass` (the whole thesis, recorded), `suggest`, `memory-after` (working set with the dictionary loaded, recorded); the metric `spell` judges `first-pass` against a fixed limit set from the first measurement (aim 100 ms, entered with the number, budget × 1.25); `typing-spell` (spelling on, marks drawn, typing in a checked paragraph) counts into `typing` (16 ms). The published size and zip size are measured (`measure.cs size`) and **entered as new budget entries**; a memory budget entry for "dictionary loaded" is recorded, not judged, and the owner decides the budget.

- [ ] **Step 1:** Add the run, the bench rows and the pinned case lists (`SpellPlaces`, the bench cases and `SpellNames` change together; a test pins them).
- [ ] **Step 2:** Measure on the Windows PC (three launches) and, after merging to `dev`, with `measure.yml` target `write` on the Linux laptop (mains power) and the Intel Mac; run `measure.cs size --check` for all three platforms. Write "Raffica Write: the spelling limit and the size after the dictionaries (M4.6c)" in `Docs/DECISIONS.md` with every number; if a size or zip limit is exceeded **stop and ask the owner**, never loosen it.
- [ ] **Step 3:** Commit `feat(write): measure spelling and the size of the dictionaries (M4.6c)`.

### Task 10: Records and gates

**Files:** Modify `Docs/DECISIONS.md` ("Raffica Write: spelling (M4.6c)": design as built, numbers, limits), `Docs/roadmap.json`, `Docs/ROADMAP.md` (generated), `CLAUDE.md` (a section "Write spelling (M4.6c)" and the `Raffica.Write.Proofing` entry), `CHANGELOG.md`, `README.md` (dictionaries and their licences if the README lists data).

- [ ] **Step 1:** Full verification: `dotnet build Raffica.slnx -c Release` (0 warnings), `RAFFICA_REQUIRE_OCR=1 dotnet test Raffica.slnx -c Release --no-build --max-parallel-test-modules 1`, `dotnet format Raffica.slnx --verify-no-changes`, `dotnet run tools/roadmap.cs -- check`, `dotnet run tools/licenses.cs -- check`, the Native AOT publishes of the app and the tools with the `IL[23][0-9]{3}` log search; the dictionaries inside the publish folders of all three systems (CI proves Linux and macOS). Record counts.
- [ ] **Step 2:** A look at the Native AOT app with real input on the Windows PC: English and German documents, marks, the menu by mouse and by Shift+F10, a suggestion, Ignore all, Add to dictionary and a restart, the set-language command, spelling off, German and English UI; hosted Linux and macOS if the owner wants it. **IME input into a marked word is unverified** (stays an open gate, like 4.3a).
- [ ] **Step 3:** Tick the roadmap with evidence; open gates (the owner's laptop and Mac, IME) stay unticked with their commands. Generate and check the roadmap; commit `docs: close milestone 4.6.3 (spelling)`; PR to `dev`. When 4.6.1 to 4.6.3 are done, 4.7 may start.
