# Sheets speed and memory budgets (milestone 5.2.3) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The Sheets app has measured speed and memory budgets, checked by `measure.yml`, and holds the scroll, jump and first-screen limits of the spec, with less memory for the texts of a large file.

**Architecture:** First the app changes: texts live in a few large buffers instead of one string each, one compaction follows a large read, and the read of the rest starts after the first frame. Then the app gets measurement runs for its own cases and `bench/shell-probe/measure.cs` a `sheets` target. That goes to `dev` as one pull request, because `measure.yml` builds only `main` and `dev`; the owner's machines are then measured and a second pull request records the budgets.

**Tech Stack:** .NET 10, Native AOT, Avalonia 12, SkiaSharp, xunit (headless Avalonia), GitHub Actions.

**Spec:** `Docs/superpowers/specs/2026-12-23-raffica-sheets-design.md`, section 5 ("Speed") and the row 5.2 of section 7.

## Global Constraints

- Limits of the spec, section 5: **scroll frame cost p95 ≤ 16 ms and p99 ≤ 25 ms**, **jump (Ctrl+End, Ctrl+Home) ≤ 50 ms**, first screen **≤ 100 ms**. All are CPU cost except the first screen.
- Owner's reading of the first screen (2026-12-25): **≤ 100 ms from a file being handed to an already running Sheets to its first rows**. Cold and warm start get budgets from measurement, like the other apps.
- Binding on the Linux laptop on mains power; the Windows PC (Core i5-9500T) and the Intel Mac are recorded. A miss on the Mac is a finding for the owner, never a reason to loosen a limit.
- App budgets: **measure, then set**; budget = median of the runs, **limit = budget × 1.25**; rounded as in M2.1 (time up to 10 ms, memory to 5 MiB, size to 1 MiB).
- Measured from a Native AOT publish. A measurement run always passes `--settings-file`.
- Heavy work starts after the first frame and never blocks typing.
- A value of a text file is converted only when it prints back exactly; nothing in this milestone changes which values a file shows.
- `Raffica.Sheets.Model` references no project. Ids of `StringPool` count up from 0 and never change; one thread writes, any number read below `Count`.
- No warning is suppressed and no test skipped or weakened. No file content in an exception message or a log line.
- No new UI string is expected; one would need an English and a German value.
- Sheets is not released: no `CHANGELOG.md` entry.

## Review Focus

1. A tab closed while its read still waits for the first frame: the worker stops at once and the file is closed (Task 5).
2. A file opened behind another one, so it is never drawn: it is read to its end all the same (Task 5).
3. Texts that are empty, hold U+0000 or surrogate pairs, or are longer than a buffer page: they come back character for character (Task 1).
4. A small file opened into a running app that holds a large one: no compaction delays its first rows (Task 4).
5. A measurement run whose file cannot be read to its end: it ends with exit code 1 and does not wait for the watchdog (Task 6).

## Starting figures (Windows PC, 2026-12-25, for before and after)

First rows from process start: 426 ms (1,000,000-row CSV), 275 ms (small workbook). Working set after the 1,000,000-row CSV: 1,004 MiB (one reading). A console probe of the libraries: private bytes 916 MiB after the CSV load with 3.89 million text strings, 390 MiB after one `GC.Collect(2, Aggressive, true, true)` that took about 740 ms; 542 and 526 MiB for `formulas-1m.xlsx` with 2.88 million strings (pause 160 ms). Runtime GC settings brought nothing.

---

## Part 1: the app and the tool (pull request 1)

### Task 1: Texts of the pool in large buffers

**Files:**
- Create: `src/Raffica.Sheets.Model/Cells/TextArena.cs`, `src/Raffica.Sheets.Model/Cells/TextSet.cs`
- Modify: `src/Raffica.Sheets.Model/Cells/StringPool.cs`, `src/Raffica.Sheets.Model/Worksheet.cs` (the `RichXml` read)
- Test: `tests/Raffica.Sheets.Tests/Model/StringPoolTests.cs`

