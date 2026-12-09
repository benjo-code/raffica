# Font sources

All fonts: SIL Open Font License 1.1 (texts in `third-party/source-sans-3`, `third-party/barlow-semi-condensed` and `third-party/carlito`). Every file below is the pinned upstream file, unchanged (one is renamed: Adobe's `SourceSans3-Semibold.ttf` is stored as `SourceSans3-SemiBold.ttf`).

| File | Upstream URL | SHA-256 |
|---|---|---|
| `SourceSans3-Regular.ttf` | https://raw.githubusercontent.com/adobe-fonts/source-sans/ed1808970eb3c7301c9a523bee26473ba0bb62fa/TTF/SourceSans3-Regular.ttf | 4644c81b86ec9caaa76b634889968ed3c4f4f52f054855933acc7c2b21e53b0f |
| `SourceSans3-SemiBold.ttf` | https://raw.githubusercontent.com/adobe-fonts/source-sans/ed1808970eb3c7301c9a523bee26473ba0bb62fa/TTF/SourceSans3-Semibold.ttf | a3f4f8dcf343a8f24dc61951de93f3ba1558b15cd250ba24af8a40e957081b7d |
| `BarlowSemiCondensed-Medium.ttf` | https://raw.githubusercontent.com/google/fonts/1179807583d55291a13604e30b6affd988d08bb4/ofl/barlowsemicondensed/BarlowSemiCondensed-Medium.ttf | 4998b693a190b76f2b11315844345a8546c1e2e6a320905507a9eed04edf8b48 |
| `BarlowSemiCondensed-SemiBold.ttf` | https://raw.githubusercontent.com/google/fonts/1179807583d55291a13604e30b6affd988d08bb4/ofl/barlowsemicondensed/BarlowSemiCondensed-SemiBold.ttf | bd299f4bc5b44d30be8d42e9bad3a5df7d66af1cd55d0ed72a8b8916360a1424 |
| `Carlito-Regular.ttf` | https://raw.githubusercontent.com/google/fonts/2fe1e8c6b137fb13041a7cfca6fdcd8a910ea4dc/ofl/carlito/Carlito-Regular.ttf | f6418f708baede9789daef5d458c0f53d2a888af9820e8062934e504fedc6595 |
| `Carlito-Bold.ttf` | https://raw.githubusercontent.com/google/fonts/2fe1e8c6b137fb13041a7cfca6fdcd8a910ea4dc/ofl/carlito/Carlito-Bold.ttf | bb5d20f79b82599ec72983597437373a80f2d2085fa91fc144fd74e876a594db |
| `Carlito-Italic.ttf` | https://raw.githubusercontent.com/google/fonts/2fe1e8c6b137fb13041a7cfca6fdcd8a910ea4dc/ofl/carlito/Carlito-Italic.ttf | 0b019225e58d702bfedcbd35c21696769f8ee115cb6343f84c2f240312450d1c |
| `Carlito-BoldItalic.ttf` | https://raw.githubusercontent.com/google/fonts/2fe1e8c6b137fb13041a7cfca6fdcd8a910ea4dc/ofl/carlito/Carlito-BoldItalic.ttf | b32928186c119599e03ca6a1ffc680fdcb7fac95772f4b95d989cf6cd3861517 |

## Why static files

Avalonia 12.1.4 on Skia does not apply the weight axis of a variable font: every weight renders as the default instance (milestone 1.1 found it with Public Sans, whose variable file drew Thin for 400, 500 and 600). So the shell embeds one static file per weight, and `SourceSans3WeightsTests` and `BarlowWeightsTests` prove that the two weights of each face draw with different widths.

Source Sans 3 comes from Adobe's own release (3.052R, the upstream of the variable file in google/fonts): its static TTFs need no instancing step and no fontTools. They are hinted and larger than an instance of the variable file would be (see "Size").

## Size

The embedded font files add 3,806,676 bytes (about 3.6 MiB) to `Raffica.Shell`: Carlito, four styles, 2,734,244; Barlow Semi Condensed, two weights, 215,332; Source Sans 3, two weights, 857,100. Milestone 1.3.1 replaced Public Sans (three weights, 183,768) with Source Sans 3 and added Barlow Medium (105,560): plus 778,892 bytes. Carlito is the bulk. If a size limit is ever hit, the first lever is a Latin subset of the UI faces (B1 spec, section 10); a subset of Source Sans 3 must be renamed (Reserved Font Name "Source", `third-party/source-sans-3/README.md`).
