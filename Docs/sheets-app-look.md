# Raffica Sheets: the look at the app

What the published (Native AOT) app shows and does on a real display: the sections Windows, Linux and macOS for milestone 5.2b, one section per system, "Editing (5.3c)" for milestone 5.3.3, and "Managing sheets (5.3.4)". Claude looked, with real keys, mouse and wheel, UI Automation and pictures of the app window only; no person was watching. The files were generated (a CSV of 1,000,000 rows, a workbook with 31 sheets, `rules.xlsx`, damaged files) or come from the test data, and every start had its own settings file.

## Windows

2026-12-25, commit `7b64e6f7`, and the places marked "fixed" again on the commits that fixed them. Windows PC (Core i5-9500T), one 1920 x 1080 display at 100 percent; the scaling of 125 and 150 percent and the screen reader on commit `c447cdfc`, the same day. English and German in the light theme, one German round in the dark theme.

The nine rows of `spikes/sheets/grid/CHECKLIST.md`:

| # | Look | Result |
|---|---|---|
| 1 | Sharp text at 100 percent | Yes; every grid line is one pixel wide. |
| 2, 3 | Sharp text at 125 and 150 percent | Yes at both; every grid line is one device pixel wide. Looked at with the display set to each: cells, frozen lines, colour rules, a range by dragging, navigator, key tips, a CSV with its fix bar, German in the dark theme, 800 points wide. A window that was open while the display went from 100 to 150 percent and back drew itself right both times (125 percent: only started at it). **Difference:** the lowest pixel of the letters g and p is missing in the labels of the ribbon, as on Linux. |
| 4 | Frozen row and column stay | Yes: wheel, sideways wheel, dragged thumb, Ctrl+End. |
| 5 | Text runs over empty cells and stops at the next value | Yes. |
| 6 | Merged cells are one box | Yes, 3 x 1 and 3 x 3 cells. |
| 7 | The colour rules of `rules.xlsx` | Yes: deny red, any amber, 0 grey. |
| 8 | Scrolling with wheel and thumb, no torn frame | Every picture taken during a drag is a whole frame. The scaling does not change the times, and Sheets misses display steps as often as Raffica Write (below). No person has said whether it looks smooth. |
| 9 | Ctrl+End, Ctrl+Home | Yes; Ctrl+Home goes to the first cell behind the frozen ones. Sort and filter do not exist yet. |

The app:

