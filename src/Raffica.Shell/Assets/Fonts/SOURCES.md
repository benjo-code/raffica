# Font sources

All fonts: SIL Open Font License 1.1 (texts in `third-party/source-sans-3`, `third-party/barlow-semi-condensed` and `third-party/carlito`). Every file below is the pinned upstream file, unchanged, except the two files in `Barlow/Unhinted`, which are the upstream files without their TrueType hinting (see "No hinting program in the chrome faces"). Adobe's `SourceSans3-Semibold.otf` is stored as `SourceSans3-SemiBold.otf`.

| File | Upstream URL | SHA-256 of the upstream file | SHA-256 of the shipped file |
|---|---|---|---|
| `SourceSans3-Regular.otf` | https://raw.githubusercontent.com/adobe-fonts/source-sans/ed1808970eb3c7301c9a523bee26473ba0bb62fa/OTF/SourceSans3-Regular.otf | 08df266400933d3178d081a45f94a08814c3e55b4b7dd2e0ff69cb1329f13ab6 | (the same) |
| `SourceSans3-SemiBold.otf` | https://raw.githubusercontent.com/adobe-fonts/source-sans/ed1808970eb3c7301c9a523bee26473ba0bb62fa/OTF/SourceSans3-Semibold.otf | 36f1cd2c344aa3109e64429bce41a41e4b2b923beb2db19b8dbf9bb56f05a4f9 | (the same) |
| `Barlow/Unhinted/BarlowSemiCondensed-Medium.ttf` | https://raw.githubusercontent.com/google/fonts/1179807583d55291a13604e30b6affd988d08bb4/ofl/barlowsemicondensed/BarlowSemiCondensed-Medium.ttf | 4998b693a190b76f2b11315844345a8546c1e2e6a320905507a9eed04edf8b48 | 3f8738eea740950e663e27d9f128fe73c126c7f6ef672f405d0a9868b8fbf581 |
| `Barlow/Unhinted/BarlowSemiCondensed-SemiBold.ttf` | https://raw.githubusercontent.com/google/fonts/1179807583d55291a13604e30b6affd988d08bb4/ofl/barlowsemicondensed/BarlowSemiCondensed-SemiBold.ttf | bd299f4bc5b44d30be8d42e9bad3a5df7d66af1cd55d0ed72a8b8916360a1424 | b812b4be30d01677500cf3dba4a1b1d98c42cdffeae6cc2be5344d75886dc2ee |
| `Barlow/Hinted/BarlowSemiCondensed-Medium.ttf` | (the same upstream file) | 4998b693a190b76f2b11315844345a8546c1e2e6a320905507a9eed04edf8b48 | (the same) |
| `Barlow/Hinted/BarlowSemiCondensed-SemiBold.ttf` | (the same upstream file) | bd299f4bc5b44d30be8d42e9bad3a5df7d66af1cd55d0ed72a8b8916360a1424 | (the same) |
| `Carlito-Regular.ttf` | https://raw.githubusercontent.com/google/fonts/2fe1e8c6b137fb13041a7cfca6fdcd8a910ea4dc/ofl/carlito/Carlito-Regular.ttf | f6418f708baede9789daef5d458c0f53d2a888af9820e8062934e504fedc6595 | (the same) |
| `Carlito-Bold.ttf` | https://raw.githubusercontent.com/google/fonts/2fe1e8c6b137fb13041a7cfca6fdcd8a910ea4dc/ofl/carlito/Carlito-Bold.ttf | bb5d20f79b82599ec72983597437373a80f2d2085fa91fc144fd74e876a594db | (the same) |
| `Carlito-Italic.ttf` | https://raw.githubusercontent.com/google/fonts/2fe1e8c6b137fb13041a7cfca6fdcd8a910ea4dc/ofl/carlito/Carlito-Italic.ttf | 0b019225e58d702bfedcbd35c21696769f8ee115cb6343f84c2f240312450d1c | (the same) |
| `Carlito-BoldItalic.ttf` | https://raw.githubusercontent.com/google/fonts/2fe1e8c6b137fb13041a7cfca6fdcd8a910ea4dc/ofl/carlito/Carlito-BoldItalic.ttf | b32928186c119599e03ca6a1ffc680fdcb7fac95772f4b95d989cf6cd3861517 | (the same) |

To make the unhinted Barlow files again: `dotnet run tools/font-dehint.cs -- dehint <upstream file> src/Raffica.Shell/Assets/Fonts/Barlow/Unhinted/<file>` (deterministic: the result has the SHA-256 above).

## Spine words

