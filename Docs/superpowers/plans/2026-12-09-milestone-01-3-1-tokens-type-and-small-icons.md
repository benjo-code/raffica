# Milestone 1.3.1 – Tokens, type and the small icons: Implementation Plan

**Goal:** The shell has the B1 tokens (light, dark, high contrast), Source Sans 3 and Barlow Semi Condensed 500 and 600 with the type scale, the control metrics, the brand ink and the primary button, and Raffica Write and Raffica PDF run in them with their present layout. The 16 and 24 px app icons are the drawn ones. The contrast test, the German layout test and the size check pass.

**Architecture:** The B1 neutrals replace the D values in `Tokens.axaml` and `Tokens.HighContrast.axaml`, with a few keys renamed or added (spec section 7). What depends on the active app (brand fill, tints, primary hover and dark edge) is resolved at run time by `ShellTheme`, from one pure colour-mix function the contrast tests call too, the way the focus ring is resolved today. The fonts change in `Assets/Fonts` and `Fonts.axaml`, the text styles in `Typography.axaml`, the control sizes in `Metrics.axaml`. The frame keeps its present structure: the title bar, tab row, band, panes, status bar and Start get their new parts in 1.3.2 to 1.3.4. The small icons are drawn by a deterministic file-based tool, `tools/icons-small.cs`, that writes the 16 and 24 px PNGs and the matching `.ico` entries.

**Tech stack:** .NET 10 Native AOT, Avalonia 12.1.4, xunit.v3 with `Avalonia.Headless.XUnit`, fontTools (design time only, for the static instances, as for Public Sans).

**Spec:** [Docs/superpowers/specs/2026-12-09-shell-redesign-b1-design.md](../specs/2026-12-09-shell-redesign-b1-design.md): sections 2, 4.1 to 4.4, 7, 8, 10 and appendix A. Visual reference: the B1 boards of the canvas "Raffica design directions" (version `1796807139-241f`) and their copies in `Docs/design/direction-b1/`; the spec wins where they differ. The D spec (`2026-11-03-design-system-shell-design.md`) stays in force where the B1 spec keeps it.

**Open ideas:** the `/ideen` skill was not available in the planning session, so the backlog was not reviewed for this milestone; do it when the skill is installed, before Task 11.

## Global constraints

