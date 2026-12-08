# Milestone 4.9: the first release of Raffica Write

Design of 2026-12-07. It completes the section "4.9" of the Write spec (`2026-11-13-raffica-write-design.md`), which left the installer shape and the release number to the owner. Marks: **(owner)** was decided by the owner, **(call)** was decided while writing this and can be corrected.

## 1. Intent

Raffica Write is published for the first time, together with Raffica PDF, as release **0.3.0** (owner, 2026-12-07). A user can install it on Windows, Linux or macOS, open a `.docx` from the file manager, make Write the default app for `.docx` if they want to, and get later versions through the app. Users who already run Raffica PDF 0.1.0 or 0.2.0 update as before and lose nothing.

The release itself happens only on the owner's instruction.

## 2. Goals, non-goals, anti-goals

**Goals**
- Write packages for all three systems, in the same release as the PDF packages.
- One installer for the suite on Windows (owner, approach A).
- A default-app offer for `.docx` that behaves like the PDF one.
- An update path for Write, and an unbroken one for installed PDF copies.
- An About card with version and third-party notices in Write.
- CHANGELOG, README and packaging checklists that describe a two-app suite.

**Non-goals**
- Code signing with a paid certificate, notarization, store or distribution channels (winget, Flatpak, rpm).
- A suite launcher or a suite-wide settings screen.
- Separate version numbers per app.
- Self-update for the `.deb` and the portable ZIP (they point to the download page, as today).
- Registering `.docm`, `.dotx` or `.doc`.
- A command line tool for Write.
- Fixing the open findings of 4.8 (they are release decisions, section 8).

**Anti-goals** (any of these means failure even if everything builds)
- An installed PDF copy can no longer update, or an update loses unsaved work in either app.
- Uninstalling or unregistering one app removes the other app's file registration.
- Write makes itself the default app without being asked.
- The release carries a file that no check has run on.

## 3. Constraints

Installed 0.1.0 and 0.2.0 copies cannot be changed, so the 0.3.0 release has to fit them:

- They read `releases/latest` of this repository, a tag `vX.Y.Z` and one signed manifest. Every release marked "latest" must therefore carry all PDF files, and both apps share one release and one version.
- The manifest parser skips kinds it does not know (`ManifestVerifier`), and takes file names from the manifest (only the safe-name rule applies). New kinds are safe; reusing a kind for a second file is not.
- The Windows update runs the file of kind `win-x64-setup` silently and then expects `RafficaPdf.exe` of the manifest version in the old install folder. The installer keeps its `AppId`, and `RafficaPdf.exe` stays at the root of the folder.
- The macOS update accepts a disk image with exactly one `.app`, with the bundle identifier of Raffica PDF. The PDF images stay single-app images.
- The AppImage update replaces one file that starts one program. The PDF AppImage stays PDF only.

Also: Native AOT without IL warnings; macOS ad-hoc signing only, minimum version from `packaging/native/versions.txt`; shared code moves out of `Raffica.Pdf`, it is not copied (Write spec); every UI string in English and German; every command with its own icon; nothing of the new features exists at startup before the first sharp page.

## 4. Approaches

- **A. Suite installer on Windows, separate Write packages on Linux and macOS.** Keeps the owner's earlier decision "one installer for the suite" where the installed copies allow it. Costs: a different package shape per system; Windows updates must respect a running second app; existing PDF users receive Write with their update.
- **B. Separate Write packages on all three systems.** Simpler updates and an unchanged PDF installer, but two installers on Windows, shared libraries installed twice, and the suite installer postponed.
- **Ruled out: one suite package everywhere.** It breaks the macOS and AppImage updates of installed copies (section 3).

**The owner picked A** (2026-12-07). This replaces nothing in `DECISIONS.md` "Suite structure and order of work"; the plan records how that decision applies per system.

## 5. Design

### 5.1 The files of 0.3.0

| System | Files | Note |
| --- | --- | --- |
| Windows | `Raffica-0.3.0-win-x64-setup.exe`, `Raffica-0.3.0-win-x64-portable.zip` | both apps; renamed from `RafficaPdf-*` **(call)** |
| Linux | `RafficaPdf-0.3.0-x86_64.AppImage`, `raffica-pdf_0.3.0_amd64.deb` | unchanged names |
| Linux | `RafficaWrite-0.3.0-x86_64.AppImage`, `raffica-write_0.3.0_amd64.deb` | new |
| macOS | `RafficaPdf-0.3.0-macos-{arm64,x64}.dmg` | unchanged |
| macOS | `RafficaWrite-0.3.0-macos-{arm64,x64}.dmg` | new |

Plus the checksum files, the signed manifest and the source archives the release already carries.

### 5.2 Windows suite

- Same `AppId`. The product is named "Raffica"; a new installation goes to `{autopf}\Raffica`, an existing one stays in its folder **(call)**.
- Both apps are always installed; there are no components to choose **(call)**. Existing PDF users get Write with their next update (owner).
- One flat folder holds both programs, so shared libraries exist once. Packaging fails when the two publish folders hold a file of the same name with different bytes **(call)**.
- One Start menu entry per app. Each app registers its own file type on install and removes only its own on uninstall.
- The portable ZIP holds both apps in the same layout.