| Item | Result |
|---|---|
| CSV of 1,000,000 rows | The first rows and the fix bar stand while the bar says "Still reading."; after the read it says "2 of 17 columns have a type, 14 are text.". The working set of the process was 1,004 MiB after the read (one reading). **Difference:** a text file starts later than a workbook: 374 ms with a CSV of 50,000 rows against 275 ms with a small workbook (medians of ten runs taken in turn, other programs running). |
| Start | File opens it. Recent files with date and folder, pin, the More menu and the filter work. |
| Several documents | Chips, Ctrl+Tab, Ctrl+Shift+Tab, Ctrl+W and a file handed over by a second start work; dragging a chip shows where it will land. |
| Fix bar | Separator, decimal mark and column type change the cells and change them back; the counts are said ("Column O: 33,333 values converted, 16,667 left as text."). A German file is read as Windows-1252 with semicolons and a decimal comma. The encoding is shown and cannot be chosen, as specified. **Differences:** the three lists in the Data tab of the ribbon have no visible label, only their value, and are empty boxes when they are off; with an English UI on a German system the bar writes `33,333` and the status bar `1.735`. The bar takes a second line in a narrow window. **Difference:** columns of a text file have the default width, so a date column can show `########`, and this version cannot widen it (column widths are milestone 5.6). |
| Sheet tabs and navigator | 31 sheets scroll; Ctrl+Page Up and Page Down; the navigator lists sheets, names, tables and hidden ones and goes to each. |
| Name box | An address, a range on another sheet and a name are found; a wrong entry gets a red sentence and Esc goes back to the cells. **Difference:** a place far behind the used cells (`XFD1048576`) is accepted, but the view ends 50 rows and 20 columns behind the used cells, so the selected cell is not seen. |
| Content box, status bar | The formula of the cell; average, count, least, greatest and sum of a range. |
| Links | A click selects, Ctrl+click shows the card with the address (closed with Cancel and Esc, never opened), a link inside the workbook goes to its cell. |
| Selection | Range by dragging, also beyond the edge of the view, whole column, row and sheet by the headers. **Fixed:** the header of a column that holds a merged cell selected all columns of the merge; it takes that column alone now, as Excel does ([sheets-excel-check.md](sheets-excel-check.md), "Headers beside merged cells"). **Fixed, found while looking at that again:** Shift+Right on whole columns went to the last row of the sheet; the rows stay where they are now. Tests: `PointerTests`, `GridKeysTests.AddingToWholeColumnsAndRowsScrollsOnlyAcrossThem`. |
| Zoom | Tried: Ctrl+wheel to 200 and to 10 percent, the keys to 125, 100 and 90 percent, and the menu opened. The range goes to 400 percent, which was not tried. |
| Keyboard | F6 and Shift+F6 go round navigator, cells, status bar and side index; the Alt key tips reach every tab and list. |
| Command search (Alt+Q) | **Fixed:** after a chosen command, and after a card it opened, the keyboard stayed in the search field, so the arrow keys did nothing in the cells. It is back in the cells now; Go to cell, the navigator and the lists still take it themselves. **Fixed too, found in the review:** the same with a file opened from the search while Start shows; the cells get the keyboard now, and a cancelled file dialog leaves it on Start. Tests: `LinkTests`, section "the command search". **Difference:** after a choice in a list of the Data tab the keyboard stays on the list, whether a click, the key tips or the search opened it; in Raffica Write a choice gives it back to the page. |
| Damaged and missing file | A card names the file and says why; Esc closes it and the other documents stay. **Difference:** when a missing and a damaged file arrive together, two cards follow each other. |
| Window sizes | 800 pixels wide, maximized and back: nothing is cut off, the ribbon becomes compact. |
| German, dark | No English left in the app's own texts; the names of the scroll bar buttons ("Line up") come from Avalonia in English. The sheet stays white in the dark theme. |
| Screen reader names | Chips, sheet tabs, name box, formula bar, figures and zoom have a name and a state. The cells are one element, and a live region holds the active cell (read through UI Automation, for example "O8, empty"). **Difference:** the two slider buttons of a scroll bar have no name. |
| Narrator (Windows 11, build 26300) | Read from its own list of what it said. **Fixed:** it said nothing when the active cell moved, and nothing of the message in the status bar when a place was refused; the cause and the fix are in [DECISIONS.md](DECISIONS.md), "Raffica: live regions that Narrator hears". Now it says the cell with its value ("B6, Short"), a range with its size ("B2 to D3, 2 rows, 3 columns"), the sheet after Ctrl+Page Down, each stop of F6, the navigator with its rows, the name box with its instruction and "There is no such place in this workbook.". **Difference:** the results of the command search are not said while typing. NVDA and JAWS were not run. |

The figures below are the record of 2026-12-25. Milestone 5.2.3 measured again in the night to 2026-12-27 (commit 00ee38b2): first rows of the CSV of 1,000,000 rows 302 ms after the start, and 261 MiB of private memory with it open (the 1,004 MiB above are a working set, so the two do not compare). The scroll run with 95.9 ms was not seen again in 20 runs; load from other programs is the best lead for it, not proven ([DECISIONS.md](DECISIONS.md), "Raffica Sheets: speed and memory budgets (M5.2c)").

Start with the CSV of 1,000,000 rows, process start to the first rows, ten runs of `--measure-startup`: 394.9, 413.0, 401.8, 414.0, 423.2, 467.9, 432.6, 430.6, 429.2 and 477.6 ms, **median 426 ms** (recorded, not judged; other programs used 6 to 62 percent of the processor).

Scrolling, `--measure-scroll`, 99th percentile of the time between two frames, four runs a file: 31.6 to 31.9 ms with the CSV of 1,000,000 rows; 31.5, 32.0, 34.5 and 95.9 ms with a workbook of 1,000,000 formulas. In the run with 95.9 ms the longest gap was 311 ms; its cause was not found, and it did not come back in later runs. On the same day Raffica Write measured 31.3 to 32.0 ms and Raffica PDF 32.4 to 33.7 ms on this PC (three runs each), so the figure is not special to Sheets.

