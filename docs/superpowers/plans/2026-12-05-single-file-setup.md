# One-file setup Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** `IDS Setup.exe`, one file that sets up IDS Charting, BDE and IDS Price Service with at
most one administrator prompt, installs itself per user with an uninstall entry, and is the tray
app afterwards.

**Architecture:**
- The setup logic lives in a new folder, `src/Ids.Service/Setup/`. It is pure where possible:
  registry access goes through `IRegistryKey`, and folders are parameters. That keeps it
  unit-testable on Linux.
- The Windows-only pieces go in `src/IdsPriceService/Setup/`: elevation, shortcuts, ACLs,
  process control and the setup window.
- The client's IDS folder and BDE travel as embedded resources, only when the build is given
  `IdsPayloadDir`.

**Tech Stack:** .NET 10, WinForms, `System.IO.Compression`, Markdig (manual → HTML), xUnit v3,
and the Wine bench (`tests/wine`).

**Spec:** `docs/superpowers/specs/2026-12-05-single-file-setup-design.md`

## Global Constraints

- IDS lives in `C:\IDSWin`. Its data folders are `Shared` and `Private.V20`.
- Installed program: `%LOCALAPPDATA%\Programs\IDS Price Service\IdsPriceService.exe`.
  Data stays in `%LOCALAPPDATA%\IDS Price Service` (`ServicePaths.Default`).
- BDE folder: `<ProgramFilesX86>\Borland\Common Files\BDE`, where `ProgramFilesX86` is
  `Environment.SpecialFolder.ProgramFilesX86`. All HKLM access uses the **32-bit view**
  (`RegistryView.Registry32`).
- NET DIR = `C:\IDSWin\NetDir`, set **in `IDAPI32.CFG`** at DRIVERS/PARADOX/INIT/NET DIR.
- Shared memory: `SOFTWARE\Borland\Database Engine\Settings\SYSTEM\INIT`, with
  `SHAREDMEMLOCATION` = `5BDE` and `SHAREDMEMSIZE` = `4096`.
- Price helper: `C:\IDSWin\ReutersPriceServer.exe /regserver`. It counts as registered when
  `HKLM\Software\Classes\CLSID\{040EB72F-A3CA-494E-ACA3-BC17525358A6}\LocalServer32` (32-bit
  view) names that file.
- Old engine files moved to `C:\IDSWin\_old_bde`: `IDAPI32.DLL`, `IDPDX32.DLL`, `IDR20009.DLL`,
  `BLW32.DLL`.
- The elevated part never touches HKCU, `%LOCALAPPDATA%` or the desktop.
- The uninstall entry is `HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\IDS Price Service`.
- `Price Tails` = 1 is never backed up or removed.
- Nothing from `.local/` is committed. `out/` stays ignored. The text the client sees follows
  MANUAL.md's plain style.

## Review Focus

1. **Setup started while IDS Charting is open.** Install must not start: the window says to
   close it first (Task 4 test `Ids_running_blocks_install`).
2. **The admin prompt is refused** (Win32Exception 1223). The window shows what is still needed
   and Install works again; nothing crashes (Task 7, bench step).
3. **Setup run again while the installed tray app is running.** It must stop the tray app
   before replacing the program file (Task 6 test
   `Install_asks_the_running_app_to_exit_before_copying`).
4. **An older setup file run on a newer install.** No downgrade: "A newer version is already
   installed", Close only (Task 7 test `Older_file_never_downgrades`).
5. **A leftover `C:\IDSWin.unpacking` or foreign content in `C:\IDSWin`.** Redo the unpack, or
   stop with a message, and never mix (Task 2 tests).

---

### Task 1: BDE config file reader/writer

**Files:**
- Create: `src/Ids.Classic.Bde/BdeConfigFile.cs`
- Test: `tests/Ids.Service.Tests/BdeConfigFileTests.cs`

**Interfaces:**
- Produces:
  - `public static class BdeConfigFile`
  - `string? Get(byte[] cfg, params string[] path)`
  - `byte[]? Set(byte[] cfg, string value, params string[] path)`: null when the file does not
    parse or the path is absent.
  - `byte[] Default()`: the bench's 81-byte file with NET DIR `C:\IDSWin\NetDir`. Used when
    BDE is installed from the payload.
