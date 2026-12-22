# Grid (spike 3): a self-drawn grid over a million rows

Can an Avalonia 12 control that draws its cells itself with SkiaSharp scroll a sheet of 1,000,000 rows within a frame cost of p95 ≤ 16 ms and p99 ≤ 25 ms, jump to the end and back (Ctrl+End, Ctrl+Home) within 50 ms, sort 1,000,000 rows within 1 s and filter them within 300 ms, with colour rules evaluated on the visible cells only (the duplicate-values rule as a separate whole-column pass, timed apart)? Throwaway spike code (spec: `Docs/superpowers/specs/2026-12-21-raffica-sheets-spikes-design.md`, section 5, spike 3). The cells come from the column store of spike 1 (`engine/Engine.CSharp/Store/ColumnStore`) through the readers of spike 2 (`reading/`), both referenced and **not changed**.

| File | What |
|---|---|
| `GridSpike.csproj` | the executable `sheets-grid` (Native AOT); references `ReadBench` (spike 2) and `Engine.CSharp` (spike 1) |
| `AxisIndex.cs` | rows and columns as prefix sums: offset of an index, index at an offset (binary search), hidden rows of size 0; a uniform axis keeps no array |
| `GridSheet.cs`, `XlsxExtras.cs` | the sheet the grid shows: the store, the formats (General, dates, the bold header), widths, heights, frozen panes, merges and the colour rules read from the XLSX (one `XmlReader` pass over styles and sheet) or set for the firewall CSV |
| `GridView.cs` | the scroll state: the row order (`null` = source order, else a permutation from sort or filter), the two axes, scroll offsets, Ctrl+End and Ctrl+Home |
| `ViewportSnapshot.cs` | `ViewportSnapshot.Build`: the immutable picture of one frame (nine clip regions: body, frozen rows, frozen columns, the frozen corner, the column and row headers), every fill, line and text in DIPs; the colour rules run here over the visible cells only |
| `GridDrawOperation.cs` | `GridRenderer` (draws a snapshot onto an `SKCanvas` in device pixels) and `GridDrawOperation : ICustomDrawOperation` (the render-thread side, with the draw gate) |
| `TextCache.cs` | shaped text as `SKTextBlob`s keyed by (text, font), two generations of 8,192 entries, font fallback per character (`SKFontManager.MatchCharacter`) |
| `ColourRules.cs` | the rules (`cellIs equal`, `duplicateValues`): the per-cell test and the whole-column duplicates pass |
| `SortFilter.cs` | the row permutation of a stable sort and of a text filter |
| `GridControl.cs` | the control: `Render` builds the snapshot and hands it to the draw operation; wheel, keys, the scroll bars |
| `Checks.cs` | the headless checks (`--check`) |
| `Measurement.cs`, `Program.cs` | the timed runs in the real window and the command line |
| `CHECKLIST.md`, `look.ps1` | the look on a real display (the script drives the AOT app on Windows with real input and takes pictures of its window), with what was done on the Windows PC and what is open |
| `results/` | the CSVs of the timed runs |

## Commands

```
# build and publish (Windows: the folder "Microsoft Visual Studio\Installer" must be on PATH for vswhere)
dotnet publish spikes/sheets/grid -c Release -r win-x64 -o artifacts/spikes/sheets-grid/win-x64

# the headless checks: exit 0 when all pass, 1 when one fails, 2 for bad input
sheets-grid --check [--data artifacts/spikes/sheets]

# the culture build (the platform's collation instead of invariant globalization), for the culture sort variant and its check
dotnet publish spikes/sheets/grid -c Release -r win-x64 -p:SheetsCulture=true -o artifacts/spikes/sheets-grid/win-x64-culture

# the interactive window (keys below)
sheets-grid artifacts/spikes/sheets/firewall-1m.csv [--rendering default|software] [--scale 1.25] [--width 1280 --height 860]

# the timed runs in the real window (refused with exit 2 unless the executable is a Native AOT publish)
sheets-grid artifacts/spikes/sheets/firewall-1m.csv --measure all --machine <label> --commit <sha> --out spikes/sheets/grid/results/grid.csv [--runs 10 --warmup 2] [--rendering default|software]

# the first screen as a picture, without a window
sheets-grid <file> --png <out.png> [--scale 1.5]
```