Where the time goes was measured with an instrumented copy of the app that is not in the repository (two runs a file). Building a frame took 0.6 to 0.9 ms and painting it 1.5 to 1.9 ms (medians). In the 259 gaps over 25 ms both together took 2.4 ms (median) and more than 8 ms in six. So most long gaps are a display step of 17 ms that was missed outside these two; what misses it was not looked for.

By display scaling, two runs each on commit `c447cdfc` (99th percentile, longest gap in ms):

| Scaling | CSV of 1,000,000 rows | Workbook of 1,000,000 formulas |
|---|---|---|
| 100 percent | 34.5, 36.1 and 34.8, 43.5 | 34.5, 39.7 and 34.2, 38.8 |
| 125 percent | 34.6, 42.8 and 34.3, 35.8 | 34.1, 46.7 and 34.1, 35.8 |
| 150 percent | 35.3, 41.3 and 34.7, 42.0 | 33.0, 38.9 and 33.0, 48.6 |

How often a step is missed, counted by a changed copy of the measurement at 100 percent (two runs of 600 frames a file, gaps over 25 ms): 52 and 50 with the CSV, 66 and 69 with the workbook, 69 and 59 with the thesis in Raffica Write. They are spread over the whole run. The longest gap was 48.8 ms in Sheets and 96.5 ms in Write; the usual one is 16.4 ms.

## Linux

2026-12-25, GitHub-hosted Ubuntu 24.04 with X11 (`xvfb`, `openbox`), at 100, 125 and 150 percent (`AVALONIA_GLOBAL_SCALE_FACTOR`). Runs 51787900131 (commit `035dbc1c`), 51789461247 (`0485d118` with the first fix below) and 51792074837 (`a494453a`). Real keys, mouse and wheel through `xdotool`, names and focus read through AT-SPI, pictures of the app window; Claude read the pictures, many of them reduced on one sheet and the ones for text and lines enlarged. The scaling is proven by the size of the window: 1280 x 860 points are 1280 x 860, 1600 x 1075 and 1920 x 1290 pixels (without the black frame of 9 points that all Raffica apps show on this system without a compositor).

| # | Look | Result |
|---|---|---|
| 1, 2, 3 | Sharp text at 100, 125 and 150 percent | Yes at all three; every grid line is one device pixel wide. |
| 4 | Frozen row and column stay | Yes: wheel, sideways wheel, dragged thumb, Ctrl+End. |
| 5 | Text runs over empty cells and stops at the next value | Yes. |
| 6 | Merged cells are one box | Yes, 3 x 1 and 3 x 3 cells. |
| 7 | The colour rules of `rules.xlsx` | Yes: deny red, any amber, 0 grey. |
| 8 | Scrolling with wheel and thumb, no torn frame | Every picture taken during a drag is a whole frame. **Open:** whether it looks smooth; there is no real display. |
| 9 | Ctrl+End, Ctrl+Home | Yes. Sort and filter do not exist yet. |

| Item | Result |
|---|---|
| CSV of 1,000,000 rows | The first rows stand while the bar says "Still reading."; Ctrl+End goes to row 1,000,001. The process held 1,063 MiB after the read. |
| Start | Recent files, pin, the More menu, the filter and the way back work. |
| Several documents | Three files given at the start; chips, Ctrl+Tab, Ctrl+Shift+Tab, dragging a chip, Ctrl+W up to Start. A second start hands its file over and ends with 0. |
| Fix bar | Separator, decimal mark and column type change the cells, and the counts are said, as on Windows. |
| Sheet tabs, navigator, name box, links | As on Windows. The link card has the keyboard on Cancel; Esc gives it back to the cells. The link was never opened. |
| Selection, zoom | Drag, scrolling beyond the edge, headers (the two fixes of the section Windows to headers and whole columns were not looked at again here); Ctrl+wheel to 200 and 10 percent, the keys and the menu. |
| Keyboard, command search | F6, Shift+F6 and the Alt key tips; after a command, or a card that one opened, the keyboard is in the cells. **Difference:** the result list of the search has the font of the system and not that of the app (shared by all Raffica apps). |
| Damaged, missing and several files | One card with the reason; the other documents stay. |
| German, dark, 800 pixels wide | Nothing is cut off except this: **Difference:** at 100 percent the lowest pixel of the letters g and p is missing in the labels of the ribbon ("Einstellungen"). The label has a line height of 14 (`RibbonButton`), so it is the same in every app. |
| Not looked at | Wayland, a real desktop, a graphics card, a screen reader. |

