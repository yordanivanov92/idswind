# Wine test bench

Runs the original IdsWinV2 + BDE 5.2 under Wine (Linux) so changes to the classic tables
can be checked in the real program. Throw-away: `bench.sh` resets `C:\IDSWin` from the
client's original data on every run.

## Inputs (gitignored, under `.local/`)

| Path | What |
|---|---|
| `.local/idswin/` | extracted `idswin.zip` (client data — never commit) |
| `.local/bde52.exe` | BDE 5.2 installer |
| `.local/bde-snapshot/` | BDE files + registry from a finished install (`snapshot-bde.sh`) |

## Scripts

- `bench.sh` — installs Wine/Xvfb/xdotool/ImageMagick if missing, creates `/run/user/0`
  (Ubuntu's Wine crashes with "free(): invalid pointer" without it), starts Xvfb on `:7`,
  restores BDE from the snapshot, resets `C:\IDSWin`, moves the program's own old BDE DLLs
  aside, sets `Price Tails`=1 and the winxp app default.
- `snapshot-bde.sh` — after a one-off interactive `wine .local/bde52.exe`, saves the
  install so later benches are unattended.
- `setup.sh` — the one-file setup end to end on a clean PC (setup spec §8): `IDS Setup.exe`
  installs IDS Charting, BDE and the service, then the first update, charts, repair, start again
  from the original data, and uninstall. Needs `out/IDS Setup.exe` (`tools/build-setup.sh`);
  keeps the price store unless `FRESH_STORE=1`.
- `draw.sh "<name>" MM DD YYYY out.png [daily|weekly|monthly]` — opens a chart with
  "Display Upto" set and screenshots the screen.

Lessons: force-killing the app (`wineserver -k`) loses its saved settings; "Display Upto"
must be on or after the data you want to see.