- Format:
  - folder = `03 00 00 00` name `00` `01 00` … `02 00`;
  - value = `03 00 01 00` name `00` `04 00` text `00`;
  - top level = a sequence of nodes to the end of the file.
  - Names and text are ANSI (code page 1252).

- [ ] **Step 1: Tests.**
  - `Reads_net_dir_from_the_bde_default_file`: the 81 bytes below give `C:\`.
  - `Setting_net_dir_changes_only_that_value`: the result equals the input with `C:\` replaced
    by `C:\IDSWin\NetDir` (94 bytes), and `Get` returns the new value.
  - `Unknown_layout_is_refused`: truncated input, and a node tag of `05 00`, both give null.
  - `Missing_path_gives_null`.
  - `Default_has_the_ids_net_dir`.

  Test bytes (BDE's own default config, not client data):
  `03 00 00 00 "DRIVERS" 00 01 00 03 00 00 00 "PARADOX" 00 01 00 03 00 00 00 "INIT" 00 01 00 03 00 01 00 "NET DIR" 00 04 00 "C:\" 00 02 00 02 00 02 00 03 00 00 00 "DATABASES" 00 01 00 02 00`
- [ ] **Step 2:** `dotnet test tests/Ids.Service.Tests --filter BdeConfigFile` fails (no type).
- [ ] **Step 3:** Implement it. Parse into a node tree, change one value, then serialize. The
  serialized form of an unchanged tree must equal the input byte for byte; check this, and
  refuse otherwise.
- [ ] **Step 4:** The tests pass.
- [ ] **Step 5:** Commit: "BDE config file reader/writer".

### Task 2: Unpacking IDS and starting again from the original data

**Files:**
- Create: `src/Ids.Service/Setup/IdsFolder.cs`
- Test: `tests/Ids.Service.Tests/IdsFolderTests.cs`

**Interfaces:**
- Produces:
  - `public enum IdsFolderState { Absent, Empty, Ids, Foreign }`
  - `static IdsFolderState IdsFolder.Inspect(string folder)`. A folder counts as `Ids` when
    `IdsWinV2.exe` exists. A leftover `<folder>.unpacking` sibling is ignored by `Inspect`.
  - `static void IdsFolder.Unpack(Stream zip, string folder)`
    - Throws `InvalidOperationException` unless the state is `Absent` or `Empty`.
    - Deletes any leftover `<folder>.unpacking`, extracts there, then renames to `folder`.
      For `Empty`, it deletes the empty folder before the rename.
    - The zip's entries are the IDS folder's **contents** (`IdsWinV2.exe` at the root).
  - `static string IdsFolder.StartAgain(Stream zip, string folder, string backupsDir, DateTimeOffset now)`
    - Zips `Shared` and `Private.V20` into `backupsDir`, using the `BackupService` naming. It
      returns the backup path.
    - Then it replaces exactly those two folders from the zip, through `<folder>\Shared.unpacking`
      and the like, then a rename.
    - Other files are untouched.
    - Note: the store's write record resets by itself. On an original folder,
      `StartingDataCheck.BeforeWrites` marks every instrument to be written in full again, so
      this method does not touch the store.

- [ ] **Step 1: Tests**, on a `TempDir`, with a small zip built in the test that holds
  `IdsWinV2.exe`, `Shared/a.DB` and `Private.V20/b.DB`:
  - `Absent_folder_is_unpacked`;
  - `Empty_folder_is_unpacked`;
  - `Leftover_unpacking_folder_is_redone`: a stale `.unpacking` with junk; the junk is gone
    after the unpack;
  - `Folder_with_ids_is_never_unpacked_over` (throws, and a marker file stays);
  - `Foreign_content_is_refused` (`Shared/` without the exe: `Inspect` returns `Foreign`, and
    `Unpack` throws);
  - `Start_again_backs_up_and_replaces_only_the_data_folders`: a changed `Shared/a.DB` comes back
    as the original; a file at the root stays; the backup zip exists and holds the changed file.
- [ ] **Step 2:** Run; it fails.
- [ ] **Step 3:** Implement, reusing `BackupService` for the zip if its API fits. Otherwise
  follow its naming, `ids-backup-yyyyMMdd-HHmmss.zip`.
- [ ] **Step 4:** Pass.
- [ ] **Step 5:** Commit: "Unpack IDS only into an empty place; start again from the original".

### Task 3: IDS defaults and the Price Tails changes