## macOS

2026-12-25, GitHub-hosted macOS 15.8.3 on Apple silicon (`macos-15`) and Intel (`macos-15-intel`), in the same three runs, and Intel in two more (51793832893 and 51795373858) for the late picture below. The display was 1920 x 1080 with a backing scale of 1.0; the machines offer no other scale, and macOS has no 125 or 150 percent. Real keys, mouse and wheel through `CGEvent`, names, focus and menus read through the accessibility interface, pictures of the app window and, for the menus, of the menu bar; Claude read them as on Linux. Both machines gave the same results except for the times.

| # | Look | Result |
|---|---|---|
| 1 | Sharp text | Yes at a backing scale of 1. **Open:** a scale of 2, as Mac displays have it. |
| 2, 3 | 125 and 150 percent | Do not exist on macOS. |
| 4 | Frozen row and column stay | Yes: wheel, sideways wheel, dragged thumb, Command+End. |
| 5 | Text runs over empty cells and stops at the next value | Yes. |
| 6 | Merged cells are one box | Yes, 3 x 1 and 3 x 3 cells. |
| 7 | The colour rules of `rules.xlsx` | Yes: deny red, any amber, 0 grey. |
| 8 | Scrolling with wheel and thumb, no torn frame | Every picture taken during a drag is a whole frame. **Open:** whether it looks smooth, and a real touch pad. |
| 9 | Command+End, Command+Home | Yes. Sort and filter do not exist yet. |

| Item | Result |
|---|---|
| Application menu | **Fixed:** it had only "About Avalonia" of the framework, and About, Settings and Open were missing: Avalonia reads this menu once, before the app had made it. It shows About Raffica Sheets and Settings now, and Open while no window is there. Test: `SheetsMacMenuTests.TheMenuOfTheApplicationIsThereAfterInitialize`. **Differences:** Raffica Write and Raffica PDF still have the same fault; Services, Hide, Show All and Quit come from Avalonia, in English also in the German app, and Hide Others has Option+Command+Q. |
| File, Edit, Data, View, Window | Complete in English and German with their shortcuts. What cannot be used is grey, the chosen separator, decimal mark and column type have a dot, Import bar and Navigator a check mark. While a card is open, Open and Close tab are grey. |
| Each shortcut acts once | Command with plus, minus, 0, A, W, O and comma and Control+Page Down: one press, one step; the same for the menu lines tried (Zoom in, Navigator, Separator). Command+A in the name box selects its text and not the cells. **Difference:** on the Intel machine the first shortcut with Command after a start showed its effect only after 1.5 to more than 4 seconds (the longest while `sample` watched the app). The app was waiting in macOS, which fills the Services menu at that moment; in the same runs a key without Command and one turn of the wheel were seen within 0.8 seconds. **Difference:** Control+Tab does nothing in any Raffica app, because macOS keeps the key. |
| Closing | Command+W closes a document, on the last one Start stands, and one more closes the window. The app stays in the menu bar with Open (About and Settings are grey until a window is there), and a second start with a file makes a new window. Command+Q ends it with 0. |
| Chinese and Japanese text | **Fixed:** it was drawn as empty boxes unless another font had been loaded before: macOS answers with PingFang, whose bytes Skia does not read. The installed font itself is used now, also in Raffica Write. Tests: `FontCatalogTests.AnInstalledFontWhoseBytesSkiaRefusesIsDrawnFromTheInstalledFont` and `ACharacterTheSystemHasAFontForHasAFace`. |
| CSV of 1,000,000 rows | The first rows stand while the bar says "Still reading.". The process held 1,211 and 1,335 MiB (Apple silicon, two runs) and 1,536 MiB (Intel) after the read. |
| Start, documents, fix bar, sheets, navigator, name box, links, selection, zoom, F6, error cards | As on Linux; Command takes the place of Ctrl. |
| Command search (Shift+Command+K) | The keyboard is in the cells after a command and after a card. **Difference:** the font of the result list, as on Linux. |
| German, dark, 800 points wide | As on Linux, with the same **Difference** in the labels of the ribbon. |
| Not looked at | A real Mac, a file opened from Finder, VoiceOver, a signed bundle: the bare program was started. |

