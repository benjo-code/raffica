# Raffica Sheets: the look at the app

What the published (Native AOT) app of milestone 5.2b shows and does on a real display, one section per system. Claude looked, with real keys, mouse and wheel, UI Automation and pictures of the app window only; no person was watching. The files were generated (a CSV of 1,000,000 rows, a workbook with 31 sheets, `rules.xlsx`, damaged files) or come from the test data, and every start had its own settings file.

## Windows

2026-12-25, commit `7b64e6f7`, and the places marked "fixed" again on the commits that fixed them. Windows PC (Core i5-9500T), one 1920 x 1080 display at 100 percent. English and German in the light theme, one German round in the dark theme.

The nine rows of `spikes/sheets/grid/CHECKLIST.md`:

| # | Look | Result |
|---|---|---|
| 1 | Sharp text at 100 percent | Yes; every grid line is one pixel wide. |
| 2, 3 | Sharp text at 125 and 150 percent | **Open.** They need another display setting of the PC, which was not changed. |
| 4 | Frozen row and column stay | Yes: wheel, sideways wheel, dragged thumb, Ctrl+End. |
| 5 | Text runs over empty cells and stops at the next value | Yes. |
| 6 | Merged cells are one box | Yes, 3 x 1 and 3 x 3 cells. |
| 7 | The colour rules of `rules.xlsx` | Yes: deny red, any amber, 0 grey. |
| 8 | Scrolling with wheel and thumb, no torn frame | Every picture taken during a drag is a whole frame. Whether it looks smooth is for a person to say; for the times see below. |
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
| Screen reader names | Chips, sheet tabs, name box, formula bar, figures and zoom have a name and a state. The cells are one element, and a live region holds the active cell (read through UI Automation, for example "O8, empty"). **Difference:** the two slider buttons of a scroll bar have no name. No screen reader was run. |

Start with the CSV of 1,000,000 rows, process start to the first rows, ten runs of `--measure-startup`: 394.9, 413.0, 401.8, 414.0, 423.2, 467.9, 432.6, 430.6, 429.2 and 477.6 ms, **median 426 ms** (recorded, not judged; other programs used 6 to 62 percent of the processor).

Scrolling, `--measure-scroll`, 99th percentile of the time between two frames, four runs a file: 31.6 to 31.9 ms with the CSV of 1,000,000 rows; 31.5, 32.0, 34.5 and 95.9 ms with a workbook of 1,000,000 formulas. In the run with 95.9 ms the longest gap was 311 ms; its cause was not found, and it did not come back in later runs. On the same day Raffica Write measured 31.3 to 32.0 ms and Raffica PDF 32.4 to 33.7 ms on this PC (three runs each), so the figure is not special to Sheets.

Where the time goes was measured with an instrumented copy of the app that is not in the repository (two runs a file). Building a frame took 0.6 to 0.9 ms and painting it 1.5 to 1.9 ms (medians). In the 259 gaps over 25 ms both together took 2.4 ms (median) and more than 8 ms in six. So most long gaps are a display step of 17 ms that was missed outside these two; what misses it was not looked for.
