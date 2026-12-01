# Raffica Write 4.5c: hyperlinks, find and replace, line and page breaks (design)

Status: approved by the owner on 2026-11-30 (builder check done: its four questions are settled in goals 1.8, 1.9, 2.3 and 2.6). Milestone 4.5.3 of `Docs/roadmap.json`. The subproject spec is `Docs/superpowers/specs/2026-11-13-raffica-write-design.md` (section 6, "Long-document tools", "Keys" and "External relationships"); this document settles how 4.5c builds what that spec decided.

Items marked **(call)** are decisions of the author of this document, not of the owner. The owner decided on 2026-11-30 that the milestone also covers **Shift+Enter (line break) and Ctrl+Enter (page break)** (a scope change: neither does anything today), and left the way of building to the author, to be checked by reading this document.

## Intent

4.5c closes the long-document tools: after it a thesis can be written in Write from scratch, with links and search, and opens in Word with working fields. The ground truth stays that of 4.3 to 4.5b: what Write writes, Word opens without repair, the incremental layout equals a full layout, and Word is the rule where behaviour could differ.

## What exists today (checked 2026-11-29 and 2026-11-30)

- **Links:** `Hyperlink` (relationship id, anchor, inlines) round-trips. No address is in the model, nothing creates an external relationship, and the save guard (`DocxFile.StructureKept`, `IsRelationshipToCreated`) refuses a new one; the recovery copy goes through the same guard. A click on a link only places the caret. `ExternalLink.TryParse` in Core accepts only `http`, `https` and `mailto`; the confirmation (`LinkCard`, `SystemLauncher`) lives in `Raffica.Pdf`. The blank document has a `Hyperlink` character style that nothing applies. Tables of contents already write anchor links.
- **Editing around links:** Enter and paste cut a link in two; formatting does not. Typing at the end of a link (and at a paragraph start that begins with one) joins the link, which Word does not do. A pasted external link stays only in the same document and part, else it becomes text.
- **Search keys:** Alt+Q is built (AltGr excluded). On macOS ⌘K is still Write's command search. The list of keys macOS reserves is internal to `Raffica.Pdf`; Write's tests hold copies.
- **Find:** nothing exists in Write. `SearchOptions(MatchCase, WholeWord)` is in Core; Core's `TextMatcher` normalizes and collapses text and is made for PDF pages.
- **Fields over several paragraphs:** only a table of contents is recognized as one (`TocRanges`); in the later paragraphs of any other such field (a bibliography of Word or of a citation manager, an index) the result looks like plain text.
- **Undo:** `EditHistory` records a step with one `BlockChange`; a result with more is not recorded and the history is then dropped. The session and the layout already apply several changes of one result.
- **Breaks:** Shift+Enter and Ctrl+Enter are unbound (pinned by `EditingKeysTests`). The model and the layout know `w:br` line, page and column breaks from files. A known layout difference (4.4b): a split after a paragraph that ends in a page break shows an extra blank page in Write and none in Word. "Page break before" exists as a paragraph switch.

## What the user gets (goals)

### 1. Hyperlinks

1. **Ctrl+K (⌘K on macOS)** opens the link card. With the caret in a link it edits that link; with a selection it links the selected text; else it inserts new text.
   ```
   Link
   Text to show:  [ Raffica on GitHub                 ]
   Link to:       (•) Web or e-mail   ( ) Place in this document
   Address:       [ https://github.com/…              ]
                          [ Insert ]  [ Remove link ]  [ Cancel ]
   ```
