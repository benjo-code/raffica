# Packaging and release: owner checklists

This file lists the steps that only the owner can do (a key, a secret, a repository setting, a release). The tools and
the workflow are described in their own headers: `tools/package.cs`, `tools/update-testserver.cs`, `tools/licenses.cs`,
`.github/workflows/release.yml`. Nothing here is done by a pull request.

## Signing key for updates

The update manifest of a release is signed with an ECDSA P-256 key. The app trusts only the public keys compiled into
`src/Raffica.Core/Updates/UpdateTrust.cs`; it holds the public half of the key `release-1` (the private half is the secret
of the environment `release-signing`). Before the key was entered it held a placeholder key whose private half was discarded.

1. Create the key outside every Git working tree (the tool refuses a path inside one and never overwrites a file):

   ```
   dotnet run tools/package.cs -- update-keygen --id release-1 --private-out <path outside the repository>
   ```

   The private half goes into the given file only (readable only by you); the tool prints the public half as a ready
   `new UpdateKey(...)` entry for `UpdateTrust.Keys`.
2. Store the content of the private file as the secret `RAFFICA_UPDATE_SIGNING_KEY` of the environment `release-signing`
   (see below), keep one copy in your password manager, then delete the file. Never paste the key into a file, an issue,
   a pull request or a log.
3. Enter the public half in `src/Raffica.Core/Updates/UpdateTrust.cs`: replace the placeholder entry and keep the id
   `release-1`, which is the `UPDATE_KEY_ID` of the job `manifest` in `release.yml`. For a later key rotation add the new
   key next to the old one first and only then change `UPDATE_KEY_ID`.
4. Check: `dotnet run tools/package.cs -- update-verify --keys-from-source` exits 0 (it fails while only the placeholder
   is present), and `RAFFICA_REQUIRE_RELEASE_KEY=1 dotnet test --project tests/Raffica.Core.Tests -c Release -- --filter-method "Raffica.Core.Tests.Updates.UpdateTrustTests.ReleaseKeysAreNotThePlaceholderWhenReleasing"` passes.

## Environment release-signing

The job `manifest` of `release.yml` runs on a GitHub-hosted runner behind the environment `release-signing`. Create it in
the repository settings (Settings, Environments):

- Deployment branches: only `main` and `dev`.
- Required reviewers: the owner.
- Environment secret: `RAFFICA_UPDATE_SIGNING_KEY` (not a repository or organisation secret). The secret appears in
  exactly one place of the workflow, the step "Sign the update manifest"; `package.cs selftest` keeps it so.
- Check: `gh api repos/benjo-code/raffica/environments/release-signing` shows the branch policy and the reviewer.

## Making the repository public

The updater and the download links use `https://github.com/benjo-code/raffica/releases`, which anonymous users can read
only when the repository is public. The OCR library is fetched from a prerelease of the same repository
(`tools/native-fetch.cs`), which needs a token as long as the repository is private (anonymous calls are limited to 60 API
calls per hour once it is public).

The boundary that keeps a fork pull request off the owner's machines is the runner group setting, not a workflow
expression: a fork controls the workflow file of its own pull request and can name any `runs-on`. The routing of `ci.yml`
and `roadmap.yml` to hosted runners (public repository or fork) is a convenience on top of it. `release.yml` refuses any
`ref` that is not `main`, `dev` or a commit on one of them; `measure.yml` and the two update-check workflows, which build the
`ref` input on the owner's desktop and laptop, accept a branch of this repository or a commit on `main` or `dev` and refuse the
head commit of a fork's pull request. None of the settings below is changed by a commit; the owner
applies them, in this order:

1. Make the signing key and the environment ready (the two sections above) and enter the public key in `UpdateTrust.cs`.
2. Runner group `raffica-ci` (organisation settings, Actions, Runner groups): restrict the workflows to
   `benjo-code/raffica/.github/workflows/release.yml@refs/heads/dev`. GitHub refuses an entry whose file does not exist at
   that ref, and `main` has no workflow file until the first release pull request (`release/vX.Y.Z` to `main`) has been
   merged: add `benjo-code/raffica/.github/workflows/release.yml@refs/heads/main` right after that merge and before the
   first `release.yml` run on `main` (without it that run finds no runner of the group).
   The group `Default` stays private-only (no access for public repositories). Until the visibility flip (step 5) `ci.yml`
   and `roadmap.yml` still run on the self-hosted runners of this group, so do steps 2 to 5 in one sitting: a pull request
   opened in between waits for a runner.
3. Repository settings, Actions, General, "Fork pull request workflows from outside collaborators": "Require approval for
   all external contributors".
4. Turn the wiki and projects off (Settings, General, Features).
5. Change the visibility (Settings, General, Danger Zone). This is a decision of the owner.
6. Right after the flip: turn on private vulnerability reporting (Settings, Code security), Dependabot alerts and
   Dependabot security updates, secret scanning and push protection.
7. Tag ruleset for `v*` (Settings, Rules, Rulesets): no update, no deletion, creation only by administrators.
8. Actions policy (Settings, Actions, General): "Require actions to be pinned to a full-length commit SHA".
9. Required reviewer on the environment `release-signing` (see "Environment release-signing"; protection rules need a
   public repository or a paid plan).
10. Open a test pull request from a fork (or a branch of another account) and check that `ci`, `changes` and `roadmap`
    ran on GitHub-hosted runners (`gh run view <id> --json jobs --jq '.jobs[].runnerName'` shows `GitHub Actions N`, not a
    machine of the owner).
11. Check: `gh repo view benjo-code/raffica --json visibility` prints `PUBLIC`, and
    `curl -sI https://api.github.com/repos/benjo-code/raffica/releases/latest` answers without a token.

