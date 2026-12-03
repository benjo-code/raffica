# Raffica Write: Word check of an edited, saved file

The owner's checklist for the one thing CI cannot answer for milestone 4.3a: whether **Microsoft Word accepts a file that Write edited and saved**, without a repair prompt and with the text and the formatting it should have. CI proves that the saved file is read again by Write and lays out like the edited model (`RealEditorOracleTests`, `SaveFlowTests.AnEditedThesisSavedThroughTheFlowLaysOutAsTheEditedModelDoes`), and that every part Write did not touch is byte-identical. It does not run Word. The first owner pass on Windows (2026-11-21, Word for Microsoft 365, German, Windows 11) is recorded in the result tables below; the first row of the edited-file table found a repair prompt that is fixed (decision "Raffica Write: one paragraph in a text, combo box, drop-down list or date control (M4.3a)"), the owner confirmed the fix with a fresh save the same day. Nothing was checked on a Mac.

## What is known not to be renumbered in 4.3a

Write does not renumber identifiers after an edit. Splitting a paragraph (Enter) gives the second half a copy of the first half's `w14:paraId`, `w14:textId`, revision ids (`w:id` of a tracked change) and content control ids (`w:id` of `w:sdtPr`), so a saved file can hold duplicates. A paste clears `w14:paraId` and `w14:textId` of the pasted paragraphs; a split does not. Whether Word tolerates the duplicates, and whether it repairs or renumbers them silently, is exactly what this check finds out. Duplicates that make Word show a repair prompt are a finding for a later milestone, not a surprise.

## The files

Use copies. Open each in Write (a Native AOT build), edit as listed, save, then open the **saved** file in Word.

| File | Why |
| --- | --- |
| `testdata/write-corpus/thesis/thesis.docx` | The generated thesis: numbered headings, fields, a table of contents, footnotes, tables, headers and footers, sections. |
| `testdata/write-corpus/poi-bug54849/poi-bug54849.docx` | Block content controls, bookmarks, endnotes, footnotes, a table. |
| `testdata/write-corpus/poi-60316/poi-60316.docx` | Block content controls, fields, bookmarks, numbering, text boxes, floating pictures. |

## Edits

For each file, one session:

1. Type a few words in the middle of a paragraph, and in a paragraph **inside a content control** (poi-bug54849 and poi-60316; in the thesis, inside a table cell instead).
2. Press Enter in the middle of a paragraph, twice in a row, and once inside a content control.
3. Select from the middle of one paragraph to the middle of a paragraph three or four paragraphs later and delete; undo; redo.
4. Copy a paragraph and paste it two pages later; paste it once inside a content control.
5. Backspace at the start of a paragraph (merge), and Backspace after a field (the first press selects the field, the second removes it).
6. Edit the footnote text of one footnote, and the text of a header or footer (double click into it), where the file has them.
7. Save (Ctrl+S). Close the file in Write.

Then once more with **Save as** to a new name (Ctrl+Shift+S) after a short edit, and open that file too.

## Formatting and a style update (milestone 4.3b)

The same question for what 4.3b writes: **does Word accept a file after direct formatting and after "Update style to match"?** CI proves that the saved file is read again by Write and lays out like the edited model (`RealEditorOracleTests` with the formatting steps), and that removing an override equals "before minus that element" on the serialized XML (`OverrideRemovalTests`). It does not run Word. The result rows below are empty on purpose.

Use copies of `testdata/write-corpus/thesis/thesis.docx` and `testdata/write-corpus/poi-60316/poi-60316.docx`. In Write (a Native AOT build):

1. **Formatting:** select a few words and make them bold, then italic, underlined, with a font, a size, a text colour and a highlight; select three paragraphs across a table cell edge or a content control (poi-60316) and set alignment, an indent, spacing before and after and a line spacing; apply a paragraph style and a character style; type a word after Ctrl+B at a caret; select all and make it bold (the thesis takes about 2 s); in the formatting pane remove one row of a paragraph and one row of a selection, then Clear direct formatting on one paragraph. Save (Ctrl+S) and Save as to a new name.
2. **Style update:** in the thesis, give one body paragraph an alignment, a spacing and a bold run that differ from its style, then use "Update style to match" and save. Several other paragraphs of that style change. Save and Save as.

In Word, open each saved file and record: a repair prompt (exact text, any prompt is a finding); whether the formatting looks as in Write (bold, font, size, colour, highlight, alignment, indents, spacing, the styles in the style gallery); whether the paragraphs of the updated style look as in Write; whether Word's "Review > Compare" of the original against the saved file shows only the formatting changes you made; whether the duplicate `w14:paraId` values after a split (see above) are tolerated.

| Date | Word version and system | File | Action (formatting, style update) | Repair prompt (text) | Formatting as in Write | Styles | Compare shows only my changes | Notes and findings |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 2026-11-21 | Word for Microsoft 365 (de), Windows 11 | thesis.docx | formatting (bold, italic, font, size, colour, highlight, alignment, styles, pane removals), Save and Save as | none | yes (owner: everything worked) | yes | not recorded | Opens by script too (`tools/word-open-check.ps1`). |
| 2026-11-21 | Word for Microsoft 365 (de), Windows 11 | thesis.docx | Update style to match, Save and Save as | none | yes (owner: everything worked) | yes | not recorded | The updated style makes Word lay the file out on 411 pages against 322 (Word, fonts of the file not installed): the owner changed the body style (not compared in detail). |

## New document and recovery (milestone 4.3c)

Two questions for what 4.3c writes: **does Word open a blank document made by Write, and a recovery copy that was restored and saved, without a repair prompt, and does the style set look as designed?** CI proves that the blank document passes the Open XML SDK's schema validation, that Write reads it again and lays it out as one empty page (`BlankDocumentTests`, `BlankDocumentLayoutTests`), that a recovery copy equals what a save of the same model writes (`SnapshotCacheOracleTests`, `DocxSnapshotGuardTests`) and that a killed process leaves a copy that opens with the typed text (`KilledProcessRecoveryTests`). It does not run Word. The result rows below are empty on purpose.

In Write (a Native AOT build):

1. **Blank document:** Home > New document (Ctrl+N). Type a heading line and apply Title, Heading 1, Heading 2 and Heading 3 to different paragraphs from the style picker, type body text, a caption line (Caption) and a contents-style line (TOC 1); make one word bold and apply the Hyperlink character style to another word if the character style picker lists it. Save as `blank-check.docx` (the first Save asks for a name). Do it once with the region set to the United States or Canada (US Letter) and once with another region (A4), if you can switch.
2. **Recovery copy:** in a new untitled document type a few paragraphs and make some text bold; wait 35 seconds (or switch to another window, which writes a copy at once); end the process (Task Manager "End task", or `kill -9`). Start Write again, choose Restore in the card, check the text, and Save as `restored-check.docx`. Do the same once with a copy of `testdata/write-corpus/thesis/thesis.docx` (edit a heading, wait, kill, restore, Save as).

In Word, open each saved file and record: a repair prompt (exact text, any prompt is a finding); whether the styles appear in the style gallery with the look in `Docs/DECISIONS.md`, "Raffica Write: new documents and recovery (M4.3c)" (Carlito 11 pt body with 8 pt after and line 1.1; Caladea bold headings from 20 pt down, blue for Heading 1 to 3 and Title, dark slate below; Title 28 pt; Caption italic 9 pt grey; Hyperlink blue underlined); whether the page size and margins are as expected (A4 with 2.5 cm, or Letter with 1 inch); whether Heading 1 to 9 show in the navigation pane as outline levels 1 to 9 and carry no numbers; whether the restored text and formatting equal what was typed; whether Word's "Review > Compare" of the thesis against the restored copy shows only the edit you made.

| Date | Word version and system | File | Action (blank document, restored copy) | Repair prompt (text) | Style set as designed | Page size and margins | Text and formatting as typed | Notes and findings |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 2026-11-21 | Word for Microsoft 365 (de), Windows 11 | blank-check.docx | blank document: Title, Heading 1 to 3, caption, body text, Save as | none | owner: looks normal | not recorded | text and formatting as typed | Region and paper size not varied. |
| 2026-11-21 | Word for Microsoft 365 (de), Windows 11 | restored-check.docx, thesis_restore.docx | recovery copy: kill, Restore, Save as (an untitled document and the thesis) | none | owner: looks normal | not recorded | edits are there | Both also open by script. |

## Headings, lists and the outline (milestone 4.4a)

The question for what 4.4a writes: **does Word open a file with numbered headings, lists and a moved chapter without a repair prompt, and do the numbers read as in Write?** CI proves that the layout equals a full layout after every structure operation and that the numbers drawn on the pages equal an independent count of the model (`StructureOracleTests`, `RealEditorOracleTests`, `ReferenceNumberingTests`), also for the saved file read again. It does not run Word, and the script check below does not look at the numbers.

The files are made by a test through the editor and `DocxFile.SaveAsync` (nothing is written without the folder variable):

```
$env:RAFFICA_WORD_CHECK_DIR = '<folder>'
dotnet test tests/Raffica.Write.Tests -c Release --filter-class "*WordCheckFilesTests"
pwsh tools/word-open-check.ps1 <folder>\numbered-headings.docx <folder>\lists.docx <folder>\numbered-thesis-chapter-move.docx
```

| File | What it holds |
| --- | --- |
| `numbered-headings.docx` | A blank document (A4) with four chapters and one sub-heading: the numbering switched on, the chapter "Methods" (with its sub-heading and body paragraphs) moved in front of "Discussion", and the sub-heading promoted to a chapter. |
| `lists.docx` | A bullet list of three, a numbered list of five restarted at the fourth item, and a multilevel numbered list made by changing levels (what Tab does). |
| `numbered-thesis-chapter-move.docx` | The generated thesis (3689 paragraphs): the second chapter moved in front of the last, the first sub-heading promoted with its sub-headings, the heading numbering switched off and on again. |

In Word, open each file and record: a repair prompt (exact text, any prompt is a finding); whether the headings show their numbers (1, 1.1 and so on) in the order of the document after the move and the promote; whether the numbers of the lists read 1 2 3, then the restart at the fourth item and 1.1, 1.1.1 in the multilevel list, and the bullets look right (Write draws every bullet round); whether the thesis numbers are continuous after the moved chapter; whether the navigation pane shows the new order; whether Word's "Review > Compare" of the thesis against `testdata/write-corpus/thesis/thesis.docx` shows the moved chapter as moved and nothing else.