**Files:**
- Create: `src/Ids.Service/Setup/IdsDefaults.cs`
- Modify: `src/Ids.Service/PriceTailsSettings.cs`. Keep `Price Tails` out of `Touched`, so it
  is neither backed up nor restored.
- Test: `tests/Ids.Service.Tests/RegistrySettingsTests.cs` (add tests)

**Interfaces:**
- Produces:
  - `public static class IdsDefaults`
  - `IReadOnlyDictionary<string, object> Values`: the 33 values IdsWinV2 writes on its first
    start, captured on the bench (listed below).
  - `int SeedMissing(IRegistryKey ids)`: writes only the absent values, and returns how many
    it wrote.

The values (strings unless marked dword):
- `Chart Height` 0x244, `Chart Left` 0x0a, `Chart Top` 0x0a, `Chart Width` 0x30c (dwords);
- `Client Code` "", `Clients Initials` "", `Colour File` "";
- `DDEAtFieldsEnd` "", `DDEAtFieldsStart` "/", `DDEBetweenFields` ",";
- `DDEChangeField` "DAC", `DDEHighField` "HI", `DDELastField` "LS", `DDELowField` "LO",
  `DDEOpenField` "OPN";
- `DDEPostData` "exchange=yahoo_europe&symbol=<SYMBOL>",
  `DDEServerHostAddress` "212.23.11.107", `DDEServerURL` "/cgi-bin/cod3.pl";
- `DDEService` "BDDE", `DDETopic` "TKR";
- `Download Directory` "C:\IDSWin\Download\", `Graph Paper` "Yes",
  `Installed Directory` "C:\IDSWin\", `Last Update OK` "Yes", `Last Window` "-1",
  `Old IDS Directory` "";
- `Private Directory` "C:\IDSWin\Private.V20\", `Shared Directory` "C:\IDSWin\Shared\";
- `Symbols Type` "Bridge", `Tapi Device` "", `Telephone Number` "0161 477 0030",
  `Use DDE or Internet` "DDE", `Version` "8.01".

- [ ] **Step 1: Tests.**
  - `Seeding_a_new_profile_writes_all_defaults` (33 written).
  - `Seeding_keeps_existing_values`: `DDEServerHostAddress` "127.0.0.1" stays.
  - `Seed_then_apply_gives_the_bridge_values_and_a_backup_of_the_ids_defaults`: after
    `SeedMissing` + `Apply`, the backup holds `212.23.11.107`.
  - `Price_tails_is_left_at_1_on_restore`: a new profile, then `SeedMissing`, `Apply` and
    `Restore` leave `Price Tails` = 1.
  - Update the existing `Values_the_PC_never_had_are_removed_again` if it asserted on
    `Price Tails`.
- [ ] **Step 2:** Run; it fails.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** All Ids.Service tests pass.
- [ ] **Step 5:** Commit: "Write IDS Charting's own defaults where missing; Price Tails stays 1".

### Task 4: Machine checks and the machine part

**Files:**
- Create: `src/Ids.Service/Setup/MachineSetup.cs`, `src/Ids.Service/Setup/BdePayload.cs`
- Test: `tests/Ids.Service.Tests/MachineSetupTests.cs`

**Interfaces:**
- Consumes: Task 1 (`BdeConfigFile`), Task 2 (`IdsFolder`).
- Produces:
  - `public sealed record MachinePaths(string IdsFolder, string BdeFolder)`, with
    `Default = new(@"C:\IDSWin", <ProgramFilesX86>\Borland\Common Files\BDE)`.
  - `public sealed record BdeRegistryValue(string Key, string Name, string Kind, string Value)`.
    - Key is relative to `SOFTWARE\Borland`.
    - Kind is `"sz"` or `"dword"`.
    - Value may contain `{BDE}`, which stands for the BDE folder.
  - `public sealed class BdePayload(Func<Stream> files, IReadOnlyList<BdeRegistryValue> registry)`:
    - `files` is a zip of the BDE folder's contents.
    - `static BdePayload? FromResources(Assembly)` reads the resources `payload/bde.zip` and
      `payload/bde-registry.json`.
  - `public enum MachineNeed { IdsMissing, IdsForeign, OldEngineFiles, NetDirFolder, BdeMissing,
    NetDirSetting, SharedMemory, PriceHelper }`
  - `static IReadOnlyList<MachineNeed> MachineSetup.Check(MachinePaths p, IRegistryKey hklm32)`:
    - `hklm32` is HKLM in the 32-bit view.
    - `BdeMissing` when `SOFTWARE\Borland\Database Engine` has no `DLLPATH`, or no `IDAPI32.DLL`
      in its first folder.
    - `NetDirSetting` when the CFG named by `CONFIGFILE01` doesn't read `C:\IDSWin\NetDir`.
  - `static IReadOnlyList<string> MachineSetup.Run(MachinePaths p, IRegistryKey hklm32,
    Func<Stream>? idsZip, BdePayload? bde, Action<string> registerHelper, Action<string> grantUsers, ILogger log)`:
    - performs the spec §6.1 steps for the needs it finds, in the spec's order;
    - returns the problems it could not fix, as plain sentences (empty = done);
    - an unreadable existing CFG gives the problem "Set NET DIR to C:\IDSWin\NetDir in BDE
      Administrator (Configuration → Drivers → Native → PARADOX)";
    - `IdsForeign` stops before any change.
  - `static bool MachineSetup.IdsRunning()`: checks for an `IdsWinV2` process.