The four words of the spine label (Write, Sheets, PDF, Slides; milestone 1.3.2) are not drawn with a font: they are path geometries in `Styles/SpineWords.axaml`, made by `tools/spine-words.cs` from Barlow Semi Condensed Bold Italic at 18 px. That file is a design-time input only: it is **not shipped and not in the repository**. It is the same family as the shipped Barlow files (SIL Open Font License 1.1, `third-party/barlow-semi-condensed`), from the same commit of google/fonts:

| File | Upstream URL | SHA-256 |
|---|---|---|
| `BarlowSemiCondensed-BoldItalic.ttf` | https://raw.githubusercontent.com/google/fonts/1179807583d55291a13604e30b6affd988d08bb4/ofl/barlowsemicondensed/BarlowSemiCondensed-BoldItalic.ttf | 65270ba022e056074b0b8f4a9e51a03b0df2e10d04700dcd0a792e524a87bced |

The tool holds the URL and the SHA-256 as constants and refuses any other file. `dotnet run tools/spine-words.cs -- generate --font <file> --out src/Raffica.Shell/Styles/SpineWords.axaml` writes the geometries; `dotnet run tools/spine-words.cs -- --check` (CI, `build-linux`, step "Spine words are up to date") downloads the pinned file and fails when the committed file differs. The outlines are read from the font's glyf table, not from Skia: Skia hands on the outline of the system's font engine (FreeType rounds it to 1/1024 em, DirectWrite raises the quadratics to cubics), so the same font gave other bytes on Linux and Windows. Advances at 18 px: Write 38.02, Sheets 48.6, PDF 27.36, Slides 42.48 px.

## Why static files

Avalonia 12 on Skia does not apply the weight axis of a variable font: every weight renders as the default instance (milestone 1.1 found it with Public Sans, whose variable file drew Thin for 400, 500 and 600). So the shell embeds one static file per weight, and `SourceSans3WeightsTests` and `BarlowWeightsTests` prove that the two weights of each face draw with different widths.

## No hinting program in the chrome faces

DirectWrite (Windows) and FreeType (Linux) run the hinting program of a TrueType font for every new glyph, size and weight. With the hinted files (Adobe's `TTF/` builds of Source Sans 3 and the autohinted Barlow of google/fonts) the first drawing of a line of chrome text took 3.4 to 3.9 ms against 1.1 ms for the unhinted Public Sans, and the start of Raffica PDF on Windows went about 40 ms over the branch point and over its limit (milestone 1.3.1). So:

- **Source Sans 3** is Adobe's CFF build (`OTF/`), unchanged: CFF has no TrueType hinting program (1.4 ms for the same line). Source Sans 3 has the Reserved Font Name "Source", so a modified file would have to be renamed; the CFF build needs no change.
- **Barlow Semi Condensed** comes in two files per weight, chosen by `OnPlatform` in `Styles/Fonts.axaml`. **Windows and macOS** take the google/fonts file without its hinting (`Barlow/Unhinted`, 1.1 ms), made by `tools/font-dehint.cs`; Barlow has no Reserved Font Name. It also reads cleaner on Windows: the dot of the i stays apart from the stem at every size and scale of the specimen (the hinted file merged it at 12.5 and 15 px). **Linux** keeps the upstream file (`Barlow/Hinted`): FreeType hints a face that has no hinting program with its own autohinter, which pulled the x-height up into the dot at 13 to 14 px in the hosted reading, while the hinted file kept them apart. The start of the apps on Linux with the hinted file is not measured yet (`measure.yml` on the Linux laptop, an owner gate). The CFF build of the Barlow project (jpt/barlow, 2020) was not taken: its tabular one is narrower than its tabular zero, so figures would not align.

`ChromeFontHintingTests` fails when a chrome face for Windows and macOS carries a TrueType hinting program again, and `FontResourcesTests.TheIndexFaceIsTheHintedFileOnLinuxOnly` pins the choice per system. Carlito keeps its hinting: it draws document content, not the chrome.

## Size

The embedded font files add 3,789,476 bytes (about 3.6 MiB) to `Raffica.Shell`: Carlito, four styles, 2,734,244; Source Sans 3, two weights, 674,560; Barlow Semi Condensed, two weights in two files each, 380,672 (unhinted 165,340, hinted 215,332). Milestone 1.3.1 replaced Public Sans (three weights, 183,768) with Source Sans 3 and added Barlow Medium and the unhinted copies: plus 761,692 bytes. Carlito is the bulk. If a size limit is ever hit, the first lever is a Latin subset of the UI faces (B1 spec, section 10); a subset of Source Sans 3 must be renamed (Reserved Font Name "Source", `third-party/source-sans-3/README.md`).