**Interfaces:**
- Produces, in `StringPool` (existing members keep their signatures and meaning):
  - `public string TextOf(int id)`: the text; the same instance for at least the last 32,768 different ids asked for, from any thread
  - `public ReadOnlySpan<char> SpanOf(int id)`: the characters, no allocation
  - `public string? RichXmlOf(int id)`: no allocation
  - `internal int AddPlain(TextSet texts)`: appends all texts of the set as plain entries without copying a character, returns the first id; the set is not used again
- Produces: `internal sealed class TextSet` with `int Count`, `int Add(ReadOnlySpan<char> text)` (id of a new or known text, from 0), `ReadOnlySpan<char> this[int id]`

- [ ] **Step 1: Write the failing tests** in `StringPoolTests`:

```csharp
[Fact]
public void ThePoolKeepsTheCharactersAndNotTheString()
{
    var pool = new StringPool();
    var text = new string('a', 20);
    var id = pool.AddShared(0, text, null);
    Assert.NotSame(text, pool[id].Text);
    Assert.Equal(text, pool[id].Text);
}

[Fact]
public void ATextReadAgainIsTheSameInstance()
{
    var pool = new StringPool();
    var id = pool.Intern("alpha");
    Assert.Same(pool.TextOf(id), pool.TextOf(id));
    Assert.Same(pool.TextOf(id), pool[id].Text);
}

[Fact]
public void TextsOfEveryShapeComeBackAsTheyWere()
{
    var texts = new List<string> { "", "\0", "a\0b", "😀", new('x', 100_000), "after the long one" };
    texts.AddRange(Enumerable.Range(0, 10_000).Select(i => $"{i:D8} 😀 padding to cross a page"));
    var pool = new StringPool();
    var ids = texts.Select((t, i) => pool.AddShared(i, t, null)).ToList();
    for (var i = 0; i < texts.Count; i++)
    {
        Assert.Equal(texts[i], pool[ids[i]].Text);
        Assert.True(pool.SpanOf(ids[i]).SequenceEqual(texts[i]));
        Assert.Equal((i, (string?)null), (pool[ids[i]].SharedIndex, pool.RichXmlOf(ids[i])));
    }
}

[Fact]
public void ASetOfTextsIsAppendedWithoutNewStrings()
{
    var set = new TextSet();
    for (var i = 0; i < 100_000; i++)
    {
        Assert.Equal(i, set.Add($"value {i:D8}"));
    }

    Assert.Equal(7, set.Add("value 00000007"));
    var pool = new StringPool();
    pool.Intern("first");
    var before = GC.GetAllocatedBytesForCurrentThread();
    var first = pool.AddPlain(set);
    Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 2 * 1024 * 1024);
    Assert.Equal((1, 100_001), (first, pool.Count));
    Assert.Equal("value 00000007", pool[first + 7].Text);
    Assert.Equal(first + 7, pool.Intern("value 00000007"));
}
```

- [ ] **Step 2: Run** `dotnet test tests/Raffica.Sheets.Tests -c Release --filter-class "*StringPoolTests"`. Expected: build errors for `TextOf`, `SpanOf`, `RichXmlOf`, `TextSet`.
- [ ] **Step 3: Implement.** `TextArena` (internal): UTF-16 pages of 32 × 1024 characters that never move (below the large object heap), a longer text on a page of its own; an entry of 8 bytes per text (page, start, length); another arena's pages can be taken over. `TextSet`: an arena and an open-addressing index over `string.GetHashCode(ReadOnlySpan<char>)`, shared with the pool's index of plain texts, which replaces its `Dictionary<string, int>` and is still built by the first `Intern` only. `StringPool` chunks of 2,048 entries hold the text place; rich XML and shared index lie in side arrays of a chunk, made only when a chunk needs one. `TextOf` keeps two generations of at most 32,768 entries in `ConcurrentDictionary<int, string>`. `Worksheet` reads `RichXmlOf` where it read `.RichXml`.
- [ ] **Step 4: Run** `dotnet test tests/Raffica.Sheets.Tests -c Release` and `dotnet test tests/Raffica.Sheets.App.Tests -c Release`. Expected: all pass, the existing wrap and colour-rule cache tests (`Assert.Same` on `Shaped` and on looks) among them.
- [ ] **Step 5: Commit** `refactor(sheets): keep the texts of a workbook in large buffers`