## Manual update check

The app never connects anywhere except for the update check against the addresses of `UpdateTrust.cs`. To try the updater
before a real release, build two versions as a test build: `-p:RafficaUpdateTestBuild=true -p:RafficaUpdateTestPort=<port>
-p:RafficaUpdateTestKey=<public test key>` swaps `UpdateTrust.cs` for `UpdateTrust.TestBuild.cs`, which trusts only that
key and a server on `127.0.0.1`. No release build sets these properties (`package.cs selftest` checks it).

1. Create a throwaway test key (`package.cs update-keygen --id test-1 --private-out <path outside the repository>`) and
   publish two versions, for example 0.0.1 and 0.0.2, with the test-build properties above.
2. Build the release files of the newer version, then `dotnet run tools/update-testserver.cs -- prepare --version 0.0.2
   --key <test key file> --out <new folder> <release files...>` and `... -- serve --root <folder> --port <port>`.
   `--tamper signature` and `--tamper checksum` produce the error cases.
3. Windows: the workflow `windows-update-check.yml` does the setup for you (`packaging/windows/update-check.ps1`): it builds two test
   installers with a throw-away key, serves the new one on 127.0.0.1, installs the old one into a test folder (below HKCU, as
   installer-smoke does, and removed again at the end; it refuses to run when it finds any trace of Raffica PDF or Raffica Write,
   an installation or a file type registration below HKCU or HKLM), starts it on the desktop
   with its own `APPDATA` and `LOCALAPPDATA` and waits for your click on "Install"; then it checks the version of the exe, that the
   staging folder is gone and that the new version runs. Start the runner in the logged-in desktop (`run.cmd`; it needs the .NET SDK
   and the Visual Studio C++ build tools for Native AOT), then `gh workflow run windows-update-check.yml --ref dev` (`-f ref=<branch>`
   for the code of a branch). The script was tried on the development machine with the install done by hand. By hand, without the
   workflow: start the older version (installed from its setup) and check that it offers, downloads and verifies the newer
   one, then "Install" restarts into the new version with the tabs back (Ctrl+K, "About" shows the version). The helper mode can also be driven without the
   interface: `dotnet run tools/package.cs -- update-smoke <Raffica-0.0.1-win-x64-setup.exe> <Raffica-0.0.2-win-x64-setup.exe> --key <test key file>`
   (per-user, in isolated folders; it passed once on the development machine). Limits: it does not exercise a real UAC
   prompt (a per-machine install), and the helper does not hand `--settings-file` on, so a run started with that switch
   cannot complete an update.
4. Linux: the AppImage updater has been unit-tested; the script below was tried in a container with a virtual display and FUSE, with
   the install done by hand, so the real click and the restart need a desktop. On the owner's laptop the workflow `linux-update-check.yml` does the setup for you (`packaging/linux/update-check.sh`): it builds
   two test AppImages with a throw-away key, serves the new one on 127.0.0.1, starts the old one through the real FUSE mount
   and waits for your click on "Install"; then it checks the file (SHA-256, mode, no `.part` leftover, a new process, FUSE start).
   Start the runner in the desktop session (`./run.sh` in `~/actions-runner`), install `squashfs-tools`, `clang` and the .NET SDK,
   then `gh workflow run linux-update-check.yml --ref dev` (`-f ref=<branch>` for the code of a branch). By hand, without the
   workflow: copy the older AppImage somewhere writable,
   run it without `--settings-file` (the restarted program does not get it and would not find the saved tabs; to keep your own
   settings out of it set `XDG_CONFIG_HOME` and `XDG_DATA_HOME` to empty folders instead), and check that the title bar shows "Update available", that "Install" replaces the file (`ls -l` shows the new
   timestamp, the mode stays executable) and that the new version starts with the tabs back (Ctrl+K opens the command search: "Check for updates" asks again, "About" shows the version). The `.deb` and the portable
   ZIP only point to the download page; check that "Install" is absent there.
5. Delete the test key file afterwards.

**Raffica Write.** The test-build properties apply to both apps (one `UpdateTrust.cs` in Core), and `update-testserver.cs prepare`
knows the names of all ten release files, so the files of Write go into the same call. Neither script drives an update of Write:
`update-check.ps1` builds both apps but starts the old PDF app and updates from it, and `update-check.sh` covers the PDF AppImage
only. The update of Write (its AppImage, its macOS image, and the Windows setup started from Write) is a check by hand.
`update-smoke` accepts an old setup named `RafficaPdf-<v>-win-x64-setup.exe` (releases up to 0.2.0) and checks after the update that
Write arrived and that the `.pdf` registration is unchanged.

## Dry run of the release workflow

