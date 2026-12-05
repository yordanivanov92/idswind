#!/bin/bash
# Builds out/IDS Setup.exe: the one file that installs IDS Charting, BDE and IDS Price Service (setup spec).
# It carries the client's IDS folder and BDE from .local/, so the result holds the client's program and data:
# it is for the client only and must NEVER be committed or uploaded anywhere (out/ is git-ignored).
#   .local/idswin/               the extracted idswin.zip
#   .local/bde-snapshot/         borland.tgz + bde.reg (tests/wine/snapshot-bde.sh)
# Usage: tools/build-setup.sh [output path]
set -euo pipefail
REPO=$(cd "$(dirname "$0")/.." && pwd)
OUT=$(realpath -m "${1:-$REPO/out/IDS Setup.exe}")
LOCAL="$REPO/.local"
[ -f "$LOCAL/idswin/IdsWinV2.exe" ] || { echo "missing $LOCAL/idswin (the extracted idswin.zip)" >&2; exit 1; }
[ -f "$LOCAL/bde-snapshot/borland.tgz" ] && [ -f "$LOCAL/bde-snapshot/bde.reg" ] \
  || { echo "missing $LOCAL/bde-snapshot (run tests/wine/snapshot-bde.sh after installing BDE)" >&2; exit 1; }
STAGE=$(mktemp -d)
trap 'rm -rf "$STAGE"' EXIT

# The IDS folder's contents (IdsWinV2.exe at the root of the zip).
(cd "$LOCAL/idswin" && zip -qr -9 "$STAGE/idswin.zip" .)

# BDE: the files of Common Files/BDE, and its registry values with the folder as {BDE}.
mkdir -p "$STAGE/borland"
tar -C "$STAGE/borland" -xzf "$LOCAL/bde-snapshot/borland.tgz"
(cd "$STAGE/borland/Common Files/BDE" && zip -qr -9 "$STAGE/bde.zip" .)
python3 -I - "$LOCAL/bde-snapshot/bde.reg" "$STAGE/bde-registry.json" <<'PY'
import json, re, sys
text = open(sys.argv[1], 'rb').read().decode('utf-16')
root = 'HKEY_LOCAL_MACHINE\\SOFTWARE\\Wow6432Node\\Borland\\'
bde = 'C:\\Program Files (x86)\\Borland\\Common Files\\BDE'
values, key = [], None
for line in text.splitlines():
    line = line.strip()
    if line.startswith('['):
        name = line[1:-1]
        key = name[len(root):] if name.startswith(root) else None
        continue
    if key is None or not line or line.startswith(';'):
        continue
    m = re.match(r'^"((?:[^"\\]|\\.)*)"=(.*)$', line)
    if not m:
        continue
    name, raw = m.group(1).replace('\\\\', '\\'), m.group(2)
    if raw.startswith('dword:'):
        values.append({'key': key, 'name': name, 'kind': 'dword', 'value': str(int(raw[6:], 16))})
    elif raw.startswith('"'):
        value = raw[1:-1].replace('\\\\', '\\').replace('\\"', '"').replace(bde, '{BDE}')
        values.append({'key': key, 'name': name, 'kind': 'sz', 'value': value})
    else:
        sys.exit(f'unsupported registry value type in {key}\\{name}: {raw[:20]}')
json.dump(values, open(sys.argv[2], 'w'), indent=1)
print(f'{len(values)} BDE registry values', file=sys.stderr)
PY

VERSION="1.0.$(date +%y%j)"
PUB="$STAGE/publish"
dotnet publish "$REPO/src/IdsPriceService" -c Release -r win-x86 -o "$PUB" \
  -p:IdsPayloadDir="$STAGE" -p:SetupVersion="$VERSION" >/dev/null
mkdir -p "$(dirname "$OUT")"
cp "$PUB/IdsPriceService.exe" "$OUT"
echo "$OUT (version $VERSION, $(du -h "$OUT" | cut -f1)): for the client only, never upload it"