- [ ] **Step 1: Tests**, with `MemoryKey` as the HKLM and `TempDir` folders. `registerHelper`
  is a fake that writes the CLSID key; `grantUsers` is a no-op that records its call.
  - `Fresh_pc_needs_everything`
    (`IdsMissing, NetDirFolder, BdeMissing, NetDirSetting, SharedMemory, PriceHelper`).
  - `Run_on_a_fresh_pc_leaves_nothing_needed`:
    - after `Run`, `Check` is empty;
    - the CFG reads `C:\IDSWin\NetDir`;
    - the registry has `{BDE}` replaced by the real folder.
  - `Existing_bde_keeps_its_files_and_gets_net_dir_set`: a pre-made BDE folder with a marker
    file and the 81-byte CFG; the marker is still there, and NET DIR is set.
  - `Old_engine_files_are_moved_aside`.
  - `Foreign_ids_folder_stops_before_any_change`.
  - `Unreadable_cfg_gives_the_bde_administrator_instruction`.
  - `Ids_running_blocks_install`: this is checked by the caller, Task 7. Here, assert that
    `IdsRunning` exists and returns false in tests.
- [ ] **Step 2:** Run; it fails.
- [ ] **Step 3:** Implement. Unzip the BDE files straight into the BDE folder, and write the
  CFG with `BdeConfigFile.Default()` when the payload brings none.
- [ ] **Step 4:** Pass.
- [ ] **Step 5:** Commit: "Machine part of setup: IDS folder, BDE, NET DIR, price helper".

### Task 5: Install state, versions and the uninstall entry

**Files:**
- Create: `src/Ids.Service/Setup/Install.cs`
- Test: `tests/Ids.Service.Tests/InstallTests.cs`

**Interfaces:**
- Produces:
  - `public sealed record InstallPaths(string ProgramFolder)`, with `Default` =
    `%LOCALAPPDATA%\Programs\IDS Price Service`, and `Exe` = `IdsPriceService.exe` inside it,
    plus `Manual` = `manual.html`.
  - `public enum LaunchMode { Tray, Setup, Repair, NewerInstalled, MachineSetup, Uninstall, LegacyInstall }`
  - `static LaunchMode Install.Decide(string[] args, string processPath, string installedExe,
    Version thisVersion, Version? installedVersion)`. The rules are spec §6.5, plus:
    - `--setup-machine` → MachineSetup;
    - `--uninstall` → Uninstall;
    - `--install` → LegacyInstall;
    - a process path equal to `installedExe` (case-insensitive) → Tray;
    - nothing installed, or this version is newer → Setup;
    - equal versions → Repair;
    - this version older → NewerInstalled.
  - `static void Install.WriteUninstallEntry(IRegistryKey uninstallRoot, InstallPaths p,
    Version v, long sizeKb)`: the spec §6.2 values.
  - `static void Install.RemoveUninstallEntry(IRegistryKey uninstallRoot)`.

- [ ] **Step 1: Tests.**
  - `Decide` covers each rule, including `Older_file_never_downgrades` and
    `Installed_copy_runs_as_tray`.
  - `Uninstall_entry_has_the_values`: UninstallString is
    `"<folder>\IdsPriceService.exe" --uninstall`; also NoModify = 1, NoRepair = 1, and
    DisplayName "IDS Price Service".