### Task 2: A text file is read without a string per text

**Files:**
- Modify: `src/Raffica.Sheets.Csv/ColumnFiller.cs`, `src/Raffica.Sheets.Csv/SheetFiller.cs`
- Test: `tests/Raffica.Sheets.Tests/Csv/` (existing classes, plus one test)

**Interfaces:**
- Consumes: `TextSet`, `StringPool.AddPlain(TextSet)`
- Produces: `ColumnFiller.AddTextsTo(StringPool pool) -> int` (the first id); `ColumnFiller.Finish(int firstId, int style)`

- [ ] **Step 1: Pin today's ids** with `TextsAreSharedWithinAColumnAndNotAcrossColumns`: read "h,i\na,a\na,b\n"; `Strings.Count` is 5 (h, i; a of column 0; a and b of column 1), the two `a` of column 0 have one id, the `a` of column 1 another. It passes before the change and must pass after it (adjust the count to what the code gives today, before editing).
- [ ] **Step 2: Note the cost before:** `GC.GetTotalAllocatedBytes(true)` and the read time around a full read of `firewall-1m.csv` in a throwaway program outside the repository.
- [ ] **Step 3: Implement:** `ColumnFiller` holds a `TextSet` in place of `_texts` and `_textIds`; `AddTextsTo` hands it to the pool; `Finish` adds the first id to each code. Per-column dedup stays, no dedup across columns, so ids and `Strings.Count` are as before.
- [ ] **Step 4: Run** `dotnet test tests/Raffica.Sheets.Tests -c Release`. Expected: all pass, `ColumnTypesTests` with its `Strings.Count` values unchanged.
- [ ] **Step 5: Measure again** as in step 2; the allocation must be lower and the time not higher. Both figures go into the commit body.
- [ ] **Step 6: Commit** `perf(sheets): fill text columns without one string per text`

### Task 3: Bulk readers make no strings

**Files:**
- Modify: `src/Raffica.Sheets.Model/Cells/CellSnapshot.cs`, `src/Raffica.Sheets.Grid/Input/SelectionStats.cs`, `src/Raffica.Sheets.Grid/Layout/FrameBuilder.Cells.cs`
- Test: `tests/Raffica.Sheets.Tests/Grid/` (the class that tests `SelectionStats`)

**Interfaces:**
- Produces: `CellSnapshot.KindOf(int row, int col) -> CellKind`; `CellSnapshot.VisitNumbers(int col, int firstRow, int lastRow, Func<CellKind, double, bool> visit) -> int` (the cells and the count of `VisitColumn`, without the text)

- [ ] **Step 1: Write the failing test** `StatisticsOfAColumnOfTextsMakeNoStrings`: a sheet with 100,000 distinct texts in column A; `GC.GetAllocatedBytesForCurrentThread()` around `SelectionStats.Of` for the whole column grows by less than 1 MiB; the count is 100,000.
- [ ] **Step 2: Run it.** Expected: FAIL (a string per cell since Task 1).
- [ ] **Step 3: Implement** both members; `SelectionStats` uses `VisitNumbers` and `FrameBuilder.HasContent` uses `KindOf`. `RuleStatistics` keeps `VisitColumn`: its rules need the texts.
- [ ] **Step 4: Run** `dotnet test tests/Raffica.Sheets.Tests -c Release`. Expected: all pass.
- [ ] **Step 5: Commit** `perf(sheets): count a selection without reading its texts`

### Task 4: One compaction after a large read

**Files:**
- Modify: `src/Raffica.Sheets/Reading/WorkbookSession.cs`
- Test: `tests/Raffica.Sheets.App.Tests/Reading/` (the session tests)

