# App icons

`brand/` holds the brand marks, one 1024x1024 PNG per app: `suite.png` (Raffica), `write.png`, `sheets.png`, `slides.png` and `pdf.png`. They are transparent outside the rounded square (a margin of 40 px on every side).

## The mark

- A rounded square in the app's accent colour (the light-theme value of `Raffica.Color.Ink.*` in `src/Raffica.Shell/Styles/Tokens.axaml`): Write `#1D4F91`, Sheets `#1E6B47`, Slides `#A3420F`, PDF `#5E1A3E`. The suite mark is `#1B1D21`.
- The two-letter monogram in off-white `#F7F7F5`, italic and bold: `Wr`, `Sh`, `Sl`, `Pd`. The suite mark has a single large `R`.
- Wind streaks run in from the left and meet the letters: three streaks in the dark-theme ink of the app (Write `#8DB4EE`, Sheets `#7CCBA2`, Slides `#F0A374`, PDF `#E5A4C5`), four streaks in the four app colours for the suite. They are the shared "Raffica" element: the gust that pulls the letters forward.
- All marks share one geometry (same letter height and placement in the four app marks, same streak thickness, positions and slant). No Pagewing artwork is used.

## Where the marks come from

The letters are taken from generated artwork that the owner supplied. The canvas, the colours, the streaks and the placement were rebuilt so the marks are consistent and the streaks meet the letter contour without a gap. The generated sources are not kept in the repository; `brand/*.png` are the masters.

## What the packaging reads

| File | Used by |
| --- | --- |
| `src/Raffica.Pdf/Assets/raffica-pdf.ico` | the Windows installer (`SetupIconFile` in `packaging/windows/raffica.iss`, passed as `/DIconFile` by `tools/package.cs installer`) and `RafficaPdf.exe` itself (`<ApplicationIcon>` in `src/Raffica.Pdf/Raffica.Pdf.csproj`: file icon, taskbar, Start menu, PDF file icon) |
| `Docs/design/icons/linux/hicolor/<n>x<n>/apps/raffica-pdf.png` | the Debian package (`/usr/share/icons/hicolor`) and the AppImage (the 256x256 file is also the root icon); sizes 16, 24, 32, 48, 64, 128, 256 and 512 |
| `Docs/design/icons/linux/hicolor/<n>x<n>/apps/raffica-write.png` | the Debian package and the AppImage of Raffica Write (derived from `brand/write.png`, the same sizes) |
| `src/Raffica.Sheets/Assets/raffica-sheets.ico` | `RafficaSheets.exe` itself (`<ApplicationIcon>` in `src/Raffica.Sheets/Raffica.Sheets.csproj`) |
| `Docs/design/icons/linux/hicolor/<n>x<n>/apps/raffica-sheets.png` | nothing yet: the Linux packages of Raffica Sheets come with its release (derived from `brand/sheets.png`, the same sizes) |
| `brand/pdf.png` itself | `dotnet run tools/package.cs -- macos-app` (macOS only) makes `Contents/Resources/RafficaPdf.icns` of the bundle from it on every run; no binary is kept in the repository |

The `.ico` and the PNGs of 32 px and up are derived from `brand/pdf.png`; the 16 and 24 px files of PDF, Write and Sheets are drawn by code (see "The small sizes"); the macOS `.icns` is built from the master at packaging time. The `.ico` holds the sizes 16, 24, 32, 48, 64, 128 and 256 (PNG entries, 256 stored as 0 in the directory). The PDF and Write marks are packaged; `src/Raffica.Write/Assets/raffica-write.ico` is the Windows icon of Write. `src/Raffica.Sheets/Assets/raffica-sheets.ico` is the one of Sheets, whose packages follow with its release. Slides follows with its app.

## The small sizes

The 16 and 24 px icons of PDF, Write and Sheets are not downscales of the master but drawings of their own in `tools/icons-small.cs` (milestone 1.3.1, B1 spec section 4.4): the rounded square in the accent, no streaks, larger letters, every horizontal edge on a whole pixel, the letters slanted by 0.25 about the baseline. `dotnet run tools/icons-small.cs -- apply` writes the six Linux PNGs and replaces the 16 and 24 px entries of the three `.ico` files, keeping every other entry byte for byte; `-- generate --out <dir>` writes all four apps (Slides too) and an enlarged sheet for review; `-- --check` fails when a committed file differs from what the code makes, and CI runs it ("Small app icons are up to date", Linux). Change a small icon only in the tool, then run `apply`.

## How to derive the files

The Linux PNGs of Write are made by steps 1 and 2 with `brand/write.png` and the name `raffica-write.png` (`Icon=raffica-write`), those of Sheets with `brand/sheets.png` and the name `raffica-sheets.png`; the `.ico` of either app by step 3.

1. Resize `brand/pdf.png` to each size from 32 px up with a Lanczos filter (`Pillow`: `Image.resize((s, s), Image.LANCZOS)`); below 48 px add a light unsharp mask (radius 0.6, 60 percent) so the letters keep their edge. The 16 and 24 px files come from `tools/icons-small.cs` (above).
2. Save the PNGs of 32, 48, 64, 128, 256 and 512 px to `linux/hicolor/<n>x<n>/apps/raffica-pdf.png` (keep the file name; `tools/package.cs` and the `.desktop` file, `Icon=raffica-pdf`, depend on it).
3. Write the `.ico` from the seven sizes 16 to 256 (the 256 px entry has width and height 0 in its directory entry), then run `dotnet run tools/icons-small.cs -- apply` so the 16 and 24 px entries are the drawn ones.
4. The macOS icon needs no step of its own: `package.cs macos-app` resizes `brand/pdf.png` with `sips -z` into an `.iconset` (16, 32, 128, 256 and 512 px at 1x and at 2x, named `icon_<n>x<n>.png` and `icon_<n>x<n>@2x.png` as `iconutil` requires) and packs it with `iconutil -c icns` into `RafficaPdf.icns`, which `Info.plist` names as `CFBundleIconFile`. Both tools are part of macOS, so the step runs only there.
5. Run `dotnet run tools/package.cs -- selftest` and build the packages as described in `packaging/README.md`.

## Known limits

- `Sl` can read as `S/` because the italic `l` is a plain stroke.
- The suite mark is close to the dark window background on a dark theme; a hairline border would help if it is used there.
