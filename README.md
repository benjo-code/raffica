# Raffica

Raffica ("gust" in Italian) is a fast, open-source office suite for Windows, Linux and macOS: Raffica Office with Write, Sheets, Slides and PDF. It grows out of the PDF editor [Pagewing](https://github.com/benjo-code/Pagewing); speed (startup, opening, scrolling) is the core promise.

**Status:** in development. Two apps exist, in English and German:

- **Raffica PDF:** view, search, print, annotate, fill forms, add a visible signature, organize pages, redact, recognize text in scans (OCR) and correct lines of text.
- **Raffica Write:** a word processor for Word documents (`.docx`): page view and writing view, formatting and styles, headings, lists and outline, sections, page numbers and page setup, tables, pictures, footnotes and endnotes, captions, cross-references and tables of contents, links, find and replace, tracked changes (shown, accepted and rejected; your own edits are not tracked), comments, spell checking (English US and UK, German), print, PDF export and recovery of unsaved work. Right-to-left text is laid out left to right, with a note. Input methods (IME) have not been checked on any system.

Sheets and Slides do not exist yet. See [Docs/ROADMAP.md](Docs/ROADMAP.md).

**Releases** are on the [releases page](https://github.com/benjo-code/raffica/releases): v0.1.0 (Raffica PDF for Windows and Linux), v0.2.0 (adds macOS) and v0.3.0 (the first with Raffica Write). The releases up to 0.2.0 contain Raffica PDF only.

**What has been tried, and what has not** (the open checks are listed in [packaging/README.md](packaging/README.md)):

- **Windows:** the installer was installed, upgraded from the published 0.2.0 installer and uninstalled on one development machine. The portable ZIP of the suite has no smoke test of its own.
- **Linux:** the packages of both apps were built and smoke-tested in a container (Ubuntu 22.04). They have **not yet been installed or run on a real Linux desktop** (test builds ran on hosted Ubuntu machines under a virtual display).
- **Updates and opening files:** checked on GitHub-hosted machines with test builds (a test key and a local server, not the release key and GitHub): updates through the apps on Windows (installer), Linux (AppImage) and macOS, and a double click on a `.docx` in Explorer, Nautilus and Finder (Explorer on a Windows with no other `.docx` program; with Word installed, Word opens the file until you choose Write). On GitHub-hosted machines the published 0.2.0 Raffica PDF also updated itself to the published 0.3.0 (Windows installer, AppImage, macOS Intel and Apple silicon), and the published packages of Raffica Write started and opened a `.docx`. None of this was done on a real device.
- **Printing:** printing from Raffica Write was checked with virtual printers only, never on paper.
- **macOS:** the disk images of both apps are built on Apple-silicon CI runners and smoke-tested there and on Intel CI runners (signature check and a start without a window; the Apple-silicon images on Apple silicon, the Intel images on Intel). An earlier Intel image of Raffica PDF (before release 0.2.0) was also checked by hand on a real Mac with macOS 15. The Apple-silicon images have not been started by hand, and the image of Raffica Write has not been tried by hand on a real Mac at all.

## Install

The table lists the files of a release from 0.3.0 on. The two Windows files carry both apps; on Linux and macOS each app is a download of its own.

| Platform | File | Notes |
| --- | --- | --- |
| Windows (x64) | `Raffica-<version>-win-x64-setup.exe` | Installer for both apps, per user by default (no administrator rights needed), English and German. Adds a Start menu entry for each app and registers Raffica PDF for PDF files and Raffica Write for Word documents. Your settings stay when you uninstall. |
| Windows (x64) | `Raffica-<version>-win-x64-portable.zip` | Both apps. Unpack anywhere and run `RafficaPdf.exe` or `RafficaWrite.exe`. See "Default app" below before you delete the folder. |
| Linux (x86_64) | `raffica-pdf_<version>_amd64.deb` | Raffica PDF. Installs to `/usr/lib/raffica-pdf` and adds the commands `raffica-pdf` and `raffica`. |
| Linux (x86_64) | `RafficaPdf-<version>-x86_64.AppImage` | Raffica PDF in one file. `chmod +x` it and run it. Needs no `libfuse2`. |
| Linux (x86_64) | `raffica-write_<version>_amd64.deb` | Raffica Write. Installs to `/usr/lib/raffica-write` and adds the command `raffica-write`. |
| Linux (x86_64) | `RafficaWrite-<version>-x86_64.AppImage` | Raffica Write in one file, as above. |
| macOS (Apple silicon) | `RafficaPdf-<version>-macos-arm64.dmg` | Raffica PDF, macOS 15 or newer. |
| macOS (Intel) | `RafficaPdf-<version>-macos-x64.dmg` | Raffica PDF, macOS 15 or newer. |
| macOS (Apple silicon) | `RafficaWrite-<version>-macos-arm64.dmg` | Raffica Write, macOS 15 or newer. |
| macOS (Intel) | `RafficaWrite-<version>-macos-x64.dmg` | Raffica Write, macOS 15 or newer. |

The files come from the [releases page](https://github.com/benjo-code/raffica/releases). A `SHA256SUMS-windows.txt`, a `SHA256SUMS-linux.txt` and a `SHA256SUMS-macos.txt` list the checksums. In releases up to 0.2.0 the Windows files are named `RafficaPdf-<version>-win-x64-setup.exe` and `-portable.zip` and contain Raffica PDF only.

**Windows.** The files are not signed with a code-signing certificate (Authenticode), so Windows SmartScreen shows "Windows protected your PC" when you start the installer or a program for the first time. Choose "More info", then "Run anyway". Only do this for a file you downloaded from the releases page above. An installation of Raffica PDF that you update to 0.3.0 or newer gets Raffica Write too, in the folder it already has.

**Linux.** The packages need glibc 2.35 or newer (Ubuntu 22.04 or newer, current Debian). The `.deb` files depend on `libfontconfig1`, `libx11-6`, `libice6`, `libsm6`, `libssl3` and the ICU library (`libicu70`, `72`, `74`, `76`, `77` or `78`), which `apt` installs; `libcups2` (printing) and `xdg-utils` are recommended. The AppImages use the same libraries from your system. An AppImage is not integrated into the desktop by itself; when you accept the app's offer to become the default or use the default-app command (see below), it also writes a menu entry and icons into your user folder. Other desktops may need `chmod +x` in the file properties first. Printing uses CUPS.

**macOS.** Pick the `.dmg` that matches your Mac (Apple menu, "About This Mac": "Apple M..." is `arm64`, "Intel" is `x64`), open it and drag the app (`Raffica PDF.app` or `Raffica Write.app`) onto the `Applications` link. The apps are only ad-hoc signed: there is no Apple Developer ID and no notarization, so macOS blocks the first launch of each app. Start it once, then open System Settings, Privacy & Security, scroll to the message about the app and choose "Open Anyway". On macOS 15 a right-click on the app and "Open" no longer skips this check. In a terminal the same is `xattr -dr com.apple.quarantine "/Applications/Raffica PDF.app"` (or `"/Applications/Raffica Write.app"`). Only do this for a file you downloaded from the releases page above. To use the PDF command line tool from a terminal, link it: `ln -s "/Applications/Raffica PDF.app/Contents/MacOS/raffica" /usr/local/bin/raffica`. Keep the apps in `Applications` (or another normal folder): started from the mounted disk image they cannot update themselves.

## Default app

When another program is the default for its file type (`.pdf` for Raffica PDF, `.docx` for Raffica Write), each app asks whether it should be the default: Raffica PDF once the first page of a document is on screen, Raffica Write after the first page or when it opens without a document. "Set as default" does it; "Not now" asks again after 30 days; "Don't ask again" stops the question. You can also do it later: in Raffica PDF under Settings and with the command "Make Raffica the default app for PDFs", in Raffica Write under Settings and with the command "Set as default app" (Home tab; on a Mac also in the application menu).

- **Windows** does not allow a program to choose for you: the app registers itself and opens the "Default apps" page of the system settings, where you confirm. Raffica PDF is listed there as "Raffica", Raffica Write as "Raffica Write".
- **Linux:** the app uses `xdg-mime`.
- **macOS:** the app asks LaunchServices, from an installed copy only (not from the disk image or a translocated copy). This was tried with Raffica PDF on a real Intel Mac with macOS 15 (before release 0.2.0), not yet with Raffica Write on a real Mac (on hosted Macs it worked with a test build).

**Portable ZIP:** nothing is registered until you accept the question or use the default-app command (also in Settings). After that, entries under `HKCU` point at the unpacked folder, and deleting the folder does not remove them. Run `RafficaPdf.exe --unregister-file-types=user` and `RafficaWrite.exe --unregister-file-types=user` before you delete it.

## Updates

Each app looks for a new version at most every 24 hours: Raffica PDF once the first page of a document is on screen, Raffica Write after the first page or when it opens without a document. It talks only to GitHub: the program asks `api.github.com` for the latest release of this repository and fetches the release information and files from `github.com`, which hands them over from GitHub's release storage. The addresses are fixed in the program; there is no other network use and no telemetry. Switch it off in the app under Settings, "Check for updates automatically"; with the switch off the app opens no connection of its own (the command "Check for updates" still checks on request). Both apps have the switch, and each has its own.

- **Windows installer:** a button "Update available" appears in the title bar. One setup updates both apps, whichever app you start it from. Close the other app first: the update is refused with a note while it runs from the same folder. After the restart only the app you updated from opens again.
- **AppImage:** the same button. Each app updates its own file.
- **macOS:** the same button. Each app downloads the `.dmg` of your architecture, copies the new app next to the old one and swaps them after it quits. It needs the folder that holds the app to be writable for you and says so when it is not; a copy that runs from the disk image gets a note to move it to Applications. The download page stays available. The update of Raffica PDF was run by hand on a real Intel Mac against a test release before 0.2.0; the update from the published 0.2.0 to 0.3.0 ran on hosted Macs only, with images downloaded without quarantine.
- **`.deb` and portable ZIP:** these forms cannot update themselves. The app only points you to the download page.
- **Before an install** the app asks about unsaved changes in every open document. If you cancel, nothing is installed. After the restart it opens your documents again (an untitled document that you did not save is not reopened).
- **What is checked:** the signature of the release information, and the size and SHA-256 of the downloaded file. Nothing is installed if one of them does not match.
- The newest release is offered as an update only when it is newer than the installed version.

**Tried on GitHub-hosted machines only:** the published 0.2.0 Raffica PDF updated itself to the published 0.3.0 (Windows installer, AppImage, macOS Intel and Apple silicon), and with test builds (a test key and a local server) both apps updated themselves from 0.3.0 to 0.3.1. **Not tried yet:** an update of Raffica Write from a published release (first possible with the release after 0.3.0), and an update of either app on a real device with these versions.

## About

"About Raffica PDF" and "About Raffica Write" show the version, the licence and the notices of the third-party components. Both apps show the same combined list.

## Command line

`RafficaPdf` (on Linux `raffica-pdf`) and `RafficaWrite` (on Linux `raffica-write`) take the files to open as arguments, and these switches:

- `--lang en|de`, `--theme light|dark|system`, `--high-contrast`
- `--settings-file <path>`: keeps the settings, recent files and other data of the app next to that file and gives the instance its own identity; for tests and measurements
- `--print-string <key>`
- `--register-file-types=user|machine` and `--unregister-file-types=user|machine` (Windows, used by the installer)
- measurement switches that start with `--measure-` (each needs `--settings-file` and a file)

A second start with a file opens it in the running window. The switches `--finish-update`, `--after-process` and `--restore-session` belong to the updater and are not meant to be typed.

`raffica` is a separate command-line tool that works on PDF files without a window: `raffica info | render | text | search | rotate | merge | split | export | redact | ocr`. `raffica --help` lists every option. It ships in the Windows packages (folder `cli`), in the `.deb` of Raffica PDF (`/usr/bin/raffica`) and inside the macOS app (`Raffica PDF.app/Contents/MacOS/raffica`, see "macOS" above for the link).

## Build from source

Prerequisite: the .NET 10 SDK (`global.json` pins the version). On Linux, Native AOT publishing also needs `clang` and `zlib1g-dev`; on macOS, the Xcode command-line tools (`xcode-select --install`); Native AOT builds only on the operating system it targets, so the macOS apps are published on a Mac (`-r osx-arm64` or `-r osx-x64`); on Windows, the Visual Studio C++ build tools (and the folder `Microsoft Visual Studio\Installer` on the `PATH`, so that the AOT publish finds `vswhere`).

```
dotnet build Raffica.slnx -c Release
dotnet run tools/native-fetch.cs -- --rid win-x64 --out artifacts/native/win-x64     # linux-x64 on Linux, osx-arm64 or osx-x64 on macOS; fetches the OCR library (no token needed)
dotnet test Raffica.slnx -c Release --no-build --max-parallel-test-modules 1         # set RAFFICA_REQUIRE_OCR=1 to fail instead of skip without the OCR library
dotnet format Raffica.slnx --verify-no-changes
dotnet publish src/Raffica.Pdf -c Release -r win-x64 -o out/pdf                      # the PDF app, Native AOT (linux-x64 on Linux)
dotnet publish src/Raffica.Write -c Release -r win-x64 -o out/write                  # the Write app, Native AOT
dotnet publish src/Raffica.Cli -c Release -r win-x64 -o out/cli                      # the command line tool, Native AOT
```

The OCR library comes from a release of this repository and needs no token. Without a token GitHub allows 60 API calls per hour per address, which is plenty for this step; set `GH_TOKEN` only if you run it many times.

The macOS bundles and images are `dotnet run tools/package.cs -- macos-app ...` and `-- dmg ...` (macOS only; `--app-kind write` for Raffica Write). The packages are built by `tools/package.cs` and the workflow `.github/workflows/release.yml`; the owner's steps for a release are in [packaging/README.md](packaging/README.md). Decisions are in [Docs/DECISIONS.md](Docs/DECISIONS.md), the change history in [CHANGELOG.md](CHANGELOG.md).

## License

GPL-3.0-or-later, like Pagewing – see [LICENSE](LICENSE). The notices of the third-party components are in `third-party/` and shown in the About card of both apps.