- [ ] **Step 2:** Run; it fails.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Pass.
- [ ] **Step 5:** Commit.

### Task 6: User part, uninstall, and the tray app's exit signal

**Files:**
- Create: `src/IdsPriceService/Setup/UserSetup.cs` (Windows-only: copying, shortcuts through
  `WScript.Shell`, the Zone.Identifier stream, starting and stopping the tray app).
- Create: `src/IdsPriceService/Setup/AppSignal.cs`: named event
  `Local\IDS Price Service Exit`. `TrayApp` waits on it and calls `Exit()`.
- Modify: `src/IdsPriceService/Setup.cs`, `src/IdsPriceService/TrayApp.cs`. Add a **Manual**
  menu item before *Open log*. Listen for the exit signal.
- Test: `tests/Ids.Service.Tests/UserSetupTests.cs`, for the parts in `Ids.Service`.
  Install-order tests run against a fake.

**Interfaces:**
- Consumes: Task 3 (`IdsDefaults.SeedMissing`, `PriceTailsSettings.Apply`), Task 5.
- Produces:
  - `static IReadOnlyList<string> UserSetup.Install(string sourceExe, InstallPaths p,
    ServiceSettings s, ILogger log)`:
    1. signal exit and wait up to 60 s for the tray app;
    2. copy the exe and delete `:Zone.Identifier`;
    3. write `mapping.csv` and `manual.html` from the resources;
    4. `SeedMissing`, then `Apply`, then `Autostart.Enable(p.Exe)`;
    5. create the shortcuts (desktop and Start menu: "IDS Charting" → `C:\IDSWin\IdsWinV2.exe`
       with working folder `C:\IDSWin`; Start menu: "IDS Price Service" → `p.Exe`);
    6. write the uninstall entry;
    7. start `p.Exe`.

    It returns the problems (empty = done).
  - `static int UserSetup.Uninstall(InstallPaths p, ILogger log)`, run from the installed exe:
    1. signal exit;
    2. `Setup.Uninstall`;
    3. remove the shortcuts and the uninstall entry;
    4. ask "Also delete the downloaded prices, logs and backups?" (default No). If Yes, delete
       `ServicePaths.Default.Root`;
    5. start the hidden `cmd /c ping -n 4 127.0.0.1 >nul & rmdir /s /q "<ProgramFolder>"` and
       exit.
  - The order of steps 1–4 of `Install` is pinned by the test
    `Install_asks_the_running_app_to_exit_before_copying`. It uses an `IInstallSteps` fake that
    records calls, so `UserSetup.Install` takes an `IInstallSteps` (Windows implementation by
    default). Put `IInstallSteps` and the ordering in `src/Ids.Service/Setup/InstallSteps.cs`,
    so the test can reach it.
- [ ] **Step 1:** Write the ordering test.
- [ ] **Step 2:** Run it; it fails.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** All tests pass, and the app builds for `win-x86`.
- [ ] **Step 5:** Commit: "User part of setup, uninstall, exit signal, Manual menu item".

### Task 7: The setup window, elevation and start-up modes

**Files:**
- Create: `src/IdsPriceService/Setup/SetupWindow.cs` (WinForms, sketch in spec §6.4).
- Create: `src/IdsPriceService/Setup/Elevation.cs`:
  `int RunMachinePart(string logPath)` starts this exe with Verb `runas` and
  `--setup-machine "<log>"`, waits, and returns the exit code. It returns -1 when the prompt is
  refused (Win32Exception 1223).
- Modify: `src/IdsPriceService/Program.cs`. Dispatch on `Install.Decide`:
  - `MachineSetup` runs `MachineSetup.Run` with the real HKLM32, `icacls`-equivalent ACLs
    (`DirectorySecurity`, Users modify, inherit) and `/regserver`, and logs to the given path;
  - `Setup`/`Repair`/`NewerInstalled` show the window;
  - `Uninstall` calls `UserSetup.Uninstall`;
  - `LegacyInstall` keeps today's `--install`.
