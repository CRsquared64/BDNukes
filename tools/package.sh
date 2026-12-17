#!/bin/bash
# Linux packaging (same layout as tools/package.ps1): release/BDNukes-<version>.zip
#   tools/package.sh [KSPDir]
set -euo pipefail
REPO="$(cd "$(dirname "$0")/.." && pwd)"; MOD="$REPO/GameData/BDNukes"
KSP="${1:-/mnt/4tb/Games/steamapps/common/Kerbal Space Program}"
export PATH="$HOME/.dotnet:$PATH" DOTNET_ROOT="$HOME/.dotnet"
V=$(python3 -c "import json;v=json.load(open('$MOD/BDNukes.version'))['VERSION'];print('%d.%d.%d'%(v['MAJOR'],v['MINOR'],v['PATCH']))")
echo "Packaging BDNukes $V"
dotnet build "$REPO/src/BDNukes.csproj" -c Release -p:Version=$V -p:SkipInstall=true -p:KSPDir="$KSP" 2>&1 | grep -E "error|Build succeeded"
[ -f "$MOD/Shaders/bdnukes-windows.shaders" ] || { echo "shader bundle missing"; exit 1; }
STAGE="$REPO/release/stage"; rm -rf "$STAGE"; mkdir -p "$STAGE/GameData/BDNukes"
cp "$REPO/README.txt" "$STAGE/"
[ -d "$REPO/Ships" ] && cp -r "$REPO/Ships" "$STAGE/Ships"
cp -r "$MOD/." "$STAGE/GameData/BDNukes/"
cp "$REPO/src/bin/Release/BDNukes.dll" "$STAGE/GameData/BDNukes/Plugins/BDNukes.dll"
find "$STAGE" -name .gitkeep -delete; rm -rf "$STAGE/GameData/BDNukes/PluginData"
cp "$REPO/LICENSE" "$REPO/README.md" "$REPO/CHANGELOG.md" "$STAGE/GameData/BDNukes/"; [ -f "$REPO/THIRD-PARTY.md" ] && cp "$REPO/THIRD-PARTY.md" "$STAGE/GameData/BDNukes/"
mkdir -p "$REPO/release"; OUT="$REPO/release/BDNukes-$V.zip"; rm -f "$OUT"
(cd "$STAGE" && zip -qr "$OUT" .)
echo "$OUT"; unzip -l "$OUT" | tail -1