| Date | Word version and system | File | Action | Repair prompt (text) | Numbers as in Write | Notes and findings |
| --- | --- | --- | --- | --- | --- | --- |
| 2026-11-22 | Word for Microsoft 365 (de), Windows 11 (script `tools/word-open-check.ps1`, read-only, repair off) | numbered-headings.docx | opened by script | none (opened, 10 paragraphs, 1 page) | OPEN: a person has not looked | The script checks the repair prompt only. |
| 2026-11-22 | Word for Microsoft 365 (de), Windows 11 (script) | lists.docx | opened by script | none (opened, 15 paragraphs, 1 page) | OPEN: a person has not looked | As above. |
| 2026-11-22 | Word for Microsoft 365 (de), Windows 11 (script) | numbered-thesis-chapter-move.docx | opened by script | none (opened, 3689 paragraphs, 321 pages) | OPEN: a person has not looked | The page count (321) is not explained and the owner compares it in Word; a guess, not checked: the promoted Heading 2 becomes a Heading 1, which may carry page-break-before. |
| 2026-11-22 | Word 16.0 (build 16.0.20625, Microsoft 365, de), Windows 11, read through Word automation (`ListString` of every list paragraph, not a person looking) | lists.docx | compared with `ReferenceNumbering` and the drawn labels | none (read-only, repair off) | yes: 12 of 12 list paragraphs equal (bullets as "is a bullet"), 0 differences | Restart at the fourth item and the multilevel 1. / 1.1. / 1.1.1. / 2. read as in Write. |
| 2026-11-22 | as above | numbered-headings.docx | as above | none | yes: 5 of 5 equal, Heading 1 numbered 1. to 5. in the order after the move and the promote | No Write bug found. |
| 2026-11-22 | as above | numbered-thesis-chapter-move.docx | as above | none | yes: 540 of 540 equal (300 outline-numbered, 120 simple-numbered, 120 bullets), chapter order after the move consecutive in Word and in Write | A person's look at the rendered page is still open. |

## Sections, page numbers and page setup (milestone 4.4b)

The question for what 4.4b writes: **does Word open a file with sections, restarted and formatted page numbers, different first pages, left and right pages, landscape sections and columns without a repair prompt, and does it show the number on every page that Write draws?** CI proves that after every section command (and its undo and redo) the layout equals a full layout and the numbers drawn on the pages equal an independent count of the model (`SectionOracleTests`, `ReferencePageNumbers`, `DrawnPageNumbers`), also for the saved file read again. It does not run Word. The rules of that count that were not settled against Word are answered below (see "Rules not yet seen in Word, now seen" in `Docs/DECISIONS.md`, "Raffica Write: sections, page numbers and page setup (M4.4b)"); the last block of files below asks Word about them.

The files are made by a test through the editor and `DocxFile.SaveAsync`; each gets a `<name>.numbers.json` with the number every page of Write's layout draws (nothing is written without the folder variable):

```
$env:RAFFICA_WORD_CHECK_DIR = '<folder>'
dotnet test tests/Raffica.Write.Tests -c Release --filter-class "*WordCheckSectionFilesTests" --filter-class "*WordCheckFilesTests"
pwsh tools/word-open-check.ps1 <folder>\page-three-one.docx <folder>\appendix-a1.docx ...        # repair prompt, one line per file
pwsh tools/word-page-numbers.ps1 <folder>\page-three-one.docx                                    # Word's number of every page against numbers.json (one file per call)
```

`tools/word-open-check.ps1` takes explicit file names (it does not expand a wildcard under `pwsh -File`; pass `(Get-ChildItem <folder> -Filter *.docx).FullName` from PowerShell). `tools/word-page-numbers.ps1` reads, for every physical page, the first paragraph that starts on it and asks Word for `Range.Information(wdActiveEndAdjustedPageNumber)` (the number Word prints, as a value whatever its format); a page on which no paragraph starts (a blank page, or one inside a long paragraph) is skipped, not compared; exit 1 on a difference. It does not read the footer text or the format of a number.

| File | What it holds |
| --- | --- |
| `page-three-one.docx` | A blank document (A4), 100 paragraphs (6 pages): numbering from page 3, start 1, Arabic. |
| `restart-page-four.docx` | The same with the numbering from page 4 (the restart on an even physical page: the forum report says Word then makes an odd-page break). |
| `appendix-a1.docx` | The generated thesis with the last chapter numbered from "A-1" (start 1, prefix "A-"). |
| `roman-front-matter.docx` | Pages 1 and 2 in lower-case Roman, then Arabic from 1 on page 3. |
| `first-page.docx` | Numbered pages with "different first page" switched on afterwards (page 1 has an empty own footer). |
| `left-right.docx` | Numbered pages with left and right pages switched on. |
| `landscape-section.docx` | Landscape from page 2, portrait again from a later page (three sections). |
| `two-columns.docx` | Two columns with a line from page 2 on (a continuous section). |
| `numbered-thesis-chapter-move.docx` | As in 4.4a, but chapter four starts a section of its own first, so the moved chapter crosses a section break. |
| `continuous-start-same-paper.docx` | A continuous section that starts in the middle of page 2 with `w:start` 5 (same paper). |
| `continuous-start-other-paper.docx` | The same, landscape (other paper). |
| `continuous-start-page-top.docx` | A continuous section whose first block is at the top of page 3, `w:start` 5. |
| `even-page-start-two.docx` | An even-page section at the top of page 3 with `w:start` 2 (the right parity). |
| `odd-page-start-one.docx` | An odd-page section at the top of page 3 with `w:start` 1 (the right parity). |
| `even-page-start-one.docx` | An even-page section at the top of page 2 with `w:start` 1. |
| `odd-page-start-two.docx` | An odd-page section at the top of page 3 with `w:start` 2. |
| `blank-page-roman.docx` | An even-page section at the top of page 3 (a blank page is needed) with `w:fmt` lowerRoman. |
| `trailing-page-break-split.docx` | A paragraph that ends in a `w:br` page break, then a split (numbering from the next paragraph). |