## Editing (5.3c)

2026-12-31, the branch of milestone 5.3.3. A script pressed real keys and moved the real mouse in the published app; **Claude read the pictures** of its window, and no person was watching. What a script alone checked (cells read back from the app or from a saved file, hashes, times) is marked "by script". The saved files in Excel and the answers of Excel are in [sheets-excel-check.md](sheets-excel-check.md), "Files the app saved (5.3c)" and "The clipboard (5.3c)".

**What was fixed, and what was seen again afterwards** (the app at 13d3f5ae was the first one looked at):

| Fixed | Commit | Seen again in the app after the fix |
|---|---|---|
| The text of the formula bar stood too high | b793eeb4 | Not recorded; the test `FormulaBarTests.TheContentStandsAtTheHeightOfTheName` |
| Where Enter goes after Shift+Tab and Shift+Enter | d4bf239c | Not recorded; the test `TypingTests.TheWayWithTabEndsWhereExcelEndsIt`, whose answers come from real keys in Excel |
| An open entry in other letters than its cell (Linux, macOS) | 10f8d796 | Not recorded, though the later hosted runs had the fix; the test `TypingTests.TheEntryHasTheLettersOfTheCell` |
| Only values between two Sheets on macOS | c219f341 | Yes, by script: the cells read back from the saved file on hosted Apple silicon (run 53021351114) |
| A file replaced without a question on Linux | 3498b74f | Yes, by script and in the pictures on hosted Ubuntu (run 53024152300) |

The fixes after the final review of the milestone (known values while one scrolls, closing during a recovery copy, the note of a save that was given up) were tested and not looked at in the app.

### Editing on Windows

The same PC, 1920 x 1080 at 100 percent, a German Windows and keyboard.

| Item | Result |
|---|---|
| Typing in the cell and in the formula bar | Yes: texts, umlauts, numbers with a decimal comma, dates and times by their keys, formulas with cells pointed at by keys and mouse, F2, F4, an entry of several lines. **Fixed:** the text of the formula bar stood a few pixels too high (`FormulaBarTests.TheContentStandsAtTheHeightOfTheName`). **Fixed:** Enter after Shift+Tab and Shift+Enter went to other cells than in Excel. The formula bar has one line, so of a longer entry it shows the line with the caret. |
| Fill handle, moving and copying with the mouse | Yes: a series, the border dragged with a dashed outline, Ctrl held for a copy with moved references. |
| Insert, hide, undo, redo | Yes. A row at the top of a workbook with 510,225 formulas takes 5 to 6 seconds; the status bar says "Working" meanwhile, and the window answers all the time (longest wait 17 ms, by script). Undo shows the old cells after 0.4 s and calculates afterwards ("Calculating"). |
| Copying | The dashed outline, cut and paste. By script, a CSV of 1,000,000 rows, 8 columns: 100,000 rows are on the clipboard after 0.2 s and 500,000 after 1.1 s, and the window never waits longer than 26 ms. Above a limit the status bar says that other programs get only the text, or that the cells can be pasted only here. |
| Refusals | In red in the status bar; the entry stays open. |
| Calculation | "Calculating"; with calculation by hand waiting results are grey and "Calculate" calculates them by a click or F9. A function that is missing gets a mark in the corner of the cell and "2 cells not up to date", which goes to the next one by a click; a save says it again. |
| Save, Save as, close | A new workbook, saving over a file, a CSV saved as a workbook, and the close question with Cancel and Don't save (the file is the same afterwards, by script). |
| After a kill | The offer at the next start; Restore opens the copy as an unsaved document, and saving it removes the copy. |
| German, dark | Everything above that was seen there is in German: import bar, save dialog, close question, offer, refusals. |
| High contrast (`--high-contrast`, over light and dark) | Outlines, marks, refusal and close question can be read. **Difference:** 800 pixels wide, a long German refusal ends in an ellipsis. |
| Narrator | Read from its own list of what it said. An entry: "P1, ab. Q1, empty", with a formula "Q1, 2, formula. P2, empty"; a refusal: its whole sentence; a missing function: "P2, #NAME?, formula. This function is not in Sheets yet.", and after a save "1 cell uses functions Sheets cannot calculate and keeps its last value."; F6 reaches "1 cell not up to date, button" with what it does; undo and redo say the cell. **Differences:** the sentence on a missing function comes twice, once with the cell; nothing is said when "Calculate" appears, nor when F9 is done; a copy is not said. |
| Small things | **Differences:** a tooltip under a resting pointer stays open while one types. In Excel Ctrl and plus insert cells, in Sheets they zoom, on purpose. |
| Not looked at | 125 and 150 percent on Windows: the display scale of the PC was not to be changed, and the app has no switch for it (Linux below has both a light and a dark round at 150 percent). |

