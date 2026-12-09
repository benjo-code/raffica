# Source Sans 3 – third-party license

Raffica embeds the font **Source Sans 3** (weights 400 and 600) as the text face of the interface (chrome) of all apps. It lies in `src/Raffica.Shell/Assets/Fonts/` and is embedded in `Raffica.Shell`.

## Source and license

- Project: https://github.com/adobe-fonts/source-sans, release `3.052R` (tag commit `ed1808970eb3c7301c9a523bee26473ba0bb62fa`), the static CFF files `OTF/SourceSans3-Regular.otf` and `OTF/SourceSans3-Semibold.otf` (not the TrueType files of `TTF/`: their hinting program made the first drawing of chrome text about three times as slow on Windows, see the decision "Design direction: B1 "Register, refined"").
- License: SIL Open Font License 1.1, text in [OFL.txt](OFL.txt) (the `LICENSE.md` of the same commit: Copyright 2010-2022 Adobe, with Reserved Font Name 'Source').
- The files are the upstream files, unchanged; `SourceSans3-Semibold.otf` is stored as `SourceSans3-SemiBold.otf`. Their SHA-256 are in `src/Raffica.Shell/Assets/Fonts/SOURCES.md`.
- **Reserved Font Name:** a modified version (for example a subset to Latin, the first lever of the B1 spec against a size limit) must not be called "Source". Subsetting therefore means renaming the family inside the file and in `Fonts.axaml`.