| Date | Word version and system | File | Repair prompt | Numbers as in Write (pages compared / differences) | Notes and findings |
| --- | --- | --- | --- | --- | --- |
| 2026-11-23 | Word 16.0 (build 16.0.20625.20108, Microsoft 365), Windows 11, read through Word automation (not a person looking), read-only, repair off | the first 15 files of the table (all but `continuous-start-page-top`, `even-page-start-two` and `odd-page-start-one`, which were added after the findings below) and the 4.4a files `lists.docx` and `numbered-headings.docx`, 17 files in all | none: all 17 opened (`word-open-check.ps1` exit 0); the three added files open too (checked by the page-number script, which opens them) | see the rows below | The thesis files have 320 and 321 pages in Word and 309 and 310 in Write: the fonts or the compatibility differ (the 4.4a row already recorded 321 and a page count that was not explained), so a comparison by physical page index is only meaningful before the first difference in pagination. |
| 2026-11-23 | as above | page-three-one.docx | none | 6 / 0 | Numbers 1 2 1 2 3 4 as in Write. The one-command "1 on page 3" opens as intended. |
| 2026-11-23 | as above | restart-page-four.docx | none | 6 / 0 | 1 2 3 1 2 3 as in Write and no extra page: Word did not turn the restart into an odd-page break in a file Write saved (the oracle's rule 4 holds). |
| 2026-11-23 | as above | appendix-a1.docx | none | not comparable by page index (320 against 309 pages) | Read by section instead: Word has 4 sections; section 3 (the appendix) starts on physical page 313 with restart on, start 1 and a footer "A-" followed by the page field; section 4 starts on page 317 with its own restart. Write has the appendix on page 302 and the following section on page 306, so both are 4 pages long in both. The cached result of the field reads `0` in the footer text (Write writes the cached value; Word computes the number when it lays out). A person has not looked at "A-1" on the rendered page. |
| 2026-11-23 | as above | roman-front-matter.docx | none | 6 / 0 | 1 2 1 2 3 4; the format (Roman) is not readable by the script. |
| 2026-11-23 | as above | first-page.docx | none | 4 / 0 | Numbers 1 2 3 4 as in Write; whether page 1 shows no number is not read by the script. |
| 2026-11-23 | as above | left-right.docx | none | 4 / 0 | As in Write. |
| 2026-11-23 | as above | landscape-section.docx | none | 6 / 0 | As in Write. |
| 2026-11-23 | as above | two-columns.docx | none | 5 / 0 | As in Write (5 pages in both). |
| 2026-11-23 | as above | numbered-thesis-chapter-move.docx | none | not comparable by page index (321 against 310 pages) | Opens without repair with the section break inside the moved chapter. A person's look is open. |
| 2026-11-23 | as above | continuous-start-other-paper.docx | none | 4 / 0 | 1 2 5 6: a continuous section on other paper restarts on a new page, as the oracle says. |
| 2026-11-23 | as above | continuous-start-same-paper.docx | none | first run 4 / **2 differences**, after the fix 4 / 0 | **Finding, fixed.** Word 1 2 6 7, Write (then) 1 2 3 4: the oracle said a continuous section on the same paper never restarts. Word reads the first paragraph of the section on page 2 as page 2 and page 3 as 6: a start of a continuous section that begins in the middle of a page leaves that page's number and the next page is start + 1. The layout (`PageFiller`) and `ReferencePageNumbers` follow Word now; re-read in Word after the fix: Write 1 2 6 7, 0 differences. |
| 2026-11-23 | as above | continuous-start-page-top.docx | none | 4 / 0 | Added after the finding above. A continuous section whose first block is at the top of page 3 begins that page with its start: Word 1 2 5 6 (the page-top case), Write (before and after the fix) 1 2 3 4 then 1 2 5 6; after the fix 0 differences. |
| 2026-11-23 | as above | even-page-start-one.docx | none | 6 / **6 differences and a different page count** | **Finding, not fixed (backlog).** Even-page section at the top of page 2 with start 1 (wrong parity). Word has 6 pages numbered 1 2 3 4 5 6 (the start is ignored, no blank page, the count goes on); Write has 7 pages numbered 1 1 2 3 4 5 6 (a blank page, then a restart). |
| 2026-11-23 | as above | odd-page-start-two.docx | none | 6 / **5 differences and a different page count** | **Finding, not fixed (backlog).** Odd-page section at the top of page 3 with start 2 (wrong parity): Word 1 2 3 4 5 6 on 6 pages, Write 1 2 2 3 4 5 6 on 7. The same cause. |
| 2026-11-23 | as above | even-page-start-two.docx | none | 6 / 0 | Experiment for the rule. Even-page section at the top of page 3 with start 2 (right parity, an odd physical page): Word 1 2 2 3 4 5 on 6 pages, as Write. Word applies a start of the right parity. |
| 2026-11-23 | as above | odd-page-start-one.docx | none | 6 / 0 | Odd-page section at the top of page 3 with start 1 (right parity): Word 1 2 1 2 3 4, as Write. |
| 2026-11-23 | as above | blank-page-roman.docx | none | 6 / 0 (page 4 skipped) | Word has the blank page 4 as Write does (7 pages in both) and the other numbers agree; **the number format of the blank page is open** (a blank page has no paragraph for the script to read). |
| 2026-11-23 | as above | trailing-page-break-split.docx | none | 2 / **2 differences and a different page count** | **Confirms the known limit.** Word has 2 pages, Write 3: a split after a paragraph that ends in a `w:br` page break shows an extra blank page in Write and none in Word. Fixed in 4.5c (section "Links, replace and breaks"). |

**The rule the four files of the even-page and odd-page starts suggest (observation, not a layout change):** Word applies a `w:start` of the parity the section type needs (even for an even-page section, odd for an odd-page one) and ignores a start of the other parity, continuing the count and adding no blank page; whether a blank page is added then depends on the parity of the number the count gives (`blank-page-roman.docx`: the count gives 3 for an even-page section, a blank page, 7 pages in both). Four files make a rule only for the physical pages tested (the section at the top of page 2 or 3 of a 6-page document); other positions and a start of 0 are untested. Write adds the blank page for a wrong-parity start and restarts; the oracle skips those pages (`SectionSteps.CheckNumbers`).

What is not read by the scripts and stays open for a person: the look of the rendered page (the chip is Write's, Word shows no marker), whether the first page shows no number, the Roman and letter formats, the prefix "A-" on the rendered page, whether "Review > Compare" of the moved thesis shows a moved chapter and nothing else, and the pane of Word's own section list.

## Tables, pictures and notes (milestone 4.5a)

The question for what 4.5a writes: **does Word open a file with tables (merged cells, borders, widths, a repeated header row), pictures (inline, floating, in a table cell, pasted, resized, wrapped, moved, deleted, undone and redone) and footnotes and endnotes without a repair prompt, and does it show the same tables, notes and pictures that Write holds?** CI proves that after every table, picture and note command and its undo and redo the layout equals a full layout (also the object map), that the recovery copy equals a full write and that the saved file read again agrees (`ObjectOracleTests`, `SnapshotCacheOracleTests`, `MediaPartTests`). It does not run Word.

The files are made by a test through the editor (the calls the app makes) and `DocxFile.SaveAsync`; each gets a `<name>.facts.txt` with what the model holds (a `summary` line with the number of tables, footnotes, endnotes, inline and floating pictures, one `picture` line each with kind, size in points and description, and `rows=` lines with the rows, cells and columns of every table). A picture file also asserts that the package holds one media part for each picture the document still shows (a deleted or undone picture leaves none). Nothing is written without the folder variable:

```
$env:RAFFICA_WORD_CHECK_DIR = '<folder>'
dotnet test tests/Raffica.Write.Tests -c Release --filter-class "*WordCheckObjectFilesTests"
pwsh tools/word-open-check.ps1 (Get-ChildItem <folder> -Filter *.docx).FullName      # repair prompt, one line per file
pwsh tools/word-object-counts.ps1 <folder>\picture-wrap.docx                          # Word's counts against facts.txt (one file per call, exit = number of differences)
```

`tools/word-object-counts.ps1` opens the file read-only through Word automation with repair off and compares `Document.Tables`, `Footnotes`, `Endnotes`, `InlineShapes` and `Shapes`, per picture the wrap kind (`WrapFormat.Type`: square, top and bottom, in front, behind; inline for an inline shape), the size in points (within 0.6) and `AlternativeText`, and per table the rows, cells and columns (`Range.Cells.Count`; the column count is skipped where Word cannot read it for a vertical merge). It opens the document window visible (the application stays hidden): with a hidden window Word returns an empty `AlternativeText` for every picture.

| File | What it holds |
| --- | --- |
| `footnote.docx`, `endnote.docx` | A blank document (A4) with one sentence and a footnote or an endnote typed into the note (the first note makes the notes part). |
| `notes-in-table.docx` | A two-cell table with a footnote in one cell and an endnote in the other, and a footnote in the paragraph behind it. |
| `table-basic.docx` | A 4 by 3 table with text in every cell and a paragraph kept behind it. |
| `table-merged.docx` | A 5 by 6 table with a merge across, a merge down and a merge both ways, a row inserted inside the vertical merge, a column inside the span, rows and a column deleted through merges and a merged cell split. |
| `table-borders.docx` | Borders (all, box, outside, none, double, dashed, dotted, sides off), shading from the fixed colour list, a header row and row heights (at least and exactly). |
| `table-widths.docx` | A percentage table and an autofit table: column widths written from the drawn widths, a row moved up and down, the table width set, the columns distributed (the first write converts both to fixed layout). |
| `table-header-multipage.docx` | A 120-row table with a repeated header row (the layout shows the heading on page 2). |
| `table-in-content-control.docx` | A table made inside a block content control. |
| `table-after-notes.docx` | A table behind a paragraph with a footnote, with a footnote and an endnote inside its cells. |
| `picture-inline.docx` | Inline pictures inside a sentence, at its end, at the start of a paragraph and a tall narrow one, with and without a description. |
| `picture-in-cell.docx` | Pictures in a 3 by 3 table: one too wide for its cell (fitted to the cell), a small one behind the text of a cell and one before it. |
| `picture-resize.docx` | A picture resized to half and to one and a half times (ratio kept), a cropped picture (an `a:srcRect` of 10 percent each side) resized and reset to its original size, and the properties card's one step (size, description with `<`, `&`, quotes and umlauts, and wrap square). |
| `picture-alt-text.docx` | A description set afterwards, changed (with special characters), removed, and one of 500 characters. |
| `picture-wrap.docx` | Square, top and bottom, behind text and in front of text; inline to square and back to inline; square to top and bottom to behind. |
| `picture-move.docx` | Floating pictures moved to a later and an earlier paragraph with offsets, nudged by arrow keys, and moved inside their own paragraph. |
| `picture-paste.docx` | A picture pasted at a caret, over a selected word and over selected text in a table cell. |
| `picture-deleted.docx` | An inline and a floating picture deleted, one of each kept (only two media parts). |
| `picture-undo-redo.docx` | An insert undone and redone, a resize and its insert undone and redone, an insert undone and replaced by another picture (three pictures, three media parts). |
| `picture-delete-undo.docx` | A deletion undone, and a deletion undone and redone (one picture, one media part). |
| `picture-table-notes.docx` | A picture, a table with a picture in a cell and an endnote in another, a footnote and a floating picture behind the table, together. |

| Date | Word version and system | File | Repair prompt | Counts as in Write (differences) | Notes and findings |
| --- | --- | --- | --- | --- | --- |
| 2026-11-25 | Word 16.0 (build 16.0.20625, Microsoft 365), Windows 11, read through Word automation (not a person looking), read-only, repair off | all 21 files above | none: all 21 opened (`word-open-check.ps1` exit 0) | 0 differences in every file (`word-object-counts.ps1` exit 0, 188 lines compared, 0 `DIFF`) | The 7 table files and 3 note files were also opened by script on 2026-11-24 and 2026-11-25 while the tables were built (no repair); this run is the first with the counts. |
| 2026-11-25 | as above | footnote.docx, endnote.docx, notes-in-table.docx | none | 0 (footnotes 1, endnotes 1; 2 footnotes and 1 endnote and a 1 by 2 table) | The notes part, the separators and the settings entries Write makes are accepted. |
| 2026-11-25 | as above | table-basic.docx, table-merged.docx, table-borders.docx, table-widths.docx, table-header-multipage.docx, table-in-content-control.docx, table-after-notes.docx | none | 0 (rows, cells and columns of every table: 3/12/4, 5/21/5 with a merged grid, 5/20/4, 3/9/3 and 4/12/3, 120/360/3, 3/9/3, 3/9/3) | Word's cell count equals the model's with a merged cell counted once. A person has not looked at the borders, shading, widths or the repeated header on the rendered pages. |
| 2026-11-25 | as above | picture-inline.docx, picture-in-cell.docx | none | 0 (4 inline pictures, and 3 in a table with the large one at 140.4 x 105.3 pt, fitted to the cell) | Sizes equal within 0.6 pt, descriptions equal. |
| 2026-11-25 | as above | picture-resize.docx, picture-alt-text.docx | none | 0 (3 inline and 1 square; 4 inline with a 500-character and a special-character description) | The cropped picture, resized and reset, has the size Write computes; the crop is kept. A description with `<`, `&` and quotes reads back as written. |
| 2026-11-25 | as above | picture-wrap.docx, picture-move.docx | none | 0 (1 inline and 5 floating: square, top and bottom, behind, in front, behind; 3 floating moved: in front, square and top and bottom) | Word reports the wrap kind of every picture as Write wrote it (`WrapFormat.Type`). **Not read by the script: the position of a floating picture on the page.** |
| 2026-11-25 | as above | picture-paste.docx, picture-deleted.docx, picture-undo-redo.docx, picture-delete-undo.docx | none | 0 (3 inline in a table; 1 inline and 1 square; 3 inline; 1 inline) | No media part for a deleted or undone picture, and Word shows exactly the pictures the model holds after undo and redo. |
| 2026-11-25 | as above | picture-table-notes.docx | none | 0 (1 table of 3 by 2 cells, 1 footnote, 1 endnote, 2 inline and 1 floating picture) | A picture, a table and both kinds of note in one document. |

What is not read by the scripts and stays open for a person: the look of the rendered pages (a table's borders, shading, widths and repeated header; a picture's place, a floating picture's position and the text around it; the note numbers at the page bottom and at the end), whether "Review > Compare" of a file against its saved copy shows only what was made, a picture pasted from a real clipboard, a picture in a header or footer (not made by Write), and whether Word's picture "Format" pane shows the same alt text.

## Fields, captions and tables of contents (milestone 4.5b)

The question for what 4.5b writes: **does Word open a file with bookmarks, captions, cross-references and tables of contents without a repair prompt, and does Word's own field update give the same results as the ones Write stored, apart from page numbers?** CI proves that after every field command and its undo and redo the stored results equal an independent count made from the model, the layout equals a full layout and the saved file read again agrees (`FieldOracleTests`, `SnapshotCacheOracleTests`, `TocStructuralRefreshTests`). It does not run Word.

The files are made by a test through the editor (the calls the app makes), the app's refresh over the layout's labels and pages, and `DocxFile.SaveAsync`. The files named `probe-*` are written by hand and ask Word how it computes a case. A file's `<name>.skip.json` lists the instructions where a difference is expected (a field Write does not update, or a recorded difference). Nothing is written without the folder variable:

```
$env:RAFFICA_WORD_CHECK_DIR = '<folder>'
dotnet test tests/Raffica.Write.Tests -c Release --filter-class "*WordCheckFieldFilesTests"
pwsh tools/word-open-check.ps1 (Get-ChildItem <folder> -Filter *.docx).FullName
pwsh tools/word-field-results.ps1 (Get-ChildItem <folder> -Filter *.docx -Exclude probe-control.docx).FullName
pwsh tools/word-field-results.ps1 <folder>\probe-control.docx        # must exit 1 (see below)
```

`tools/word-field-results.ps1` opens a copy of each file visibly through Word automation with repair off, reads the result of every field of the body as stored, updates the tables of contents and of figures and then all fields twice, and compares. A difference is classed as **page** (a `PAGEREF` result, or the number after the last tab of a list line, or after the last separator that `\p` names: Word's pagination may differ), **expected** (listed in the skip file) or **DIFFERENT**; the exit code is 1 for a DIFFERENT result, a different number of fields or a file it could not read. **Negative control:** `probe-control.docx` stores a wrong result for every supported field kind and the script must report each (5 DIFFERENT and 1 page difference); this shows that the "stored" values are read before Word updates anything. A field that Word updates by itself while it opens a file (`DATE` in `fields-mixed.docx`) shows no difference for that reason.

**The comparison reads text only and cannot see layout:** it reported the lists as equal while every entry of a numbered heading was shown broken over two lines. Look at the pages too: export each file that holds a list to PDF as saved (with the fields locked, as Word recalculates some of them while exporting) and after "Update table" and "Update field", and compare both with Write's own drawing (`write-layout-bench render <page> <out.png> --file <docx>`).

| File | What it holds |
| --- | --- |
| `fields-captions.docx` | Figure, table and equation captions with and without chapter numbers, a table caption above a table, captions inserted before others (renumbered). |
| `fields-cross-references.docx` | A cross-reference of every kind to every target: heading (number, text, page), caption (label and number, number, text, page), footnote and endnote (number, page), bookmark (text, page). |
| `fields-contents.docx` | A table of contents of the levels 1 to 3, a list of figures and a list of tables (hyphen leader) over three numbered chapters. |
| `fields-contents-options.docx` | Contents without page numbers, with page numbers that are not right-aligned (`\p " "`; until the visual check of 2026-11-27 a plain tab and no switch), and of level 2 alone with an underscore leader. |
| `fields-contents-wide.docx`, `-chapters`, `-roman`, `-appendix`, `-suffix` | Twelve numbered chapters and a very long heading with numbers of different widths (`10.1.1.`, `Chapter 12.1.1:`, roman from XIII, `Appendix L.A`, a space after the number); each file holds a right-aligned list, one that is not and one without page numbers. |
| `fields-contents-empty.docx` | Numbered headings without text (empty, white space, a tab, line and column breaks, deleted text, a bookmark, hidden runs, a footnote only) and ones Word leaves out (a hidden paragraph mark, a page break), in four lists, one with `\p "-"`. |
| `fields-contents-style-stops.docx` | TOC styles with tab stops of their own (as in the thesis, one the numbers are longer than, a hanging indent). |
| `fields-contents-renumbered-*.docx` | A list with short titles whose numbers changed under it: grown (`XVIII.`, `Chapter %1:`) and short again (two files), left grown, and grown and short again over a `TOC1` style with a left stop of its own (`-style-stops`). |
| `fields-contents-caption-tabs.docx` | A list of figures over captions that hold tabs: one, two, two in a row and one at the end. |
| `fields-stale-contents.docx` | A table of contents after a heading was added, one renamed, one removed and the pages moved. |
| `fields-bookmarks.docx` | A bookmark, references to its text and page after the text changed, chapter captions. |
| `fields-thesis.docx` | The corpus thesis with one more heading, its table of contents brought current. |
| `fields-mixed.docx` | Supported fields beside unsupported ones (`DATE`, `SEQ \h`, `PAGEREF \p`, `REF \w`). |
| `fields-german.docx` | A file with the style ids of a German Word (no `toc 3` style): captions with chapter numbers, two tables of contents (one without `\u`) brought to three levels by the refresh, a list of figures, a cross-reference to a heading. |
| `fields-removed-contents.docx`, `fields-removed-every-list.docx` | Remove table of contents: the table of contents removed while the list of figures stays, then the list of figures too; a cross-reference to a heading stays. |
| `probe-removed-contents*.docx` | Removing hand-written lists: a `_Toc` bookmark a `PAGEREF` outside still uses, another bookmark inside an entry with a `REF` to it, a list alone in a content control and in a table cell, a list after a table at the end of the body, of a cell and of a content control, and a list between two tables. |
| `fields-deleted-bookmarks.docx` | Delete bookmark: a bookmark in a paragraph (with references to its text and page), one over two paragraphs, a point and one in a table cell; one bookmark stays. |
| `probe-deleted-bookmarks.docx` | Deleting bookmarks as files hold them: an end marker between two paragraphs, markers inside a link and a content control. |
| `probe-chapter-numbers-*.docx` | `SEQ` restarts with `\s`, `\r`, `\c`, `\n`, formats, `STYLEREF 1 \s` and `REF \n`, `\r` over heading labels with a trailing period, a word and brackets. |
| `probe-label-*.docx` | `STYLEREF 1 \s` over level texts and number formats (`Chapter %1:` in capital Roman, `Appendix %1`, `Part 2.%1:`, `A-%1-`, `[ %1 ] .`, `%1.0`, and headings on a second list level). |
| `probe-seq-restarts.docx`, `probe-seq-odd.docx` | When a number restarts, what counts, hidden and unsupported switches, bookmark arguments, nested fields, headings in cells, deleted and inserted headings. |
| `probe-seq-tracked.docx`, `probe-seq-moved.docx` | `SEQ` in tracked insertions, deletions and moves, and the list of figures over them. |
| `probe-self-reference.docx` | A `REF` to a bookmark that holds the reference itself. |
| `probe-picture-heading.docx` | A heading that is a picture and no text, in the thesis. |
| `probe-foreign-bookmarks.docx` | Bookmarks Write does not read (between blocks, in a table row) and bookmarks of a footnote and a footer, with the highest ids and generated names, followed by Write's own bookmark, table of contents and cross-reference: every id and name in the saved file is used once. |
| `probe-control.docx` | The negative control. |

| Date | Word version and system | Files | Repair prompt | Field results | Notes |
| --- | --- | --- | --- | --- | --- |
| 2026-11-27 | Word 16.0 (build 16.0.20625.20142, Microsoft 365, German), Windows 11, read through Word automation (not a person looking), repair off | the 27 files that existed then (no removal cases) | none: all 27 opened (`word-open-check.ps1` exit 0) | `word-field-results.ps1` on 26 files: exit 0, no DIFFERENT result; `probe-control.docx`: exit 1 as it must | After the engine was changed to follow the findings below (the first run of this day found them). |
| 2026-11-27 | as above | fields-captions, fields-bookmarks, fields-contents-options, fields-stale-contents, fields-thesis, all `probe-chapter-numbers-*` and `probe-label-*`, probe-seq-tracked | none | every result equal (probe-seq-tracked: the fields inside the changes are listed as expected and Word left the deleted one unchanged) | |
| 2026-11-27 | as above | fields-contents.docx | none | 3 page differences (two headings and a figure: Write puts them on page 7 or 8, Word one page earlier), everything else equal | |
| 2026-11-27 | as above | fields-cross-references.docx | none | 1 page difference (`PAGEREF`, Write 3, Word 2), everything else equal | |
| 2026-11-27 | as above | fields-mixed.docx | none | 3 expected: `SEQ \h` shows nothing, `PAGEREF \p` shows "above", `REF \w` shows "0"; Write keeps the stored results and marks the fields | |
| 2026-11-27 | as above | 36 files: the 27 and the first versions of the 9 for Remove table of contents and Delete bookmark | `probe-removed-contents-cell-ends-in-table.docx`: Word did not open it ("Die Datei ist möglicherweise beschädigt.") | not run on the refused file | Word also read the two tables of `probe-removed-contents-between-tables.docx` as one. Cause: Remove table of contents left a table last in the cell, or two tables together; fixed, an empty paragraph stays there. |
| 2026-11-27 | as above | all 36 files, made again with the fix | none: all 36 opened (`word-open-check.ps1` exit 0) | `word-field-results.ps1` on 35 files: exit 0, no DIFFERENT result; `probe-control.docx`: exit 1 as it must. Of the new files only `probe-removed-contents.docx` has an expected difference: the `REF` to the bookmark that stood in the removed entry (Word: "Fehler! Verweisquelle konnte nicht gefunden werden."; Write keeps the stored result). | Word reads two tables in the between-tables file (Word automation). The references of `fields-deleted-bookmarks.docx` still work: they point at Write's own hidden bookmarks. |
| 2026-11-27 | as above | all 37 files, made again after the fixes of the whole-branch review (`probe-foreign-bookmarks.docx` is new; a table of contents that would end its body, cell or control now leaves a paragraph after it) | none: all 37 opened (`word-open-check.ps1` exit 0) | `word-field-results.ps1` on 36 files: exit 0, no DIFFERENT result; the page and expected differences are those of the rows above (3 pages in `fields-contents`, 1 in `fields-cross-references`; 2 fields of `probe-foreign-bookmarks.docx` equal); `probe-control.docx`: exit 1 as it must (5 DIFFERENT, 1 page) | Word automation does not say which bookmarks it kept; that the ids and names are unique is checked on the saved XML by the test. |
| 2026-11-27 | as above; the files with a list exported to PDF and looked at | the files of the rows above | none | no new text differences | **The pages showed what the text comparison did not:** (1) every entry of a numbered heading was broken, in Word as saved and in Write: only a right tab stop, so the title stood at the right edge and the page number on a second line; Word's update repaired the look. (2) A list with "Right-align page numbers" off came back right-aligned with dots after Word's update. (3) A numbered heading without text was missing from Write's list. The rows above that report the lists as equal compared their text only. |
| 2026-11-27 | as above, after the fixes | all 44 files (7 new) | none: all 44 opened (`word-open-check.ps1` exit 0) | `word-field-results.ps1` on 43 files: exit 0, no DIFFERENT result; page differences only in `fields-contents-appendix`, `-chapters`, `-empty` and `fields-cross-references`, the expected ones as above; `probe-control.docx`: exit 1 as it must (5 DIFFERENT, 1 page) | Pages looked at (Write's drawing, Word as saved, Word updated) for the 15 files with a list and for 10 edge cases (new files, files saved in the broken shape and brought current by the refresh, a list in a table cell): every short entry is one line with the title after the number, and Word's update moves no title and no page number sideways, with two exceptions: `fields-contents-style-stops` (the update takes the style's own stops, so the page numbers of its first two levels lose the dots and the second level's moves behind the title) and `probe-seq-moved` (a hand-written list without tab stops keeps none in Write; the update writes its right stop). In `fields-contents-empty` Write starts the headings behind the lists on a new page and Word does not (their keep-with-next chain is the likely cause, not isolated), so Write's page numbers are one higher; in `fields-contents-options` Word's "Update table" writes dots for the underscore leader (below). |
| 2026-11-27 | as above, after the two tab stop fixes of the task review (a refresh removed the user's left stops from entries without a number, and left a stop behind a number that grew, which took the page number once it shrank) | all 47 files (3 new: `fields-contents-renumbered-*`) | none: all 47 opened (`word-open-check.ps1` exit 0) | `word-field-results.ps1` on 46 files: exit 0, no DIFFERENT result, the page and expected differences of the row above; `probe-control.docx`: exit 1 as it must (5 DIFFERENT, 1 page) | Pages looked at for the 3 new files: the renumbered lists (grown, and grown and short again) are the same in Write, in Word as saved and after Word's update, every page number at the right edge. The images of the other 15 files with a list are pixel for pixel those of the row above. |
| 2026-11-27 | as above, after the fixes of the re-review (a stop written for a long number came back in front of a style stop; a caption's tab was read as a space) | all 49 files (2 new: `fields-contents-renumbered-style-stops`, `fields-contents-caption-tabs`) | none: all 49 opened (`word-open-check.ps1` exit 0) | `word-field-results.ps1` on 48 files: exit 0, no DIFFERENT result, the page and expected differences of the rows above; `probe-control.docx`: exit 1 as it must (5 DIFFERENT, 1 page) | Pages looked at for the 2 new files: the list of figures is the same in Write, in Word as saved and after Word's update; the renumbered list over a style stop is the same in Write and in Word as saved, and Word's update keeps every title and page number in place and drops the dots (it takes the style's own right stop). The images of the other 18 files with a list are those of the rows above, but for `fields-contents-chapters`, where a stop behind a very wide number is 1 twip further left (no visible change). |
| 2026-11-27 | as above, after the second re-review (a refresh removed stops Word writes over a hanging indent) | all 49 files, made again; and 217 files with a list made by Word itself for the probes | none: all 49 opened (`word-open-check.ps1` exit 0) | `word-field-results.ps1` on 48 files: exit 0, no DIFFERENT result, the page and expected differences of the rows above; `probe-control.docx`: exit 1 as it must (5 DIFFERENT, 1 page) | The images of the 20 files with a list are pixel for pixel those of the rows above. The Word-made files and the corpus thesis, one refresh each in Write with nothing changed (scratch program, German style ids renamed in memory): no entry's tab stops changed. Four of them renumbered three ways, in Word with "Update table" and in Write with a refresh: the same stops (4 twips apart behind a wide number), or none in Write where the hanging indent takes the new number. |
| 2026-11-28 | as above | 6 documents made by Word itself (headings `A` and `Beta`, numbers `%1.` and `%1.%2.`): a left stop of TOC1 at 600 with a TOC2 indent of 1200 and of 1320, and a hanging indent of TOC1 of 400 with a TOC2 indent of 1200, each as inserted and after "Update table" | not checked (Word's own files) | not run | Over the style stop Word writes the single stop `left:1200` (`left:1320`) on the level-1 entry, no right stop, and draws `1.  A  1` with the page number at that stop, in the middle of the line. Over the hanging indent it writes the right stop with dots only, and the page number is at the right edge. Two of the files were also looked at as exported page images. Write keeps the stop in the first case (as Word has it); in the second it kept a stop written for larger letters until this check, fixed. |
| 2026-11-28 | as above | 16 documents made by Word itself over hanging indents of TOC1 and TOC2: first lines at, left of and 20, 240, 360 and 400 twips behind the margin, one with a tab stop in the style besides, two also after "Update table" | not checked (Word's own files) | not run | Where the hanging indent takes the number, no stop behind it when the first line starts at the margin or left of it; a stop behind it when the first line starts 240 twips or more behind the margin, none at 20. One refresh each in Write with nothing changed, with the 6 files above and the 217 of the second re-review and the corpus thesis (scratch program, German style ids renamed in memory): no entry's tab stops changed. |

### What Word does (found on 2026-11-27; Write follows unless said otherwise)

| Case | Word 16 | Write |
| --- | --- | --- |
| `STYLEREF 1 \s` | The heading's number from the first to the last placeholder of its level text, without the text around it: `Chapter I:` gives `I`, `(1)` gives `1`, `Part 2.1:` gives `1`, `01.0` gives `01`, `Sec 1 - 2)` gives `1 - 2`. | Follows (it showed the whole label without a trailing period before this check). |
| `REF \n` and `\r` to a numbered heading | The whole label without trailing periods (`Chapter 1:` stays, `1.1.` gives `1.1`). | Follows (as before). |
| `SEQ \s n` | Restarts only when a heading of level n or higher (a lower number) stands between the field and the previous field of the same label; a heading of a deeper level does not restart. `\r` or any other field of the label in between uses up the heading. | Follows (before: any heading of exactly level n since the last field with `\s`). |
| `SEQ \c` | Repeats the current number; at a new start it shows 0 and the next field shows 1. With `\n \c` Word counts on. | Follows. |
| `SEQ \r abc`, `\s 0`, `\s abc` | `\r` with no number sets 0; an unreadable `\s` restarts nothing. | Follows. |
| Which `SEQ` fields count | Every one of the label that is not deleted or moved away: hidden ones (`\h`), other formats (`\* CardText`, `\* Ordinal`, `\#`), fields nested in another field, fields in a tracked insertion or in moved-in text. One that names a bookmark (`SEQ T Mark`) or has an unknown switch (`\q`, Word shows an error) does not count. | Follows for counting; fields Write does not update keep their stored result (the results of hidden, other-format, nested and tracked fields differ from Word's, the numbers after them agree). |
| A list of figures | Lists captions in tracked insertions and moved-in text; not deleted ones, not hidden ones (`\h` without a format). | Follows. |
| A heading that is only a picture, a symbol or a non-breaking hyphen | Listed in the table of contents with a copy of it. | **Differs:** left out (recorded, `probe-picture-heading.docx`). |
| A numbered heading without text (empty, white space, tab, line or column break, footnote reference, comment, bookmark, hidden runs, deleted text, empty field) | Listed as its number: number, the separator before the page number, page; no left tab stop. | Follows (before: left out). |
| A numbered heading without text whose paragraph mark is hidden, or that is a page break (with or without spaces) | Left out. A heading with text and a hidden mark, or with a page break and text, is listed. | Follows. |
| A heading without number and text | Left out of the table of contents (the cross-reference list names one of white space). | Follows (cross-references unchanged). |
| The tab stops of an entry with a number and a tab | A left stop in the paragraph: the left indent of the first of TOC1 to TOC9 (in that order; 220 twips per level where the style is missing) behind the end of the number plus 240 twips, else that place. With a hanging indent that takes the text behind the number Word writes no stop behind the indent when the first line starts at the margin or in front of it (probed 2026-11-28 at levels 1 and 2; the earlier files agree). When the first line starts behind the margin it often writes its stop all the same (behind the indent, at it or in front of it; left indent 580 with a hanging indent of 360: `left:800` at level 2), and sometimes none: that condition is not worked out. A short entry with such a stop behind the indent has its page number at the stop (looked at: `1.1.` `A` at `left:800`). Over a single left stop of TOC1 behind the number, on a first line without a hanging indent, Word writes its stop all the same (a TOC1 stop at 600, a TOC2 indent of 1200: `left:1200` at level 1) and draws the page number of a short entry at it. No stop when the style has a left stop behind the number and another behind that (seen in earlier probes). The right stop of the page number is left out when the style has any tab stop. | Follows the position. **Differs:** Write writes no stop when a hanging indent or any left stop of the style serves (in a list it makes or for an entry it adds; a refresh keeps a stop at Word's place, but not one behind a hanging indent on a first line at the margin), and writes its right stop (with the card's leader) also over a style with stops. |
| A table of contents without links (`TOC` without `\h`) | No link around an entry; the page reference still is `PAGEREF _Toc... \h`. | Follows (until the second re-review a refresh took the `\h` away and so rewrote every entry). |
| Headings whose first one is of a deeper level (level 3, then level 1) | Counts the first level-1 heading as 2. | **Differs:** Write counts it as 1 (a numbering difference of the layout, found in lists Word made, not fixed). |
| A number followed by a space or nothing (`w:suff`) | A space in the entry, no left stop. | Follows. |
| "Update table" after a number grew, shrank or went (checked: roman II to XVIII and back, `Chapter %1:` and back, an empty level text) | The stops are written anew: one stop for the current number, also on the way back; none without a number; a stop the user added is dropped. | Follows for the number's stop. **Differs:** Write keeps the user's stops, and a stop of the user's that took the number stays while it takes the text behind the new number; it takes a stop of the paragraph away only where it would catch the tab before the page number (behind a stop of the style or a hanging indent, unless it stands where Word writes one too; or in front of which no stop is needed any more) or where it leaves the title no room (`Docs/DECISIONS.md`). |
| A tab in a heading or in a caption (`A<tab>B<tab>C`, two tabs in a row, a tab at the start or the end) | A table of contents reads every tab of a heading as a space. A list of figures keeps the first tab of a caption, with a left stop behind the text before it, reads later ones as spaces and trims the ones at the start and the end. A line break is a space in both. | Follows (a caption's tab was read as a space until the re-review of 2026-11-27). |
| "Right-align page numbers" off | `TOC \o "1-3" \p " "` (lists: `TOC \p " " \h \z \c "Figure"`, after `\n`), a space before the page number; the right stop with dots stays in the paragraphs. | Follows (before: a plain tab, no switch). |
| `\p` with another value | The first character of the value is the separator; empty is a space; no value, or a tab, is a tab and right-aligned. | Follows (another control character: the list is not updated). |
| The leader after "Update table" (`TableOfContents.Update`) | The leader the running Word last set in any document (dots in a new session), also over a list Word made; "Update field" (`Fields.Update`) keeps the file's. | Nothing to follow: the file does not decide it. |
| A `REF` to a bookmark that holds the reference | "Error! Not a valid bookmark self-reference." (German: "Fehler! Ungültiger Eigenverweis auf Textmarke."). | **Differs:** the stored result stays and the field counts as not updated. |
| A heading in a deleted or inserted paragraph, a heading in a table cell, an outline level without a heading style | The first three restart `\s`; the outline level does not. | Follows. |
| Fields inside a tracked change | Updated by Word. | **Differs:** Write keeps their stored results (spec limit). |
| A table last in a table cell | Word does not open the file. | Follows: Remove table of contents leaves an empty paragraph (before the second check it left the table last). |
| Two tables with nothing between them | Read as one table. | Follows: Remove table of contents leaves an empty paragraph between them. |
| A table last in the body or in a content control | Opens, with a paragraph after the table. | Remove table of contents leaves an empty paragraph there too. |

### Built-in style names (probed 2026-11-28, Word 16.0, German)

Hand-written packages over a document a German Word made (style ids `Standard`, `berschrift1`, `Verzeichnis1`, `Beschriftung`; names `Normal`, `heading 1`, `toc 1`, `caption`), fields updated through automation.

| Case | Word 16 | Write |
| --- | --- | --- |
| Which styles are headings (`TOC \o`, `SEQ \s`, `STYLEREF 1`) | A paragraph style named `heading N` in any case, whatever its id (`zz1` named `heading 1`, `Heading1` named `Heading 1`), without `w:outlineLvl` too, also one without `w:type`. Not: the id `Heading1` with another name or none, a `w:pStyle` that names no style, a character style, a name with aliases (`heading 1,Kapitel`), a style marked `w:customStyle="1"` (Word renames it, `Überschrift 11`), a style based on a heading, a style or paragraph with an outline level. | Follows. |
| A paragraph without `w:pStyle`, or one naming no paragraph style | Takes the default paragraph style: its outline level, and its heading level when it is `heading N`. | Follows. |
| Two styles of one built-in name | Read as one, the first (`heading 1` twice: both sets of paragraphs are headings and become `berschrift1`; `toc 1` twice: the first). | Follows (both are headings; entries take the first). |
| Style outline level | The first style of the `basedOn` chain with a `w:outlineLvl` (9: body text) or that is a heading. | Follows. |
| `TOC \o` without `\u` | Headings at their level (a direct `w:outlineLvl`, also 9, ignored), other paragraphs at their style outline level; a direct level alone lists nothing. | Follows (before: only headings by id). |
| `TOC \o ... \u`, `TOC \u` | Headings at their level; else the direct `w:outlineLvl` when there is one (9: not listed), else the style outline level. | Follows (before: a direct 9 fell back to the style). |
| Entry styles | By name (`toc N`, `table of figures` in any case); a `w:customStyle` style of that name is renamed and a built-in one made; a style with the id `TOC1` and another name is not used. Where the file has none, Word makes one (renaming a custom style that holds the id it wants). | Follows; the style Write makes takes a free id (`TOC3`, `TOC31`) and Write renames nothing. |
| Caption style (`InsertCaption`) | The built-in style named `caption` in any case; not the id `Caption` with another name, not a custom style of that name. Where there is none Word makes one based on the default paragraph style. | Follows. |
| The sentence of an empty table of contents | Written in the default paragraph style. | **Differs** where the file has the entry style of the first level (Write names it, as before); where it has none, the sentence names no style, as in Word. |

Check of the change (2026-11-28, Word 16.0, German, Windows 11, through automation, repair off): the 50 files of `WordCheckFieldFilesTests`, `fields-german.docx` among them, all open (`word-open-check.ps1` exit 0); `word-field-results.ps1` on 49 of them: exit 0, no DIFFERENT result, the page and expected differences of the rows above, none in `fields-german.docx`; `probe-control.docx`: exit 1 as it must. The two documents a German Word made (a table of contents with and without `\u`, a list of figures, captions with and without chapter numbers, a cross-reference), refreshed by Write with nothing changed: no block written and no style added (before the change the list without `\u` became the sentence of an empty list and the list of figures lost its style); the saved files open and every field result is Word's. `fields-german.docx` exported to PDF as saved and after "Update table" and looked at beside Write's drawing: the three lists are alike in all three; Word's update moves the titles of levels 2 and 3 sideways by a few pixels. The file lacks `toc 4` to `toc 9`, and the new positions fit an indent of 240 twips per missing level where Write takes 220 (read from the page images, not from the saved stops).

**Not changed, seen in this check:** the indent of a `toc N` style Write makes, and the indent it assumes for a level the file has no style for, stay at 220 twips per level; a document a German Word made with 12 point text indents `toc 2` by 240.

What is not read by the scripts and stays open for a person: the owner's own look at the rendered pages (those of 2026-11-27 were looked at as exported images), the links, clicking a link of a list or a reference, Word's own "Update field" on a page someone looks at, and a thesis-sized comparison of page numbers (the pagination differs, see the thesis rows of 4.4b).

**Checked again for the open gates (2026-11-29)**, by Claude at the owner's request, not by the owner (Word 16.0, German, Windows 11): the 50 files of `WordCheckFieldFilesTests` open with no repair; `word-field-results.ps1` on 49 of them: exit 0, no DIFFERENT result, page differences in `fields-contents-appendix`, `-chapters`, `-empty` and `fields-cross-references` and the expected ones of the rows above; `probe-control.docx`: exit 1. The 22 files that hold a list, and the caption, cross-reference and bookmark files, compared as pictures (Write's drawing, Word's pages as saved and after an update): the differences recorded above and three of layout that are older than this milestone (a wider gap after a heading number, more room above a heading at the top of a new page, other automatic column widths in `probe-foreign-bookmarks.docx`). A document made in the app (headings, a table of contents, captions, cross-references) opened with 6 fields, 0 differences and the same pages. After the fixes of PR 144 a file saved by the app (a new German document, a heading, a caption) opened with no repair, its one field equal. Not checked: clicking a link of a list or a reference, and a comparison of page numbers on a thesis-sized file.

## Links, replace and breaks (milestone 4.5c)

Not a check of a file Write saved: **what Word itself does**, asked before Write is built to do it (design `Docs/superpowers/specs/2026-11-30-raffica-write-4-5c-links-find-and-breaks-design.md`). Word is the rule, so a row that says "differs from the design" wins over the design where the design says "probe Word". `tools/word-link-probe.ps1` makes a new document with made-up text per case through Word automation, runs one operation and records every step; `-ReadFiles` makes Word open an existing file read-only and report on it (a file in an older compatibility mode also after it was switched to mode 15, saved and opened again).

```
pwsh tools/word-link-probe.ps1 -OutDir <folder>                                    # every built case, exit 0
$env:RAFFICA_WORD_CHECK_DIR = '<folder2>'
dotnet test tests/Raffica.Write.Tests -c Release --filter-method "*ASplitAfterAParagraphThatEndsInAPageBreakIsSavedForWord"
pwsh tools/word-link-probe.ps1 -OutDir <folder> -ReadFiles <folder2>\trailing-page-break-split.docx
```

The fixtures are `tests/Raffica.Write.Tests/TestData/Word45c/<case>.xml`: per step the facts (pages, page of every paragraph, caret, links as Word reports them), the body of the saved main part, the hyperlink relationships and the styles the body names. Removed from the body: revision session ids, `w14:paraId` and `w14:textId`, proofing marks, cached page break marks and the last section's `w:sectPr`. **Run boundaries are not part of an answer:** Word splits runs where proofing or an editing session ended. `caretOffset`, `caretPosition` and `range` are Word's character positions, which count the hidden field code of a link.

All rows: 2026-11-30, Word 16.0 (build 16.0.20625, German, Microsoft 365), Windows 11, new documents in compatibility mode 15 unless said otherwise, driven by automation (no person looking). The 110 built cases ran with no failure; with the one file Word only read there are 111 fixtures.

**What automation did not prove.** Nothing was typed on a keyboard: typing is `Selection.TypeText`, which does not run AutoCorrect (on in this Word: sentence capitals, smart cut and paste, automatic links) and may handle a link boundary differently from a keystroke; window messages posted to Word's document window changed nothing, and real input was not sent on the owner's desktop. Carets were set by position, `MoveRight`, `MoveLeft`, `HomeKey` and `EndKey`, never by a mouse click. Page breaks are `Selection.InsertBreak(7)` (one case also ran the ribbon command, with the same result); that Ctrl+Enter and Shift+Enter do the same as `InsertBreak(7)` and `(6)` was not tried. Links were made and changed through the object model, not the Link dialog; replace through `Find.Execute`, not the Replace dialog. No IME commit.

### Page and line breaks

| Date | Word | Case (fixtures) | XML shape Word leaves | Pages |
| --- | --- | --- | --- | --- |
| 2026-11-30 | 16.0.20625 | Page break in the middle of a paragraph (`page-break-middle`, `-middle-type`, `-ribbon`) | Three paragraphs: the first half with the original `w:pPr`; a new one holding only `<w:r><w:br w:type="page"/></w:r>`, with **no** `w:pPr` (no style, alignment or spacing); the second half with the original `w:pPr`. Caret at the start of the second half. Enter adds an empty paragraph with the original `w:pPr` (paragraph mark bold, from the following text) **between the break paragraph and the second half**; the caret stays in the second half. Text typed at once or after Enter takes the format of the following character (bold). | 1, break 2, Enter 2 |
| 2026-11-30 | 16.0.20625 | At the start of a paragraph (`page-break-start`, `-start-type`) | The break paragraph (no `w:pPr`) is inserted **before** the paragraph, which stays whole; caret at its start. Enter adds an empty paragraph with its `w:pPr` in front of it. Typed text is not bold (the following character is not). | 1, 2, 2 |
| 2026-11-30 | 16.0.20625 | At the end of a paragraph that ends bold (`page-break-end`, `-end-type`) | The paragraph (its mark now bold), then the break paragraph (no `w:pStyle`, `w:b` on mark and break run), then a **new empty paragraph with the original `w:pPr`** that holds the caret, then the next paragraph unchanged. Typed text is not bold. Enter adds one more such paragraph. | 1, 2, 2 |
| 2026-11-30 | 16.0.20625 | At the end of the document's last paragraph (`page-break-document-end`, `-type`) | Paragraph, break paragraph, an empty `<w:p/>` (the paragraph had no properties) with the caret. | 1, 2, 2 |
| 2026-11-30 | 16.0.20625 | At the end of a Heading 1 (`page-break-heading-end`, `-end-type`; style id `berschrift1`, name `heading 1`, next `Standard`) | Heading, a break paragraph **without `w:pStyle`** whose paragraph mark carries the heading's run formatting as direct formatting (theme fonts, colour, size 20 pt; the break run has none), then an **empty Heading 1** with the caret. Typed at once: Heading 1. Enter on the empty heading: the next paragraph (caret, typed text) is `Standard`, after the empty heading. | 1, 2, 2 |
| 2026-11-30 | 16.0.20625 | In the middle and at the start of a Heading 1 (`page-break-heading-middle`, `-start`, each with `-type`) | The break paragraph as above (no style, heading look on the mark). Middle: both halves stay Heading 1. Start: the break paragraph before the unchanged heading. Caret at the start of the part after the break; Enter adds an empty Heading 1 before it. | 1, 2, 2 |
| 2026-11-30 | 16.0.20625 | In an empty paragraph (`page-break-empty`, `-type`) | Break paragraph, then the empty paragraph with the caret. | 1, 2, 2 |
| 2026-11-30 | 16.0.20625 | In a numbered list item: end, middle, start (`page-break-list-end`, `-middle`, `-start`, each with `-type`; `Listenabsatz` with `numId` 1) | The break paragraph is plain (**no list, no style**). Every other part keeps `w:pStyle` and `w:numPr`. End: break paragraph, then a new empty list item with the caret, then the next item. Middle and start: as for a plain paragraph. Enter adds an empty list item (it does not end the list). | 1, 2, 2 |
| 2026-11-30 | 16.0.20625 | In a table cell (`page-break-cell`, `-type`, first row; `page-break-cell-second-row`, `-type`) | Word does not break inside the cell: it puts the break paragraph **before the row's table** (first row: before the table; second row: the table is split into two with the break paragraph between). The cell text is untouched. The caret ends **in the break paragraph, behind the break** (typed text lands in that paragraph); Enter adds an empty paragraph between it and the table. Write refuses this (design 3.2). | 1, 2, 2 |
| 2026-11-30 | 16.0.20625 | Over a selected word (`page-break-selection`) | The selection is removed and the break goes there, as in the middle of a paragraph. | 2 |
| 2026-11-30 | 16.0.20625 | Backspace twice after a break in the middle (`page-break-backspace`) | First: the break paragraph and the second half join (`<w:br w:type="page"/>` then the text) in a paragraph **without the original `w:pPr`**. Second: the break goes; the two halves stay two paragraphs and the second stays without the properties. | 2, 1 |
| 2026-11-30 | 16.0.20625 | Line break in the middle, at the start, at the end, over a selection (`line-break-middle`, `-start`, `-end`, `-selection`) | `<w:br/>` (no type) in the same paragraph, in a run of its own (at the start: first child of the following run), with the format of the character before (at the end: bold). Caret behind it. Text typed after it takes the format of what follows: bold in the middle, not bold at the end of the paragraph (the paragraph mark). | 1 |
| 2026-11-30 | 16.0.20625 | In a content control: plain text, plain text multi-line, rich text, all inside a line (`line-break-plain-control`, `-multiline-control`, `-rich-control`) | `InsertBreak(6)`, `TypeParagraph` and `InsertBreak(7)` are **refused in all three** and change nothing. `TypeText` of a vertical tab wrote `<w:br/>` into all three, the single-line plain-text control included. So automation does not settle what Shift+Enter does in a single-line control (open). | 1 |
| 2026-11-30 | 16.0.20625 | A paragraph that ends in an inline break (`TypeText` of a form feed; `trailing-break-enter-after`, `-before`, `-next`) | The break stays in its paragraph. Page 2 starts at the next paragraph: **no blank page**. Enter behind the break (the caret could stand there) or at the start of the next paragraph adds one empty paragraph on page 2; Enter in front of the break gives the text paragraph, then a paragraph with the break alone. | 2 throughout |
| 2026-11-30 | 16.0.20625 | Write's `trailing-page-break-split.docx` opened (`trailing-page-break-split`; step `opened` in mode 12, which Word takes for this file with no compatibility setting, and step `saved-in-mode-15`: switched to mode 15, saved to a second file and opened again) | The paragraph holds the text, `<w:br w:type="page"/>` and the (next-page) section break in its `w:pPr` (in the mode 15 file Word wrote page size, margins and columns into that `w:sectPr`); the final section with `w:pgNumType` is not in the fixture. In **both modes** the paragraph starts on page 1 and the next on page 2: **2 pages, no blank page** (Write showed 3 then, known since 4.4b; fixed in 4.5c). | 2 in mode 12, 2 in mode 15 |

### Pages around a page break (asked for Write's layout)

`pwsh tools/word-break-pages.ps1 -OutDir <folder> -Mode 15` (and `-Mode 12`) builds small documents with made-up text, opens each read-only and prints the page and the height of every paragraph. Write's page layout follows these rows (`PageBreakLayoutTests`, mode 15).

| Date | Word | Cases | What Word does | Pages |
| --- | --- | --- | --- | --- |
| 2026-11-30 | 16.0.20625 | A break at the end of a paragraph or alone in one, text behind it (`trail-next`, `alone-next`, `trail-next-before`, `trail-after`) | The paragraph mark stays with the break: **no empty line on the next page**. The next paragraph is at the top of the page, its space before kept (36 pt gives y 108 instead of 72); the space after of the break paragraph does not carry. | 2 |
| 2026-11-30 | 16.0.20625 | The break is the last thing of the document (`trail-last`, `alone-last`, `alone-only`) | **No second page.** With an empty paragraph behind it (`alone-empty`, the shape Write and Word make at the end) there is one. | 1, with the empty paragraph 2 |
| 2026-11-30 | 16.0.20625 | Two breaks; "page break before" behind a break (`two-alone`, `trail-twice`, `trail-pbb`, `alone-pbb`) | Each break starts one page; the paragraph with "page break before" adds no second one. | 3, 3, 2, 2 |
| 2026-11-30 | 16.0.20625 | A break in a paragraph that ends a section, and a continuous section behind it (`trail-sectnext`, `alone-sectnext`, `trail-sectcont`, `alone-sectcont`) | One new page: no blank page between the break and the section break. A continuous section starts on the new page. **In mode 12 the continuous cases have 1 page** (the break is not honoured there); Write follows mode 15. | 2 (mode 12, continuous: 1) |
| 2026-11-30 | 16.0.20625 | An empty paragraph that only ends a section, behind a break (`trail-then-sectmark`, `ab-sectmark`, `ab-sectmarkcont`, `first-sectmark`) | It **stays with the break on its page** (same height as the break paragraph). A paragraph with text, or an empty one in front of the section mark, goes to the next page as usual (`ab-sectmarktext`, `ab-empty-sectmark`, `ab-sectmarkcont-c`, `after-sect-alone`, `trail-trail-sectmark`). | 2; the others 3, 3, 2, 3, 3 |
| 2026-11-30 | 16.0.20625 | A break in the middle or at the start of a paragraph, and in front of a table (`middle`, `lead`, `trail-table`) | The text behind the break is at the top of the next page. | 2 |

Write against the rows of the table below (differences that remain, none from the break itself): Enter on the empty list item behind a break at the end of a list item ends the list in Write (as at a keyboard, 4.4a), `TypeParagraph` added another item; Enter in front of bold text gives Word an empty paragraph with a bold mark, Write's has none.

Text typed behind a line break takes the format of what follows, as in the rows below, where text (or a tab or another break) stands right behind it in the same link, content control or tracked change, or where the break ends the paragraph. Where something else follows (a link, a control, a tracked change, a field, a note reference, an object, a bookmark or comment mark, or the end of the container that holds the break), the text stays beside the break with the break's format, so that it never enters or leaves one of them by itself; Word was not asked about these places.

### Hyperlinks

| Date | Word | Case (fixtures) | XML shape Word leaves, and what Word reports | Pages |
| --- | --- | --- | --- | --- |
| 2026-11-30 | 16.0.20625 | `https` address on a selection, at a caret with a text, over bold and italic words (`link-https`, `link-caret-text`, `link-formatted-selection`) | `<w:hyperlink r:id="rId4" w:history="1">`, every run with `<w:rStyle w:val="Hyperlink"/>` beside its own `w:b` or `w:i`; relationship `Target="https://example.org/page" TargetMode="External"`. Style added to the file: character style, **id `Hyperlink`, name `Hyperlink`**, based on the default paragraph font, `uiPriority` 99, `unhideWhenUsed`, colour `467886` theme `hyperlink`, single underline. | 1 |
| 2026-11-30 | 16.0.20625 | Address with `#`: `page#section`, a query and `#`, two `#`, a trailing `#` (`link-hash`, `link-query-hash`, `link-two-hashes`, `link-trailing-hash`) | **One relationship target that holds the whole address, `#` included; no `w:anchor`.** Word reports the part before the first `#` as the address and the rest as the sub-address (`one#two` for two; empty for a trailing `#`, which stays in the target). | 1 |
| 2026-11-30 | 16.0.20625 | Address and sub-address given separately (`link-address-and-subaddress`) | Target without `#` plus `w:anchor="section"` on the same `w:hyperlink`. | 1 |
| 2026-11-30 | 16.0.20625 | A file whose target is `page` and whose anchor is `two`, opened and saved (`read-link-target-and-anchor`) | Kept: target plus `w:anchor`. | 1 |
| 2026-11-30 | 16.0.20625 | A file whose target is `page#one`, no anchor (`read-link-target-hash`) | Saved by Word as target `page` plus `w:anchor="one"`: **the combined target of a new link becomes the split shape after a reopen and save.** | 1 |
| 2026-11-30 | 16.0.20625 | A file whose target is `page#one` and whose anchor is `two` (`read-link-target-hash-and-anchor`) | **Word takes the target's fragment and drops the anchor**: reports `page` and `one`, saves target `page`, anchor `one`. Differs from design 1.8 ("target plus `#` plus anchor"), which holds only for a target without `#`. | 1 |
| 2026-11-30 | 16.0.20625 | `mailto:`, with and without `?subject=A%20question` (`link-mailto`, `link-mailto-subject`) | The address as the relationship target, unchanged. | 1 |
| 2026-11-30 | 16.0.20625 | A bookmark, also a hidden `_Ref` one on a heading (`link-bookmark`, `link-hidden-bookmark`) | `<w:hyperlink w:anchor="Target_1" w:history="1">` with **no `r:id`** and no relationship; the `Hyperlink` style as above. | 1 |
| 2026-11-30 | 16.0.20625 | Changing an existing link through the object model (`link-formatted-selection`, later steps) | A new text replaced the runs by one with the link style only (**the bold of the first character was lost**; design 1.5 keeps it, and the dialog was not tried). A new address with `#` rewrote the one target. Setting the address to empty and a sub-address did not clear the target: target kept (with its `#part`), `w:anchor` added. | 1 |
| 2026-11-30 | 16.0.20625 | A selection over two paragraphs (`link-two-paragraphs`) | Allowed: a `HYPERLINK` complex field over both paragraphs, no `w:hyperlink`, no relationship. Write refuses this (design 1.5). | 1 |
| 2026-11-30 | 16.0.20625 | Remove the link, `Hyperlink.Delete` (`link-remove`) | `w:hyperlink`, relationship and `rStyle` gone; the text and its direct formatting (bold) stay. | 1 |

### Typing and Enter at a link

A link is a field in Word's model, so there are two positions at each end: outside the field and inside it, at the edge of the shown text. `MoveRight`, `MoveLeft`, `HomeKey` and `EndKey` only ever stopped at the **outside** ones.

The same link can be saved as `w:hyperlink` or as a `HYPERLINK` complex field: in one of two full runs the first save of the `type-link-paragraph-start-*` cases (a link that begins the document) was a field with no relationship, in the other (the committed fixtures) `w:hyperlink`. A file from Word may hold either.

| Date | Word | Case (fixtures) | Where the typed `XY` lands | Pages |
| --- | --- | --- | --- | --- |
| 2026-11-30 | 16.0.20625 | At the start: mid-paragraph by position, `MoveRight` and `MoveLeft`; at the paragraph start by position and `HomeKey` (`type-link-start-set`, `-start-right`, `-start-left`, `type-link-paragraph-start-set`, `-homekey`) | **Before the link**, a run with no link style. As design 1.6. | 1 |
| 2026-11-30 | 16.0.20625 | At the end: mid-paragraph by position, `MoveRight`, `MoveLeft`; at the paragraph end by position and `EndKey` (`type-link-end-set`, `-end-right`, `-end-left`, `type-link-paragraph-end-set`, `-endkey`) | **Behind the link**, a run with no link style. As design 1.6. | 1 |
| 2026-11-30 | 16.0.20625 | Inside: in the middle, behind the first character, by position and `MoveRight` (`type-link-inside`, `-inside-first`, `-inside-right`) | Inside the link, with the link style. | 1 |
| 2026-11-30 | 16.0.20625 | Positions only automation reaches (`type-link-start-result`, `type-link-paragraph-start-result`, `type-link-end-result`, `type-link-paragraph-end-result`) | Start of the shown text: **inside** the link, with **no** link style. End of the shown text: behind the link. | 1 |
| 2026-11-30 | 16.0.20625 | Backspace behind a link, then typing (`type-link-backspace-end`); Backspace at the end of the shown text (`-backspace-end-result`) | Behind the link the first Backspace **selects the whole link**; typing then replaces its text and keeps link and style. At the inner end it deletes the last character and the typing goes behind the link. | 1 |
| 2026-11-30 | 16.0.20625 | Typing over a selection in the link: last word, first word, whole text, whole link (`type-link-delete-last`, `-select-first`, `-select-result`, `-select-all`) | The text stays in the link with the link style, also when the whole link was selected. | 1 |
| 2026-11-30 | 16.0.20625 | Typing over a selection that crosses the link's end or start (`type-link-select-over-end`, `-over-start`) | Word widens the selection to the **whole link**; the link is removed and the typed text is plain, outside any link. | 1 |
| 2026-11-30 | 16.0.20625 | Enter behind a link, mid-paragraph or at its end, or at the start of a paragraph that begins with one (`enter-link-end`, `-end-result`, `-paragraph-end`, `-paragraph-start`) | The link stays whole in one paragraph; text typed in the new paragraph is plain and outside it (at the paragraph start the empty paragraph comes before). | 1 |
| 2026-11-30 | 16.0.20625 | Enter inside a link (`enter-link-inside`) | **One link stays**: Word rewrites it as a `HYPERLINK` complex field over both paragraphs (the relationship goes). Write cuts a link in two today. | 1 |

### Replace

`Find.Execute` with `wdReplaceAll`, match case. A hit that was not replaced was searched again without a replacement and then replaced once through the selection.

| Date | Word | Case (fixtures) | Result | Pages |
| --- | --- | --- | --- | --- |
| 2026-11-30 | 16.0.20625 | Inside a link: middle, start, end, whole text (`replace-link-inside`, `-from-start`, `-to-end`, `-whole`) | Replaced; the new text is in the link with the link style. | 1 |
| 2026-11-30 | 16.0.20625 | The whole link text by nothing (`replace-link-whole-empty`) | An empty `<w:hyperlink r:id="..."/>` stays. | 1 |
| 2026-11-30 | 16.0.20625 | Across a link's end (long, short and one-character replacement), its start, or around the whole link (`replace-link-over-end`, `-long`, `-short`, `-over-start`, `-around`) | **Not replaced.** The search finds the hit (the selection widens to the whole link at the crossed edge), but replace all and replace once both do nothing. Design 2.5: follow Word, so Write does not replace such a hit. | 1 |
| 2026-11-30 | 16.0.20625 | Inside a content control, or its whole text (`replace-control-inside`, `-whole`) | Replaced; the new text stays in the control. | 1 |
| 2026-11-30 | 16.0.20625 | Across a control's end or start, or around it; rich text and plain text (`replace-control-over-end`, `-over-start`, `-around`, `replace-plain-control-over-end`, `-over-start`) | **Not replaced** (found, but replace all and replace once do nothing). Design 2.5: follow Word. | 1 |
| 2026-11-30 | 16.0.20625 | Mixed formatting: first character bold, first character plain, from a bold word into an italic one (`replace-mixed-bold-first`, `-plain-first`, `-inside-word`) | The whole new text takes the format of the **first replaced character** (longer and shorter than the hit). As design 2.5. | 1 |
| 2026-11-30 | 16.0.20625 | A hit that holds a whole bookmark or comment range (`replace-bookmark-inside`, `replace-comment-inside`) | Replaced, and Word **removes** the bookmark, or the comment (range and reference), that lay inside the hit. Design 2.5 keeps both: a difference to keep or change knowingly. | 1 |
| 2026-11-30 | 16.0.20625 | A hit that crosses a bookmark's start or its end (`replace-bookmark-over`, `-over-end`) | Replaced. The new text lands **outside** the bookmark (before its start, or behind its end), and the bookmark keeps the characters that were not in the hit. | 1 |
| 2026-11-30 | (Write) | The same hits in Write (`ReplaceTests.BookmarksAndCommentMarksSurvive`) | **Differs from Word, owner-approved (design 2.5):** a bookmark or comment wholly inside a hit is kept, empty, behind the new text (Word removes it). A range whose start or end the hit crosses is treated as in Word (new text outside it). Also not probed in Word: an empty tracked insertion left by a replace is removed, a replace across the edge of a tracked insertion is refused, a line break in the replacement text becomes a blank, and a hit in a content control whose lock forbids editing its content (`contentLocked`, `sdtContentLocked`) is found and not replaced. | - |

### The files Write saved (checked 2026-12-01)

```
$env:RAFFICA_WORD_CHECK_DIR = '<folder>'
dotnet test tests/Raffica.Write.Tests -c Release --filter-class "*WordCheckLinkFilesTests"
pwsh tools/word-open-check.ps1 (Get-ChildItem <folder> -Filter *.docx).FullName
pwsh tools/word-links.ps1 <folder>\*.docx
pwsh tools/word-field-results.ps1 (Get-ChildItem <folder> -Filter *.docx).FullName
```

`WordCheckLinkFilesTests` makes 102 files, every operation through the editor as the app calls it:

- **Links:** body, table cell, footnote, header, a heading and a bookmark as places, `#` and `mailto:` addresses, edited, removed, undone, undone and redone, pasted into other stories and into content controls.
- **Replace:** "Replace all" over body, table, footnote and endnote (a tab, a link, a bookmark), and empty replacements (a whole link, a bookmark, content controls inline and as a block: plain text, date, drop-down, combo box, rich text).
- **Page breaks:** every case of "Page and line breaks" that Write makes (`page-break-middle`, `-start`, `-end`, `-document-end`, `-heading-end`, `-heading-middle`, `-heading-start`, `-empty`, `-list-end`, `-list-middle`, `-list-start`, `-selection`, `-ribbon`), each alone, with typing behind the break and with Enter and typing; Backspace behind a break, after the first and after the second; for a paragraph that ends in an inline break, Enter behind the break, in front of it and at the start of the next paragraph (`trailing-break-enter-after`, `-before`, `-next`); the section split behind such a paragraph that showed a blank page in 4.4b (`break-trailing-page-break-split`, a file with no compatibility setting, which Word reads in mode 12); a page break in front of a new section.
- **Line breaks:** the four cases (`line-break-middle`, `-start`, `-end`, `-selection`), each alone, with typing and with Enter and more typing; in content controls a line break in rich text and multi-line plain text, inline and block (alone), and a page break in a rich text block.
- **Not made, because Write refuses them:** a page break in a table cell (`page-break-cell`, `page-break-cell-second-row`) and a line break in a one-line plain text control (`line-break-plain-control`). The cases of "Pages around a page break" are not saved files; `PageBreakLayoutTests` holds Write's layout to them.
- **`thesis-from-scratch.docx`**, made with editor commands only on a blank document (title page, contents, three chapters, a picture, a table, captions, cross-references, footnotes, a web and a heading link, page breaks, page numbers, one "Replace all").

Next to each file `<name>.expected.json` holds what Write reads from the saved file, and `word-links.ps1` opens the file in Word and compares: the page count of Write's layout; every paragraph of the body and the notes in order, empty ones too, with line, page and column breaks written out; every distinct header and footer text; every link (story, address, sub-address, text). **Not compared:** formatting, styles and numbering labels; section breaks (only through the page count); note marks, pictures and other objects; spaces and tabs at the ends of a paragraph; the numbers in headers and footers, empty header and footer paragraphs and which section shows which header or footer.

All rows: Word 16.0 (build 16.0.20625, German, Microsoft 365), Windows 11, driven by automation with repair off; a script check and Claude looking at pictures of pages, **not the owner's check**. Carlito and Caladea are not installed on this PC, so Word drew Calibri and Cambria.

| Check | Result |
| --- | --- |
| `word-open-check.ps1` on the 102 files | All open, exit 0. |
| `word-links.ps1` on the 102 files | No difference in page counts, paragraph texts with their breaks, header and footer texts or links, exit 0. Controls, each exit 1: a line break removed from a saved file (the paragraph differs), a page break removed (page count and paragraph differ), the inline page break removed from the split file (the paragraph differs), a header text changed in the file, and a wrong address in an `.expected.json` (4 differences). A file that is not there: exit 2. An earlier form of the script stripped the break characters, dropped empty paragraphs and compared no header text, so a lost line break passed it. |
| `word-field-results.ps1` on the 102 files | Exit 0, no DIFFERENT result. One expected difference: see the empty link below. |
| The generated thesis opened in the Native AOT app, edited there with real keys and clicks (a link through the card, a typed line break and page break) and saved with Ctrl+S | Opens with no repair, 6 pages as the app showed, 9 fields without a difference, the new link with its address, the line break on page 3 and the text behind the page break at the top of page 4. A thesis **typed from an empty document in the app was not made** (the PC's display was not usable any more when that step came). |
| `thesis-from-scratch.docx` | 5 pages in both, 8 fields without a difference. Word's PDF of the file as saved and after "Update table" and an update of the fields, looked at beside `write-layout-bench render`: the same pages, breaks, contents, captions, references, footnotes and page numbers (title and contents pages 1 and 2, the chapters from 1). Layout differences seen: a wider gap after a heading number and more room above a heading at the top of a page (both recorded for 4.5b), more room under the paragraph that holds the picture in Write (not investigated), and after Word's own update a small gap between the dot leader and the page numbers of the list. |
| A thesis typed by hand in the Native AOT app (2026-12-03, Windows PC, Claude with real mouse and key input and screenshots at the owner's request; `thesis-by-hand.docx`, not committed) | Made from an empty document: title, three headings numbered with "Number headings", a table of contents, a table with a caption, a cross-reference to it, a footnote, a web link made with the link card, a page break and the footer with PAGE and NUMPAGES; saved with Save as. Opens in Word 16.0 (German) with repair off, **2 pages in Word and in Write**, 28 paragraphs, 12 fields; none changed after "Update field" and after updating the table of contents; `word-field-results.ps1` finds no DIFFERENT result. A table caption made with the caret inside a cell once showed above the cell text with "Below" chosen; not reproduced in later tries, recorded as a possible limit. |

Findings, each seen in the files above or in a probe of the same day:

| Case | Word 16 | Write |
| --- | --- | --- |
| A link followed at once by a field (header text, then `PAGE`) | The link's range, as automation reports it, takes the page number with it (`the site1`); the XML Word saves again holds the link around its own text, as Write wrote it. | The generated file keeps a space between the two, so the script compares the link's own text. |
| Copied content (a link from the body or from a footnote) pasted inside an inline plain text, date, drop-down, combo box or rich text control | Opens with no repair and shows two controls with the link between them, also when both halves carry one `w:id`. | **Cuts the control in two** and puts the pasted content between the halves, as any paste of copied content has done since 4.3a (backlog). No link ends up inside a control that Word allows none in. |
| The same pasted into a block control of one paragraph (plain text, date, drop-down, combo box) | Opens; the control holds plain text. | Pastes the plain text and says that the link came in as text (since the end of the milestone; before, no note). A rich text block control keeps the link. |
| A whole link text replaced by nothing | Opens with an empty `w:hyperlink`, the shape Word's own replace leaves. "Update field" writes the address as the link's text, in a file Word made itself too. | Leaves the same shape (the expected difference of `replace-empty-link.docx`). |
| A content control emptied by a replace (inline and block: plain text, date, drop-down, combo box, rich text) | Opens with no repair; an empty control, no placeholder text; saved again by Word it stays empty (looked at for inline plain text, date and drop-down and block plain and rich text). | Leaves the empty control. |

## Checking a file from a script

On a Windows machine with Word, `pwsh tools/word-open-check.ps1 <files>` opens each file through Word's COM automation (read-only, repair off, on a temporary copy) and prints whether Word accepted it; the exit code is the number of files Word refused. It answers the repair-prompt question for any number of files at once and is how the cause of the first finding was bisected (`Docs/DECISIONS.md`, "one paragraph in a text, combo box, drop-down list or date control"). It does not look at the result, so the "looks as in Write" columns stay the owner's. `pwsh tools/word-object-counts.ps1 <file>` (4.5a) goes one step further for the files that have a `.facts.txt`: it compares the tables, notes and pictures Word reports with the model's (see the section above); `tools/word-page-numbers.ps1` does it for page numbers (4.4b), `tools/word-field-results.ps1` for field results (4.5b) and `tools/word-links.ps1` for links, paragraph texts with their breaks, header and footer texts and page counts (4.5c).

## In Word

Open the saved file. Record, per file and per save kind:

- Did Word show a repair prompt ("Word found unreadable content...")? **Any prompt is a finding**; record its exact text.
- Is the edited text where it should be, in the right paragraph, with the formatting of the paragraph it was typed in?
- Do the fields (page numbers, the table of contents, cross references) show a value, and does Update Field work?
- Do the content controls still exist as controls (click into one; in poi-60316 and poi-bug54849)?
- Do footnotes and endnotes still point to the right text, and is the text you edited in the right note?
- Do headers, footers, numbering, tables and pictures look as in the original?
- Does Word's "Review > Compare" (original against saved) show only the edits you made?

## Results

| Date | Word version and system | File | Save or Save as | Repair prompt (text) | Text and formatting | Fields | Content controls | Notes and findings |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 2026-11-21 | Word for Microsoft 365 (de), Windows 11 | thesis.docx | Save and Save as after the edits above | none reported | owner: no finding | fields not recorded | no content controls | The saved files open by script (`tools/word-open-check.ps1`). Backspace after a field was tried on a line after a table, where it does not apply. |
| 2026-11-21 | Word for Microsoft 365 (de), Windows 11 | poi-bug54849.docx | Save, then Save as | Ctrl+S: a repair prompt (unreadable content); Save as: the first file did not open at all, the second one opened with no prompt | not recorded | not recorded | not recorded | Cause: Enter inside a plain-text content control made a second paragraph; combo box, drop-down list and date controls fail the same way. Fixed (decision "one paragraph in a text, combo box, drop-down list or date control"); the owner checked a fresh save with the fixed build on 2026-11-21 and considers it done. Backspace at the start of a paragraph after a table or content control does not merge, by design (the owner reported it as not working). |
| 2026-11-21 | Word for Microsoft 365 (de), Windows 11 | poi-60316.docx | Save and Save as | none | looks completely different from Write | not recorded | not recorded | A known limit, not an editing bug: the left column is a group of text boxes, Write draws only the first text box of a group and lays floats out as boxes (decision "the layout library and the viewer (M4.2)", known limits). |