**Interfaces:**
- Produces: `WorkbookSession.CompactFrom = 200_000` (texts of the pool plus rows of all sheets); `internal int Compactions`

- [ ] **Step 1: Write the failing tests:** `ALargeFileIsCompactedOnceAfterItsLastSheet` (a CSV of 200,000 rows: `Compactions` becomes 1 after `Outline.IsComplete`, and stays 1 after `SetColumnTypeAsync`); `ASmallFileIsNeverCompacted` (3,000 rows, also while a large session is alive: 0).
- [ ] **Step 2: Run** `dotnet test tests/Raffica.Sheets.App.Tests -c Release --filter-class "*Session*"` and check the count of tests run. Expected: build error for `Compactions`.
- [ ] **Step 3: Implement** in `Work()`, after the `RaiseChanged` of the read step that completed the last sheet, never in `Open`: `GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true)`.
- [ ] **Step 4: Run** the tests again. Expected: PASS.
- [ ] **Step 5: Measure the pause and the effect** on the Windows PC with a Native AOT publish and the large files (`sheets-corpus generate --large`): private bytes and `GC.GetTotalPauseDuration()` with and without the call, three runs each, for both files. Write the figures into the commit message body. **If the pause is above 150 ms after Tasks 1 and 2, or the call saves less than 50 MiB, remove the call and its tests and record why** (the DECISIONS entry of Task 9 needs these figures either way).
- [ ] **Step 6: Commit** `perf(sheets): compact the heap once after a large file was read`

### Task 5: The rest of a file is read after the first frame

**Files:**
- Modify: `src/Raffica.Sheets/Reading/WorkbookSession.cs`, `src/Raffica.Sheets/SheetsWindow.Documents.cs`
- Test: the session tests

**Interfaces:**
- Produces: `WorkbookSession.RestHold = TimeSpan.FromMilliseconds(500)`; `internal void ReleaseRead()`; an optional `TimeSpan restHold` (default zero) on the internal `OpenAsync`. The app's opener passes `RestHold`; `CreateTab` calls `tab.Session.ReleaseRead()` on `FirstFrameDrawn`.

- [ ] **Step 1: Write the failing tests**, with `beforeStep` recording the steps and a hold of 30 s: `TheRestWaitsForTheFirstFrame` (only the first step after 200 ms; after `ReleaseRead()` the next one starts); `AnotherSheetOrAQuestionEndsTheWait` (`Activate(1)` and, in a second session, `FormulaAsync(0, new CellRef(5000, 0))` release it); `ASessionThatIsNeverDrawnReadsOnByItself` (hold of 100 ms, no release, `Outline.IsComplete` comes); `ClosingWhileItWaitsStopsAtOnce` (`Dispose()`, then `Stopped` completes within 5 s).
- [ ] **Step 2: Run them.** Expected: build error.
- [ ] **Step 3: Implement:** the hold applies only to the read picked by `Next`; jobs that can end are answered during it; `Activate` and a job that needs rows release it; `Monitor.Wait` uses the remaining time.
- [ ] **Step 4: Run** `dotnet test tests/Raffica.Sheets.App.Tests -c Release`. Expected: all pass.
- [ ] **Step 5: Time the first rows before and after** on the Windows PC (`--measure-startup`, 10 runs each, both large files); put the figures into the commit body. Keep the change whatever they are: the spec asks for it.
- [ ] **Step 6: Commit** `feat(sheets): read the rest of a file after its first frame`

### Task 6: The measurement runs of the app

**Files:**
- Modify: `src/Raffica.Sheets/SheetsOptions.cs`, `Program.cs`, `App.axaml.cs`, `SheetsWindow.axaml.cs`, `Grid/GridView.cs`, `Grid/GridView.Draw.cs`, `Grid/GridDrawOperation.cs`, `Grid/GridView.Keys.cs`, `Measurement.cs`
- Test: `tests/Raffica.Sheets.App.Tests/MeasurementTests.cs`, `SheetsOptionsTests.cs`

