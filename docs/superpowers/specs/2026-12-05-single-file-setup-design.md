# One-file setup for IDS Charting and IDS Price Service: design

Date: 2026-12-05. Status: draft for the user's approval. Follows the phase A design
(`2026-12-04-price-feed-classic-app-design.md`).

## 1. Intent

Today the client installs in five manual steps:
1. copy the IDS folder to `C:\IDSWin`;
2. run the BDE installer;
3. run `setup-idswin.bat` as administrator;
4. change NET DIR in BDE Administrator;
5. run `install-price-service.bat` as administrator, which copies the program into Program Files.

The user wants none of that: the client double-clicks **one file** and everything is set up. It
must work on **Windows 10 and Windows 11**.

The user chose (2026-12-05):
- **one administrator prompt** during setup is acceptable;
- **approach A**: one file that installs everything properly, with an uninstall entry (see §5).

## 2. Goals

1. **One file**, `IDS Setup.exe` (about 95 MB), carries:
   - the tray app;
   - the IDS Charting program folder with the client's data (the contents of `idswin.zip`);
   - BDE 5.2.
2. **Double-clicking it** opens a small setup window. It says what will happen, and **Install**
   does all of it. There is **at most one** administrator prompt, and none when nothing
   machine-wide is missing.
3. **After setup**, the client has:
   - IDS Charting in `C:\IDSWin`, working, with a desktop shortcut;
   - IDS Price Service running by the clock, starting with Windows, and doing its first update;
   - an **IDS Price Service** entry in *Settings → Apps* (and *Programs and Features*) that
     uninstalls it.
4. **Running a newer `IDS Setup.exe`** on a PC that already has it is an update. It replaces the
   program, re-checks every setting, and keeps all data.
5. **Windows 10 (22H2) and Windows 11**, 64-bit; 32-bit Windows 10 should also work.

## 3. Non-goals

- Installing without administrator rights.
- Making IDS Charting itself portable: it must live in `C:\IDSWin`, and BDE is machine-wide.
- Code signing. Windows will show "Windows protected your PC" (*More info → Run anyway*) for a
  downloaded file, and "Unknown publisher" in the admin prompt; the manual says so.
- Updating itself over the internet.
- Several Windows users on one PC each using IDS Charting. The service is per user, as today.
- Removing IDS Charting or BDE on uninstall. They are the client's program and data, and they
  keep working with the prices already written.

## 4. Anti-goals (failure even if it "works")

- Setup **overwrites or changes the client's IDS data** (`Shared`, `Private.V20`) when
  `C:\IDSWin` already exists.
- A **half-finished setup that says nothing**. Every step reports success or exactly what
  failed, and running setup again finishes the job.
- The setup file ends up **anywhere public**. It contains the client's program and data, so it
  is built locally from `.local/` and never committed or uploaded.
- An administrator prompt **outside setup**: none at start-up, during updates, or for routine
  use.
- Settings written for the **wrong Windows user**. If the admin prompt is answered with another
  account's password, the per-user settings must still go to the signed-in user.

## 5. Approaches considered

- **A. One file that installs everything (chosen).** The tray app gains a setup mode. The same
  file is the tray app afterwards.
- **B. Portable: runs from wherever the file sits.** Rejected: moving or deleting the file
  silently stops the updates, and there is no uninstall entry. It still has to set up
  `C:\IDSWin` and BDE, so it isn't really portable.
- **C. A conventional installer (Inno Setup).** Rejected: it is a second tool to build and
  maintain, needs the same setup logic anyway, and gains little over A.

## 6. What setup does

Setup runs as the signed-in user and starts **one elevated copy of itself** for the
machine-wide part. The two parts are split so the elevated copy never touches the user's
settings (HKCU, AppData, desktop), which may belong to a different admin account.

### 6.1 Machine part (elevated; skipped entirely if nothing is missing)

1. **IDS Charting.**
   - If `C:\IDSWin\IdsWinV2.exe` is missing, unpack the carried IDS folder to `C:\IDSWin`.
   - If it exists, **leave every file as it is**. The only exceptions are steps 2 and 3, which
     today's `setup-idswin.bat` also does.
2. **Old engine files.** Move `IDAPI32.DLL`, `IDPDX32.DLL`, `IDR20009.DLL` and `BLW32.DLL` from
   `C:\IDSWin` to `C:\IDSWin\_old_bde`.