- Modify: `src/IdsPriceService/IdsPriceService.csproj`:
  - single-file: `PublishSingleFile`, `SelfContained`, `IncludeNativeLibrariesForSelfExtract`
    and `EnableCompressionInSingleFile`, all true when publishing for `win-x86`;
  - `mapping.csv` and `win11-setup/MANUAL.md` (moved to `windows-setup/` in Task 9) as
    `EmbeddedResource`;
  - when `$(IdsPayloadDir)` is set, embed `idswin.zip`, `bde.zip` and `bde-registry.json` as
    `payload/...`;
  - `Version` from `$(SetupVersion)`, default `1.0.0`;
  - Markdig `PackageReference`.

Window behaviour:
- Install is disabled, with "Close IDS Charting first", while `MachineSetup.IdsRunning()`.
- The checks run first, and the machine part runs only if `Check` is non-empty.
- A refused prompt shows "Windows did not give permission. Nothing on the computer was changed.
  Press Install to try again."
- Each line ticks or shows its problem.
- Repair mode also offers **Start again from the original IDS data**. It confirms with the
  spec's text, then stops the tray app, calls `IdsFolder.StartAgain` and restarts the tray app.
- A build without the payload, on a PC that needs IDS or BDE, says: "This copy of IDS Setup
  does not include IDS Charting. Please use the full IDS Setup file."

- [ ] **Step 1:** Add `Decide` tests to Task 5's file if any mode was missed. Then build:
  `dotnet publish src/IdsPriceService -c Release -r win-x86 -o out/setup-test` succeeds and
  gives a single `IdsPriceService.exe`.
- [ ] **Step 2:** Commit: "Setup window, elevation, single-file build".

### Task 8: Build script and bench run

**Files:**
- Create: `tools/build-setup.sh`. Delete `tools/build-kit.sh`.
  - It stages the payload from `.local/`:
    - `idswin.zip` from `.local/idswin/*`;
    - `bde.zip` from `borland.tgz`'s `Common Files/BDE/`;
    - `bde-registry.json` from `bde.reg`: UTF-16 converted to JSON, keys made relative to
      `SOFTWARE\Wow6432Node\Borland`, and `C:\\Program Files (x86)\\Borland\\Common Files\\BDE`
      replaced by `{BDE}`. The CFG goes through `BdeConfigFile` at install time, not here.
  - It publishes with `-p:IdsPayloadDir=<stage> -p:SetupVersion=<date-based, e.g. 1.0.YYDDD>`.
  - It copies the result to `out/IDS Setup.exe`.
  - It refuses to run if `.local/idswin` or the BDE snapshot is missing.
- Create: `tests/wine/setup.sh`, the spec §8 bench steps 1–6:
  - it builds a clean state by removing `C:\IDSWin`, the BDE folder, `HKLM\...\Borland`, the
    IDS HKCU key, the install folder and the uninstall entry;
  - it drives the window with xdotool;
  - it checks the files, the registry, `PDOXUSRS.NET` in NetDir, the tray log, and a chart
    drawn by `draw.sh`.
- Modify: `tests/wine/service.sh`, so it installs from `out/IDS Setup.exe` instead of the
  `.bat` steps. Also `tests/wine/README.md`.

- [ ] **Step 1:** `tools/build-setup.sh` gives `out/IDS Setup.exe` of about 95 MB.
- [ ] **Step 2:** `tests/wine/setup.sh` passes. Record the results in the progress ledger.
- [ ] **Step 3:** Commit: "build-setup.sh and the setup bench run".

### Task 9: Documentation

**Files:**
- Rename `win11-setup/` to `windows-setup/`. Delete the three `.bat` files.
- Rewrite MANUAL.md:
  - sections 1–3 become: what you need (just `IDS Setup.exe`), Install, the admin prompt,
    SmartScreen, Smart App Control;
  - section 6: "Start again from the original IDS data" replaces the fresh start;
  - section 7: Settings → Apps;
  - troubleshooting: drop the BDE Administrator and NET DIR rows, and add "Windows did not give
    permission";
  - section 9: the new locations;
  - "Windows 10 and 11" throughout.
- Update TESTING.md to match the new flow.
- Update README: install, layout, build (`build-setup.sh`), "never upload `IDS Setup.exe`",
  and Windows 10.
- Update the S3 spike's mention of the kit, if any.
- [ ] **Step 1:** `grep -rn "win11-setup\|build-kit\|\.bat\b"` over README, `windows-setup`,
  tools and tests shows no stale references.
- [ ] **Step 2:** Commit and push to `main` and `ccr-8b737dd6-88rphw`.
