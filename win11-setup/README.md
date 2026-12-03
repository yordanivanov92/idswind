# Running IDS Charting (IdsWinV2) on Windows 10 / 11

> **Status: DRAFT - not yet tested on Windows 11.** Derived from analysing the
> program files and from running them under Wine. The program starts but needs the
> complete Borland Database Engine (BDE) 5.2. The `idswin.zip` copy
> contains only part of it.

## What the program needs

| Item | Where it is expected |
|---|---|
| Program + data | `C:\IDSWin\` (hard-coded default: `Shared\`, `Private.V20\`, `Download\`) |
| Borland Database Engine 5.x **complete** | normally `C:\Program Files (x86)\Common Files\Borland Shared\BDE\` |
| BDE language drivers (`*.BLL`) | same BDE folder; registry key `Borland\BLW32` |
| BDE config file `IDAPI32.CFG` | same BDE folder; registry `Borland\Database Engine\CONFIGFILE01` |
| App settings | `HKLM\Software\Investment Data Services\Charting Software\Version 2.0` |

The zip only contains `IDAPI32.DLL`, `IDPDX32.DLL`, `IDR20009.DLL`, `BLW32.DLL` -
**the language drivers and the config file are missing**, so start-up fails with
"Runtime error 217".

## Steps

1. **Copy the program folder** to `C:\IDSWin` (the whole `idswin` folder contents,
   so that `C:\IDSWin\IdsWinV2.exe` and `C:\IDSWin\Shared\` exist).
   Do *not* put it under `C:\Program Files` - Windows blocks writes there.
2. **Install BDE 5.2** - use the *same installer that was used on the XP machine*
   (right-click -> *Run as administrator*). It installs to
   `C:\Program Files (x86)\Common Files\Borland Shared\BDE`.
   *Alternative:* copy that BDE folder from the XP machine and import
   `bde-registry-manual.reg` (only if you copied the folder rather than installing).
3. **Run `setup-idswin.bat` as administrator.** It:
   - creates `C:\IDSWin\NetDir` (BDE lock-file folder; Windows 11 won't allow it in `C:\`),
   - gives normal users write permission to `C:\IDSWin`,
   - applies the BDE shared-memory fix for modern PCs,
   - creates a desktop shortcut.
4. **Point BDE at the lock folder:** Start -> *BDE Administrator* (run as admin) ->
   *Configuration* -> *Drivers* -> *Native* -> *PARADOX* -> set **NET DIR** to
   `C:\IDSWin\NetDir` -> *Object -> Apply*.
   Also *Configuration* -> *System* -> *INIT* -> **LOCAL SHARE** = `FALSE`.
5. Start **IDS Charting** from the desktop shortcut.

## Troubleshooting

| Symptom | Fix |
|---|---|
| `Runtime error 217` at start | BDE not installed / language drivers missing (step 2) |
| "An error occurred while attempting to initialize the Borland Database Engine (error $2501)" | shared-memory fix (step 3) or reboot |
| "Network initialization failed" / `PDOXUSRS.NET` errors | NET DIR (step 4) |
| "Directory is controlled by other .NET file" | delete `*.NET` and `*.LCK` files in `C:\IDSWin\NetDir`, `Shared`, `Private.V20` with the program closed |
| Window text/icons tiny on a 4K screen | shortcut -> Properties -> Compatibility -> Change high DPI settings -> *System* |