- **Colour values** are exactly those of the B1 spec, table 4.1 (light control edge #847F75, not #8A857B). Tints: accent mixed into the sheet, 9 and 16 % in light, 12 and 22 % in dark, in sRGB, each channel rounded half away from zero (the canvas used CSS `color-mix(in srgb, ...)` with `Math.round`). The primary button's dark edge is the dark accent mixed 62 % into the brand.
- **Weights:** Source Sans 3 400 and 600; Barlow Semi Condensed 500 and 600; the index face is 600 below 13.5 px. No weight 500 of the text face, no 700 anywhere in this milestone (the spine words come in 1.3.2).
- **Tokens only:** no hex in component styles (`NoHexInComponentStylesTests`). Every new key is in light, dark and high contrast (`TokenParityTests`), classified in `ContrastPolicy`, pinned in `TokenValuesTests` and listed in the gallery's `FoundationsSection`.
- **Strings looked up by key from code:** about 25 files call `Raffica.Brush.*` or `Raffica.Color.*` by string. Every renamed or removed key is searched for as a string in `src/`, `tests/` and `bench/` before the commit (a missed one fails at run time, not at build).
- **Text-width tests are fixed by changing labels or layout, never by loosening the test:** `GermanLayoutTests`, `LabelFit`, `BadgeFit`, `RibbonLabelFitTests`, `RibbonKeyTipFitTests`, `RibbonStartupTests`, `PdfRibbonLabelTests`, `PdfRibbonKeyTipTests`, `StatusBarFitTests`. The Home hint `WriteRibbon.HomeFullWidthAtLeast` (2500) must stay at or below the real band in English and German; if the new face makes the band narrower than 2500, the hint goes down with it in all three places that pin it (`RibbonStartupTests`, `FindCommandTests`, `ObjectRibbonTests`).
- **Limits are never loosened** (D spec 9.4, `CheckCommand`). A size or start limit the change misses is reported to the owner with the numbers.
- **Not in this milestone:** the spine label and its words, quick access, document chips, index tabs, the File tab, the band's new layout and corner arrows, side indexes, the pane and status bar redesign, Start, the frame sizes (title bar, band, status bar, panes) and the sheet radius of frame parts. Those are 1.3.2 to 1.3.4.
- **Done** means: `dotnet build Raffica.slnx -c Release`, the test command of `CLAUDE.md` (with `RAFFICA_REQUIRE_OCR=1`), `dotnet format Raffica.slnx --verify-no-changes` and `dotnet run tools/roadmap.cs -- check` are green, and each acceptance criterion carries its proof.
- **Commits:** Conventional Commits, no attribution lines, the noreply address, files staged by name, `git show --stat HEAD` after each. Branch `feature/m01-3-shell-b1`; PR to `dev` at the end. Tick the roadmap tasks as they finish. CRLF from the Write tool or `.resx` edits is converted to LF before a commit.

## Calls made while planning (author's calls, the owner can overturn them)

1. **`Surface.Page` is renamed `Surface.Field`.** In D it is the brightest surface (title bar, inputs, lists). In B1 the title bar lies on the board and inputs and lists are fields; the page is white paper in both themes and has its own `Paper.*` tokens. The rename makes every use be decided once (board or field) instead of leaving a misleading name.
2. **`Button.Primary.Fill` and `Button.Primary.Hover` are removed** and replaced by the run-time brushes `Raffica.Brush.Brand`, `Raffica.Brush.Brand.Hover` and `Raffica.Brush.Brand.Edge`. The static per-app values are the tokens `Brand.Write`, `Brand.Sheets`, `Brand.Pdf`, `Brand.Slides` (the light inks, the same in both themes).
3. **Primary hover** is the brand mixed 85 % with #000000 (the boards draw no hover). White and #F7F7F5 on it have more contrast than on the brand.
4. **`Text.OnBrand`** (#FFFFFF light, #F7F7F5 dark) is new; `Text.OnInk` stays the text on an accent fill (checked boxes, segmented on state), which is light in dark and needs dark text.
5. **`Selection.Field` is removed.** A field's selected text uses tint 2 (`Raffica.Brush.Tint.Strong`) under `Text.Primary`, as on the boards.
6. **`Grid.Line`** takes the value of `Rule` in both themes; it stays a separate key because Sheets will need it.
7. **`Review.Tint`** keeps its role and gets a warm value: violet mixed 9 % into the sheet in light and 12 % in dark (by `InkMix`, the values pinned in Task 3); the review violet text must pass 4.5 on it in both themes, or the pairing goes into `Forbidden` with the reason.
8. **`Scrim`** is the new text colour at 32 % in light (#521D1B18) and stays #80000000 in dark.
9. **The control sizes go to 28** (`Size.Button`, `Size.Dropdown`, `Size.RowList`); the frame sizes (`TitleBar`, `Ribbon`, `StatusBar`, `PanelHeader`) stay until their milestone. The ribbon's small buttons follow `Size.Button`; if two rows of 28 do not fit the present 82 px band, they keep 26 through a ribbon-only key `Raffica.Size.RibbonButton` until 1.3.2 changes the band (decided in Task 6 by measuring, recorded in the decision).
10. **The index face key:** `Raffica.Font.Index` is new and `Raffica.Font.FieldCode` points to the same family; badges keep their key so no field-code code changes.
11. **The small icons are code** in `tools/icons-small.cs` (outlines, shear 0.25, 16 x 16 supersampling, own PNG writer), so a review sees the drawing and CI can check the files are what the code makes. The node script of the canvas is not kept.
12. **Scaling check:** the small index type is rendered headless at 100, 125 and 150 % (a type specimen through `RenderTargetBitmap` at 96, 120 and 144 dpi) on Windows and on hosted Linux and macOS runners (a throwaway branch with a push trigger, never merged, deleted only with the owner's yes). A person's look on the owner's machines stays an owner gate.

## Review focus

1. **A token key renamed or removed in AXAML but still looked up by string in code** (overlays, badges, cards). Expected: no `Raffica.Brush.Surface.Page`, `Raffica.Brush.Selection.Field` or `Raffica.Brush.Button.Primary.*` anywhere. Pinned by a new test `NoCodeLooksUpAKeyThatDoesNotExist` (Task 3) that scans `src/` for `"Raffica.Brush.` and `"Raffica.Color.` literals and resolves each against the three token dictionaries and the run-time keys of `ShellTheme`.
2. **The tint or brand of the wrong app** after a theme switch or in a second window. Expected: every window shows its own app's brand and tints, in light and dark, and after a switch. Pinned by `ShellThemeTests.BrandAndTintsFollowTheInkAndTheVariant` (Task 5).
3. **Text that passes in light and fails in dark** (or on a tint, or on board hover). Expected: every pairing of appendix A passes, the tints of all four apps included. Pinned by `ContrastTests` (Task 3) with the tint pairings computed from the same mix function as `ShellTheme`.
4. **A weight the system cannot draw** (a variable font on Skia, a missing static file). Expected: 400 and 600 of Source Sans 3 and 500 and 600 of Barlow give distinct widths. Pinned by `SourceSans3WeightsTests` and `BarlowWeightsTests` (Task 1).
5. **A label that no longer fits** at 28 px controls or in the new face, in German. Expected: nothing clipped at 1440 and 1024 px; Home hint at or below the real band. Pinned by the fit tests listed above (Task 6).
6. **An `.ico` whose other entries changed** or a PNG that differs between two runs. Expected: only the 16 and 24 px entries change, byte for byte what the tool makes. Pinned by `dotnet run tools/icons-small.cs -- --check` in CI (Task 8).

---

### Task 0: Baseline

- [ ] `git switch feature/m01-3-shell-b1` (branched from `dev` at `97c3f387`); `git status` shows only the spec, the board copies and this plan as new files.
- [ ] Build, test (CLAUDE.md command) and format on the branch point; note the test count.
- [ ] Publish Write, PDF and the gallery with Native AOT (`Microsoft Visual Studio\Installer` on `PATH`) and record `measure.cs size` for each and `--measure-startup` (cold, warm; Write also `thesis`) with 3 interleaved rounds of 10 runs on the Windows PC. These are the "before" numbers of Task 10; keep the published folders of the branch point for the interleaving.

### Task 1: Fonts

**Files:** `src/Raffica.Shell/Assets/Fonts/` (add `SourceSans3-Regular.ttf`, `SourceSans3-SemiBold.ttf`, `BarlowSemiCondensed-Medium.ttf`; remove the three `PublicSans-*.ttf`), `SOURCES.md`, `Styles/Fonts.axaml`, `third-party/source-sans-3/` (OFL text), remove `third-party/public-sans/`, `third-party/licenses.json`, `src/Raffica.Distribution/Resources/ThirdPartyNotices.txt`, tests `Typography/FontResourcesTests`, `PublicSansWeightsTests` (becomes `SourceSans3WeightsTests`), new `BarlowWeightsTests`, `tests/Raffica.Pdf.Tests/Dialogs/AboutCardTests` (and Write's notice test if it names faces).

- [ ] Pin a current `google/fonts` commit. Source Sans 3 is upstream only as the variable `ofl/sourcesans3/SourceSans3[wght].ttf`: make the static 400 and 600 instances with `fonttools varLib.instancer ... wght=<400|600> --update-name-table` (the Public Sans recipe of `SOURCES.md`), record the fontTools version, the input URL and SHA-256 and the hashes of the two outputs. Take `ofl/barlowsemicondensed/BarlowSemiCondensed-Medium.ttf` as it is, with URL and SHA-256. Keep `BarlowSemiCondensed-SemiBold.ttf` (its pinned commit may stay older; the table says so).
- [ ] Check the family names inside the files (`name` table IDs 1, 16): the `avares://Raffica.Shell/Assets/Fonts#<family>` URI must name the typographic family. Fix the URI, not the file.
- [ ] `Fonts.axaml`: `Raffica.Font.Ui` → Source Sans 3; new `Raffica.Font.Index` → Barlow Semi Condensed; `Raffica.Font.FieldCode` names the same family; `Raffica.Font.Document` unchanged. **The Carlito files are not moved or renamed** (`Raffica.Write.Layout` embeds them from this folder).
- [ ] Licences: `third-party/source-sans-3/OFL.txt` from the same upstream commit, the `licenses.json` entry, the notice text; remove Public Sans everywhere; `dotnet run tools/licenses.cs -- check` green for both apps.
- [ ] Tests first: `SourceSans3WeightsTests` (400 and 600 of `Raffica.Font.Ui` give two distinct widths of a fixed string), `BarlowWeightsTests` (500 and 600 of `Raffica.Font.Index`), `FontResourcesTests` with the new URIs and keys, the About notice tests with "Source Sans 3". Run them red, then green.
- [ ] `SOURCES.md` "Size": the new byte count of the embedded fonts and the difference to Public Sans.
- [ ] Commit `feat(shell): ship Source Sans 3 and Barlow Semi Condensed Medium`.

### Task 2: Type scale

**Files:** `Styles/Typography.axaml`, the users of the removed class, `Styles/Controls/FieldCode.axaml`, `Styles/Frame/Ribbon.axaml` (group label), `Styles/Frame/StatusBar.axaml`, new `tests/Raffica.Shell.Tests/Typography/TypeScaleTests.cs`, `FieldCodeBadgeTests`.

- [ ] The classes after the change (line height in px, 1.3 for single lines unless noted):

| Class | Face | Size / weight | Line height |
|---|---|---|---|
| `heading-view` (new) | Ui | 16 / 600 | 20.8 |
| `heading-dialog` | Ui | 16 / 600 (was 15) | 20.8 |
| `ui` | Ui | 14 / 400 | 18.2 (multiline 19.6) |
| `ui-emphasis` | Ui | 14 / 600 | 18.2 |
| `secondary` | Ui | 12.5 / 400 (was 13) | 16.25 (multiline 17.5) |
| `small` | Ui | 12.5 / 400 (was 12) | 16.25 (multiline 17.5) |
| `label` | Index | 13 / 600, `Text.Secondary` (was Ui 12 / 400; 12.5 until the reading of task 9) | 16.9 (multiline 18.2) |
| `index-tab` (new) | Index | 16 / 500, current 600 (15 until the reading of task 9) | 20.8 |
| `index-side` (new) | Index | 14 / 500, current 600 | 18.2 |
| `index-figure` (new) | Index | 13.5 / 500, `tnum` | 17.55 |
| `index-small` (new) | Index | 13 / 600, `tnum` (12.5 until the reading of task 9) | 16.9 |

- [ ] **`ui-medium` is removed.** Each use is decided: names, titles and current items go to `ui-emphasis`, the rest to `ui`. List the decisions in the commit body.
- [ ] Apply the index face where the part exists today: the ribbon group label (`label` class: 13 / 600, text 2, owner's decision 6), the status bar's text cells (`index-figure`), counters in panes, key-tip badges (13 / 600; the badge stays 18 high, `FieldCodeBadgeTests` updated). The tab row keeps the text face until 1.3.2.
- [ ] `TypeScaleTests`: every style in `Typography.axaml` and the shell's control styles that sets `Raffica.Font.Index` with a size below 13.5 sets weight 600 (owner's decision 3); no style sets weight 500 with `Raffica.Font.Ui`; no style sets weight 700. Red before the class changes, green after.
- [ ] Run `TabularFiguresTests` and the status bar tests; commit `feat(shell): the B1 type scale`.

### Task 3: Colour tokens, light and dark

**Files:** `Styles/Tokens.axaml`, every user of a renamed or removed key (AXAML and code), `tests/Raffica.Shell.Tests/Tokens/{TokenValuesTests,ContrastPolicy,ContrastTests,TokenParityTests}`, new `Tokens/TokenKeyUseTests.cs`, `src/Raffica.Gallery/Sections/FoundationsSection.axaml(.cs)`.

- [ ] Tests first: `TokenValuesTests` with the B1 table (spec 4.1) for every key in both themes, `NoTokenOutsideAppendixAExists` renamed `NoTokenOutsideTheSpecExists` and pointed at the B1 spec. Red.
- [ ] The key set after the change:
  - kept with B1 values: `Surface.Desk` (board), `Surface.Band` (sheet), `State.Hover` (sheet hover), `Rule`, `Border.Control` (control edge), `Text.Primary`, `Text.Secondary`, `Text.Disabled`, `Text.OnInk`, `Grid.Line` (= rule), `Scrim`, `Review.Tint`, and unchanged `Ink.*`, `Review.Violet`, `Danger`, `Warning.Icon`, `Paper.*`, `Shadow.Page`;
  - new: `Surface.Field`, `Surface.Fill`, `Surface.DeskHover`, `Edge.Sheet`, `Brand.Write`, `Brand.Sheets`, `Brand.Pdf`, `Brand.Slides`, `Text.OnBrand`;
  - removed: `Surface.Page` (renamed, see below), `Selection.Field`, `Selection.Tint` (replaced by the run-time tints of Task 5), `Button.Primary.Fill`, `Button.Primary.Hover`.
- [ ] **The `Surface.Page` audit.** `git grep -n "Surface.Page"` in `src/`, `tests/`, `bench/` (AXAML and C# strings). Each use becomes `Surface.Desk` (the title bar and anything that lies on the board) or `Surface.Field` (inputs, lists, the start file list, menus' input areas); the document paper is never a token (Write draws `Brushes.White`, PDF its `PageTheme`). Write the mapping in the commit body. The same for `Selection.Tint` (→ `Raffica.Brush.Tint`), `Selection.Field` (→ `Raffica.Brush.Tint.Strong` with `Text.Primary`) and `Button.Primary.*` (→ `Raffica.Brush.Brand*`).
- [ ] `TokenKeyUseTests.NoCodeLooksUpAKeyThatDoesNotExist`: collect every `"Raffica.Brush.` / `"Raffica.Color.` string literal and every `{DynamicResource Raffica.…}` in `src/`; each resolves to a key of the light dictionary, the dark dictionary and the high-contrast dictionary, or to a run-time key `ShellTheme` documents (`Ink`, `Focus.Ring`, `Brand`, `Brand.Hover`, `Brand.Edge`, `Tint`, `Tint.Strong`). It must fail on the branch point after the rename and before the uses move.
- [ ] `ContrastPolicy`: the backgrounds become board, board hover, sheet, field, fill, sheet hover; `Brand.*` are `Fill` (checked with `Text.OnBrand` on them, and the streak pairing for the 1.3.2 spine as a recorded value); `Edge.Sheet` is `Decorative`; `Surface.Fill` and `Surface.DeskHover` are backgrounds. Re-evaluate `Forbidden` and the exempt list against the new values; every entry keeps a reason.
- [ ] `ContrastTests`: text 4.5 and UI 3 on the six backgrounds; per app: the accent on sheet and board (text), the accent and text on both tints (text), white or #F7F7F5 on the brand and on its hover, the dark primary edge on the dark sheet (UI 3). The tints and the edge come from `InkMix` (Task 5). The numbers must equal spec appendix A to two decimals (a test asserts a few of them, so a later change of a value updates the spec too).
- [ ] Values into `Tokens.axaml`, both themes. Gallery `FoundationsSection` lists the new keys and drops the removed ones.
- [ ] Commit `feat(shell): the B1 colour tokens`.

### Task 4: High contrast

**Files:** `Styles/Tokens.HighContrast.axaml(.cs)`, `TokenParityTests`.

- [ ] Every new key gets a system colour: `Surface.Field`, `Surface.Fill` → Window; `Surface.DeskHover` → the hover colour the set uses for `State.Hover`; `Edge.Sheet` → WindowText; `Brand.*` → Highlight; `Text.OnBrand` → HighlightText. Removed keys go from this file too.
- [ ] `ShellTheme` in high contrast resolves `Brand`, `Brand.Hover` and `Brand.Edge` to Highlight and the tints to the set's selection colour (spec 7: the brand fill uses the system highlight there).
- [ ] `TokenParityTests` green (one key set, high-contrast pairings at their thresholds); commit `feat(shell): high-contrast values for the B1 keys`.

### Task 5: Brand, tints and the run-time brushes

**Files:** new `src/Raffica.Shell/Theming/InkMix.cs`, `Theming/ShellTheme.cs`, `Styles/Focus.axaml` (comment), `tests/Raffica.Shell.Tests/Tokens/ShellThemeTests.cs`, new `InkMixTests.cs`.

- [ ] `InkMix` (pure, no Avalonia types beyond `Color`):

```csharp
/// <summary>The colour mixes of the B1 spec: CSS color-mix in sRGB, each channel rounded half away from zero.</summary>
public static class InkMix
{
    public static Color Mix(Color a, double share, Color b) => Color.FromRgb(
        Channel(a.R, share, b.R), Channel(a.G, share, b.G), Channel(a.B, share, b.B));

    private static byte Channel(byte a, double share, byte b) =>
        (byte)Math.Round(a * share + b * (1 - share), MidpointRounding.AwayFromZero);

    public static Color Tint(Color accent, Color sheet, bool dark) => Mix(accent, dark ? 0.12 : 0.09, sheet);
    public static Color TintStrong(Color accent, Color sheet, bool dark) => Mix(accent, dark ? 0.22 : 0.16, sheet);
    public static Color PrimaryEdge(Color darkAccent, Color brand) => Mix(darkAccent, 0.62, brand);
    public static Color PrimaryHover(Color brand) => Mix(brand, 0.85, Colors.Black);
}
```

- [ ] `InkMixTests`: the Write tints in both themes equal the canvas values (from `contrast-b1.mjs` output: compute and pin them), the mix of a colour with itself is itself, share 0 and 1 give the ends.
- [ ] `ShellTheme.ResolveInk` also sets `Raffica.Color.Brand`/`Raffica.Brush.Brand` (from `Brand.<App>`), `Raffica.Brush.Brand.Hover`, `Raffica.Brush.Brand.Edge` (transparent in light, the 62 % mix in dark), `Raffica.Brush.Tint` and `Raffica.Brush.Tint.Strong` (from the active variant's accent and `Surface.Band`); it re-resolves on every variant change as it does for the ink. Update the class comment with the full run-time key list.
- [ ] `ShellThemeTests.BrandAndTintsFollowTheInkAndTheVariant`: Write light, Write dark, PDF light, PDF dark, and a switch light to dark; brand and tints equal `InkMix` of the token values.
- [ ] Commit `feat(shell): brand and tint brushes per app`.

### Task 6: Control metrics and the control styles

**Files:** `Styles/Metrics.axaml`, `MetricsTests`, `Styles/Controls/*.axaml` (Button, ComboBox, TextBox, CheckBox, RadioButton, SegmentedControl, Menu, ContextMenu, ToolTip, Dialog, NotificationBar), `Styles/Frame/{TitleBar,SearchField,StartView,AppFrame,Ribbon}.axaml`, the app styles that used a removed key (`src/Raffica.Pdf/Styles/{Panes,SearchBar}.axaml`, `src/Raffica.Write/Styles/{OutlinePane,SectionsPane}.axaml`), `ButtonTests` and the other control tests.

- [ ] `Metrics.axaml`: `Size.Button` 28, `Size.Dropdown` 28, `Size.RowList` 28; `MetricsTests` first (red), then the values. Measure the ribbon: two small buttons of 28 plus the group label in the present 82 px band. If they do not fit, add `Raffica.Size.RibbonButton` 26 for the band only (call 9) and pin it in `MetricsTests` with a comment that 1.3.2 removes it.
- [ ] Control styles by role (spec 4.1):
  - buttons: rest transparent or sheet, hover `State.Hover`, pressed `Raffica.Brush.Tint.Strong` (was the ink fill), checked `Raffica.Brush.Tint` with the accent text; **primary**: fill and border `Raffica.Brush.Brand`, text `Text.OnBrand`, hover `Brand.Hover`, a 1 px `Brand.Edge` border; destructive unchanged;
  - inputs (TextBox, ComboBox, the search field): `Surface.Field` fill, `Border.Control` edge, selection `Tint.Strong` under `Text.Primary`;
  - segmented choices and toggle groups: `Surface.Fill` ground, the on segment a sheet with `Edge.Sheet`;
  - menus, context menus, tooltips and dialogs: `Surface.Band` (sheet) with `Edge.Sheet`;
  - the title bar fill: `Surface.Desk` (the board; spec 5.1);
  - list selection (start list, pane lists): `Tint` with the accent text, no ink edge.
- [ ] Run the text-fit and layout suites (`GermanLayoutTests`, `LabelFit`, `BadgeFit`, `AppFrameLayoutTests`, the Write and PDF ribbon and status bar fit tests, `RibbonStartupTests`). Fix labels or layout where something no longer fits; never the test. If the Home band in the new face measures below 2500 in either language, lower `WriteRibbon.HomeFullWidthAtLeast` to the measured value rounded down to 100 and update the three pins.
- [ ] Commit `feat(shell): controls in the B1 roles and 28 px sizes` (split per control family if the diff is large).

### Task 7: The two apps

**Files:** whatever the string search of Task 3 finds in `src/Raffica.Pdf`, `src/Raffica.Write`, `src/Raffica.Hosting`, `src/Raffica.Distribution`, `src/Raffica.Gallery`; the apps' test projects.

- [ ] Run the whole test command. Every failure is a look value or a missing key; fix the use, not the expectation, unless the expectation pinned a D value that B1 replaces (then the test takes the B1 value and the commit says so).
- [ ] The app mark in the title bar (`CreateAppMark` in both windows) uses `Raffica.Brush.Brand` and `Text.OnBrand` until 1.3.2 replaces it with the spine label.
- [ ] Start the Native AOT Write and PDF apps on the Windows PC in light, dark and high contrast, English and German (`--lang`, `--theme`, `--high-contrast`), drive them with real input (memory: BitBlt with CAPTUREBLT and UI Automation, window crops only, never the whole desktop) and look at: title bar, ribbon, a card with a primary button, a text field with a selection, menus, the comments and marks panes, the status bar. Findings are fixed or listed in the decision.
- [ ] Commit `fix(...)` per app as needed.

### Task 8: The small app icons

**Files:** new `tools/icons-small.cs`, `src/Raffica.Pdf/Assets/raffica-pdf.ico`, `src/Raffica.Write/Assets/raffica-write.ico`, `Docs/design/icons/linux/hicolor/{16x16,24x24}/apps/raffica-{pdf,write}.png`, `Docs/design/icons/README.md`, `.github/workflows/ci.yml`.

- [ ] Port the canvas generator to a file-based C# tool (no packages): the four monograms as upright polygons in pixel units, sheared by 0.25 about the baseline; the rounded square (24 px: square 1..23, radius 5; 16 px: square 0..16, radius 3.5); letter boxes (24 px: top 7, baseline 17, x-height 9, stem 2.5, bar 2; 16 px: top 4, baseline 12, x-height 6, stem 2, bar 2); the `W` and `h` outlines as drawn on the canvas board "B1 · App mark and small type"; coverage by 16 x 16 supersampling; colours brand ink and #F7F7F5; output an RGBA PNG through `ZLibStream` with a fixed compression level and no time chunk, so two runs give the same bytes.
- [ ] Verbs: `generate` writes the eight PNGs (four apps, two sizes) to a folder; `apply` writes the PDF and Write PNGs into `Docs/design/icons/linux/hicolor/...` and replaces the 16 and 24 px entries of the two `.ico` files, keeping every other directory entry and image byte-identical; `--check` regenerates into memory and compares with the committed files (exit 0 equal, 1 different). Sheets and Slides are generated but not applied (their apps do not exist).
- [ ] Compare the output with the canvas crops (`drawn-*-16.png`, `drawn-*-24.png` in the scratchpad) pixel by pixel; a difference above one level per channel is a bug of the port.
- [ ] CI: a step "Small app icons are up to date" running `dotnet run tools/icons-small.cs -- --check` in the Linux build job. `dotnet run tools/package.cs -- selftest` stays green.
- [ ] README: the 16 and 24 px rows say they come from the tool, the "How to derive" steps skip 16 and 24 for PDF and Write and name the tool, "Known limits" drops the first item and keeps `Sl`.
- [ ] Look at the icons at 100 % in Explorer (details and small icons view), the taskbar and Alt+Tab of the AOT app on the Windows PC; crop and keep the pictures out of the repo.
- [ ] Commit `feat(icons): hand-drawn 16 and 24 px app icons`.

### Task 9: Small type at 125 and 150 % and on other systems

**Files:** a gallery section or switch for a type specimen (`--section typography` if it exists, else a `TypeSpecimen` control in `FoundationsSection`), new `tests/Raffica.Shell.Tests/Typography/TypeSpecimenRenderTests.cs` (writes PNGs only when `RAFFICA_TYPE_SPECIMEN_DIR` is set).

- [ ] The specimen: every index style of Task 2 with German and English words that carry an i, j, l, 1 and ä (for example "Einfügen", "Inhaltsverzeichnis", "Zeilen 1–12", "Seite 11 von 111"), and the same words at 500 for comparison.
- [ ] Render it headless at 96, 120 and 144 dpi on the Windows PC; render it on hosted `ubuntu-latest` and `macos-15` through a throwaway branch with a push-triggered workflow that uploads the PNGs as an artifact (CLAUDE.md, "Screenshots of the app on other systems"); delete the branch only with the owner's yes.
- [ ] Read the pictures at 1:1 and at 4x: the i dot is separate from its stem at every size and scale at 600; 500 at 13.5 to 15 px is legible. Record the reading in the decision. If 500 fails somewhere, the scale changes (for example 600 up to 14 px) and the spec, the plan and `TypeScaleTests` change with it, before the frame milestones use it.
- [ ] Commit the specimen and the test; the pictures are not committed.

### Task 10: Measurement

- [ ] CI size steps green for the gallery, PDF and Write (`measure.cs size --check <rid>`); record the font bytes before and after.
- [ ] `--measure-startup` on the Windows PC, the branch point against this branch, 3 interleaved rounds of 10 runs (cold, warm, Write `thesis`, PDF cold and warm). A regression the method can see is a finding: report it with the numbers; the first lever for the faces is subsetting to Latin (spec 10), not a loosened limit.
- [ ] After the merge to `dev`: `gh workflow run measure.yml --ref dev -f platform=<linux|macos> -f target=<gallery|pdf|write>` on the Linux laptop (mains) and the Intel Mac is an **owner gate** (the runners serve `measure.yml` only).

### Task 11: Documents, roadmap and PR

- [ ] `Docs/DECISIONS.md`: "Design direction: B1 "Register, refined"" (the owner's six decisions, the calls of this plan, the font sources and sizes, the contrast table reference, the scaling reading of Task 9, the measured numbers). It supersedes the look of "Design direction: D "Formular Neutral"" and keeps its structure.
- [ ] `CLAUDE.md`, section "Shell": fonts (Source Sans 3, Barlow 500 and 600, the index-face rule), the run-time keys of `ShellTheme`, `TokenKeyUseTests`, `tools/icons-small.cs` with `--check`.
- [ ] `CHANGELOG.md` `[Unreleased]`: the new colours, type and small icons of Write and PDF.
- [ ] Roadmap: tick the tasks and criteria with evidence, status `done` with the date, regenerate, `check`.
- [ ] Build, the full test command, format, roadmap check; PR to `dev`; merge when CI is green (squash allowed).

## Acceptance (as in the roadmap)

1. The B1 tokens are in light, dark and high contrast; `TokenValuesTests`, `TokenParityTests`, `ContrastTests` (all four apps' tints and brand pairings) and `TokenKeyUseTests` pass.
2. Source Sans 3 400 and 600 and Barlow Semi Condensed 500 and 600 are shipped from pinned sources with SHA-256 and licences; the weight tests and `tools/licenses.cs check` pass; Public Sans is gone.
3. The type scale is in place and `TypeScaleTests` proves the 600 rule below 13.5 px; the reading at 100, 125 and 150 % on Windows, Linux and macOS is recorded.
4. Write and PDF run in the new tokens and type with their present layout; the full test command, the German layout test and the fit tests pass; the AOT apps were looked at on the Windows PC in both themes, high contrast and both languages.
5. The 16 and 24 px icons of Write and PDF are the drawn ones in the `.ico` files and the Linux PNGs; `icons-small.cs --check` runs in CI.
6. The size checks pass and the start comparison on the Windows PC shows no regression the method can see, or the owner has the numbers.

**Owner gates:** `measure.yml` on the Linux laptop and the Intel Mac after the merge; a person's look at the small type and the icons on the owner's machines at their own scaling.
