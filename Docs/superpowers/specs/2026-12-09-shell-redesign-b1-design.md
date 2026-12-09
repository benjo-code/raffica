# Raffica Office – Shell redesign B1 "Register, refined"

**Status:** draft for owner approval, 2026-12-09 · **Subproject:** 2 – Design system and shell · **Milestones:** 1.3.1 to 1.3.4

This spec turns the chosen design direction B1 into the shell that Raffica Write and Raffica PDF run in, and that Sheets and Slides will run in later. It amends the design system spec of 2026-11-03 (`2026-11-03-design-system-shell-design.md`, "the D spec"): section 1 below names what it replaces and what stays.

Calls marked *(author's call)* were made while writing this spec, not by the owner; the owner can overturn them on review.

**Visual reference:** the Claude Design canvas "Raffica design directions", https://claude.ai/artifact/5iYMczEqurKnsgkdhSnFNh, version `1796807139-241f`, the ten boards whose names start with "B1 ·". The other boards (Today, A, B, C) are the history of the choice. **Sources in the repo:** `Docs/design/direction-b1/` holds the rendered board pages (open one in a browser; the fonts come from Google Fonts). **Precedence:** this spec wins over the boards. For what it does not state (icon shapes, proportions of Start and panes, example content), the boards are the reference.

## 1. Relation to the D spec

**Replaced** (B1 wins): D spec sections 4.1 (colour), 4.2 (type), 4.3 (geometry, except the spacing scale and hit targets), 5 (app frame, except the notification bar and the settings dialog) and appendix A sections 1.1, 2.2 and 4.1 (neutral tokens, their contrast, type scale). The anti-goal "uppercase condensed labels" stays: B1's index face is condensed but always in sentence case.

**Kept unchanged:** section 4.4 (field codes, F6, compact mode, search as an accelerator, the status bar cells never reflow), 4.5 (the field-code sequence), 6 (implementation constraints; this spec adds to the fonts and the primary button), 7 (localization), 8 (platform notes), 9 (measurement method and the rule that limits are never loosened to pass), the app inks, review violet, danger and warning of appendix A 1.2, and every keyboard path.

**Decisions entry:** milestone 1.3.1 records "Design direction: B1 "Register, refined"" in `Docs/DECISIONS.md`. It supersedes the look of "Design direction: D "Formular Neutral"" and keeps its structure (ribbon with named groups, neutral chrome, one ink per app, review violet, red only for destructive actions).

## 2. The owner's decisions (2026-12-09)

1. **Direction:** B1 after its second round, with the **neutral title bar** ("Spine label"); the full-colour title bar of B is not built.
2. **Spine label: the word.** The app is named in a word (Write, Sheets, PDF, Slides), not in its monogram. The label has **one fixed width in every app**, set by the widest word, so Save, Undo, Redo and the first document chip never move between apps.
3. **Small index type:** every label in the index face below 13.5 px is weight 600 (the Avalonia test of round 2: weight 500 merges the dot of the i at 12.5 and 13 px on Windows and Linux). Amended 2026-12-09 by the reading of milestone 1.3.1: 600 merges the dot too at 12.5 px at 150 % and at 15 px at 125 % (Skia on Windows), so the small index styles are 13 / 600 and the command tabs 16 (owner's decision).
4. **Icon:** the monogram stays the app icon. **16 and 24 px are drawn by hand** (no streaks, larger letters, horizontal edges on the pixel grid); 32 px and up stay as they are.
5. **Start** shows only the spine label in its title bar; the name beside it is gone (the window title of the system keeps "Raffica Write").
6. **Group names** stay in the secondary text colour, never the primary, so 13 / 600 does not outweigh the commands.

## 3. Intent

Raffica is a binder. The **board** is the frame; what you work with lies on it as a **sheet**; a sheet's sections are **index tabs**. Four rules carry the direction:

1. **One sheet, one tab shape.** A sheet has a 1 px edge and a 3 px radius. Its sections are index tabs with a clipped corner: on top for commands, at the side for panes, at the bottom for sheets of a workbook. Nothing else gets that shape.
2. **The app is named once.** The spine label carries the brand ink, the streaks of the app icon and the app's name. The rest of the chrome is neutral. Ink returns only for what is current, selected or the primary action.
3. **Two voices.** Source Sans 3 says commands and content. Barlow Semi Condensed, already shipped for field codes, says structure and coordinates: tab and group names, page numbers, counters, cell references, dates.
4. **Edges before shadows.** Sheets get an edge, not a blur. Only the document page and popups cast a shadow.

## 4. Design language

### 4.1 Colour

**Neutrals** are warm greys. In light the board is the darkest surface and fields are the brightest; in dark the order of the layers stays, fields become wells and edges are lit.

| Token | Light | Dark | Used for |
|---|---|---|---|
| board | #E5E2DC | #151412 | Title bar, work area around the page, side index, gaps between sheets |
| board hover | #D8D4CC | #24221F | Hover on the board (title-bar buttons, chips, side tabs) |
| sheet | #FCFBF9 | #272521 | Band, panes, status bar, current index tab, current chip, dialogs, menus |
| field | #FFFFFF | #1B1A17 | Inputs, the search field, the file list of Start |
| fill | #F1EEE8 | #32302B | Toggle groups, the ground of segmented choices |
| sheet hover | #EBE8E1 | #36342E | Hover on a sheet (buttons, rows, tiles) |
| rule | #DDD9D0 | #3B3933 | Rules inside a sheet (group separators, list rows) |
| sheet edge | #C8C3B8 | #4A4740 | The 1 px edge of a sheet and of a tab joined to it |
| control edge | #847F75 | #918C82 | The 1 px edge of inputs, dropdowns, the search field |
| text | #1D1B18 | #EFECE6 | All text that is not secondary |
| text 2 | #57534C | #B7B2A8 | Group names, counters, hints, status items, placeholders |
| text disabled | #9E9D9B | #7B7974 | Disabled text (42 % text on sheet) |

The light control edge is #847F75, not the board's #8A857B: a control on the board (the search field) needs 3:1 against the board, and #8A857B has 2.84 (*author's call*, appendix A).

**App inks** are the shipped tokens and do not change: Write #1D4F91, Sheets #1E6B47, PDF #5E1A3E, Slides #A3420F (light); #8DB4EE, #7CCBA2, #E5A4C5, #F0A374 (dark).

- **Brand ink** (new token per app): the light ink, the same in both themes. It fills the spine label and the primary button, and it is the colour of the app icon.
- **Accent** (the existing `Ink.*` tokens): the brand ink in light, its light partner in dark. It marks what is current or selected: the current tab's text, the on state of a toggle, the selected row, the focus ring, field codes.
- **Tints** are mixed from the accent and the sheet: tint 9 % light / 12 % dark (selected row, on state of a tile), tint 2 16 % / 22 % (text selection, pressed). `ShellTheme` computes them from the active app's accent, as it does for the focus ring today.
- **Primary button:** brand ink fill with #FFFFFF text in light and #F7F7F5 text in dark; in dark it gets a 1 px edge mixed 62 % accent into brand, so it does not look like a sweet on the dark sheet. This replaces D's dark neutral primary button.
- **Review** stays violet (#7B2FBE, dark #B48CF0), **danger** red (#B21F2D, dark #FF6F66), **warning** amber (#8A6A00, dark #D9A93A). None of them is an app ink.
- **The page is white in both themes.** Only the chrome follows the theme. Write's paper is always white today; the PDF app's page-appearance setting (`AppSettings.PageAppearance`, default Light; `FollowTheme` gives the dark ground of `PageThemeColors`) stays as it is.

### 4.2 Type

| Style | Face, size / weight | Used for |
|---|---|---|
| Text 16 / 600 | Source Sans 3 | View headings (Start: New, Files) |
| Text 14 / 600 | Source Sans 3 | Pane titles, names in lists, the current chip, primary buttons |
| Text 14 / 400 | Source Sans 3 | Commands, rows, fields: the base |
| Text 12.5 / 400 | Source Sans 3 | Tile labels, hints under a name |
| Index 16 / 500 · 600 | Barlow Semi Condensed | Command tabs (600 for the current tab) |
| Index 14 / 500 · 600 | Barlow Semi Condensed | Sheet tabs and side tabs (rotated) |
| Index 13.5 / 500 | Barlow Semi Condensed | Status bar, page numbers, figures in lists |
| Index 13 / 600 | Barlow Semi Condensed | Group names, counters, column heads, times, key tips |
| Spine 18 / 700 italic | Barlow Semi Condensed, as outlines | The word in the spine label |
| Document | Caladea, Carlito | Unchanged |

- **Two weights per face** in the chrome: Source Sans 3 400 and 600, Barlow Semi Condensed 500 and 600. Weight 700 italic exists only as the four spine words.
- **Below 13.5 px the index face is always 600** (owner's decision 3). Milestone 1.3.1 read a headless specimen (Skia, light and dark) on Windows and Linux at 100 to 200 % and on macOS at 1x and 2x: every style of this table keeps the dot of the i apart from its stem, except **14 / 600 on macOS at 1x**, where it merges (the current side tab; no app shows side tabs before their milestone, which must choose another size or weight first). A real Linux display and the owner's machines at their own scaling are still open.
- Figures are tabular everywhere in the chrome.
- Tab and group names are one pixel larger in the index face than they would be in the text face; the eight German tab names of Write take 370 px against 356 px in the text face at 14 px.
- No uppercase, no monospace in the chrome (D spec, kept).

### 4.3 Geometry

- **Radius 3** for sheets and controls; **radius 0** for rows and cells; **a clipped corner of 10 px** (top right on top tabs, the matching corner on side and bottom tabs) for index tabs only. The clipped corner is a path, not a radius.
- **4 px grid.** Controls 28 high, list rows 28, cells 24, sheets 6 apart, pane inset 12.
- **Sizes at 100 %:**

| Part | Size |
|---|---|
| Title bar | 36 |
| Spine label | 92 wide (set by Sheets: 49 px for the word at 18 / 700 italic, plus streaks and padding) |
| Tab row | 32 |
| Band | 92 = 8 + 28 + 4 + 28 + 22 for the group name, plus the edge |
| Chrome above the document | 166 (D: 36 + 32 + 82 + rule = 151 without the gaps) |
| Side index, each side | 28 |
| Pane, left and right | 232 and 300 |
| Status bar | 26 |
| Gap between sheets | 6 |

### 4.4 Icons

- **Lucide stays the line base:** 1.5 px stroke, 18 px in rows, 24 px on tiles, one icon per command (`CommandIconTests` stays).
- **A tint plane only at tile size,** and only on icons of an object (page, note, table, mark, file): about twenty tile icons get a second path filled with 20 % of the accent.
- **App icons:** from 32 px up the masters in `Docs/design/icons/brand` are unchanged. **16 and 24 px are drawn per size** on the pixel grid: no streaks; cap height 10 px in the 22 px square at 24 px and 8 px at 16 px; cap line, x-height, baseline and bars on whole pixels; the master's slant is kept, so only the slanted sides of the stems carry grey pixels. The drawings are code: `tools/icons-small.cs` holds the outlines and renders them byte for byte the same on every run (its `--check` runs in CI, as `gen-linebreak.cs` does); the `.ico` of each app and the 16 and 24 px Linux PNGs take them, and the other entries of the `.ico` stay byte-identical. The macOS `.icns` keeps being made from the master (its 16 px entry is out of scope). `Sl` can still read as `SI` at 16 px (open, as the icon README notes).

## 5. The frame

One frame for every app. An app changes the ink, the tabs, the band and what lies on the board; it never changes where things are. From the top:

1. **Title bar, 36, on the board.** From the left: the **spine label** (92 px, brand ink, three streaks in the accent of dark, the word in 18 / 700 italic, set from the left; a button that opens Start; the only place brand ink fills a surface), **quick access** (Save, Undo, Redo; fixed, so they do not leave with a tab; a 1 px rule after them), the **document chips**, the **command search** (a field, so it looks like one; Alt+Q in Write, Ctrl+K in PDF, as today), the window buttons. On macOS the system buttons stay on the left and the spine label follows them.
2. **Document chips.** The current chip lies on the board as a small sheet (sheet fill, sheet edge, 600 weight); others are text on the board. A dot marks unsaved changes (the close button replaces it on hover); "+" opens a new document; a list at the end holds what does not fit. Chips shrink to 120 px before they go into the list; the current chip never leaves. Drag to reorder.
3. **Tab row, 32.** Command tabs are index tabs in the index face (16 / 500, current 600 in the accent), the current one joined to the band. **File** is a tab like the others, set in the accent, and opens Start. A chevron at the end of the row hides the band ("tabs only"); a click on a tab then shows the band over the document.
4. **Band, 92, a sheet.** Two rows of controls and the group name. The group name sits **on the left** under its group in the index face (13 / 600, text 2). A **corner arrow** after the group name opens the pane or card that holds the rest of the group, where the app has one. Rules between groups run the full height. One field style. Overflow, compact mode and field codes keep their logic.
5. **Side index, 28 per side.** Named tabs, rotated, on the side where their pane opens (index 14 / 500, current 600). One pane per side; the current tab closes it. A closed side keeps its tabs; a side with no pane has no index.
6. **Pane, a sheet** (232 left, 300 right): a header (name, count, close), flush rows of 28, and a footer for the commands of the selection. Rows: rest, hover (sheet hover), selected (tint with the accent text, no ink edge).
7. **Board and page.** The board shows through between the sheets. The page is the one thing with a shadow and is white in both themes.
8. **Status bar, 26, a sheet.** Every item is a button: page, words, language, view, zoom (Write); page field, size, marks, fit, zoom (PDF). Figures in the index face (13.5 / 500). Items keep their places (D 4.4).
9. **Notification bar, settings dialog, cards:** as today, in the new tokens; card footers keep `CardFooter`.
10. **Start** replaces the start view. Title bar: the spine label, the search field, the window buttons (no name beside the label). Left, on the board: **Open** (Ctrl+O), **Locations** (Documents, Desktop, Downloads), **Folders of recent files** (with counts), Settings and About at the bottom. Right, on a sheet: **New** (Blank document with Ctrl+N, then templates when they exist) and **Files**: pinned and recent in one table (name, folder, last opened, pin) with a filter field. There is no separate "New document" button: Start offers a new document once. *(author's call)* Templates other than Blank need DOCX files in both languages; Start ships with Blank alone and shows the template tiles only once templates exist.

**Behaviour:**
- **Narrow windows.** Home of Write must fit a 1280 px window with both side indexes; below that the band scrolls with chevrons and then falls back to the compact row, as `RibbonView` does today. The width hint of Home is pinned again against the new metrics.
- **Keyboard.** Field codes, F6 between panes and the command search stay as they are. Focus is a 2 px ring in the accent. The side tabs, chips and status items are reachable by keyboard and have automation names.
- **German.** Tab and group names in the index face; the German layout test runs on the new frame.

## 6. What changes in the apps

- **Write:** the comment actions Reply and Resolve become quiet buttons in text colour with a small icon (not links); the outline keeps move, promote and demote; the formatting, comments, changes and sections panes move behind the right side index. The New document command and Start meet in one place (Start's Blank tile, Ctrl+N).
- **PDF:** pages, bookmarks and marks behind the left and right side indexes; the page field in the status bar; the dark primary button follows 4.1.
- **Sheets and Slides:** the B1 Sheets boards (formula bar, headers in the index face, selection in the accent, sheet tabs as index tabs at the bottom, sum and count in the status bar) are the reference for their specs; nothing is built for them here.

## 7. Implementation constraints

- **Tokens** stay in `Tokens.axaml` (light, dark) and `Tokens.HighContrast.axaml`, one key set (`TokenParityTests`). Existing keys keep their meaning where B1 has the same role (`Surface.Desk` = board, `Surface.Band` = sheet, `State.Hover` = sheet hover, `Rule`, `Border.Control`, `Text.*`, `Ink.*`); new keys: `Surface.Fill`, `Surface.DeskHover`, `Edge.Sheet`, `Brand.<App>`, `Text.OnBrand` (#FFFFFF / #F7F7F5: `Text.OnInk` stays the text on an accent fill, which is dark in the dark theme), and the tint brushes. **`Surface.Page` becomes `Surface.Field`**: its D role (the brightest surface: the title bar, inputs, lists) splits into board (the title bar) and field (inputs, lists, the Start file table); every use is reviewed and moved to one of them. `Selection.Field` (the selected text of a field, white on grey) gives way to tint 2 under normal text. Every new key is classified in the contrast policy and pinned in `TokenValuesTests`. A key whose role B1 drops is removed with its uses, not left with a B1 value. **About 25 files look a token up by string from code** (overlays, badges, cards, bars): a renamed or removed key fails at run time, not at build, so every rename is searched for as a string too.
- **Tints and brand at run time.** `ShellTheme` resolves the active app's ink into `Raffica.Brush.Ink` and the focus ring today; it also resolves `Raffica.Brush.Brand`, the two tints (mixed from the accent and the sheet by one pure function that the contrast tests call too) and the primary button's hover and dark edge.
- **Fonts:** Source Sans 3 Regular and SemiBold replace Public Sans (three files). Barlow Semi Condensed Medium joins the shipped SemiBold. Static files from pinned upstream sources with SHA-256 in `SOURCES.md` and the licence in `third-party/` and `licenses.json`; Avalonia does not apply a variable font's weight axis (see `SOURCES.md`). The spine words are **outlines** (four path geometries made from Barlow Semi Condensed Bold Italic at design time), not a fifth font file. The size each face adds is reported; the size budgets are not loosened (D 9.4). The Carlito files stay where they are: `Raffica.Write.Layout` embeds them from the shell's folder. The About notices of both apps name the faces (`AboutCardTests`), so the notice text changes with them.
- **No hex in component styles** (`NoHexInComponentStylesTests`); the clipped tab is a shared geometry, not a copy per control.
- **Start cost:** nothing of the side indexes, chips list or Start's file table is built before first use beyond what the first frame shows; the Home band hint (`RibbonTabDefinition.FullWidthAtLeast`, `WriteRibbon.HomeFullWidthAtLeast` 2500, pinned in `RibbonStartupTests`, `FindCommandTests` and `ObjectRibbonTests`) stays at or below the real band in English and German and is lowered with it if a face makes the band narrower; `--measure-startup` is compared before and after each milestone.
- **What is new behaviour, not a restyle:** quick access in the title bar (Save, Undo and Redo live only in Home's first groups today), the File tab (there is none; file commands are Home's first group), drag to reorder document chips (no drag code exists), corner arrows (no dialog launcher exists), side indexes (one pane per side with no tabs), status items as buttons (plain text cells today) and a Blank tile on Start (neither app shows one). Each is built with its keyboard path and automation name.
- **High contrast** keeps the system-colour set; the brand fill of the spine label and the primary button use the system highlight there.
- **Accessibility:** every new control has an automation name; the spine label's name is "<App name>: start page"; rotated side tabs expose their name unrotated.

## 8. Measurement

The frame milestones are judged by the existing limits: cold and warm start, input latency and memory of the gallery (`s_galleryBudgets`), the start and typing cases of Write (`s_writeBudgets`) and the PDF cases (`s_pdfBudgets`), and the size budgets of all three, on the owner's machines through `measure.yml` (Windows PC, Linux laptop on mains, Intel Mac) after each merge to `dev`. A limit that the redesign misses is a finding for the owner, never a loosened limit.

## 9. Milestones

| Id | Title | Goal |
|---|---|---|
| 1.3.1 | Tokens, type and the small icons | The shell has the B1 tokens (light, dark, high contrast), Source Sans 3 and Barlow Semi Condensed 500 and 600 with the type scale, the control metrics (controls and rows 28), the brand ink and the primary button, and both apps run in them with their present layout (the frame sizes change with their parts in 1.3.2 and 1.3.3). The 16 and 24 px app icons are the drawn ones. The contrast test, the German layout test and the size check pass. |
| 1.3.2 | Title bar, index tabs and band | The spine label, quick access, document chips, search field, the clipped command tabs with File and the tabs-only chevron, and the band as a sheet with group names on the left and corner arrows, in Write and PDF. Field codes, compact mode and overflow unchanged; Home hint re-pinned. |
| 1.3.3 | Side index, panes and status bar | The side indexes with rotated tabs on both sides, panes as sheets with header, rows and footer, the status bar of buttons, Write's quiet comment actions, in Write and PDF. F6 and every pane keep their keyboard paths. |
| 1.3.4 | Start and release check | The new Start in Write and PDF, the look checked on the three machines in both themes and languages and at 125 % and 150 %, `measure.yml` within the limits, the gallery updated, ready for a release. |

Each milestone gets its own plan when it starts. Its tasks and criteria are in the roadmap.

## 10. Risks and open points

- **Barlow 500 at 13.5 to 15 px** held at 100 % on Windows and off screen on Linux; 125 %, 150 %, macOS and a real Linux display are checked in 1.3.1 before the scale is used everywhere.
- **Size:** Source Sans 3 statics are larger than the Public Sans instances; if a size limit is hit, the first lever is subsetting the UI faces to Latin, not a loosened limit.
- **Width:** tabs and group names in the index face, the 92 px band and the 28 px side indexes change the widths that `GermanLayoutTests`, `LabelFit`, `BadgeFit` and `RibbonStartupTests` pin. Each milestone runs them and fixes labels, not the tests.
- **Rotated text** in Avalonia (side tabs) needs a check of hit testing, focus ring and automation bounds.
- **Wayland** title bars: as in the D spec, section 8.

## Appendix A – Contrast of the B1 tokens

WCAG 2.x ratios of the values in 4.1, computed from the token values (light / dark). Thresholds: 4.5 for text, 3 for UI parts. The milestone's `ContrastTests` are the proof; this table is the design check.

| Pairing | Light | Dark |
|---|---|---|
| Text on sheet / board / field / fill / sheet hover | 16.61 / 13.29 / 17.18 / 14.84 / 14.04 | 12.97 / 15.61 / 14.76 / 11.18 / 10.55 |
| Text 2 on sheet / board / field / fill / sheet hover | 7.39 / 5.91 / 7.64 / 6.60 / 6.25 | 7.25 / 8.72 / 8.24 / 6.24 / 5.89 |
| Text on board hover | 11.63 | 13.46 |
| Control edge on sheet / board / field | 3.85 / 3.08 / 3.98 | 4.57 / 5.50 / 5.20 |
| White on brand (Write, Sheets, PDF, Slides) | 8.14, 6.46, 12.40, 6.28 | 7.59, 6.03, 11.56, 5.86 (#F7F7F5) |
| Streaks on brand (spine label) | 3.84, 3.36, 6.17, 3.05 | same |
| Primary edge on dark sheet | | 4.55, 5.28, 4.10, 5.00 |
| Review violet on sheet / board | 6.79 / 5.43 | 5.79 / 6.97 |
| Danger on sheet / board | 6.49 / 5.19 | 5.62 / 6.77 |
| Warning icon on sheet / board | 4.90 / 3.92 | 7.06 / 8.49 |

The accent of each app on the sheet and the board, text and accent on the tints (selected rows, on states): all pass 4.5 in both themes; the lowest is the Slides accent on the light board, 4.86 (the focus ring needs 3). The milestone's contrast policy lists them per app.