### Editing on Linux

GitHub-hosted Ubuntu 24.04 with X11 (`xvfb`, `openbox`), runs 53017638958, 53021351114, 53023088176 and 53024152300 of a temporary branch.

| Item | Result |
|---|---|
| Typing, keys, fill handle, refusal, undo, marks, "3 cells not up to date", CSV in German and dark, high contrast | As on Windows. **Fixed:** an open entry had other letters than its cell, because the font of the cell is not installed there (`TypingTests.TheEntryHasTheLettersOfTheCell`; the same on macOS). **Difference:** a font with serifs that is not installed, Cambria too, is shown without them while one types, and with them (Caladea) as soon as the entry ends. Where Cambria is installed the entry has Cambria and the cell Caladea, which is as wide. `Ö` arrived as `ö`: the tool that presses the keys (`xdotool`) does that, not the app. |
| 150 percent (`AVALONIA_GLOBAL_SCALE_FACTOR`) | Light in English and dark in German: entry, outline and marks are sharp and in their place. |
| Clipboard | See the table in sheets-excel-check.md. **Difference:** copied cells are gone when Sheets ends, unless the desktop has a clipboard manager. |
| Save dialogs (GTK) | Workbooks, templates and add-ins, each with its own kind of file. **Fixed, it lost a file:** a name typed without extension (`exists`) replaced `exists.xlsx` without a question, because the dialog asks first and gets its extension afterwards. Now the save is refused with the reason and the dialog comes again; with the extension the dialog asks, and nothing is replaced before the answer (`SaveFlowTests.TheDialogOfLinuxIsGivenNoExtensionToAddAfterItsQuestion`, and the hash of the file by script). |
| Close and quit question, kill and restore | As on Windows; the restored document was not saved. |
| Not looked at | Wayland, the dialogs of a desktop portal (the same fix applies there by the source of Avalonia), IME, a screen reader. |

### Editing on macOS

GitHub-hosted macOS 15 on Apple silicon and Intel, the runs 53017638958 and 53021351114, and Apple silicon in 53023088176. Of the first run the pictures of the Intel machine were not read, of the second a part of them.

| Item | Result |
|---|---|
| Typing, keys, refusal, undo, marks, high contrast, German and dark | As on Linux, with Command. The mouse was not tried for filling and moving. |
| Menu bar | Edit and Data have the new commands, grey while an entry is open; Undo works from the menu. |
| Clipboard | **Fixed:** between two Sheets only values arrived (see sheets-excel-check.md). Copied formulas can be pasted after the first Sheets has ended. Seen on Apple silicon; on Intel the formats have their content, and the paste itself was not reached by the script. |
| Save dialogs | macOS asks before it replaces a file, also when the name was typed without extension. **Difference:** the dialog for an add-in proposes `add.xlam.xlam`, because macOS knows no type for add-ins. |
| Close question, Command+Q with Cancel and Don't save, kill and restore | Yes; the restored document was not saved. |
| Not looked at | A real Mac, a backing scale of 2, IME, VoiceOver. |