**Interfaces:**
- Produces:
  - `--measure-second` takes **no value** (as in the PDF app and Write): the run takes the instance lock, and the file arrives from a second launch. `SheetsOptions.SecondFile` is removed. New switch `--measure-jump`.
  - `SheetsWindow.HandoverArrived` (event), posted by `OnHandover` as `WriteWindow` does
  - `internal readonly record struct FrameCost(double BuildMs, double PaintMs)`; `GridView.FrameMeasured` (`Action<FrameCost>?`, raised on the UI thread after a paint, nothing measured while null); `GridView.Jump(bool toEnd)` (the Ctrl+End or Ctrl+Home move)
  - output lines, invariant culture:
    - `grid-scroll p95-ms=… p99-ms=… max-ms=… gap-p99-ms=… gen2=… gc-pause-ms=…`
    - `grid-jump end-ms=… home-ms=… max-ms=… latency-ms=…`
    - `second-page ms=…`, `first-page`, `memory-bytes <n>` as before

What the two grid runs measure:
- A step is one wheel notch. Its cost is the time of the scroll call, plus the frame build, plus the paint call on the render thread. The next step starts on the animation frame after that paint. 600 steps; p95, p99 and max are of the cost, `gap-p99-ms` of the times between steps; `gen2` and `gc-pause-ms` are the collections during the run.
- A jump run waits until every sheet was read, then does 20 × Ctrl+End and Ctrl+Home in turn. `end-ms` and `home-ms` are the medians of the cost of each direction, `max-ms` the largest, `latency-ms` the median from the call to the end of the paint.
- A memory run waits until every sheet was read, then the 2 s of `MeasurementRun`.
- The watchdog is 30 s for `--measure-startup` and 150 s for the other switches.

- [ ] **Step 1: Write the failing tests.** Update `EachSwitchPrintsItsLine` to the lines above (for `--measure-second` the test calls `window.OnHandover([path])` after `first-page`), add `--measure-jump` with `^grid-jump end-ms=\d+\.\d\d home-ms=\d+\.\d\d max-ms=\d+\.\d\d latency-ms=\d+\.\d\d$`; add `TheMemoryRunWaitsForTheWholeFile` (hold the last step back: no `memory-bytes` line until it is set) and `ARunOnAFileThatCannotBeReadToItsEndFails` (a `beforeStep` that throws `IOException` on the second step, for `--measure-jump` and `--measure-memory`: exit `MeasurementRun.Failed`, message without a path). In `SheetsOptionsTests`, `--measure-second` with one file parses and with two is refused.
- [ ] **Step 2: Run** `dotnet test tests/Raffica.Sheets.App.Tests -c Release --filter-class "*MeasurementTests"` (check the count). Expected: FAIL.
- [ ] **Step 3: Implement.** `Measurement` overrides `AfterFirstPage` for scroll, jump and memory; the shared `ScrollFrame` of `MeasurementRun` stays as it is for the other apps. In `Program`, a `--measure-second` run goes the normal path with `SingleInstance.TryBecomePrimary`, and fails when another instance holds the lock; every other measurement stays without one.
- [ ] **Step 4: Run** the app tests. Expected: all pass, `StartupTests` included (no frame clock in a normal run).
- [ ] **Step 5: Run each switch once** on a Native AOT publish with the large files; each prints its line and exits 0.
- [ ] **Step 6: Commit** `feat(sheets): measure the app's scroll, jumps, memory and second file`

### Task 7: The `sheets` target of the measurement tool

**Files:**
- Modify: `bench/shell-probe/measure.cs`, `bench/shell-probe/README.md`

**Interfaces:**
- Consumes: the lines of Task 6; `PdfRun.ExecuteFor`
- Produces: `run|size|check --target sheets`; `run` takes `--testdata <folder of the large files>` (default `artifacts/sheets-corpus`) and finds the small files in `testdata/sheets-corpus`; CSV mode `sheets`

