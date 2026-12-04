#!/bin/bash
# Saves an installed BDE (files + registry) to .local/bde-snapshot so bench.sh can restore it unattended.
set -euo pipefail
REPO=$(cd "$(dirname "$0")/../.." && pwd)
export WINEDEBUG=-all
mkdir -p "$REPO/.local/bde-snapshot"
tar -C "$HOME/.wine/drive_c/Program Files (x86)/Borland" -czf "$REPO/.local/bde-snapshot/borland.tgz" .
wine reg export 'HKLM\SOFTWARE\Wow6432Node\Borland' 'C:\bde.reg' /y >/dev/null
cp "$HOME/.wine/drive_c/bde.reg" "$REPO/.local/bde-snapshot/bde.reg"
echo "saved to .local/bde-snapshot"