2. **Addresses (call):** only what `ExternalLink.TryParse` accepts. `www.` gets `https://` and a bare mail address gets `mailto:` before the check; anything else refused is said in the card (`ValidationHint`), nothing is repaired silently.
3. **Places in the document (call):** headings and bookmarks. A heading gets a hidden `_Ref` bookmark as a cross-reference does; the link is a `w:anchor` link.
4. **Look:** a new link takes the character style named `Hyperlink`, found by name (the 4.5b rule for built-in styles) and added when the file lacks it. Removing a link keeps the text and takes that style off it.
5. **Text:** an unchanged "Text to show" wraps the selected content and keeps its formatting; a changed one replaces it with the formatting of its first character. A link stays inside one paragraph: a selection over several, one that cuts a field, another link or a tracked-change boundary, or one in a table of contents is refused with a reason **(call)**.
6. **Typing at the edges** of a link goes outside it and does not take the link style, as in Word **(call: a change of today's behaviour; probe Word first)**. Typing inside stays inside.
7. **Following (call):** Ctrl+click (⌘click on macOS) follows a link; a plain click places the caret. An address asks first with the card that shows it in full and arms after a delay, moved out of `Raffica.Pdf` into a shared project and used by both apps; a place in the document scrolls there and sets the caret. The entries of a table of contents follow the same way. The command "Open link" does it from the keyboard. The hand cursor shows only while the key is held over a link; a pointer move without the key reads nothing.
8. **Files from elsewhere:** a link whose address Write does not open (a file path, another scheme, a missing relationship) is kept byte for byte; following it shows a note, and the card shows its address and lets the user replace it or remove the link. An existing relationship is never rewritten: a changed address gets a new one; an unused one stays in the file. **A link with both a relationship and an anchor (call; probe Word's shape first):** the address is the target plus `#` plus the anchor, and exactly that combined string is gated, shown and opened; it is never taken for a place in the document. Only an anchor without a relationship is one. Changing the destination replaces both values, and a new address with `#` is written the way Word writes it.
9. **Paste (call):** a link pasted into the same part keeps its relationship, as today. Into another story of the same document it gets a new relationship there, but only for an address Write opens; any other link becomes text, with a note. So the save never writes a new relationship with a target the gate refuses (a copied header part still repeats its existing ones). Into another document a link becomes text, as today (backlog).
10. Links can be made in every story that can be edited. Commands: Insert or edit link, Open link, Remove link, on the Insert tab, in the command search and the macOS menu.

### 2. Find and replace

1. **A bar above the page** (never the notification slot the fields bar uses):
   ```
   [ Find: methode        ]  3 of 17   [↑] [↓]   [ ] Match case  [ ] Whole words   [×]
   [ Replace: Methode     ]  [ Replace ] [ Replace all ]
   ```
   Keys **(call)**: Ctrl+F find, Ctrl+H with the replace row; on macOS ⌘F and ⌥⌘F. Enter and Shift+Enter in the find box, F3 and Shift+F3 (⌘G and ⇧⌘G) go to the next and previous hit; Esc closes, gives the page the focus and leaves the current hit selected. The bar starts with the selected text when it is within one paragraph.
2. **What is searched (call):** the visible text (tracked deletions and hidden text are not in it) of the body, tables, content controls, footnotes and endnotes, in reading order of the body with the notes after it. **Not** headers, footers and comments (backlog); the bar says so when nothing is found. The writing view draws no notes, so it searches the body only and says so.
3. **Matching (call):** exact characters within one paragraph; "Match case" off compares ignoring case without a culture; "Whole words" uses the editor's word rule (`TextBoundaries`). No normalizing, no wildcards, no special codes for tabs or breaks (backlog). **Footnote and endnote marks, pictures and placeholders are never matched, no hit spans them, and they end a word** ("Methode" followed by note 1 is the word "Methode", and a search for "1" never finds the mark), so a replace cannot delete one. What is searched and where a hit lies never depend on how far the layout has got.
4. **Display:** every hit on a visible page is marked, the current one stronger; the count updates after edits, debounced. Hits are drawn over the page, never into it (not in print or export).
5. **Replace:** the new text takes the formatting of the first replaced character and stays in the link or content control that holds the whole hit (probe Word for hits across such a boundary and follow it). Bookmarks and comment marks inside a hit are kept. "Replace" replaces the current hit and goes to the next.
6. **What is never replaced:** text in a field result, whether the field lies in one paragraph or over several (a table of contents, a bibliography, an index; **(call)** the cross-paragraph walk is extended from tables of contents to every field). Such hits are found and shown; replacing them is refused, and "Replace all" reports it: "17 replaced, 2 not replaced (inside fields or tables of contents)". Fields refresh from the new text as after any edit. Inserting, editing and removing a link and inserting a page break are refused there too; ordinary typing inside a field over several paragraphs that is not a table of contents stays as today (recorded limit, backlog) **(call)**.
7. **"Replace all" is one undo step.** One Ctrl+Z puts every place back.
8. Replace is disabled while a save runs, in a document that cannot be edited, and for an empty search. An empty replacement deletes.

### 3. Line and page breaks

1. **Shift+Enter** puts a line break at the caret (replacing a selection). In a plain-text content control that takes no break it does nothing and says why.
2. **Ctrl+Enter (⌘Return on macOS)** and the command "Insert page break" start a new page. The XML shape, the caret and the style of what follows are **the ones Word makes**, read from Word before the code is written. Refused with a reason in a table cell, header, footer, note, single-paragraph control and table of contents (Word splits a table there; Write does not, call).
3. The known extra blank page (above) is fixed wherever the breaks Write makes, and the next Enter, can reach it: page count equal to Word on the check files.
4. The writing view keeps showing breaks as it does today.

### 4. The macOS search key

**⇧⌘K** on macOS **(call)**: ⌘K becomes the link key, and the search stays next to it. The list of reserved macOS keys moves to a shared project and both catalogs and the search keys are audited against it. Windows and Linux keep Alt+Q; the PDF app keeps Ctrl+K and ⌘K.

## Non-goals and anti-goals

- No automatic links while typing, no hover preview, no context menu, no following of cross-references or `HYPERLINK` fields by click, no editing of `HYPERLINK` fields, no links on pictures, no links kept on paste between documents, no screen-tip text editing.
- No regular expressions, wildcards, formatting search, find in all open documents or search of headers, footers and comments.
- No column break command, no visible break marks, no header text from nothing, no symbol dialog, no indent settings, no bibliography.
- Anti-goals: an address opened without the card; anything fetched; a replace that changes a field result or a table of contents; a save that changes an existing relationship; an address or searched text in a log or exception message; a find bar that makes typing slow.

## Constraints that bind

Everything of `CLAUDE.md` for Write. In particular: shared code moves and is not copied (the link card, the launcher, the reserved keys; a shared find bar only if it fits without a second behaviour); strings in English and German ("Sie"), LF; an own Lucide icon and a disabled reason per command; cards through `CardFooter` and registered in both card test lists; no key with Ctrl plus Alt; every mutating editor path goes through the table-of-contents guard, raises, attributes and has its oracle and snapshot-cache cases; nothing exists before first use and the Home band's width hint is unchanged; the model stays the only vocabulary. The new link card needs its first box focused, which `DialogHost` overrides today (backlog "small problems found in the 4.5b app check"): fix it there.

## Approaches considered

**Where a new link's address lives.**
- **A. A store of link targets in the model, per part, like the picture store (chosen).** The save writes an external relationship for every id a link uses, undo never touches the store, and the guard learns to accept exactly the new hyperlink relationships the save wrote. Costs a change to the guard.
- B. A relationship added to the opened package when the link is made. Undo and the unchanged-parts rule would have to follow it. Rejected.
- C. A `HYPERLINK` field, which needs no relationship. Write treats a field result as one unit, so the link text could not be edited. Rejected.

**Undo of "Replace all".**
- **A. A new history step that holds every changed block (chosen):** memory only for what changed, any mix of cells and stories.
- B. One block change from the first to the last hit: no new kind, but it copies up to the whole body (about 7 MB a step on the thesis) and cannot cross stories. Rejected.
- C. One step per hit. Rejected.

**Where find and replace lives.** A bar above the page (chosen: keeps the page width, familiar from the PDF app and browsers); a pane with a hit list (more context, takes width and competes for the right slot); a card (hides the text, rejected).

**Mac search key.** ⇧⌘K (chosen); ⌘/ is hard to type on a German layout; ⇧⌘P is wanted by printing.

## Speed

Measured like 4.5a and 4.5b on the generated thesis and judged on all three machines: showing the first hit after the search text changed, going to a hit on a far page, "Replace all" of a frequent word (hundreds of hits), and inserting a link. Each gets a fixed limit from the first measurement (budget times 1.25), with 100 ms named as the aim and claimed only when met. Typing stays within 16 ms with the find bar open and hits recounting. The search never blocks typing in either box.

## Left to the builder

Class and file names, the shared project's choice, the form of the new history step, how relationship ids are allocated per part and how they are written, how the hits are cached and refreshed, whether a many-change result lays out change by change or starts the layout over (measure both if needed), the icons and the ribbon group's place and letters, metric names.

## Acceptance (as proposed for the roadmap)

1. After every link, replace and break command, and its undo and redo, the incremental layout equals a full layout, the recovery cache equals a full write and the saved file read again gives the same model (tests).
2. The save accepts exactly the new link relationships it wrote and still refuses every other change of a relationship part (tests).
3. An address opens only after the card and only if the gate accepts it (tests).
4. Word opens the files made by the link, replace and break commands without repair, with the same links, text and page count (script check, recorded).
5. A thesis made in Write from scratch (title page, contents, chapters, a figure, a table, captions, cross-references, footnotes, links, page breaks, page numbers) opens in Word with working fields (owner, recorded).
6. The measured commands are within their limits and typing within 16 ms with the find bar open (three machines).
7. A look at the Native AOT app on Windows, the Linux laptop and the Intel Mac: the link card, Ctrl or ⌘ click, the find bar and its marks, the breaks, ⇧⌘K (owner).
