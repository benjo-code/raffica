# Milestone 4.9: First Release of Raffica Write — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Raffica Write can be installed, opens `.docx` from the file manager, offers itself as default app and updates itself, and is ready to be released with Raffica PDF as 0.3.0 without breaking installed PDF copies.

**Architecture:** The update, default-app and About code moves from `Raffica.Pdf` into a new project `Raffica.Distribution`, driven by one description per app (`SuiteApp` in Core). Windows gets one suite installer that grows from the PDF installer (same `AppId`); Linux and macOS get separate Write packages. One release, one signed manifest with new kinds for Write.

**Tech Stack:** .NET 10 Native AOT, Avalonia 12, Inno Setup 6, dpkg, AppImage, macOS `codesign`/`hdiutil`, GitHub Actions.

**Spec:** `Docs/superpowers/specs/2026-12-07-raffica-write-4-9-release-design.md` (read it with this plan). Also `CLAUDE.md`, sections "PDF app" (Packaging and release) and "macOS" (M3.3).

## Global Constraints

- Version **0.3.0**, tag `v0.3.0`, one release for both apps. **Nothing is released, tagged or merged to `main` without the owner's explicit instruction.**
- Installed 0.1.0/0.2.0 copies must update: Inno `AppId={{E2602600-DBDA-4741-8773-A1D1284E2562}` unchanged; `RafficaPdf.exe` at the root of the install folder; manifest `format` 1, existing six kinds unchanged in meaning; the PDF `.dmg` holds exactly one `.app` with id `io.github.benjo-code.raffica.pdf`; the PDF AppImage starts only PDF.
- `ProjectGuardTests.NoWriteProjectCreatesNetworkOrProcessTypes` and its allow list stay unchanged. `Raffica.Hosting` references only Core and Shell. Only `RafficaPdf` and `RafficaWrite` (and test projects) reference `Raffica.Distribution`.
- Code is **moved with `git mv`, never copied**. After every move the PDF tests are green.
- Native AOT publish of both apps without `IL[23][0-9]{3}` lines.
- Every UI string in English and German ("Sie"); every command with its own Lucide icon and a reason in every disabled state; every card through `CardFooter`.
- Nothing of About, default app or update exists before first use or before the first sharp page; never in a measurement run.
- macOS: ad-hoc signing only; minimum version from `packaging/native/versions.txt`.
- Commits: Conventional Commits, no attribution lines, selective `git add`. LF line ends (`.resx` and new files; `dotnet format` fails on CRLF).
- Build/test/format commands: see `CLAUDE.md`. A test filter that matches nothing passes silently: check the count.

## Review Focus

1. A user whose `.pdf` default is Raffica PDF keeps it after the suite upgrade and after Write registers or unregisters (Task 1: `WriteRegistrationSharesNoKeyWithPdf`).
2. An update while a document is untitled or a recovery copy was restored and not yet saved: it is asked about, and Don't save leaves no ghost tab after the restart (Task 6).
3. Paths with spaces and non-ASCII letters: install folder, `.docx` name, registry command quoting, `Exec=` line (Tasks 1 and 7).
4. Write started from the mounted disk image or a translocated copy: no default-app offer, update refused with the existing wording naming Raffica Write (Tasks 5 and 6).
5. The other app running as another user or with unreadable process data counts as running: the Windows update is refused, never forced (Task 4).

## File Structure

| Path | Holds |
| --- | --- |
| `src/Raffica.Core/Distribution/SuiteApp.cs` (new) | the one description of each app |
| `src/Raffica.Distribution/` (new project) | `About/`, `DefaultApp/`, `Updating/`, `Platform/{Windows,Linux,MacOS}/`, `Resources/` (strings, `ThirdPartyNotices.txt`) |
| `src/Raffica.Hosting/Cards/` | `NoticeCard`, `ArmingLock` (used by both apps, no network or process) |
| `src/Raffica.Write/WriteWindow.{About,DefaultApp,Update}.cs` (new) | Write's wiring |
| `packaging/windows/raffica.iss` (renamed from `raffica-pdf.iss`) | suite installer |
| `packaging/linux/write/` (new) | `AppRun`, `raffica-write.desktop`, `control.template`, `copyright.template` |
| `Docs/design/icons/linux/hicolor/*/apps/raffica-write.png` (new) | Write icons |

---

### Task 1: One description per app (Core)

**Files:**
- Create: `src/Raffica.Core/Distribution/SuiteApp.cs`
- Modify: `src/Raffica.Core/Distribution/{FileTypeRegistration,DesktopEntry}.cs`, `src/Raffica.Core/Updates/{UpdateManifest,PackageForm,UpdateChecker}.cs`
- Modify (callers, pass `SuiteApp.Pdf`): `src/Raffica.Pdf/Platform/**`, `src/Raffica.Pdf/Updating/{UpdateServices,UpdateFlow}.cs`
- Test: `tests/Raffica.Core.Tests/Distribution/SuiteAppTests.cs` and the existing registration, desktop entry, package form and checker tests

**Interfaces — Produces:**