`--data` is the generator's folder (`dotnet run --project spikes/sheets/testdata -c Release -- generate`); the checks also read Excel's copy `excel/rules.xlsx` there when it exists. A profile build (`dotnet build spikes/sheets/grid -c Release -p:SheetsProfile=true`, symbol `PROFILE`) adds phase times of the sort and the text-cache counters; a timed build has none of them (the calls are `[Conditional("PROFILE")]`).

Keys of the window: wheel (3 rows a notch; Shift or a horizontal wheel scrolls columns), Page Up and Down, the arrows, Ctrl+End and Ctrl+Home, a drag of the scroll-bar thumb or a click on its track; Ctrl+Shift+S sorts by the address column F (text), Ctrl+Shift+N by the hit-count column M (number), Ctrl+Shift+F keeps the rows whose F contains `10.0.`, Ctrl+Shift+R goes back to the source order; in the culture build Ctrl+Shift+C sorts F by a culture's collation (the measurement sets en-US, then de-DE). The window title says which order is shown.

The JIT refusal asks `JitInfo.GetCompiledMethodCount() > 0` (as `reading/` does): `RuntimeFeature.IsDynamicCodeSupported` is false in a plain JIT build of a `PublishAot` project too.

## The checks (`Checks.cs`)

1. **AxisIndexFindsRows:** an axis of 50,001 rows with 584 seeded custom heights, 87 of them hidden (synthetic: `rules.xlsx` has no custom row heights, unlike what the brief assumed), answers `IndexAt` and `Offset` for 1,600 offsets (1,000 random, 600 at the edges of custom rows) equal to a linear scan over the same heights (so a hidden row is never the answer), and 1,576 of the offsets give another row than a uniform axis would (the negative control).
2. **SnapshotIsImmutable:** a snapshot of a synthetic sheet of 300 rows and 10 columns (331 texts on screen) drawn into a Skia bitmap gives the same pixels after the store under it was changed, and different pixels for a new snapshot of the changed store; in a headless window, a frame captured again without an invalidation is the old picture and one after an invalidation the new one (this part is weak: the headless platform re-presents its last frame and did not call the draw operation again, so it proves that nothing redraws without a render pass, not that a re-run draw operation repeats its pixels; the bitmap part proves that).
3. **RulesMatch:** the generator's `rules.xlsx` and Excel's saved copy (which numbers its `dxf`s in another order) on a 1,600 × 900 screen: every visible cell of a rule column has the fill and ink of the rule an independent oracle (the cell's shown text against the rule's operand, Excel's equality: text ignoring case, a blank equals 0 and `""`, text never equals a number) says, in both files 663 cells with red 22, amber 6, grey 9 and 135 uncoloured; `Equal` is also asked negative cases.
4. **SortIsStable:** `firewall-50k.csv` sorted by the address column (text, 2,803 equal neighbours) and the hit-count column (number, 12,001 equal neighbours): equal keys keep the source order, the order is Excel's (numbers, text, logicals, errors, blanks), descending by the number column is right, and an introsort of the same keys is caught as unstable (the negative control).
5. **TextRanksMatchTheComparer** (added with the optimisation round): the ranks of `SortFilter.TextRanks` equal those of a comparer sort with `OrdinalIgnoreCase` for the 47,197 distinct addresses of `firewall-50k.csv` and 19,346 seeded synthetic texts (case twins, shared prefixes of 8, 16 and 24 characters, NUL, letters outside ASCII such as `ı`, `ſ` and the Kelvin sign, a surrogate pair, the empty text), by the prefix keys and by the fallback path; a case-sensitive ranking differs (the negative control).
6. **CultureRanksMatchTheCollator** (added in fix round 1; runs only in the culture build, `-p:SheetsCulture=true`, and says SKIP in the invariant one): `SortFilter.CultureRanks` ranks the inputs of check 5 as a comparison sort with `StringComparer.Create(culture, IgnoreCase)` does, for en-US and de-DE, and a sort of `firewall-50k.csv` by the address in that collation is a stable permutation in the collator's order; the negative control is that the collation orders some neighbours of the ordinal order the other way round (2 address pairs of 47,197 addresses and 3,191 pairs of the 19,348 synthetic texts, ICU on the Windows PC).
7. **FilterMatches:** "address contains `10.0.`" keeps 57 of 50,000 rows, equal to an oracle over the shown text (ignoring case), also after a sort; a text that is nowhere keeps none.
8. **OverflowAndMerges** (an extra): text runs into empty neighbours and stops at the next non-empty cell, and drawn, the vertical grid lines are hidden only as far as the text runs (a pixel test, added after the real display showed them hidden to the next value), a number never overflows (`####` when too wide), a merge spans its cells and hides the covered texts and lines, text from a column left of the view still reaches into it.

## How the grid works

- **The UI thread builds, the render thread draws.** `GridControl.Render` builds a `ViewportSnapshot` (the only place that reads the store) and hands it to a new `GridDrawOperation`; the draw on the render thread reads the snapshot and the text cache only and touches no visual. A snapshot is never changed after it was built (records and arrays only), so an edit of the store between build and draw cannot tear a frame. The origin is rounded to a whole device pixel and every line is snapped to one device pixel (Write's `PageDrawOperation` rules). The draw gate closes without blocking when the control is detached and the last draw disposes the text cache.
- **Axes.** Rows are a prefix-sum array when any height differs (offset by index O(1), index by offset O(log n)); a sheet without custom heights (the 1M CSV) keeps no array. The body has 50 extra rows and 20 extra columns past the data so the end can be scrolled into view.
- **Frozen panes** are separate clip regions drawn in their own order (body, frozen columns, frozen rows, corner, headers), so the frozen header row and first column never move with the body.
- **Text.** Font 11 pt (14.667 DIP), Calibri, else Carlito, else the system default; fallback per character. Text is bottom-aligned with 3 DIP padding as in Excel. Left-aligned text overflows into empty neighbours (also from a column left of the view: the builder looks back); right-aligned numbers that do not fit show `####`; a line break shows as a space.
- **Formats** (the subset the test files need): General (an integer below 10^11 as it is, else 10 significant digits, scientific outside 10^-9 to 10^11), the date formats 14 to 17 as `yyyy-MM-dd` and 22 as `yyyy-MM-dd HH:mm`, the CSV's typed columns as the reader shows them; the header row of a CSV is bold.
- **Colour rules.** `cellIs equal` is tested per visible cell in the render pass (its time is `RulesMs` of the snapshot); `duplicateValues` needs the whole column, so it is one pass at load (counts per string-pool id, case folded, and per number) and a look-up per visible cell afterwards.
- **Sort** (`SortFilter.Sort`): the distinct string-pool ids of the column are ranked once (`SortFilter.TextRanks`: ordinal, ignoring case; equal-ignoring-case strings share a rank; since the optimisation round by a most-significant-digit sort of 64-bit keys of eight upper-cased ASCII characters, a run of equal keys by the next eight, with the comparer for a run that holds a character outside ASCII and a final neighbour check that falls back to a comparer sort), then a least-significant-digit radix sort over 16-bit digits of the keys (digits that are equal for every row are skipped) and a counting pass by class (number, text, logical, error, blank). A radix sort is stable by construction, so equal keys keep the source order. The result is a permutation of the data rows; the header row stays.
- **Filter** (`SortFilter.Filter`): "contains, ignoring case" over the shown text, decided once per string-pool id and then per row by a look-up.

## How each number is measured

Every timed run is a Native AOT publish in a real window (1,280 × 860 DIP) on the real display, `firewall-1m.csv` (1,000,001 rows, 16 columns), 2 warm-up runs and 10 timed runs; a CSV row is the median of the 10 runs with their min and max.

- **Input** is injected the way Write's typing measurement injects keys: an event raised on the grid (`RaiseEvent`, wheel, pointer press, move and release, key down) inside an animation-frame callback, so it takes the control's own input path. The next input follows only after the frame that shows this one was drawn, so frames never overlap.
- **Frame cost** (the judged number for scrolling, Write's reading of its 16 ms criterion) is the sum of three CPU times taken with `Stopwatch`: the input handler (from the raise to its return), the UI render pass that shows it (`GridControl.Render` only: the snapshot and the colour rules; Avalonia's own layout and composition work on the UI thread is not in it) and the render-thread draw of that snapshot (`GridDrawOperation.Render`). The split is recorded too (`-handler-`, `-render-`, `-draw-p95`).
- **Latency** (from the raise to the end of the draw) holds the wait for the next display frame (about 16.7 ms on this 60 Hz display; Windows reports it as 59 Hz in `../machines/windows-i5-9500t.txt`; the two values name the same display) and is recorded apart (`-latency-`). For Ctrl+End, Ctrl+Home, sort and filter the latency is the judged number: input to the next drawn frame. `-permutation` is the time of the sort or filter alone.
- **What the draw time does not hold:** with the default rendering on Windows (ANGLE, the GPU) the draw time is the time to record the Skia commands; the GPU's own work and the flush and present after the draw are not in it. The software run (`--rendering software`, Avalonia's software renderer) rasterizes inside the draw, so its draw time holds the pixels; both are recorded (engine `grid-default` and `grid-software`).
- **Scroll:** 1,000 wheel frames (one notch, 3 rows each, from the top) and 1,000 frames of a scroll-bar thumb drag over the whole track (about 1,000 rows a frame on the 1M file, so nearly every frame shows rows never seen before and the text cache misses). Percentiles per run, then the median over runs.
- **Jump:** Ctrl+End then Ctrl+Home from the top, one frame each.
- **Sort:** Ctrl+Shift+S (text, the address column) and Ctrl+Shift+N (number, the hit-count column) from the source order; going back to the source order is not timed. In the culture build also Ctrl+Shift+C with en-US and with de-DE (`sort-text-culture-<culture>-*`, engine `grid-<rendering>-icu` or `-nls`).
- **Filter:** Ctrl+Shift+F from the source order.
- **Rules:** the visible-cell pass over 200 wheel frames (`rules-visible-*`, part of the render pass) and the duplicates pass over the whole comment column once (`rules-duplicates`).
- **Memory:** the working set after a forced full collection, after the first screen and at the end; it holds the store of the whole file.

## Calls made

- **The firewall CSV gets `rules.xlsx`'s rules and widths** (deny red in D, any amber in F and H, 0 grey in M), so the colour rules run on the 1M file too, plus a spike rule "duplicate values" over the comment column P (fill `DDEBF7`, ink `1F4E79`): the test files have no duplicates rule. Header row and first column are frozen.
- **Merges are synthetic:** no test file has one, so the firewall CSV gets B3:D3, O5:P7 and two rows of N:O every 1,000th row (1,001 merges). Merges are drawn in source order only (a sort or filter hides them), which is what a real sheet with merges in a sort range refuses anyway.
- **Sort order** of text is ordinal ignoring case in the main reading, not Excel's: Excel sorts by the locale's collation (punctuation and umlauts weighted, not by code unit). The culture variant (fix round 1) measures what a collation costs: the ICU or NLS sort key of every distinct text (`CompareInfo.GetSortKey` into one byte arena, ignoring case), ordered by the same prefix-key sort over the key bytes, then the same radix pass over the rows. It needs a build without invariant globalization (`-p:SheetsCulture=true`); the default build stays invariant. The classes are in Excel's order in both.
- **No cluster shaping:** text is shaped per run of one font with a fallback per character, not with HarfBuzz; an emoji with a variation selector (`☁️`) draws the selector as a missing-glyph box (seen on the real display). Raffica Write shapes with HarfBuzz and the real grid must too; its cost is not in these numbers.
- **Scaling.** Real per-monitor DPI cannot be set per process on Windows (Avalonia has no scale override on Win32), and the display settings of the owner's PC were not changed. `--scale` puts the grid in a `LayoutTransformControl`, so the draw sees 1.25 or 1.5 device pixels per DIP and the text cache shapes at that size: it shows the text at those sizes, but not the platform's own DPI path (see `CHECKLIST.md`).

## Licences

| Package | Version | Licence | Checked |
|---|---|---|---|
| Avalonia, Avalonia.Desktop, Avalonia.Headless | 12.1.6 | MIT | NuGet licence expression |
| SkiaSharp | 3.119.4 | MIT | NuGet licence expression |

The other packages come from spikes 1 and 2 (their READMEs).

## Binding results (three machines, `a85338f3`, 2026-12-22)

The binding runs (`../README.md`, "The binding runs"): Native AOT publish of `a85338f3`, `firewall-1m.csv`, the real window on each machine's real display, 2 warm-ups and 10 timed runs, the median of the runs; CSVs `results/<machine>/grid.csv` (engines `grid-default`, Avalonia's default rendering, and `grid-software`) and `grid-culture.csv` (the culture build, `-p:SheetsCulture=true`, default rendering). **The Linux laptop is binding** (on mains power, `../machines/linux-hp-probook.txt`; a Wayland session); the Windows PC (by hand with the job's steps, Intel UHD 630, 1920 × 1080 at 59 Hz) and the Intel Mac are recorded. `sheets-grid --check` passed for both builds on all three before the timed runs. Values in ms unless noted, default / software rendering.

| Metric | Limit | Windows PC | Linux laptop | Intel Mac | Verdict |
|---|---|---:|---:|---:|---|
| wheel scroll, frame cost p95 | ≤ 16 | 3.22 / 3.23 | **7.27 / 7.83** | 2.60 / 5.17 | met |
| wheel scroll, frame cost p99 | ≤ 25 | 4.58 / 4.21 | **10.38 / 12.42** | 3.17 / 5.99 | met |
| thumb drag, frame cost p95 | ≤ 16 | 5.09 / 4.27 | **13.03 / 12.30** | 5.48 / 6.53 | met (the laptop with 3 to 4 ms of room) |
| thumb drag, frame cost p99 | ≤ 25 | 10.29 / 10.55 | **20.03 / 23.33** | 9.77 / 10.86 | met (the laptop's software rendering with 1.7 ms of room; its slowest run 24.20) |
| Ctrl+End, input to drawn frame | ≤ 50 | 16.3 / 15.8 | **15.7 / 16.5** | 16.4 / 32.7 | met |
| Ctrl+Home, input to drawn frame | ≤ 50 | 16.6 / 15.9 | **16.8 / 16.1** | 16.6 / 32.6 | met |
| sort 1M rows by text, ordinal ignoring case | ≤ 1,000 | 183.4 / 191.0 | **177.8 / 177.4** | 267.2 / 280.5 | met |
| sort 1M rows by number | ≤ 1,000 | 66.6 / 63.7 | **48.4 / 61.9** | 99.4 / 97.5 | met |
| sort 1M rows by text, collation en-US (culture build) | ≤ 1,000 | 955.9 | **872.1** | 1,363.2 | met on the laptop and the Windows PC, **missed on the Mac** |
| sort 1M rows by text, collation de-DE (culture build) | ≤ 1,000 | 948.1 | **871.7** | 1,339.3 | the same |
| filter 1M rows (address contains `10.0.`) | ≤ 300 | 116.6 / 111.3 | **113.0 / 129.0** | 151.0 / 146.5 | met |
| colour rules, visible-cell pass p95 per frame | part of the frame | 0.051 / 0.029 | 0.087 / 0.066 | 0.031 / 0.029 | |
| duplicate-values pass, whole comment column | recorded | 17.7 / 17.4 | 43.6 / 16.7 | 20.4 / 23.3 | |
| working set after the first screen (MiB) | recorded | 1,216 / 1,149 | 1,118 / 1,075 | 990 / 1,129 | |
| working set at the end (MiB) | recorded | 1,720 / 1,615 | 1,714 / 580 | 785 / 923 | |
| loading the whole file | recorded | 2,037 / 2,043 | 2,156 / 2,181 | 4,452 / 4,207 | |
| native size (MiB), invariant / culture build | recorded | 39.17 / 39.39 | 38.50 / 38.69 | 35.53 / 35.73 | |

- **Every limit is met on the binding Linux laptop**, the culture sort included (872 ms). The 1 s sort limit holds for an ordinal order on every machine (183 / 177 / 267 ms); with ICU collation (en-US, de-DE) it is 956 / 872 / 1,363 ms on the Windows PC / the Linux laptop / the Intel Mac, so an Excel-like order meets it on two machines and misses it on the Mac. Most of the culture time is making the sort keys (a profile build on the Windows PC: 727 of 925 ms in `CompareInfo.GetSortKey`, see "Culture sort variant" below). The Mac's collation library could not be named by the spike (engine `grid-default-unknown`), the Windows PC and the laptop used ICU.
- The thumb drag is the hardest scroll case (nearly every frame shows rows never seen before, so their texts are shaped for the first time); on the laptop it is the one row with little room. The slowest single frames of a run (`*-cost-max`) (the median over the runs of each run's slowest frame) were 28 to 60 ms on the laptop (60 ms with the software rendering), 11 to 28 ms on the Windows PC and 7 to 18 ms on the Mac, where one run had a frame of 269 ms; they are one or two frames of 1,000 and are not judged.
- With the software rendering the Mac's jumps take two display frames (32.7 ms latency at about 5 ms of CPU); the default rendering takes one.
- The working set at the end can be lower than after the first screen (the laptop's software run 580 MiB, the Mac): why was not looked into; read these rows as recorded, not compared.
- The look on a real display: done on the Windows PC on 2026-12-21 at 100 % by script (`CHECKLIST.md`); real 125 % and 150 % scaling and the look on the Linux laptop and the Mac are open for the owner (`CHECKLIST.md`). The timed runs did open the window on each machine's display.

## Results (Windows PC, before the binding runs)

**Machine label corrected (2026-12-22):** the Windows PC of these spikes is an HP ProDesk 600 G5 Mini with an Intel Core i5-9500T (6 logical processors, 31.8 GiB). The earlier rows and this README named it "Ryzen 7 7800X3D" (labels `windows-7800x3d`, `Windows Ryzen 7 7800X3D` and `windows-pc`), which was wrong; the labels were corrected to `windows-i5-9500t` (`Windows Intel Core i5-9500T` in the Excel rows), the numbers are unchanged. The owner's Ryzen PC of the Write measurements is another machine.

Windows PC (`windows-i5-9500t`: Intel Core i5-9500T, Windows 11, one 1920 × 1080 display at 60 Hz and 100 %), Native AOT, `firewall-1m.csv`, 10 runs after 2 warm-ups, the median of the runs (min to max in brackets). The limits are binding on the Linux laptop (mains power); these numbers are indicative. `results/grid-first.csv` is the first version (`6f36ed9c`), `results/grid.csv` the final one (`a4463bb7`: the optimisation round of the text sort, `848e52db`, and the overflow-line fix the real display found, `a4463bb7`, which changes the draw by one cache look-up per overflowing text). `grid-default` is Avalonia's default rendering on Windows (ANGLE, GPU), `grid-software` its software renderer.

| Metric | Limit | First, default | Final, default | Final, software |
|---|---|---|---|---|
| Wheel scroll, frame cost p95 | ≤ 16 ms | 2.87 | 2.79 (2.64 to 3.15) | 3.25 (3.14 to 3.39) |
| Wheel scroll, frame cost p99 | ≤ 25 ms | 4.46 | 4.49 (3.50 to 4.79) | 4.11 (3.91 to 4.49) |
| Thumb drag, frame cost p95 | ≤ 16 ms | 4.77 | 4.88 (4.64 to 5.09) | 4.28 (4.06 to 4.52) |
| Thumb drag, frame cost p99 | ≤ 25 ms | 10.37 | 10.30 (9.24 to 11.15) | 10.40 (8.63 to 12.90) |
| Ctrl+End, input to drawn frame | ≤ 50 ms | 16.53 | 16.30 (15.42 to 16.91) | 15.59 (14.27 to 32.58) |
| Ctrl+Home, input to drawn frame | ≤ 50 ms | 16.43 | 16.47 (15.95 to 18.16) | 16.09 (15.61 to 32.34) |
| Sort 1M rows by text (ordinal ignoring case, not Excel's order), input to drawn frame | ≤ 1 s | 781.8 | **187.3** (182.6 to 269.2) | 197.9 (173.6 to 222.9) |
| Sort 1M rows by number, input to drawn frame | ≤ 1 s | 66.4 | 67.7 (66.1 to 128.7) | 78.2 (64.0 to 94.1) |
| Filter 1M rows (contains), input to drawn frame | ≤ 300 ms | 116.3 | 116.8 (110.5 to 128.2) | 126.0 (110.3 to 127.7) |
| Colour rules, visible-cell pass p95 per frame | (part of the frame) | 0.041 | 0.041 | 0.029 |
| Duplicate-values pass, whole comment column | (timed apart) | 23.6 | 17.2 (14.7 to 28.5) | 16.1 (14.5 to 20.5) |

All limits are met on this PC, in both renderings, **with the text sort judged in ordinal-ignoring-case order, which is not Excel's order** (see "Culture sort variant" below: Excel's kind of order costs 0.93 s here).

### Culture sort variant (fix round 1)

The 1 s sort limit is judged on the ordinal reading above (`sort-text-*`), which is the first-class reading of this spike; it does **not** hold for an Excel-compatible order. Excel sorts text by the locale's collation, and the ordinal prefix-key trick does not carry over to it (it needs the code units in order). The culture variant measures that order: the collation's sort key of every distinct text (ignoring case), the same prefix-key sort over the key bytes, the same radix pass over the rows. Culture build (`-p:SheetsCulture=true`, ICU from Windows' `icu.dll`; the collation library is named in the engine, `grid-default-icu`), commit `3da11b86`, `results/grid-culture.csv`, same method (Ctrl+Shift+C injected, input to the drawn frame), 10 runs after 2 warm-ups:

| Metric | Limit | Windows PC |
|---|---|---|
| Sort 1M rows by text, ordinal ignoring case (`sort-text`, same build) | ≤ 1 s | 183.6 (182.8 to 212.5) |
| Sort 1M rows by text, collation en-US (`sort-text-culture-en-US`) | ≤ 1 s | **935.9** (923.8 to 971.5) |
| Sort 1M rows by text, collation de-DE (`sort-text-culture-de-DE`) | ≤ 1 s | **930.1** (924.8 to 944.0) |

- On the Windows PC the culture sort just meets 1 s (935.9 ms in this run, the slowest run 971.5 ms; 955.9 ms in the binding run); the binding Linux laptop, expected to miss it, met it with 872.1 ms, and the Intel Mac missed it with 1,363.2 ms ("Binding results" above). A profile build put 727 ms of the 925 in the sort keys (`CompareInfo.GetSortKey`, about 0.8 µs per distinct text, 938,000 texts), 140 ms in ordering the keys and 37 ms in the row radix pass. The one lever left is to make the keys on several cores (not tried: the one optimisation round went to the ordinal sort).
- For these addresses the two orders barely differ (2 neighbour pairs of 47,197 addresses in `firewall-50k.csv`, check 6), but for text with punctuation, umlauts or mixed scripts they do (3,191 of the 19,348 synthetic pairs).
- The culture build is 39.2 MiB (39.0 invariant) and publishes with no IL2xxx or IL3xxx warning; on Linux it needs the system's ICU (`libicu`), on Windows it uses the system's `icu.dll` (NLS when .NET falls back to it).

What the numbers say:

- **Scrolling costs little:** the draw on the render thread is most of a frame (wheel p95 2.4 ms of 2.8; drag 3.6 of 4.9: a drag shows rows never seen before, so most texts are shaped for the first time), the render pass (snapshot and colour rules) 0.3 ms, the handler 0.03 ms. The worst single frame of a run was 12 to 22 ms (default) and 11 to 26 ms (software), once or twice in 1,000 frames (the shaping of a screen of new texts, garbage collections); the p99 stays near 10 ms. A frame cost in the default rendering does not hold the GPU's work and the present; the software rendering holds the rasterizing and costs about the same.
- **Latency** is the next display frame (median 16.5 ms at 60 Hz, which Windows reports as 59 Hz). With the software renderer the latency p95 is 31 ms: about one frame in ten waits a second display frame, though its CPU cost is 3 to 4 ms (Avalonia's software present, not measured further).
- **Jumps** are one frame: Ctrl+End costs 2.5 ms of CPU; the latency is the display frame.
- **Sort (ordinal reading):** the first version ranked the 938,000 distinct addresses with a comparer sort (730 of its 780 ms). The optimisation round orders them by 64-bit prefix keys (see "How the grid works"): 187 ms, of which about 130 ms are the ranks and 40 ms the radix sort of the 1M rows (from a profile build: `-p:SheetsProfile=true`). A number column sorts in 68 ms. Both include the frame.
- **Filter:** 102 ms for the permutation, almost all of it the "contains" test over the distinct texts of the column (once per pool id) and the row pass.
- **Colour rules** over the visible cells cost 0.03 to 0.04 ms a frame; the duplicates pass over 1M comments is 16 to 17 ms once (and again after an edit of that column, which the spike does not do).
- **Memory** (working set after a full collection): 1,220 MiB after the first screen (the store of the whole 1M-row file, spikes 1 and 2), 1,726 MiB at the end (default rendering; permutations, the rank arrays and the text cache of the runs). Loading the whole file takes 2.2 s (spike 2's reader). The native executable is 39.0 MiB.

**Open:** the binding numbers are recorded ("Binding results" above); the look at real 125 % and 150 % and on the Linux laptop and the Intel Mac is open (`CHECKLIST.md`).
