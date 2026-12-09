# Barlow Semi Condensed – third-party license

Raffica embeds the font **Barlow Semi Condensed** Medium (500) and SemiBold (600) as the index face of the interface: group names, figures, counters and the field-code badges of the apps. It lies in `src/Raffica.Shell/Assets/Fonts/` and is embedded in `Raffica.Shell`.

## Source and license

- Project: https://github.com/jpt/barlow, taken from https://github.com/google/fonts at commit `1179807583d55291a13604e30b6affd988d08bb4` (`ofl/barlowsemicondensed/BarlowSemiCondensed-Medium.ttf` and `-SemiBold.ttf`; the SemiBold file is byte-identical to the one first taken at commit `2fe1e8c6b137fb13041a7cfca6fdcd8a910ea4dc`).
- License: SIL Open Font License 1.1, text in [OFL.txt](OFL.txt) (Copyright 2017 The Barlow Project Authors).
- **Two files per weight:** Linux takes the upstream files, unchanged (`src/Raffica.Shell/Assets/Fonts/Barlow/Hinted`). Windows and macOS take a **modified** copy without the TrueType hinting (`Barlow/Unhinted`), made by `dotnet run tools/font-dehint.cs -- dehint <upstream> <shipped>`: the tables fpgm, prep and cvt removed, the glyph instructions emptied, the hinting limits of maxp and two flags of head cleared; outlines, metrics, names and every other table unchanged. The hinting program made the first drawing of chrome text about three times as slow on Windows and pushed the start of Raffica PDF over its limit; on Linux FreeType would hint the unhinted copy itself and merge the dot of the i with its stem (decision "Design direction: B1 "Register, refined""). The OFL allows modified versions; Barlow has no Reserved Font Name, so the family keeps its name. The SHA-256 of the upstream and the shipped files are in `src/Raffica.Shell/Assets/Fonts/SOURCES.md`.
