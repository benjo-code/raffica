# Raffica Sheets: the look at the app

What the published (Native AOT) app of milestone 5.2b shows and does on a real display, one section per system. Claude looked, with real keys, mouse and wheel, UI Automation and pictures of the app window only; no person was watching. The files were generated (a CSV of 1,000,000 rows, a workbook with 31 sheets, `rules.xlsx`, damaged files) or come from the test data, and every start had its own settings file.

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
