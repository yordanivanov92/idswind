#!/bin/bash
# Builds the Windows 11 kit: the scripts and notes in win11-setup/ plus the published IdsPriceService
# folder, in one zip (default out/ids-win11-kit.zip). The client's own files (idswin.zip, bde52.exe)
# are not in it: they are copied next to it on the PC.
set -euo pipefail
REPO=$(cd "$(dirname "$0")/.." && pwd)
OUT=$(realpath -m "${1:-$REPO/out/ids-win11-kit.zip}")
STAGE=$(mktemp -d)
trap 'rm -rf "$STAGE"' EXIT

KIT="$STAGE/ids-win11-kit"
mkdir -p "$KIT" "$(dirname "$OUT")"
cp "$REPO"/win11-setup/*.bat "$REPO"/win11-setup/*.md "$KIT/"
dotnet publish "$REPO/src/IdsPriceService" -c Release -r win-x86 --self-contained -p:PublishSingleFile=false \
  -o "$KIT/IdsPriceService" >/dev/null
[ -f "$KIT/IdsPriceService/IdsPriceService.exe" ] && [ -f "$KIT/IdsPriceService/mapping.csv" ] \
  || { echo "publish is missing IdsPriceService.exe or mapping.csv" >&2; exit 1; }
rm -f "$OUT"
(cd "$STAGE" && zip -qr "$OUT" ids-win11-kit)
echo "$OUT ($(du -h "$OUT" | cut -f1))"