Cases (name, runs, warm-ups, pause ms, switch, file, line): `cold` 10/0/5000 and `warm` 10/3/500 with `excel-formulas.xlsx`; `csv-1m` and `xlsx-1m` 10/2/500 (`--measure-startup`); `second` 10/1/500 (hands over `generated-values.xlsx`), `second-csv-1m` and `second-xlsx-1m` 10/2/500 (hand over the large file to an app that shows the small one); `scroll-csv`, `scroll-xlsx`, `jump-csv`, `jump-xlsx` 5/1/500; `memory-csv`, `memory-xlsx` 10/0/500. `PdfRun.Case` gets an optional `Second` file name; a case with one is a hand-over case. Rows cases write `<case>/<name>` rows with the keys of the line without `-ms`.

Metrics of the check (key, value from the rows, rule):

| Key | Value: median over the runs of | Limit |
|---|---|---|
| `cold`, `warm`, `csv-1m`, `xlsx-1m`, `second` | the case | budget × 1.25, Task 9 |
| `second-csv`, `second-xlsx` | the hand-over of the large file | fixed 100 ms (budget 80) |
| `scroll-p95` | the worse of `scroll-csv/p95`, `scroll-xlsx/p95` | fixed 16 ms (budget 12.8) |
| `scroll-p99` | the worse of the two `p99` | fixed 25 ms (budget 20) |
| `jump` | the worst of `end` and `home` of `jump-csv` and `jump-xlsx` | fixed 50 ms (budget 40) |
| `memory-csv`, `memory-xlsx` | the case, in MiB | budget × 1.25, Task 9 |
| `size`, `zip` | the publish folder, main executable `RafficaSheets` | budget × 1.25, Task 9 |

The fixed limits stand in the table of `linux` only; on `windows` and `macos` they are "not judged". A platform with no limit at all makes `check` exit 2 with `no limits recorded for target sheets`; once a platform has one app budget, an app metric without one is `unrecorded` (exit 1); before that, app metrics are "not judged", as for Write.

- [ ] **Step 1: Add the failing checks** to the `selftest` verb, in the style of the Write ones (`SheetsTableForTests`): the two line parsers; the `jump`, `scroll-p95` and `memory-xlsx` values from hand-written rows; verdicts `ok`, `over`, `missing`, `unrecorded`, `not judged`; exit 2 for an empty table; the case list and its arguments (`--measure-second` carries no file value).
- [ ] **Step 2: Run** `dotnet run bench/shell-probe/measure.cs -- selftest`. Expected: does not build.
- [ ] **Step 3: Implement** `SheetsRun`, `s_sheetsBudgets` (fixed limits only for now) and the three verbs.
- [ ] **Step 4: Run** `selftest` (0 failures), then on the Windows PC every case once with `--runs 1`, `size` and `check`. Expected on Windows: `check` exits 2 with `no limits recorded for target sheets` and still prints the medians.
- [ ] **Step 5: Commit** `feat(bench): measure the Sheets app`

### Task 8: The workflow, and pull request 1

**Files:**
- Modify: `.github/workflows/measure.yml`

- [ ] **Step 1:** For `target=sheets`, `PROJECT` and `EXE` become `src/Raffica.Sheets` and `RafficaSheets`; the library bench is published to `out/bench` (`BENCH_EXE`, as `ENGINE_EXE` for Write) and keeps its steps. After it: one step per app case with `--testdata out/sheets-data`, `size --target sheets`, and `check --target sheets` in the Windows and the bash form (not on `macos-hosted`, whose summary step includes the sheets app CSVs). `RAFFICA_RENDERING` applies to `sheets` too. The descriptions and comments of the file say so.
- [ ] **Step 2: Verify:** `dotnet build Raffica.slnx -c Release`, `dotnet test Raffica.slnx -c Release --no-build --max-parallel-test-modules 1` with `RAFFICA_REQUIRE_OCR=1`, `dotnet format Raffica.slnx --verify-no-changes`, the AOT publish of Sheets and of `sheets-bench` with no `IL[23][0-9]{3}` in the log, `sheets-bench run … --check` on the Windows PC (the library figures must not be worse than the CSVs of run 51666006302 allow).
- [ ] **Step 3: Commit** `ci: measure the Sheets app in measure.yml`, push the branch, open the pull request to `dev`, merge it when every check is green.