```csharp
namespace Raffica.Core.Distribution;
public sealed record SuiteApp
{
    public required string ProductName { get; init; }      // "Raffica PDF" | "Raffica Write"
    public required string ExecutableName { get; init; }   // "RafficaPdf" | "RafficaWrite"
    public required string Extension { get; init; }        // ".pdf" | ".docx"
    public required string MimeType { get; init; }         // application/pdf | application/vnd.openxmlformats-officedocument.wordprocessingml.document
    public required string MacContentType { get; init; }   // com.adobe.pdf | org.openxmlformats.wordprocessingml.document
    public required string BundleId { get; init; }         // io.github.benjo-code.raffica.pdf | ...raffica.write
    public required string LinuxName { get; init; }        // raffica-pdf | raffica-write
    public required string ProgId { get; init; }           // Raffica.PDF | Raffica.DOCX
    public required string DocumentName { get; init; }     // "Raffica PDF Document" | "Raffica Write Document"
    public required string Description { get; init; }      // "Fast, offline PDF viewer" | "Fast, offline word processor"
    public required string DescriptionDe { get; init; }    // "Schneller PDF-Betrachter ohne Netzwerk" | "Schnelle Textverarbeitung"
    public required string GenericName { get; init; }      // "PDF Viewer" | "Word Processor"
    public required string GenericNameDe { get; init; }    // "PDF-Betrachter" | "Textverarbeitung"
    public required string Categories { get; init; }       // "Office;Viewer;" | "Office;WordProcessor;"
    public required string CapabilitiesKey { get; init; }  // Software\Raffica\Capabilities | Software\Raffica\Write\Capabilities
    public required string RegisteredName { get; init; }   // "Raffica" | "Raffica Write"
    public required string UpdaterFolder { get; init; }    // "updater" | "updater-write"
    public required string UpdateSubfolder { get; init; }  // "" | "write-update"  (below the config folder)
    public required string AppImageKind { get; init; }     // linux-appimage | linux-write-appimage
    public required string MacArm64Kind { get; init; }     // macos-arm64-dmg | macos-write-arm64-dmg
    public required string MacX64Kind { get; init; }       // macos-x64-dmg | macos-write-x64-dmg
    public static SuiteApp Pdf { get; }
    public static SuiteApp Write { get; }
    public string DebDirectory => "/usr/lib/" + LinuxName + "/";
    public string UpdateDirectory(string configDirectory);  // configDirectory itself for PDF
}
```
- `FileTypeRegistration.Entries(SuiteApp app, string exePath)`, `Removals(SuiteApp app)`; the `ProgId` constant goes (use `app.ProgId`).
- `DesktopEntry.Render(SuiteApp app, string execPath, string iconName)`; `StartupWMClass` is `app.ExecutableName`.
- `PackageFormDetector.Detect(SuiteApp app, bool isWindows, ...)`; `DebDirectory` constant goes.
- `UpdateChecker.Pick(SuiteApp app, UpdateManifest manifest, PackageForm form)`; Windows installer is `win-x64-setup` for both.
- `UpdateFileKinds`: add `LinuxWriteAppImage = "linux-write-appimage"`, `LinuxWriteDeb = "linux-write-deb"`, `MacOsWriteArm64Dmg = "macos-write-arm64-dmg"`, `MacOsWriteX64Dmg = "macos-write-x64-dmg"`; `All` = the six old, then these four.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void WriteRegistrationSharesNoKeyWithPdf()
{
    var pdf = FileTypeRegistration.Entries(SuiteApp.Pdf, @"C:\A ä\RafficaPdf.exe");
    var write = FileTypeRegistration.Entries(SuiteApp.Write, @"C:\A ä\RafficaWrite.exe");
    Assert.Empty(pdf.Select(e => (e.KeyPath, e.ValueName)).Intersect(write.Select(e => (e.KeyPath, e.ValueName))));
    // No removal of one app touches a key or value the other wrote (a removed key covers its subkeys).
    foreach (var (mine, other) in new[] { (SuiteApp.Pdf, write), (SuiteApp.Write, pdf) })
        foreach (var r in FileTypeRegistration.Removals(mine).Where(r => !r.OnlyIfEmpty))
            Assert.DoesNotContain(other, e => r.ValueName is null
                ? e.KeyPath == r.KeyPath || e.KeyPath.StartsWith(r.KeyPath + @"\", StringComparison.OrdinalIgnoreCase)
                : e.KeyPath == r.KeyPath && e.ValueName == r.ValueName);
    Assert.Contains(write, e => e.KeyPath.EndsWith(@"shell\open\command") && e.Value == "\"C:\\A ä\\RafficaWrite.exe\" \"%1\"");
}
[Fact] public void PdfEntriesAreUnchanged()  // pins the nine entries 0.2.0 wrote, literally
[Fact] public void WriteDesktopEntry()       // Name=Raffica Write, the DOCX MimeType=...;, StartupWMClass=RafficaWrite, Categories=Office;WordProcessor;
[Fact] public void WriteDebIsDetectedByItsFolder()   // /usr/lib/raffica-write/RafficaWrite -> Deb for Write, Unknown for Pdf
[Fact] public void PickTakesTheFileOfTheApp()        // a ten-kind manifest: each (app, form) gives its kind; WindowsInstaller gives win-x64-setup for both; Deb/Portable give null
[Fact] public void UpdateDirectoryKeepsPdfWhereItWas()  // Pdf -> config; Write -> config/write-update
[Fact] public void AFourOrSixKindManifestHasNoWriteFile()  // Pick(Write, oldManifest, AppImage) == null
```
`PdfEntriesAreUnchanged` compares with the literal list now in `FileTypeRegistration.Entries`.

Note: the PDF removal today is `Software\Raffica` (whole). New removals: PDF removes the key `Software\Raffica\Capabilities`, Write removes the key `Software\Raffica\Write`; both then remove the parent `Software\Raffica` with a new flag, `RegistryRemoval(KeyPath, ValueName, bool OnlyIfEmpty = false)`: `WindowsFileTypeRegistry.Remove` deletes such a key only when it has no subkeys and no values.

- [ ] **Step 2: Run** `dotnet test tests/Raffica.Core.Tests -c Release` — expected: compile errors / FAIL.
- [ ] **Step 3: Implement** the signatures above; update callers with `SuiteApp.Pdf`; add the `OnlyIfEmpty` handling and its test in the registry writer's existing tests (`tests/Raffica.Pdf.Tests`, a temporary `HKCU` subkey as they already do).
- [ ] **Step 4: Run** Core and Pdf tests — expected: PASS, PDF update and registration tests unchanged in what they assert apart from signatures.
- [ ] **Step 5: Commit** `refactor: describe each app in one SuiteApp record (M4.9)`

---

### Task 2: The project `Raffica.Distribution` with About and the default app

**Files:**
- Create: `src/Raffica.Distribution/Raffica.Distribution.csproj` (`IsAotCompatible`, `AllowUnsafeBlocks`; references Core, Shell, Hosting; `InternalsVisibleTo` RafficaPdf, RafficaWrite, Raffica.Pdf.Tests, Raffica.Write.App.Tests; the two `EmbeddedResource` lines as in `Raffica.Write.csproj` with `Raffica.Distribution.Strings.{en,de}.resources`), `DistributionStrings.cs` (same shape as `WriteStrings`), `Resources/Strings.{en,de}.resx`; add to `Raffica.slnx`
- `git mv` to `src/Raffica.Hosting/Cards/`: `Raffica.Pdf/Dialogs/{NoticeCard,ArmingLock}.cs`
- `git mv` to `src/Raffica.Distribution/`: `Dialogs/AboutCard.cs` → `About/`; `Packaging/ThirdPartyNotices.cs` and `Resources/ThirdPartyNotices.txt` → `About/`, `Resources/`; `Packaging/DefaultAppFlow.cs`, `Dialogs/DefaultAppCard.cs` → `DefaultApp/`; `Platform/{IProcessRunner,SystemProcessRunner,IRegistryWriter,RegistrationCommand,PlatformDefaultAppServices}.cs`, `Platform/Windows/{ShellNative,WindowsDefaultAppService,WindowsFileTypeRegistry}.cs`, `Platform/Linux/LinuxDefaultAppService.cs`, `Platform/MacOS/{ILaunchServices,LaunchServicesNative,MacBundle,MacDefaultAppService}.cs` → `Platform/...`
- Modify: `tools/licenses.cs` (notices path and its three messages), `tools/package.cs` (`Layout` notices path), `src/Raffica.Hosting/Raffica.Hosting.csproj` (`InternalsVisibleTo Raffica.Distribution`), `Raffica.Pdf.csproj` (reference, remove the notices resource), `tests/Raffica.Pdf.Tests/AppProjectTests`, `CardFooterTests`
- Test: `tests/Raffica.Write.Tests/ProjectGuardTests.cs`

**Interfaces — Produces** (namespace `Raffica.Distribution.*`, all `internal`):
- `AboutCard.Create(SuiteApp app, string version, string? testBuildNote, string notices, Action done, Action? openProject = null)`; `ThirdPartyNotices.Read()`
- `DefaultAppSettings(DefaultAppPromptSetting Prompt, DateOnly? SnoozedUntil)` record
- `DefaultAppFlow(SuiteApp app, IDefaultAppService service, Func<DefaultAppSettings> read, Action<DefaultAppPromptSetting> write, DialogQueue cards, TimeProvider? time = null, Action<DateOnly>? snooze = null)`; `static bool IsSnoozed(DefaultAppSettings, TimeProvider?)`
- `DefaultAppCard.Create(SuiteApp app, Action<DefaultAppChoice> chosen, TimeProvider? time = null)`
- `PlatformDefaultAppServices.Create(SuiteApp app)`
- `RegistrationCommand.Run(SuiteApp app, RegistrationScope? register, RegistrationScope? unregister, IRegistryWriter writer, string exePath)` (no app options type)
- `MacBundle.PathOf`, `LocationOf` (the identifier comes from `SuiteApp.BundleId`)
- The services take `SuiteApp` as first constructor argument: desktop file `app.LinuxName + ".desktop"`, icon `app.LinuxName`, settings URI `ms-settings:defaultapps?registeredAppUser=` + `Uri.EscapeDataString(app.RegisteredName)` (and `registeredAppMachine=`).

Strings: every `PdfStrings.About*` and `DefaultApp*` value used by moved code goes to the new resx; a value naming the product or file type gets a `{0}` for `app.ProductName` (and `{1}` for `app.Extension` where the sentence names PDFs: write the sentence so that ".pdf" / ".docx" reads in both languages). PDF's own settings and command strings stay in the PDF app.

- [ ] **Step 1: Write the failing guard test**

```csharp
[Fact] public void OnlyTheAppsReferenceDistribution()
{
    var allowed = new[] { "Raffica.Pdf", "Raffica.Write", "Raffica.Pdf.Tests", "Raffica.Write.App.Tests" };
    // every *.csproj under src, tests, bench with a ProjectReference to Raffica.Distribution.csproj is in `allowed`
}
[Fact] public void DistributionReferencesOnlyCoreShellAndHosting()
```
- [ ] **Step 2: Run** `--filter-class "*ProjectGuardTests"` — FAIL (project missing).
- [ ] **Step 3: Create the project and move** in two commits: cards to Hosting, then About + default app. Update `AppProjectTests.TheAppReferencesOnlyCoreShellAndHosting` to also allow Distribution (rename to `...HostingAndDistribution`). `CardFooterTests` must still find the moved card factories: extend its reflection to the Distribution and Hosting assemblies it covers.
- [ ] **Step 4: Verify** full build, `dotnet test` for Pdf, Core, Hosting, Write.Tests; `dotnet run tools/licenses.cs -- selftest` and `check`; `dotnet run tools/package.cs -- selftest`; `NoWriteProjectCreatesNetworkOrProcessTypes` green and its file list unchanged.
- [ ] **Step 5: Commit** `refactor: move About and default app into Raffica.Distribution (M4.9)`

---

### Task 3: Move the update path into `Raffica.Distribution`

**Files:**
- `git mv` to `src/Raffica.Distribution/`: `Raffica.Pdf/Updating/{GitHubUpdateSource,UpdateButton,UpdateFlow,UpdateHelperWindow,UpdateServices,UpdateWording}.cs`, `Dialogs/{UpdateCard,UpdateProgressCard}.cs` → `Updating/`; `Platform/{IUpdateProcessStarter,SystemUpdateProcessStarter,PlatformUpdateApplier,UpdateApplierSupport}.cs`, `Windows/{WindowsUpdateHelper,WindowsUpdateInstaller}.cs`, `Linux/AppImageUpdater.cs`, `MacOS/{MacAppUpdater,MacStagingMount,MacSwapScript}.cs` → `Platform/...`
- Create: `Updating/UpdateWindowFlow.cs` — the card sequence now in `PdfWindow.Update.cs` (`CheckForUpdatesAsync`, offer, `InstallUpdateAsync`, progress cards)
- Create: `Updating/SessionRestore.cs`
- Modify: `PdfWindow.Update.cs`, `Program.cs` (PDF), `UpdateInstallGuard` stays in PDF (it is `CloseGuard`-bound)

**Interfaces — Consumes:** `SuiteApp` (Task 1). **Produces:**

```csharp
internal static class UpdateServices
{
    public static bool MeasurementKeepsUpdatesOff(bool isMeasuring);
    public static UpdateFlow Create(SuiteApp app, string configDirectory, Func<bool> enabled, Action? shutdown = null); // uses app.UpdateDirectory(configDirectory)
}
internal interface IUpdateHost   // implemented by each window
{
    SuiteApp App { get; }
    DialogQueue Cards { get; }
    bool FileJobRunning();
    Task<bool> AskAllDocumentsAsync(Action afterLastAnswer);   // false: cancelled or a save failed
    SessionSnapshot CaptureSession();                          // empty: nothing to restore
    Task OpenDownloadPageAsync();
}
internal sealed class UpdateWindowFlow(IUpdateHost host, UpdateFlow flow, string updateDirectory, Func<bool>? otherAppRunning = null, TimeProvider? time = null)
{
    public Task CheckAndOfferAsync(CancellationToken token);
}
internal static class SessionRestore
{
    public static (IReadOnlyList<string> Files, string? Active) Take(string updateDirectory, IReadOnlyList<string> commandLineFiles); // reads once, deletes, drops missing files
}
```
- `PlatformUpdateApplier.Create(SuiteApp app, PackageForm form, string updateDirectory, Action shutdown)`; `WindowsUpdateInstaller` uses `app.ExecutableName + ".exe"` and `Raffica\<app.UpdaterFolder>`; `WindowsUpdateHelperSetup` gets `SuiteApp App`; `MacAppUpdater` bundle names `.{ProductName} update.app` / `.{ProductName} previous.app`, identifier `app.BundleId`; `GitHubUpdateSource.Create(SuiteApp app)` user agent `app.ExecutableName`; `UpdateHelperWindow(SuiteApp app, WindowsUpdateHelper helper)`; `UpdateCard.Create(SuiteApp app, ...)`.
- `UpdateWording` keys move to the Distribution resx; product names become `{0}`/`{n}` placeholders.

- [ ] **Step 1: Move and re-point.** No behaviour change: the existing PDF update tests (`*Update*` in `Raffica.Pdf.Tests`) are the test; they change namespaces and add `SuiteApp.Pdf`, no assertion changes (strings read the same with the PDF name filled in).
- [ ] **Step 2: Add** `SessionRestoreTests` (in Pdf.Tests): order of files, command-line file stays last and active wins as `Program.RestoreSession` does today, file deleted, missing files dropped.
- [ ] **Step 3: Verify** Pdf, Core, Write.Tests green; AOT publish of `Raffica.Pdf` (win-x64) with no IL lines; `tools/package.cs selftest`; `StartupCreatesNoPackagingWorkTests` green.
- [ ] **Step 4: Commit** `refactor: move the update path into Raffica.Distribution (M4.9)`

---

### Task 4: Refuse a Windows update while the other app runs

**Files:**
- Create: `src/Raffica.Distribution/Platform/Windows/SiblingApp.cs`
- Modify: `Updating/UpdateWindowFlow.cs`, `Platform/Windows/WindowsUpdateHelper.cs`, both resx
- Test: `tests/Raffica.Pdf.Tests/Updating/SiblingAppTests.cs`, the helper tests

**Interfaces — Produces:**
```csharp
internal sealed record ProcessFacts(string? ExecutablePath);   // null: unreadable
internal static class SiblingApp
{
    public static SuiteApp Of(SuiteApp app);                       // Pdf <-> Write
    public static bool IsRunning(string programDirectory, SuiteApp other, Func<string, IReadOnlyList<ProcessFacts>>? processesByName = null);
}
```
Rule: true when a process named `other.ExecutableName` has an executable in `programDirectory` (case-insensitive full paths) **or** an unreadable path. Wording `UpdateCloseOtherAppFormat`: "Close {0}, then install again." / "Schließen Sie {0} und installieren Sie dann erneut."

- [ ] **Step 1: Failing tests:** `SameFolderIsRunning`, `AnotherFolderIsNotRunning`, `UnreadableProcessCountsAsRunning`, `NoProcessIsNotRunning`; `UpdateWindowFlow` with `otherAppRunning: () => true` shows the note and neither downloads nor asks about documents; becomes true only after the download → asked nothing, session not written; true at the last check → session deleted. Helper: with the sibling running, state is `Failed`, retryable, the note, and the installer is never started.
- [ ] **Step 2: Run** — FAIL.
- [ ] **Step 3: Implement.** The window flow checks at the same three places as `FileJobRunning`; only for `PackageForm.WindowsInstaller`. The helper checks right before it starts Inno.
- [ ] **Step 4: Run** — PASS. **Step 5: Commit** `feat: do not update the suite while the other app runs (M4.9)`

---

### Task 5: Write gets About and the default-app offer for `.docx`

**Files:**
- Create: `src/Raffica.Write/WriteWindow.About.cs`, `WriteWindow.DefaultApp.cs`
- Modify: `Raffica.Write.csproj` (reference Distribution), `WriteOptions.cs`, `Program.cs`, `App.axaml.cs`, `Settings/{WriteSettings,WriteSettingsController}.cs`, `Commands/{WriteCommandIds,WriteCommandCatalog,WriteCommandRules}.cs`, `Platform/MacOS/WriteMacMenu.cs`, both resx, `WriteProjectTests` (reference list)
- Test: `tests/Raffica.Write.App.Tests/Distribution/{AboutTests,DefaultAppTests,StartupCreatesNoDistributionWorkTests}.cs`

**Interfaces — Produces:**
- Command ids `app.about` (`About`) and `app.default` (`MakeDefaultApp`), beside `app.settings`'s group, icons as the PDF catalog uses for the same ids (a shared icon between apps is allowed; within Write each is unique).
- `WriteSettings` gets `DefaultAppPromptSetting DefaultAppPrompt = Ask`, `DateOnly? DefaultAppPromptSnoozedUntil = null`, `bool UpdateCheck = true` (the last is used in Task 6); `Normalized()` resets an undefined enum.
- `WriteOptions`: `RegisterFileTypes`, `UnregisterFileTypes` (`--register-file-types=user|machine`, `--unregister-file-types=…`), same errors as `PdfOptions`; `WithFiles` carries them.
- `Program.Main`: registration runs and returns before the instance lock, as in the PDF `Program`.
- Window: `Func<IDefaultAppService>? DefaultAppServices` set by `App` to `() => PlatformDefaultAppServices.Create(SuiteApp.Write)`, null when measuring; `OfferDefaultAppAsync()` after `FirstSharpPageDrawn`, or after `Opened` for a window with no file (read how `PdfWindow.Packaging.cs` and its caller order it and keep the recovery offer first).

- [ ] **Step 1: Failing tests:** `AboutShowsVersionAndNotices` (card names "Raffica Write"); `DictionariesAreInTheNotices`; `OfferComesOncePerRunAndNotNowSnoozes30Days`; `NeverInAMeasurementRun`; `RegistrationSwitchesParse` and `RegisterAndUnregisterCannotBeCombined`; `SettingsRowStoresAskOrNever`; `MacImageOrTranslocatedCopyOffersNothing` (service `IsSupported == false` for such a bundle path); `StartupCreatesNoDistributionWork` (no flow, no service, no notices read, no `GitHubUpdateSource.ClientsCreated` before the first sharp page); recovery card shown before the default-app card.
- [ ] **Step 2: Run** `dotnet test tests/Raffica.Write.App.Tests -c Release` — FAIL.
- [ ] **Step 3: Implement,** mirroring `PdfWindow.Packaging.cs` and `PdfSettingsController`'s default-app row. About joins the Mac application menu.
- [ ] **Step 4: Run** App tests, `TranslationTests`, `GermanTermsAreUsedConsistently`, `RibbonStartupTests`, `CardFooterTests` — PASS.
- [ ] **Step 5: Commit** `feat(write): About and the default app offer for .docx (M4.9)`

---

### Task 6: Write updates itself

**Files:**
- Create: `src/Raffica.Write/WriteWindow.Update.cs`
- Modify: `Documents/CloseGuard.cs`, `WriteOptions.cs`, `Program.cs`, `App.axaml.cs`, `Settings/WriteSettingsController.cs`, commands, `WriteMacMenu`, resx
- Test: `tests/Raffica.Write.App.Tests/Distribution/{UpdateTests,UpdateCloseGuardTests,SessionTests}.cs`

**Interfaces — Consumes:** `IUpdateHost`, `UpdateWindowFlow`, `UpdateServices`, `SessionRestore`, `SiblingApp` (Tasks 3, 4). **Produces:**
- `CloseGuard.AskForUpdateAsync(IReadOnlyList<WriteTab> tabs)`: collects every answer first, runs the saves afterwards, closes nothing; Cancel or a failed save returns false and nothing has been written before the last answer.
- Command `app.update` (`Update`), title bar `UpdateButton`, setting "check automatically" bound to `WriteSettings.UpdateCheck`.
- `WriteOptions`: `FinishUpdate`, `AfterProcess`, `RestoreSession`, `ActiveFile` (as `PdfOptions`); `Program` runs the helper before the lock and restores the session through `SessionRestore.Take(SuiteApp.Write.UpdateDirectory(config), files)`.
- `FileJobRunning()`: any tab saving (`_saves.IsRunning`), `PrintJobRunning`, or a recovery restore in progress.
- `CaptureSession()`: tabs with a path, `View` null.

- [ ] **Step 1: Failing tests:** `CancelOnTheSecondDocumentSavesNothing`; `AnUntitledDocumentIsAskedAndDontSaveIsNotRestored`; `ARestoredRecoveryCopyIsAskedAndDontSaveLeavesNoSessionEntry`; `SessionHoldsSavedPathsAndTheActiveOne`; `NoInstallWhileASaveOrPrintRuns`; `UpdateStateLiesInWriteUpdate` (`update.json`, `updates/`, `session.json` below `write-update`, PDF's untouched); `NoCheckWhenSwitchedOffAndNeverWhenMeasuring`; `DontSaveDocumentsLeaveNoRecoveryCopyAfterTheInstallStarts` and `ACancelledOrFailedInstallKeepsEveryDocumentAsItWas`; `RestartSwitchesParse`; `RunsFromTheImageRefusesWithRafficaWrite`.
- [ ] **Step 2: Run** — FAIL. **Step 3: Implement.** On a successful hand-off to the installer, release the tabs the way a confirmed close does (`EndForUpdate` sets `_closeConfirmed`), so Don't-save recovery copies are deleted.
- [ ] **Step 4: Run** App tests; AOT publish of Write (win-x64): no IL lines, no `pdfium.dll`; `NoWriteProjectCreatesNetworkOrProcessTypes` green.
- [ ] **Step 5: Commit** `feat(write): update from inside the app (M4.9)`

---

### Task 7: The Windows suite installer and ZIP

**Files:**
- `git mv packaging/windows/raffica-pdf.iss packaging/windows/raffica.iss`
- Modify: `tools/package.cs` (`Layout`, `ZipCommand`, `Installer`, `IssRules`, `InstallerSmoke`, `UpdateSmoke`, `SelfTest`), `packaging/windows/update-check.ps1`, `.github/workflows/windows-update-check.yml`

**Interfaces — Produces:**
- `layout --rid win-x64 --app <pdf publish> --write <write publish> --cli <dir> --out <dir>`; `--write` required for `win-x64`, refused for `linux-x64`.
- `Layout.Merge`: a file present in both publishes must be byte-identical, else exit 1 naming it.
- `Installer.SetupFileName(v)` = `Raffica-{v}-win-x64-setup.exe`; ZIP `Raffica-{v}-win-x64-portable.zip`, root folder `Raffica-{v}/`.
- `RequiredLayoutFiles` adds `RafficaWrite.exe`.
- `.iss`: `AppName=Raffica`, `DefaultDirName={autopf}\Raffica`, `UninstallDisplayName=Raffica`; icons "Raffica PDF" and "Raffica Write"; `[Run]` registers both apps (not `skipifsilent`), then one `postinstall skipifsilent` entry per app, Write's with `unchecked`; `[UninstallRun]` unregisters both with distinct `RunOnceId`s. No `[Components]`, no `[UninstallDelete]`.

- [ ] **Step 1: Failing selftest checks:** merge refuses differing duplicates and accepts identical ones; setup and zip names; `IssRules` requires both register and unregister lines, the unchanged `AppId`, `AppName=Raffica`; `UpdateSmoke.VersionOf` accepts `Raffica-0.3.0-win-x64-setup.exe` and still `RafficaPdf-0.2.0-win-x64-setup.exe` (the old setup of the upgrade smoke).
- [ ] **Step 2: Run** `dotnet run tools/package.cs -- selftest` — FAIL. **Step 3: Implement.**
- [ ] **Step 4: Extend the smoke tests:** `installer-smoke` checks both ProgIDs, `.pdf` and `.docx` `OpenWithProgids`, opens a `.docx` and a `.pdf` through the registered commands from a folder with spaces and non-ASCII letters, and after uninstall nothing of either remains. `update-smoke` after updating a PDF-only old install asserts `RafficaWrite.exe` present, `.docx` registered, `.pdf` registration unchanged.
- [ ] **Step 5: Verify on this PC:** publish both, `layout`, `zip`, `installer`, `installer-smoke` — all pass; record sizes of setup and zip.
- [ ] **Step 6: Commit** `build: one Windows installer for the suite (M4.9)`

---

### Task 8: Linux packages of Write

**Files:**
- Create: `packaging/linux/write/{AppRun,raffica-write.desktop,control.template,copyright.template}`, `Docs/design/icons/linux/hicolor/<the 8 sizes>/apps/raffica-write.png` (from `brand/write.png`, same method as `Docs/design/icons/README.md` describes for PDF; update that README)
- Modify: `tools/package.cs` (`Deb`, `DebSmoke`, `AppImage`, `AppImageSmoke`, `SelfTest`, a Linux layout for Write), `packaging/linux/container-build.sh`

**Interfaces — Produces:**
- `layout --rid linux-x64 --write <publish> --out <dir>` (without `--app`/`--cli`: the Write layout; requires `RafficaWrite`, `LICENSE`, `THIRD-PARTY-NOTICES.txt`, refuses any `*pdfium*`).
- `deb --app write ...` and `appimage --app write ...` (`--app pdf` default, current behaviour byte-identical).
- `raffica-write_{debversion}_amd64.deb`: `/usr/lib/raffica-write`, `/usr/bin/raffica-write` link, no CLI; `Depends` as the PDF control file minus what only OCR or the CLI needs (read `control.template`; `check-binary` output of the Write publish is the truth); `Recommends: libcups2, xdg-utils`.
- `RafficaWrite-{v}-x86_64.AppImage`: AppRun execs `usr/lib/raffica-write/RafficaWrite`; desktop `Exec=RafficaWrite %F`.
- `.desktop` file equals `DesktopEntry.Render(SuiteApp.Write, "raffica-write", "raffica-write")` (pin it as the PDF one is pinned).

- [ ] **Step 1: Failing selftest checks** for the plans (entry list, modes), file names, desktop equality, and that the PDF plan is unchanged.
- [ ] **Step 2: Run** — FAIL. **Step 3: Implement.** `appimage-smoke --app write` starts with `--measure-startup --settings-file` on a `.docx` of `testdata/write-corpus` and expects the line `first-page`.
- [ ] **Step 4:** add the Write package, smoke and sums lines to `container-build.sh` (both new files go into `SHA256SUMS-linux.txt`) and replace the comment "nothing of it is packaged".
- [ ] **Step 5: Verify** in the container (Docker on this PC if present, else a throwaway push workflow on a hosted Ubuntu runner): `deb-smoke` and `appimage-smoke` green for both apps. `selftest` green.
- [ ] **Step 6: Commit** `build: .deb and AppImage of Raffica Write (M4.9)`

---

### Task 9: macOS bundle and disk image of Write

**Files:**
- Modify: `tools/package.cs` (`MacApp`, `Dmg`, `DmgSmoke`, `SelfTest`), `.github/workflows/ci.yml` (`build-macos`), `.github/scripts/macos-paths.sh` (add `src/Raffica.Distribution/`, `src/Raffica.Write/Platform/`), `bench/shell-probe/measure.cs`, `Docs/DECISIONS.md`

**Interfaces — Produces:**
- `macos-app --app-kind write --rid ... --app <write publish> --out <dir> --version <v>` (no `--cli`, no `--native`; `pdf` default unchanged): `Raffica Write.app`, id `io.github.benjo-code.raffica.write`, executable and icon `RafficaWrite` (from `brand/write.png`), one document type `org.openxmlformats.wordprocessingml.document` (extension `docx`, role Editor, rank Alternate), signing order `RafficaWrite` binaries then bundle.
- `RafficaWrite-{v}-macos-{arm64,x64}.dmg`, volume "Raffica Write".
- `measure.cs size --target write` accepts `--app` and `--dmg`; `s_writeBudgets` gets `app` and `dmg` for `macos`.

- [ ] **Step 1: Failing selftest checks:** the Write plist (id, executable, document type, minimum system version), names, the PDF plist byte-identical. In `measure.cs` selftest replace "the bundle options belong to the PDF app until 4.9" with acceptance for Write.
- [ ] **Step 2: Run** both selftests — FAIL. **Step 3: Implement.** CI step builds bundle and image for both architectures, runs the Mach-O check, `dmg-smoke`, and `size --target write --app --dmg` in record mode.
- [ ] **Step 4:** push the branch with label `ci:macos`; from the run take the measured `app` and `dmg` sizes; set the limits by the rule of the M3.3 size entry in `DECISIONS.md` (read it, apply the same margin), add a decision entry, switch the step to `--check`.
- [ ] **Step 5: Verify** `build-macos` green. **Step 6: Commit** `build(macos): bundle and image of Raffica Write (M4.9)`

---

### Task 10: Manifest and release workflow

**Files:**
- Modify: `tools/package.cs` (`UpdateManifestRules`, `ManifestJobParts`, `LinuxContainerParts`, `UpdateReleaseParts`), `tools/update-testserver.cs`, `.github/workflows/release.yml`, `tests/Raffica.Core.Tests/Updates/ReleaseToolTests.cs`, `packaging/README.md` (file list)

**Interfaces — Produces:** `UpdateManifestRules.Kinds` in `UpdateFileKinds.All` order with the names of spec 5.1. Required: `win-x64-setup`, `win-x64-portable`, `linux-appimage`, `linux-deb`, `linux-write-appimage`, `linux-write-deb`; the two PDF dmgs optional as a pair, the two Write dmgs optional as a pair and only together with the PDF pair. A sums entry is matched to a kind by its **full expected name**; any other entry ending in a known ending is still an error.

- [ ] **Step 1: Failing tests:** `TenFileReleaseGivesTenKinds`; `MissingWriteAppImageFails`; `HalfAMacPairFails`; `WriteDmgsWithoutPdfDmgsFail`; `AnOldClientStillAcceptsTheNewManifest` (Core: `ManifestVerifier.Verify` of a signed ten-kind manifest, and the copy of the v0.2.0 kind list: the six old kinds each resolve to a `RafficaPdf`/`raffica-pdf`/`Raffica-` file). The committed signed vector in `testdata/updates` stays byte-identical.
- [ ] **Step 2: Run** — FAIL. **Step 3: Implement.** `release.yml`: windows job layout takes `--write out/write`; macOS job builds, smokes and sums both Write images; uploads include the new files; job and step counts pinned by the selftest are updated with them.
- [ ] **Step 4: Verify** `package.cs selftest`, Core tests. **Step 5: Commit** `ci: release Raffica Write beside Raffica PDF (M4.9)`

---

### Task 11: Open the PR, then the dry run and the proof on real systems

**Files:** `Docs/DECISIONS.md`, `Docs/roadmap.json` + `Docs/ROADMAP.md`, `README.md`, `CHANGELOG.md`, `packaging/README.md`, `CLAUDE.md`

- [ ] **Step 1: Documents.** README: suite, install table with all files of spec 5.1, Updates and default-app sections for both apps, `raffica-write` command line switches; correct "Not now asks again at the next start" (it is 30 days) and "Write … do not exist yet". CHANGELOG `[Unreleased]`: "Raffica Write: first release" (packages, default app, updates, About; Windows suite installer, existing PDF users receive Write). `packaging/README.md`: checklists and open checks for Write. DECISIONS: "Raffica: the suite installer and the first Write release (M4.9)" (how "one installer for the suite" applies per system, the new project and why, the new kinds). CLAUDE.md: a short "Write release (M4.9)" section; fix the stale "ImageCache … due before 4.9" note.
- [ ] **Step 2:** full verification (CLAUDE.md commands, `RAFFICA_REQUIRE_OCR=1`), `dotnet run tools/roadmap.cs -- check`; PR to `dev`, merge when CI is green.
- [ ] **Step 3: Release dry run** on the merge commit: `gh workflow run release.yml --ref dev -f tag=v0.3.0 -f ref=<40-hex> -f upload=false`; all jobs green (`release-manifest` skipped). The Windows and Linux jobs need the owner's self-hosted runners: if they are offline, say so and stop here.
- [ ] **Step 4: Old copies update** (spec 6). Throwaway branch with push-triggered workflow on hosted runners (never merged; deleting it needs the owner's yes), with a throwaway key from `package.cs update-keygen`: build **test builds of the `v0.2.0` tag** and a 0.3.0 candidate with the same test address and key, serve with `tools/update-testserver.cs`, update Windows (installer), AppImage and macOS. The tag `v0.2.0` has the test-build properties (`RafficaUpdateTestBuild` in its `Directory.Build.props`). Expected: PDF reports 0.3.0 and starts; Windows additionally has Write installed and registered and the PDF registration unchanged.
- [ ] **Step 5: New copies update:** 0.3.0 test build of each app to a 0.3.1 candidate; on Windows once with the other app open (refused) and once with an unsaved document cancelled (nothing installed).
- [ ] **Step 6: Open from the file manager:** Windows PC with the installed build (Explorer double-click through real input, as in `memory/real-display-checks-on-windows.md`); hosted Ubuntu under xvfb, `.deb` and AppImage, `xdg-open` after the offer set the default; hosted macOS arm64 and Intel, `open -b io.github.benjo-code.raffica.write file.docx` and `open file.docx` after setting the default. Record screenshots and results in `packaging/README.md`. The owner's Linux laptop and Intel Mac are listed open.
- [ ] **Step 7:** tick the roadmap tasks and criterion 2 with this evidence (criterion 1 stays open until the release), PR to `dev`.

---

### Task 12: The release — only on the owner's instruction

- [ ] **Step 1: Stop and ask.** Give the owner the open list of spec section 8, plus anything Task 11 left open, and ask whether to release.
- [ ] **Step 2 (after "yes"):** the procedure of `CLAUDE.md` "Releases": `release/v0.3.0` from `dev`, CHANGELOG `[0.3.0] – <date>` naming milestones 4.1 to 4.9, PR to `main` (merge commit), `gh release create v0.3.0 ...`, then the release workflow with `upload=true` as `packaging/README.md` "First release" describes, then return `main` to `dev` by PR (merge commit).
- [ ] **Step 3: The published files are the checked ones:** download every asset; `package.cs sums-verify` against the three SHA256SUMS; `package.cs update-verify --keys-from-source`; an installed 0.2.0 on this PC offers 0.3.0 and updates.
- [ ] **Step 4:** roadmap: criterion 1, milestone 4.9 `done` with `completedOn`; PR to `dev`.