3. **Lock-file folder and permissions.** Create `C:\IDSWin\NetDir`, and give *Users* modify
   rights on `C:\IDSWin`, inherited, so the user can write the tables.
4. **BDE.**
   - If BDE is not installed (`HKLM\SOFTWARE\Borland\Database Engine`, 32-bit view, with an
     existing `IDAPI32.DLL` under its `DLLPATH`), copy the carried BDE files to
     `%ProgramFiles(x86)%\Borland\Common Files\BDE` and write its registry values (32-bit
     view). The carried set is the same one the Wine bench has always installed this way: the
     files plus the registry export, with paths adjusted to the real Program Files folder.
   - In either case, make sure of three settings:
     - **NET DIR** = `C:\IDSWin\NetDir` **in BDE's config file** (`IDAPI32.CFG`, named by
       `CONFIGFILE01`). The bench showed that BDE takes NET DIR from this file, not from the
       registry: with `C:\` in the file, the lock file went to `C:\` even though the registry
       said `C:\IDSWin\NetDir`. The file is a small tagged tree (see §8). Setup changes only
       that value and keeps the rest.

       If an already-installed BDE has a config file setup cannot read, setup leaves it
       alone. The window then says to set NET DIR in BDE Administrator, with the steps from
       today's manual. On the client's new PC, BDE comes from the carried files, so this
       should not happen.
     - **Shared memory:** `SHAREDMEMLOCATION` = `5BDE` and `SHAREDMEMSIZE` = `4096` in the
       registry, as today.
5. **Live-price helper.** Register `C:\IDSWin\ReutersPriceServer.exe` (`/regserver`).

The elevated copy writes its progress to a log file whose path the user part passes it, and it
exits with a code the user part reads. The user part skips the prompt when every check above
already passes: on an update, or after a repair that only needed per-user steps.

### 6.2 User part (the signed-in user)

1. **Program.** Copy the running file to
   `%LOCALAPPDATA%\Programs\IDS Price Service\IdsPriceService.exe`.
   - If an older copy is running, ask it to exit first. A named event is enough.
   - Program Files is no longer used. Nothing needs moving from the old kit, because the
     client has not installed it.
2. **Price Tails and autostart:** the existing `Setup.Install`. The old Price Tails values are
   kept for uninstalling, and the Run key points to the copied program.
3. **Shortcuts.**
   - *IDS Charting* on the user's desktop and in the Start menu.
   - *IDS Price Service* in the Start menu. It starts the tray app if it isn't running.
4. **Uninstall entry** in `HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\IDS Price Service`,
   with: DisplayName, DisplayVersion, DisplayIcon, Publisher (none), InstallLocation,
   EstimatedSize, NoModify/NoRepair, and UninstallString
   `"…\IdsPriceService.exe" --uninstall`.
5. **Start the installed tray app** and close the setup window. The first update then runs as
   it does today.

### 6.3 Uninstall (`--uninstall`, from Settings → Apps)

1. Ask the running tray app to exit.
2. Restore the old Price Tails values and remove the autostart: the existing `Setup.Uninstall`.
3. Remove the shortcuts and the uninstall entry.
4. Remove the program folder. A running program cannot delete its own file, so it schedules
   that: for example, a short-lived copy in `%TEMP%` that deletes the folder once the
   uninstaller has exited.
5. Ask one question: **"Also delete the downloaded prices, logs and backups?"**, default **No**.

It leaves `C:\IDSWin`, BDE and the price helper's registration in place, so IDS Charting keeps
working with the prices already written.

### 6.4 The setup window

```
┌ IDS Charting and IDS Price Service ─────────────────────────────┐
│  This sets up:                                                   │
│   ✓ IDS Charting in C:\IDSWin  (already there: your data is kept) │
│   • the database engine IDS Charting needs                        │
│   • IDS Price Service, which keeps the charts up to date          │
│  Windows will ask once for permission to change the computer.     │
│                                         [ Install ]  [ Cancel ]   │
└──────────────────────────────────────────────────────────────────┘
```

- During setup, each line ticks or shows its error.
- At the end: "Done. The first price update is running (10–20 minutes). Keep IDS Charting
  closed until the dot by the clock turns green." with a **Close** button.
- If the admin prompt is refused, nothing machine-wide changes. The window says what is still
  needed, and **Install** can be pressed again.

### 6.5 When the setup file is started

- **No arguments, not yet installed** (or this file is newer than the installed copy): show the
  setup window.
- **No arguments, run from the installed location:** the tray app, as today.
- **Started from elsewhere, same version already installed:** show the setup window as a
  repair. It says "Already installed" and offers **Repair** and **Close**.
- `--setup-machine <log path>` is the elevated part. `--uninstall` is uninstall. The existing
  `--install` stays, for the bench scripts.

## 7. Building it

- `tools/build-kit.sh` becomes `tools/build-setup.sh` and produces `out/IDS Setup.exe`:
  - a single-file, self-contained, compressed `win-x86` publish of `IdsPriceService`, with
    native libraries included;
  - `mapping.csv` embedded instead of a loose file. The rest of the code reads it from the
    embedded copy, unless `settings.json` names another one.
- **Payload**, included only when the build is given the folder that holds it (an MSBuild
  property pointing at `.local/`):
  - the IDS folder, zipped from `.local/idswin/`;
  - the BDE files and registry values, from `.local/bde-snapshot/`.

  The bench's NET DIR fix to the config file is part of setup, not of the payload. A build
  without the payload (CI, `dotnet test`) still works as the tray app and as a setup for PCs
  that already have IDS and BDE. If either is missing, the setup window says this copy cannot
  install them.
- Nothing under `.local/` is ever committed. `out/` is already ignored by git.

## 8. Parts and their tests

| Part | Where | Tested by |
|---|---|---|
| BDE config file reader/writer. Format as seen in the bench's file: a folder is `03 00 00 00` + name + `00` + `01 00`, its entries, then `02 00`; a value is `03 00 01 00` + name + `00` + `04 00` + text + `00`. Change one value, keep the rest byte for byte | `Ids.Classic.Bde` (pure, no BDE needed) | unit tests: the bench's 81-byte file round-trips; changing NET DIR gives the expected bytes; an unknown file is refused, not rewritten |
| Setup checks: what is missing, so whether a prompt is needed | `Ids.Service` | unit tests with fake registry and folders |
| Machine steps, user steps, uninstall | `Ids.Service` (logic) + `IdsPriceService` (window, elevation, shortcuts) | unit tests for the logic; the Wine bench for the rest |
| Payload unpacking: never over an existing `C:\IDSWin` | `Ids.Service` | unit test on a temp folder |
| Uninstall entry values | `Ids.Service` | unit test with a fake registry |
| End to end | `tests/wine/setup.sh` (new) | see below |

**Bench run** (`tests/wine/setup.sh`), on a Wine prefix with no BDE and no `C:\IDSWin`:
1. Run `IDS Setup.exe`, drive the window with xdotool, and press Install.
   - Expect `C:\IDSWin` unpacked, BDE installed, and the lock file in `C:\IDSWin\NetDir`.
   - Expect the price helper registered, the uninstall entry present, and the tray app running.
   - After the first update: charts drawn, and today's bar during market hours.
2. Run it again. Expect no machine part and "Already installed".
3. Run it with an existing `C:\IDSWin` holding a marker file. Expect the marker untouched.
4. Uninstall. Expect the settings restored, the program folder gone, and `C:\IDSWin` still
   there.

Wine reports Windows 10 Pro (build 19043) to programs, so the bench is a Windows 10 run. Wine
has no UAC, so the admin prompt itself is checked only on a real PC (TESTING.md).

## 9. Documentation

- `win11-setup/` becomes `windows-setup/`, and the `.bat` files are removed.
- MANUAL.md section 2–3 becomes "Run `IDS Setup.exe`, click Install, answer Yes". Uninstall
  becomes "Settings → Apps". Troubleshooting loses the BDE Administrator and NET DIR rows.
- TESTING.md follows. It adds the admin prompt, SmartScreen, and "repair after a refused
  prompt".
- README: the install section, the layout, and "never upload `IDS Setup.exe`".
- Windows 10 everywhere Windows 11 is named.

## 10. Left to the builder

- How the payload is embedded (embedded resources or a separate bundled file) and unpacked.
  Unpack straight to the destination; no temp copy of 100 MB is needed.
- The window's exact layout and wording (in the manual's plain style), and the version
  comparison (assembly version, set by the build).
- How the running tray app is asked to exit (named event or window message).
- How the uninstaller removes its own folder.
- Whether the machine part copies the BDE registry values as data embedded at build time or
  generates them. Paths must follow the real `%ProgramFiles(x86)%`, which is `Program Files`
  on 32-bit Windows.