Run green on 2026-11-08 (run 42422270038, `dev` commit 4a31a74b81563f6015dc773ebe07a7b12ab16ca9; the first run, 42418844306,
had failed in the Linux part of the packaging selftest and was fixed by PR #37). It built the Windows and Linux files,
ran every smoke test (installer, `.deb`, AppImage, CLI, licenses) and uploaded nothing (that run predates milestone 3.3). The run of milestone 3.3, 42883424963 (`dev` commit
79efc9b78135ef6b0d5036b3f55ff8289a476c0e, `upload=false`), is green for `release-preflight`, `release-linux`, `release-macos` and
`release-windows`; `release-manifest` was skipped as expected, so the manifest with `upload=true`, the real upload and the first
release were still open then. With `upload=false` the key check is skipped and the job `release-manifest` does not run.

With the packaging of milestone 4.9 the run 48055683805 (`dev` commit 6b8fa03f, `upload=false`, 2026-12-08) is green on its second
attempt for `release-preflight`, `release-windows`, `release-linux`, `release-macos` and `release-macos-intel-smoke`;
`release-macos-upload` and `release-manifest` were skipped as expected. In the first attempt the self-hosted Linux runner lost
communication during the container build; the cause is unknown, and it happened again in a later dry run (48094535345). The run
with `upload=true`, the release itself (48112465226, 2026-12-08), is green for all seven jobs.

1. Push the branch you want to build. The workflow file must exist on `dev` (a workflow can only be dispatched when the
   default branch has it).
2. Start it from `dev`, with the branch or the 40-character commit SHA as `ref` (with a PR branch use its commit SHA):

   ```
   gh workflow run release.yml --ref dev -f tag=v0.3.0 -f ref=<40-hex commit on dev or main> -f upload=false
   ```

   Dispatching with `--ref dev` and a commit SHA as `ref` is verified to work. Since M2.7 the preflight, Windows and
   Linux jobs refuse a `ref` that is neither `main`, `dev` nor a commit on one of them (a commit of a PR branch that is not
   merged yet is refused too), so merge to `dev` first and pass its head.
3. Watch it: `gh run watch`. Check that the jobs `release-preflight`, `release-windows`, `release-linux`, `release-macos` and
   `release-macos-intel-smoke` are green and `release-macos-upload` and `release-manifest` are skipped. The Linux job runs the container build (`packaging/linux/container-build.sh`,
   Ubuntu 22.04) with `deb-smoke` and `appimage-smoke`. The macOS job runs on the hosted `macos-15` runner (Apple silicon) and builds both images there: it
   publishes `osx-arm64` and `osx-x64`, makes the bundles (`macos-app`), the images (`dmg`), checks the Mach-O files and runs
   `dmg-smoke` for the Apple-silicon image, the CLI smoke with a real OCR run, the same bundle, Mach-O check, image and
   `dmg-smoke` for Raffica Write, writes `SHA256SUMS-macos.txt` and hands the files on as a workflow artifact. The job
   `release-macos-intel-smoke` (hosted `macos-15-intel`) then runs `dmg-smoke` natively for the Intel images of both apps; only
   after it does `release-macos-upload` attach the macOS files to the release. No release job checks the published sizes. `ci.yml` checks
   them against their limits for Raffica PDF on all three systems and for Raffica Write on macOS; the sizes of Raffica Write on
   Windows and Linux it only records (the limits there are judged by the check step of `measure.yml`).
   A prerelease tag (`v0.3.0-rc.1`) fails `release-macos` on purpose, because the plist of the bundle has only the numeric
   form `X.Y.Z`; Windows and Linux succeed, so a `-rc` dry run ends red. A plain `vX.Y.Z` tag is not affected.

   Since milestone 4.8 the three build jobs also publish Raffica Write (Native AOT, the same `IL[23][0-9]{3}` log search as in
   `ci.yml`), check its licence inventory (`licenses.cs check --publish-dir`), check its binaries and smoke-test it
   (`RafficaWrite --print-string TabView --lang de`, then `write-layout-bench check --root .` on the published benchmark), and run
   `write-corpus fuzz --root testdata/write-corpus --seed 1 --iterations 1000 --seconds 60` on the published corpus tool. The binary
   check is `tools/check-binary.cs` with the glibc floor on Linux (inside the container, `packaging/linux/container-build.sh`) and its
   Mach-O rules on macOS (both architectures, the Intel build under Rosetta); on Windows it can only assert that the publish folder has
   its executable and no PDFium library, because the tool reads ELF and Mach-O files. Since milestone 4.9 Write is packaged,
   smoke-tested and uploaded too (the Windows setup and ZIP hold both apps; Linux and macOS have their own Write files), and the
   release has no new secret.
4. Runners: `release-preflight`, `release-windows` and `release-linux` run on the owner's self-hosted runners. `release-windows` runs
   `installer-smoke`, which starts both GUI apps with a document, so its runner must run in a logged-in desktop session (`run.cmd`),
   not as a service. It refuses to run when the machine already has a trace of either app.

## Manual check on a Mac (M3.1)

Since milestone 3.3 the CI artifact is a disk image, not a publish folder. The CI build is the `osx-x64` build: on an Apple
silicon Mac it runs under Rosetta and says nothing about arm64.

1. Download the artifact `raffica-pdf-macos-x64-dmg` of the CI job `build-macos` (a pull request run with the label
   `ci:macos`, or a run on `dev`). A browser download is a zip around the file: unzip it first (`gh run download <run id> -n
   raffica-pdf-macos-x64-dmg` hands over the `.dmg` itself). It is `RafficaPdf-0.0.0-macos-x64.dmg`, built with the version
   0.0.0 (no release exists yet, so it is offered no update).
2. Open the image and drag `Raffica PDF.app` onto the `Applications` link (or into another folder you own). Eject the image.
3. The first launch of an ad-hoc signed app is blocked: start it once, then System Settings, Privacy & Security, "Open
   Anyway". On macOS 15 a right-click and "Open" no longer skips the check. In a terminal, `xattr -dr com.apple.quarantine
   "/Applications/Raffica PDF.app"` clears the quarantine mark instead.
4. Check, and write down what you see:
   a. Double-click a PDF in the Finder with Open With, Raffica PDF: the file opens in a tab.
   b. `open -a "/Applications/Raffica PDF.app" file.pdf` opens the file.
   c. While the app runs, `open -a "/Applications/Raffica PDF.app" a.pdf b.pdf` opens both files in the same instance.
   d. Open a scanned page and run OCR: the text is recognized (this loads the Tesseract library of the bundle).

## Manual check on a Mac (M3.2)

Milestone 3.2 (menu bar, keys, life cycle, trackpad, Retina, printing; decision "Raffica on macOS: menu bar, keys and life
cycle (M3.2)" in `Docs/DECISIONS.md`) is proven by CI as far as headless tests reach. What follows needs a real Mac. Get the
app as in "Manual check on a Mac (M3.1)", steps 1 to 3 (artifact `raffica-pdf-macos-x64-dmg` of the `build-macos` run of the
pull request, installed from the image); start it from Applications or with `open -a "/Applications/Raffica PDF.app"`. Write down what you see in your own words; the roadmap evidence of milestone 3.2
takes it from there. Apple silicon stays "not tested by hand" (the CI build is x64, which runs under Rosetta there). Every box
stays unticked until it is done. Done by the owner on 2026-11-11 (macOS 15.8.2, Intel); box h on a real printer (the Mac has no PDF printer).

- [x] a. **Menu bar.** (First check on a Mac, 2026-11-11: the bar showed only "Avalonia Application"; the menus now belong to the window, see `Docs/DECISIONS.md`, "... the menus belong to the window ...", so repeat this box with a build that has the fix.) The bar shows the app menu, File, Edit, View, Window and Help. The app menu has About, Check for updates
  and Settings, and below them Services, Hide, Hide others, Show all and Quit (these five come from Avalonia's native side;
  if one is missing, report which: `Docs/DECISIONS.md` names the fallback). No item is twice in the bar (Enter Full Screen,
  Minimize, Zoom). Start with `--lang de` (`open -a "/Applications/Raffica PDF.app" --args --lang de`, or run
  `"/Applications/Raffica PDF.app/Contents/MacOS/RafficaPdf" --lang de`): the German wording reads right, the system items
  in Apple's terms, the rest as in the ribbon.
- [x] b. **Items act.** With a document open, the File, Edit and View items act on the document (Open, Open Recent, Close, Save,
  Save as, Print, Undo, Redo, Copy, Select all, Find, zoom, layouts, panes, dark page, Enter Full Screen). With a comment
  box (or the text-box editor or the search field) focused, Cmd+Z, Cmd+C, Cmd+A, Cmd+X and Cmd+V act on the box and not on
  the document or the marks history.
- [x] c. **Cmd+Q.** With unsaved marks, Cmd+Q asks the close questions; Cancel keeps the app and the window; a later plain
  close of the window does not quit the app; answering Save or Don't save quits.
- [x] d. **Life cycle.** Close the last window: the app stays in the Dock and in the menu bar (only Open works in it), a Dock
  click shows a new window, a PDF opened from the Finder (`open -a "/Applications/Raffica PDF.app" a.pdf`) with no window
  creates one, a second Finder file while a window is open becomes a tab. A PDF dropped on the Dock icon while the last window
  is closing (a close question is open) opens in the next window and is not lost.
- [x] e. **Pinch and Retina.** Pinch zoom on the trackpad zooms around the pointer; the zoom commands (Cmd+plus, Cmd+minus, fit)
  step on from the pinched value. On a Retina display pages are sharp at 2x: zoom in on text and compare with Preview.
- [x] f. **Title bar.** The traffic lights sit in the 80 px inset, the bar drags the window, Ctrl+Cmd+F and the View menu item
  both enter and leave full screen, and there is no empty gap on the left in full screen.
- [x] g. **Option key.** Option types `@`, the euro sign and friends in a text box on the German layout and nothing flashes in
  the ribbon (no key tips). Shift+Cmd+R recognizes text; Shift+Cmd+Q is the system's Log Out dialog and not ours (cancel it).
- [x] h. **Printing.** A page prints through the app's own print card to a real printer and to a PDF printer (the print card
  lists the printers of the Mac; check the paper, the duplex choice and that the output matches the page).
- [x] i. **Search and Tab.** The title-bar search (Cmd+K) and F6 still work, and no Alt field codes appear.
- [x] j. **Shortcut once.** A single Cmd+S saves exactly once (watch the file or the marks flag) and Shift+Cmd+D flips the
  dark page once, not twice (the native menu key equivalent and the window's own shortcut handler must not both act); holding
  a one-shot key (Cmd+S, Shift+Cmd+D) does not repeat the command.
- [x] k. **Menu follows the focus.** Open the Edit menu with a comment box focused and again with the page focused: Cut, Copy,
  Paste, Undo and Redo are enabled and act as the focused part says (the menu refreshes when it opens).
  This is the `NeedsUpdate` check of the submenus: with the page view focused, Cut and Paste are disabled; with a text box
  focused they are enabled, each time you open the Edit menu (no click elsewhere in between).
- [x] l. **Paste once.** Cmd+V in a text box pastes once, not twice.
- [x] m. **Page list.** In organize mode (Pages tab, click Organize first: the list owns these keys only while a plan is open) with the page list focused, Cmd+A selects pages and not page text, Cmd+C
  does not copy page text, and Cmd+D duplicates the selection (the Edit menu shows Copy and Select all disabled then).
- [x] n. **Window comes and goes.** Close the first window, click the Dock icon, close that window and open one again, repeat a
  few times: no beach ball, the app still opens a new window each time, and a crash or update card shown after that is still
  answered.
- [x] o. **Restart and log out.** With Raffica open and nothing unsaved, restart the Mac (and log out in a second try): Raffica must
  not abort the restart or the log out. (Known risk: the window cancels every close, also the system's; see the known limits of
  the decision.) With unsaved marks the close question may appear; that is expected.

## Manual check on a Mac (M3.3)

Milestone 3.3 (bundle, disk image, default app, update; decision "Raffica on macOS: packaging, default app and updates (M3.3)"
in `Docs/DECISIONS.md`) is checked by CI as far as hosted runners reach: `build-macos` builds both bundles and
images and checks the signature (`codesign --verify --deep --strict`), the Mach-O files and the 5-second start of `dmg-smoke`
(green on CI run 42860216762, head e1ca1b3, both architectures; since milestone 4.9 the Intel images are started by the job
`smoke-macos-intel` on an Intel runner). What follows needs a real Mac. Install the app from the Intel image as in "Manual check on a Mac (M3.1)", steps 1 to 3, unless a box says
otherwise. Apple silicon stays "not tested by hand" (the Intel image runs under Rosetta there; the arm64 image has not been run by hand). Every box stays unticked until it is done; write what you see in your own words.

- [x] a. **Open the image.** Open the `.dmg`: it shows `Raffica PDF.app` and the `Applications` link. Drag the app into
  Applications and start it. macOS blocks the first launch; System Settings, Privacy & Security, "Open Anyway" (as the README
  says) starts it. Note whether macOS asks twice, and what the message says.
- [x] b. **Icon and Open With.** (First check on a Mac, 2026-11-11: a PDF had another icon than the app; the document type now names the app icon, see `Docs/DECISIONS.md`, "... the PDF document type shows the app icon ...", so repeat this box with a build that has the fix and look at a PDF that Raffica is the default for.) The Raffica PDF icon shows in the Finder (also in a folder with Icon view), in the Dock
  and in the app switcher. A PDF's Open With list names Raffica PDF.
- [x] c. **Default app.** Start the app from Applications while another program is the default for PDF files: the card offers
  the default; "Set as default" makes Raffica PDF the default (Finder, Get Info on a PDF shows it) and a double-click on a PDF
  opens it. The call `LSSetDefaultRoleHandlerForContentType` is deprecated; if it fails on this macOS, write down the card's
  text. Also check that the card does not appear when the app runs from the mounted image.
- [x] d. **Update.** Build two test versions, 0.0.1 and 0.0.2, as in "Manual update check": publish `osx-x64` (or `osx-arm64` on
  your Mac) with `-p:Version=<version> -p:RafficaUpdateTestBuild=true -p:RafficaUpdateTestPort=<port>
  -p:RafficaUpdateTestKey=<public test key>`, make a bundle with `package.cs macos-app ... --version <version>` and an image with
  `package.cs dmg ... --version <version> --out RafficaPdf-<version>-macos-<arch>.dmg` for each version (`<arch>` is `x64` or
  `arm64`). The test key comes from `package.cs update-keygen --id test-1 --private-out <key file outside the repository>`. Then
  prepare and serve the newer one:

  ```
  dotnet run tools/update-testserver.cs -- prepare --version 0.0.2 --key <key file> --out <new folder> RafficaPdf-0.0.2-macos-<arch>.dmg
  dotnet run tools/update-testserver.cs -- serve --root <new folder> --port <port>
  ```

  (`--id test-1` is the default; `prepare` refuses a file whose name is not that of version 0.0.2 and an `--out` folder that
  exists and is not empty. The port must be the `RafficaUpdateTestPort` of the test builds.) Install the 0.0.1 app into
  Applications (first launch as in a), then in Terminal `xattr -l "/Applications/Raffica PDF.app"` and write the output down.
  Start the app and use "Install" on the update button: the app quits, the new version starts with the tabs back (Ctrl+K,
  "About" shows 0.0.2) and **no Gatekeeper prompt appears**. Run `xattr -l "/Applications/Raffica PDF.app"` again and write
  the result down: whether a quarantine mark is on the new bundle, and whether macOS still asked. Then look for leftovers:
  `ls -la /Applications | grep Raffica` must show only `Raffica PDF.app`, no `.Raffica PDF update.app` and no
  `.Raffica PDF previous.app` (write down what is there if not). Also write down whether macOS showed a prompt such as
  "Raffica PDF was prevented from modifying apps on your Mac" (App Management, macOS 13 and later) while the app replaced
  itself. Whether App Management lets an ad-hoc signed app replace itself in `/Applications` is **unverified**: the swap is
  made by a shell script that `/bin/sh` runs after the app has quit, and nothing here has run on a Mac yet. If the prompt
  appears or the swap fails, the user's Privacy & Security setting "App Management" for Raffica PDF is the first thing to look at.
- [x] e. **From the mounted image.** Start the app from the open image (not copied): "Update available" and "Install" end with
  the sentence "Raffica is running from the downloaded disk image ... Move Raffica PDF to the Applications folder ..." in
  English and, with `--lang de`, in German, and nothing is replaced. Note that the image is downloaded before this sentence
  appears (a known limit).
- [x] f. **Write-protected folder.** Put the app into a folder you cannot write to (for example make the folder read-only with
  Get Info) and try the update: the card says the folder is write-protected and names it, and offers the download page.
- [x] g. **Command line link.** `ln -s "/Applications/Raffica PDF.app/Contents/MacOS/raffica" /usr/local/bin/raffica` (a folder
  that does not exist or needs `sudo` is fine to note), then `raffica info <file.pdf>` and, with a scanned file, `raffica ocr`
  work from Terminal.

Not on this list because CI answered it (CI run 42860216762, green): `codesign --verify --deep --strict` of the bundle with tessdata in `Contents/Resources` and the libraries in
`Contents/MacOS` (the first run failed with tessdata in `Contents/MacOS`), and the 5-second ceiling of the image smoke under Rosetta (the first
Intel start took 2.43 s). That is a hosted Apple-silicon runner, not a real Mac: the boxes above stay open. CI no longer starts an Intel image under Rosetta.

## Manual check of Raffica Write and the suite (M4.9)

Done so far, by the development machine and CI only: on Windows `installer-smoke` passed, the published 0.2.0 installer was upgraded
silently by a 0.3.0 setup in a test folder (both apps in the old folder, `.pdf` registration unchanged, `.docx` registered, clean
uninstall), and `update-smoke` passed from a test build of the tag `v0.2.0` to a 0.3.0 test build (helper mode only: no download, no
window of the update). On Linux the container build in `ubuntu:22.04` was green for both apps (no FUSE) and both `.deb` files install on
a clean Ubuntu without recommended packages. On macOS the CI job `build-macos` made the bundle and both images of Write and
`dmg-smoke` passed (then with the Intel image under Rosetta; it is now started on an Intel runner). The Intel disk image of Write is in the CI artifact `macos-x64-dmg-smoke` (version
0.0.0, 3 days, beside the PDF one); otherwise build it on the Mac (`macos-app --app-kind write`, `dmg --app-kind write`) or take
it from a release.

On 2026-12-08 the updates and the opening of a `.docx` (boxes b, c and e) were checked on GitHub-hosted machines with test builds
of `6b8fa03f` and of the tag `v0.2.0`: a throw-away key `test-1` and a loopback address served by `tools/update-testserver.cs`
(throwaway branch `tmp/m49-proofs`, never merged; deleting it needs the owner's yes). Limits: not the release key and not the GitHub
addresses; no wrong signature or checksum was tried; the Linux packages were built on Ubuntu 24.04, not in the 22.04 container of
`release.yml`, and ran under xvfb and openbox, not in a desktop session; the macOS bundles were copied from the image without
quarantine, so no Gatekeeper or App Management prompt was seen; Windows was a Server 2025 with an elevated account and a per-user
install; German was not tried; nothing ran on the owner's devices.

Every box stays unticked until it is done; write what you see in your own words.

- [x] a. **Release dry run** on the merge commit (section "Dry run of the release workflow"): run 48055683805 on 6b8fa03f.
- [x] b. **Old copies update to 0.3.0** (test builds of the tag `v0.2.0` and of the 0.3.0 candidate, same test address and key):
  Windows installer form, PDF AppImage and PDF on macOS. PDF reports 0.3.0 and starts; on Windows Write is also installed and
  registered and the PDF registration is unchanged. Hosted: Windows (run 48061977397; the install folder is unchanged and the
  document reopens), AppImage (48067995725), macOS arm64 and Intel (48061977342).
- [x] c. **0.3.0 updates to a 0.3.1 candidate**, each app, in each form that updates itself. On Windows once with the other app open
  (refused with a note, nothing installed) and once with an unsaved document cancelled (nothing installed). After the restart the
  documents are open again. Hosted: Windows (48067995610), AppImage (48067995725), macOS arm64 and Intel (48072580888); the
  question was also cancelled on Linux and macOS. In the Windows run the scripted check "unsaved question shown" is red; the
  screenshots show the "Save changes?" card, so the check was at fault.
- [ ] d. **Windows installer by hand:** the wizard in English and German, both Start menu entries, the two "start" boxes at the end,
  an install for all users, the uninstall.
- [x] e. **Open a `.docx` from the file manager** on each system, by a real double click on hosted machines: Explorer on Windows with
  no other `.docx` handler (48067995610; "Set as default" opens the system's "Default apps" page, where no choice was made),
  Nautilus on Ubuntu 24.04 with the `.deb` and the AppImage (48075412246) and Finder on macOS arm64 and Intel (48075412486); on
  Linux and macOS after "Set as default" in the app's offer.
- [ ] f. **Cards on a real display:** the default-app card and the About card of Write, the reworded default-app card of PDF, the
  update button and update card of Write. (The hosted runs have screenshots of some of these; nobody looked at them on a real
  display.)
- [ ] g. **Linux desktop** (the owner's laptop): the `.deb` and the AppImage of Write (FUSE mount), menu entry and icon,
  `StartupWMClass=RafficaWrite` on X11 and Wayland, the default-app offer,
  `xdg-mime query default application/vnd.openxmlformats-officedocument.wordprocessingml.document` prints `raffica-write.desktop`,
  and a double click on a `.docx` in the file manager.
- [ ] h. **Intel Mac:** the Write image: first launch of a downloaded image ("Open Anyway"), icon, Finder (double click on a `.docx`)
  and Open With, default app, update.
- [ ] i. **Apple-silicon Mac:** both images started by hand.
- [ ] j. **Windows PC** (Word is installed there): install the build, choose Raffica Write for `.docx` in Settings, double click a
  file in Explorer. Until that choice the double click opens Word.
- [ ] k. **A `.pdf` still opens in Raffica PDF** by a double click after Write was made the default for `.docx` (not tried).
- [x] l. **Update with the release key** from the published release, 0.2.0 Raffica PDF to 0.3.0, through the app's window, on
  GitHub-hosted machines only: Windows installer (48117519477), AppImage (48117519543), macOS Intel (48117519714, again
  48118945883) and arm64 (48118945883). The published Write packages started and opened a `.docx` in the same runs (Windows
  installer and ZIP, AppImage and `.deb`, both macOS images). The macOS images were downloaded without quarantine, so no
  Gatekeeper or App Management prompt was seen; nothing ran on the owner's devices; Write's own update can first be tried with
  the release after 0.3.0.

## Native OCR library for macOS (M3.1)

The Windows and Linux libraries are release `native-tesseract-5.5.4-1`; the macOS libraries are release
`native-tesseract-5.5.4-2` (assets `libtesseract-osx-x64.dylib` and `libtesseract-osx-arm64.dylib`). Pins (size and SHA-256
per asset) are in `Pins.Libraries` of `tools/native-fetch.cs`; the sources and the deployment target are in
`packaging/native/versions.txt`. Rebuild or change a version:

1. Change `packaging/native/versions.txt` (a change is an entry in `Docs/DECISIONS.md`) and use a new release number: the
   workflow refuses a tag that exists ("a rebuild needs a new number"). A failed run leaves an empty prerelease behind:
   `gh release delete native-tesseract-5.5.4-<n> --cleanup-tag --yes` before the next dispatch.
2. `gh workflow run native-tesseract.yml --ref <branch> -f build=<n> -f systems=macos` (the input `systems` limits the run
   to one platform, so the other pins stay as they are). `packaging/native/build-macos.sh` builds both RIDs on a hosted
   macOS runner and asserts the result (`lipo -archs`, no NEON symbol in the x86_64 library, the Mach-O rules of
   `tools/check-binary.cs`).
3. Download the assets, note size and SHA-256, and enter them in `Pins.Libraries` together with the new release tag; then
   `dotnet run tools/native-fetch.cs -- selftest` and `dotnet run tools/check-binary.cs -- selftest`.

Pitfalls (macOS bash is 3.2; the x86_64 library is cross-built on the arm64 runner): see `Docs/DECISIONS.md`, "Raffica on
macOS: native libraries, paths and activation (M3.1)", lessons from the Tesseract build.

## Open checks on real machines

Each item below was not verified during Milestone 2.6; the command or step says how to check it. The first release with the macOS images, v0.2.0, was published on 2026-11-12 (release run 43238663941, dry run 43232994234). Still open for macOS: the Apple-silicon image on a real Apple-silicon Mac and an update on a person's Mac from a real release to a later one (0.2.0 to 0.3.0 ran on hosted Macs without quarantine, box l of "Manual check of Raffica Write and the suite (M4.9)"); Windows and Linux can try the update from 0.1.0 to 0.2.0 or later. Done and not listed any
more: the release dry run, the container build with `deb-smoke` and `appimage-smoke`, `desktop-file-validate` and
`StartupWMClass=RafficaPdf` on X11 (see `Docs/DECISIONS.md`, "Raffica PDF: packaging and release (M2.6)", "Dry run and Linux build").

| Item | Check |
| --- | --- |
| `StartupWMClass=RafficaPdf` matches the window on Wayland | on a Wayland desktop run `RafficaPdf` and look up the window's `app_id` with the compositor's tool; it must be `RafficaPdf` (X11 is confirmed: `xprop WM_CLASS` returned "RafficaPdf", "RafficaPdf"), otherwise fix `packaging/linux/raffica-pdf.desktop` and `src/Raffica.Core/Distribution/DesktopEntry.cs` |
| AppImage on a real desktop (FUSE mount) and its update | run the AppImage without `APPIMAGE_EXTRACT_AND_RUN`, then step 4 of "Manual update check" (the updater's unit tests passed 10 of 10 on real Linux) |
| `.deb` on a real Debian or Ubuntu machine | `sudo apt install ./raffica-pdf_<v>_amd64.deb`, open a PDF with `raffica-pdf`, `sudo apt remove raffica-pdf`; check the menu entry and icon |
| Per-machine install through the helper (real UAC prompt, declined prompt) | install the older setup for all users, run the update, accept and then decline the prompt |
| Default app on real desktops | Windows: the first-start card, "Set as default", the system page opens; Linux: `xdg-mime query default application/pdf` prints `raffica-pdf.desktop` |
| Printing on real printers | Windows print dialog and a CUPS printer (`RAFFICA_TEST_CUPS_PRINTER=<name> dotnet test tests/Raffica.Pdf.Tests -c Release --filter-namespace "*Platform*"`) |
| macOS first launch, Finder, Open With and icon | the boxes a, b and g of "Manual check on a Mac (M3.3)" |
| macOS default app (`LSSetDefaultRoleHandlerForContentType`, deprecated, assumed to work on macOS 15) | box c of "Manual check on a Mac (M3.3)" |
| macOS update without a Gatekeeper prompt, quarantine result, mounted-image and write-protected refusals | boxes d, e and f of "Manual check on a Mac (M3.3)" |
| macOS speed budgets for time and memory on the Intel Mac (the `macos` entry of `s_pdfBudgets` holds the four size limits only, from CI run 42865447655; the time and memory budgets and the macOS rendering default are **open**: the Mac runner was offline, nothing has run, see `Docs/DECISIONS.md`, "Raffica PDF on macOS: published sizes and the hosted record (M3.3)") | `gh workflow run measure.yml --ref <branch> -f platform=macos -f target=pdf -f rendering=default -f note="<machine>"` and again with `rendering=software`; the Apple-silicon record runs hosted: `-f platform=macos-hosted` (recorded, not judged) |
| Raffica Write packages, default app and updates (M4.9) | the boxes of "Manual check of Raffica Write and the suite (M4.9)" |
| Speed and size on the binding machines | `gh workflow run measure.yml --ref <branch> -f platform=windows (or linux) -f target=pdf -f note="<machine>"`, and `dotnet run bench/shell-probe/measure.cs -- size --check <rid> --target pdf --publish-dir <dir> --fonts-dir src/Raffica.Shell/Assets/Fonts` (the Windows size was 68.32 MiB against the budget of 66 MiB, see `Docs/DECISIONS.md`, "Raffica PDF: packaging and release measurements (M2.6)") |

The container build by hand (the same call as the step "Build, package and smoke-test in ubuntu:22.04" of `release.yml`; run it
in the repository root on a Linux host with Docker, and export `GITHUB_TOKEN` first while the repository is private):

```
export DOTNET_INSTALL_DIR=$HOME/.dotnet      # the .NET SDK of global.json must be installed there
export UBUNTU_IMAGE=ubuntu:22.04@sha256:076e7bf82319619f28dd0aa9c02ab34b055ad37100395b4f49a2ffba04fb5e11   # the digest of release.yml
dotnet run tools/native-fetch.cs -- --rid linux-x64 --out out/native
docker run --rm --name raffica-release-build   -v "$PWD:/work" -v "$DOTNET_INSTALL_DIR:/dotnet:ro" -w /work   -e VERSION=0.1.0 -e DEBVERSION=0.1.0 -e "HOST_UID=$(id -u)" -e "HOST_GID=$(id -g)"   "$UBUNTU_IMAGE" bash packaging/linux/container-build.sh
```

The files end up in `out/release`, those of both apps.

## Replacing the icons

The icons are the brand marks in `Docs/design/icons/brand/` (see `Docs/design/icons/README.md`); the PDF and Write marks are packaged.
The steps below are for PDF. Write is the same with `brand/write.png`, `src/Raffica.Write/Assets/raffica-write.ico` and the files
`Docs/design/icons/linux/hicolor/<n>x<n>/apps/raffica-write.png`. The suite installer has no icon of its own: it uses the PDF one.

1. To change the mark, replace `Docs/design/icons/brand/pdf.png` (1024x1024, transparent outside the squircle), then derive the sizes as described in
   `Docs/design/icons/README.md` and overwrite `src/Raffica.Pdf/Assets/raffica-pdf.ico` and the files under
   `Docs/design/icons/linux/hicolor/<n>x<n>/apps/raffica-pdf.png`.
2. The same `.ico` is used twice: by the installer (`SetupIconFile`) and, through `<ApplicationIcon>` in
   `src/Raffica.Pdf/Raffica.Pdf.csproj`, as the icon of `RafficaPdf.exe` itself (file icon in Explorer, taskbar, Start menu
   and the PDF file icon). Nothing else needs changing; rebuild after overwriting the file.
3. Check: `dotnet run tools/package.cs -- selftest`, then build the packages and look at the installer, the start menu entry
   and the Linux menu entry.

## First release

Before the first release: the signing key, the environment and the repository visibility are done, `CHANGELOG.md` has
the version, and `dotnet run tools/package.cs -- selftest` passes on the owner's runners. The same steps make every later release.

1. Dry run (section "Dry run of the release workflow" above), then continue only when it is green.
2. Create the release (this is the release procedure of `CLAUDE.md`), then attach the files and the signed manifest:

   ```
   gh release create vX.Y.Z --target main --prerelease --title "vX.Y.Z" --notes "<CHANGELOG section>"
   gh workflow run release.yml --ref main -f tag=vX.Y.Z -f upload=true
   ```

   The workflow checks that the tag is on `main` or `dev` and that `UpdateTrust.cs` trusts a real key, builds the Windows,
   Linux and macOS files, and the job `manifest` (after your approval of `release-signing`) signs `update-manifest.json`. The manifest job waits for the macOS job.
3. Check: the release lists `Raffica-X.Y.Z-win-x64-setup.exe`, `Raffica-X.Y.Z-win-x64-portable.zip` (both apps),
   `RafficaPdf-X.Y.Z-x86_64.AppImage`, `raffica-pdf_X.Y.Z_amd64.deb`, `RafficaPdf-X.Y.Z-macos-arm64.dmg`, `RafficaPdf-X.Y.Z-macos-x64.dmg`,
   `RafficaWrite-X.Y.Z-x86_64.AppImage`, `raffica-write_X.Y.Z_amd64.deb`, `RafficaWrite-X.Y.Z-macos-arm64.dmg`, `RafficaWrite-X.Y.Z-macos-x64.dmg`,
   the source archives of the AppImage runtime, `update-manifest.json`, `update-manifest.json.sig`, `SHA256SUMS-windows.txt`,
   `SHA256SUMS-linux.txt` and `SHA256SUMS-macos.txt` (the manifest then lists ten files; the six Windows and Linux files are
   required, the two disk images of an app come as a pair, and those of Write only together with those of PDF),
   and
   `dotnet run tools/package.cs -- update-verify --manifest update-manifest.json --sig update-manifest.json.sig --keys-from-source`
   accepts the downloaded manifest.
4. Switch the release to latest with `gh release edit vX.Y.Z --prerelease=false --latest` only after all files and the manifest
   are checked, so that `releases/latest` never names a half release.

## Release 0.3.0, the first with Raffica Write

Released on 2026-12-08 (tag on `main` at af25d113, run 48112465226); all 17 files and the signed manifest were checked before the
release was switched from pre-release to latest. Installed copies of 0.1.0 and 0.2.0 that can update themselves are offered it, and
on Windows it installs Write beside PDF (seen from the published 0.2.0 on a hosted machine, box l of "Manual check of Raffica Write
and the suite (M4.9)"; from 0.1.0 not tried). These points were open at the release; they were listed to the owner, who then
instructed the release:

- two speed rows of Write on the Windows PC are over their limits (second file, scroll p99; see `Docs/DECISIONS.md`, "Raffica Write:
  speed at release readiness (M4.8)");
- the macOS findings L17 (command search runs the wrong row) and L18 (Esc does not close the open-error card), `Docs/write-live-pass.md`;
- no screen reader was run;
- nothing was printed on paper from Write;
- the Linux packages were never run on a real desktop;
- the Apple-silicon images were never run by hand;
- the update card starts with the keyboard focus on "Open download page", so Enter does not install (already so in 0.2.0; backlog);
- the unticked boxes of "Manual check of Raffica Write and the suite (M4.9)".

The nightly fuzz workflow (`fuzz.yml`) did not wait for this release: the default branch is `dev`, and its scheduled run
48079681842 succeeded there on 2026-12-08, before it.
