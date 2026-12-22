# Grid spike: the look on a real display

Run the Native AOT build: `sheets-grid artifacts/spikes/sheets/firewall-1m.csv` (and `rules.xlsx`), then go through the list. The Windows PC column was done on 2026-12-21 on the owner's PC (HP ProDesk 600 G5 Mini, Intel Core i5-9500T, one 1920 × 1080 display at 100 %, 96 DPI; an earlier version of this file named it "Ryzen 7 7800X3D", which was wrong) by `look.ps1`: real input (`SetCursorPos`, `mouse_event`, `SendKeys`) into the AOT app of commit `a4463bb7`, pictures of its window (`BitBlt` with `CAPTUREBLT`) in `artifacts/spikes/sheets-grid/look/` (not committed), read by Claude, no person watching.

```
pwsh spikes/sheets/grid/look.ps1 -Exe artifacts/spikes/sheets-grid/win-x64/sheets-grid.exe -Data artifacts/spikes/sheets -Out artifacts/spikes/sheets-grid/look
```

| # | Look | Windows PC | Linux laptop | Intel Mac |
|---|---|---|---|---|
| 1 | Text is sharp (no blur, no half-pixel lines) at 100 % | done: grey-scale antialiased text, one-pixel lines | open (owner) | open (owner) |
| 2 | Text is sharp at 125 % | **not done at a real 125 %**: only the `--scale 1.25` proxy (sharp, one-pixel lines); see below | open (owner) | open (owner) |
| 3 | Text is sharp at 150 % | **not done at a real 150 %**: only the `--scale 1.5` proxy (sharp); see below | open (owner) | open (owner) |
| 4 | Header row and column A stay while scrolling down and right | done (wheel 20 notches, 12 × Right, a thumb drag to row 469,981, Ctrl+End) | open (owner) | open (owner) |
| 5 | Text overflows into empty neighbours and stops at the next value | done after a fix: the first look showed the vertical lines hidden from a text to the next value or the end of the view, also behind a short text; fixed in `a4463bb7` (the lines are hidden only as far as the text runs) and a pixel check added | open (owner) | open (owner) |
| 6 | Merged cells (B3:D3, O5:P7) are one box, no line through them | done (text bottom-aligned in the area, as Excel) | open (owner) | open (owner) |
| 7 | The three colour rules of `rules.xlsx`: deny red, any amber, 0 grey | done (and the spike's duplicate-values rule on the comment column of the CSV) | open (owner) | open (owner) |
| 8 | Scrolling by wheel and by dragging the thumb looks smooth, no torn frame | partly: pictures during the drag show whole frames; smoothness was not watched by a person | open (owner) | open (owner) |
| 9 | Ctrl+End and Ctrl+Home, sort (Ctrl+Shift+S) and filter (Ctrl+Shift+F) show the right rows | done (row 1,000,001 at Ctrl+End; addresses from `10.0.0.109` upward; only addresses holding `10.0.`) | open (owner) | open (owner) |

**Found on the real display:** besides the overflow lines (row 5), an emoji with a variation selector (`☁️`, U+2601 U+FE0F) draws the selector as a missing-glyph box: the spike falls back per character and does not shape clusters (Raffica Write shapes with HarfBuzz; the real grid must too).

**Real 125 % and 150 %:** Avalonia has no per-process scale override on Windows and the display settings of the owner's PC were not changed, so the platform's own DPI path is unchecked. To check it: Settings, System, Display, Scale 125 % (then 150 %), start `sheets-grid artifacts/spikes/sheets/rules.xlsx` and look at row 1 to 3 at full size (a zoomed picture shows whether a line is one device pixel and the text has no blur), then set the scale back. On the Linux laptop the same with the desktop's scale setting (Wayland and X11), on the Mac on its own display (2x) and an external one at 1x.