---

## Part 2: the numbers (pull request 2, branch `feature/m05-2c-sheets-limits` from `dev`)

### Task 9: Measure, hold the limits, record the budgets

**Files:**
- Modify: `bench/shell-probe/measure.cs`, `.github/workflows/ci.yml`, `Docs/DECISIONS.md`, `CLAUDE.md`, `Docs/sheets-app-look.md`, `Docs/roadmap.json`, `Docs/ROADMAP.md`
- Create: `Docs/measurements/sheets-app-<date>/` (the CSVs)

- [ ] **Step 1: Measure** each machine whose runner is online: `gh workflow run measure.yml --ref dev -f platform=<linux|windows|macos> -f target=sheets -f note="<machine>"`. The Linux run binds only when `machine.txt` shows mains power online. Before the budgets are in, the check judges only the fixed limits on Linux and says "no limits recorded" elsewhere. A runner that is offline is an open owner gate, recorded as such.
- [ ] **Step 2: Judge the fixed limits on the Linux run** (on the Windows PC if the laptop is offline, stated as not binding). For each miss, find the cause with `superpowers:systematic-debugging`, fix it with a test, and measure again. Known places to look: hand-over of the XLSX (the open of the package before the first screen), jump (frame build at the last rows, the status bar), scroll (allocations per frame, a gen2 during the run). A limit is never changed here; a miss that cannot be fixed within the milestone is put to the owner.
- [ ] **Step 3: The unexplained scroll run:** run `scroll-xlsx` with `--runs 10` on the Windows PC and read `gap-p99-ms`, `gen2` and `gc-pause-ms` of every run. Write the cause into the DECISIONS entry if one shows, otherwise that ten runs did not show it; then remove the backlog entry in `Docs/roadmap.json`.
- [ ] **Step 4: Fill `s_sheetsBudgets`** from the medians, platform by platform, and write the entry "Raffica Sheets: speed and memory budgets (M5.2c)" in `Docs/DECISIONS.md`: method, the table of budgets and limits per machine, the fixed limits, memory before (the starting figures) and after with what was done, the pause of the compaction, the first-rows figures before and after Task 5, what is open.
- [ ] **Step 5: CI:** in `ci.yml`, after the Sheets publish, `measure.cs -- size --check ${{ matrix.rid }} --target sheets --publish-dir out/sheets --fonts-dir src/Raffica.Shell/Assets/Fonts`; correct the comment that says Sheets has no limits.
- [ ] **Step 6: Run** `selftest`, then one `measure.yml` run per machine with the limits in force (after the merge, as in M4.2). Expected: every check step green.
- [ ] **Step 7:** `CLAUDE.md`, "Sheets app (M5.2b)": correct the measuring and known-limit bullets and add the rules a later change needs (texts live in the pool's buffers, read them with `SpanOf` in bulk; the hold before the rest; the cases of app and tool change together). Tick the tasks and criteria of 5.2.3 with evidence, set the status, run `dotnet run tools/roadmap.cs -- generate` and `-- check`.
- [ ] **Step 8: Commit** `docs(sheets): record the speed and memory budgets`, open the pull request to `dev`, merge when green.

---

## Self-review

- Spec coverage: the app budgets and their cases (Tasks 6, 7, 9), `measure.yml` `sheets` target and table (7, 8), memory limit and what was done (1–4, 9), heavy work after the first frame (5), section 5 limits in the app (7, 9), published size (7, 9).
- The row 5.2 of section 7 also asks for a look at the Native AOT app; it was done for 5.2.2 and this milestone changes nothing visible.
- Not in this plan: the limits of edits, sorting and filtering (5.3 to 5.5), dropping the XLSX file image (5.3 needs its bytes to save).