### Left for the owner

1. An input method (Chinese or Japanese) in a cell and in the formula bar, on each system: the candidate window has to stand at the caret, and Enter must take the word, not the entry.
2. The Intel Mac: typing, the fill handle and moving cells with the touch pad, copying between two windows of Sheets and to Numbers or Excel.
3. The Linux laptop on its own desktop (Wayland): typing, a paste after Sheets was closed, and Save as over a file that exists, with and without the extension.
4. Windows at 125 and 150 percent: an open entry stands exactly on its cell, and the fill handle can be caught.
5. VoiceOver on macOS and Orca on Linux: what they say when an entry opens, ends or is refused, and at "Calculate" and a copy. Only Narrator was heard.

## Managing sheets (5.3.4)

2027-01-02, commit `842ca2ae`, and the place marked "fixed" again with its fix (`a867eafc`). The published (Native AOT) app on the Windows PC (Core i5-9500T), one 1920 x 1080 display at 100 percent, light theme in English, a round in the dark theme, and one in high contrast in German. Keys and mouse came from a script; Claude read the pictures of the window, and no person was watching. The files were a small workbook made by Excel (a hidden sheet, a chart, a name, formulas between the sheets), a CSV, a new workbook, one with 16 sheets, and `formulas-50k.xlsx`. What Excel says about the saved files is in [sheets-excel-check.md](sheets-excel-check.md), "Files the app saved (5.3.4)".

| Item | Result |
|---|---|
| New sheet | "+" puts it behind the sheet on screen, also before a hidden one, and Shift+F11 in front. It is shown at once and takes a formula that reads another sheet. Undo and redo of both. An open entry ends first. |
| Rename | A double click on the tab and F2 open the box with the name selected; Enter takes it, Esc does not. A name that is taken or has a character like `/` keeps the box open, with the reason in red in the status bar. The box stays open while another program is used, and a name copied there can be pasted. A formula on another sheet has the new name afterwards, and the old one after undo. |
| Menu of a tab | Opens with the right button, Shift+F10 and the Menu key, and upwards in a maximized window. What is not possible is grey. Esc gives the keyboard back. **Difference:** the first entry has a focus ring after a right click too. |
| Move | By menu, by the ribbon, and by dragging to the front, between others and behind the last one, with a line where the sheet will land. Esc gives a drag up. Undo and redo. |
| Delete | By menu and ribbon, without a question. The sheet to the right is shown, else the one to the left. A formula that read the sheet shows `#REF!`; undo brings back the sheet and the values, also after a save. With one visible sheet left the command is off, with the reason as its tooltip. |
| Save | Save, undo, save again, redo. An undo back to what was saved makes the file clean, and closing asks nothing. |
| Dark theme, high contrast, German | Tabs, box, menu, drop line, refusal, tooltip and close question can be read. |
| 16 sheets in a window 1,000 points wide | The tabs scroll, "+" stays at the right end, and the box for a name of 31 characters stays inside the row. **Fixed:** the last tab was cut at the edge after it got a longer name (`SheetTabRenameTests.ATabThatGetsALongerNameIsWhollyInView`). |
| CSV, new workbook | Both take new sheets. The CSV was not saved afterwards. |
| `formulas-50k.xlsx` | While a change runs the status bar says "Working", and the commands for cells and sheets and "+" are grey. Shift+F11 then says that the last change is not finished; an undo pressed meanwhile runs after it. It takes long: deleting `Rules`, which 500,218 formulas read, took about 21 s, `Lookup` (200,011 formulas) about 8 s, each with the calculation, and renaming `Rules` about 23 s (processor time of the app, one reading each). |

**What a user may stumble over:**
- **A sheet whose cells are the categories of a chart on another sheet cannot be deleted,** which an ordinary column chart is enough for. The message is "Something in this workbook names the sheet and cannot follow the change." and does not name the chart.
- The saved file opens on the sheet that was on screen at the last change of the sheets, not on the one that was on screen at the save.

**Not checked:** a person's look, a screen reader, an input method in the box, 125 and 150 percent, touch and pen, and all of it on Linux and macOS, where only the headless tests run.