### 5.3 Linux and macOS packages

- Linux: package `raffica-write`, program folder `/usr/lib/raffica-write`, command `raffica-write`, desktop file with the DOCX MIME type, `StartupWMClass=RafficaWrite`, icons made from `Docs/design/icons/brand/write.png`.
- macOS: `Raffica Write.app`, identifier `io.github.benjo-code.raffica.write`, document type `org.openxmlformats.wordprocessingml.document` (role Editor, rank Alternate), its own icon, ad-hoc signed.

### 5.4 Default app for `.docx`

- The same behaviour as the PDF app: after Write's first start with another default, one card (Set as default, Not now for 30 days, Don't ask again), a command and a settings row. Never in a measurement run.
- Windows registers Write under its own names (ProgID `Raffica.DOCX`, capabilities and registered application of its own) and opens the system's Default apps page; Linux uses `xdg-mime`; macOS asks LaunchServices from an installed copy.
- The PDF registration keeps its keys. Its removal is narrowed to those keys, because today it deletes all of `Software\Raffica` **(call)**.

### 5.5 Updates

- Write gets the same update button, command, card and "check automatically" setting as PDF, with the same checks (signature, size, SHA-256).
- New manifest kinds for the Write AppImage, Write `.deb` and the two Write disk images. On Windows both apps use `win-x64-setup`.
- Before an install, every unsaved document is asked about; Cancel stops the install. After the restart the saved documents that were open come back.
- **Windows only:** while the other app of the same installation is running, the install is refused with a note that names it ("Close Raffica Write, then install again"). Nothing closes the other app by force **(call)**.
- Each app keeps its own update state, session file, staging folder and helper folder. PDF keeps its current places; neither app reads or deletes the other's.

### 5.6 About and notices

Write gets an About card (version, licence, third-party notices), also in the Mac menu. Both apps show one combined notices file; a split per app goes to the backlog **(call)**.

### 5.7 Code

The update flow, the default-app services, the registry writer with the registration switches and the About card move from `Raffica.Pdf` with `git mv` into **a new shared project** for the two apps (`Raffica.Distribution` as a working name; it references Core, Shell and Hosting) **(call)**.

Why not `Raffica.Hosting`: the 4.8 test `NoWriteProjectCreatesNetworkOrProcessTypes` scans Hosting and every `Raffica.Write*` project for network and process types, so that a document can never make Write fetch or run anything. The moved code does both. In a project of its own, that test and its allow list stay as they are. Only the two apps may reference the new project (a guard test pins this); no document library can reach it. Write does gain network access, for the update check and nothing else.

What names the app (executable, identifiers, file types, manifest kinds, folders, product name in texts) becomes a description each app passes in. This also applies to code already in Core that is written for PDF only: `FileTypeRegistration`, `DesktopEntry.Render`, `PackageFormDetector.DebDirectory` and `UpdateChecker.Pick`. `Raffica.Hosting` still references only Core and Shell. The PDF tests stay green after each move. `MacMenuBinder` stays where it is; Write has its own menu **(call)**.

### 5.8 Release files and documents

`tools/package.cs`, `release.yml`, the CI jobs and the rule self-tests learn the new files. The macOS bundle and image of Write get size limits measured first and then recorded in `DECISIONS.md`, as the PDF ones were. README, CHANGELOG (`[0.3.0]`) and `packaging/README.md` describe the two apps.

## 6. Proof

- **Old copies update:** a test build made from the `v0.2.0` tag (loopback address and test key, as the update smoke test uses) updates to a 0.3.0 candidate on Windows, the Linux AppImage and macOS. On Windows, Write is then installed and registered and the PDF default is unchanged.
- **New copies update:** a test build of 0.3.0 of each app updates to a 0.3.1 candidate, including the refusal on Windows while the other app runs and an unsaved document that is cancelled.
- **Opening from the file manager:** an installed build opens a `.docx` on the Windows PC, hosted Ubuntu (`.deb` and AppImage) and hosted macOS (Apple silicon and Intel). The owner's Linux laptop and Intel Mac stay listed as open until checked.
- **Release:** a dry run with all files is green; after the release the published files are downloaded and their checksums and the manifest signature verified.

## 7. Left to the builder

Names of types and folders inside the rules above, the installer script's file name, which app the setup offers to start at the end, how the running second app is detected, how the shared strings take the product name, and the order of the moves.

## 8. Before the release: the owner's decision

The plan ends the building work with a list of what is still open, and the owner decides whether to release: the two Windows speed rows over their limits (4.8), the macOS findings L17 and L18, no screen reader run, no print on paper, the Linux packages never installed on a real desktop, and the Apple-silicon image never run by hand. Merging to `main` also starts the nightly fuzz run for the first time.
