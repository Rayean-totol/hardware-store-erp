#!/usr/bin/env bash
# Builds SmartBusinessHubWebPro-Setup.exe on Linux (needs: .NET 8 SDK, Node.js 18+/npm, NSIS 3 "makensis").
#
# Optional inputs (never committed to the repository):
#   installer/keys/publickey.pem       Smart License Manager Pro PUBLIC key (SBH-001); embedded into the API at build time.
#                                      NEVER place the private signing key anywhere in this tree.
#   installer/redist/vc_redist.x64.exe Microsoft Visual C++ 2015-2022 x64 redistributable; installed silently when missing.
#
# Usage: installer/build-installer.sh            (output: artifacts/SmartBusinessHubWebPro-Setup.exe)
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${OUT:-$ROOT/artifacts}"
STAGE="$OUT/stage"
CACHE="$OUT/cache"
VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$ROOT/backend/Directory.Build.props")"
PG_PKG_VERSION="${PG_PKG_VERSION:-17.12.0-beta.19}"   # npm @embedded-postgres/windows-x64 (PostgreSQL 17.x official Windows build)
PGMAJOR="${PG_PKG_VERSION%%.*}"

echo "== Smart Business Hub Web Pro $VERSION: installer build"
command -v makensis >/dev/null || { echo "ERROR: makensis (NSIS 3) is not installed."; exit 1; }
rm -rf "$STAGE"; mkdir -p "$STAGE"/{app,manager,pgsql,docs} "$CACHE"

echo "== 1/5 Frontend"
( cd "$ROOT/frontend" && npm ci --no-audit --no-fund && npm run build )
rm -rf "$ROOT/backend/src/SmartBusinessHub.Api/wwwroot"
cp -r "$ROOT/frontend/dist" "$ROOT/backend/src/SmartBusinessHub.Api/wwwroot"

echo "== 2/5 Web server (self-contained win-x64)"
KEYARG=()
if [[ -f "$ROOT/installer/keys/publickey.pem" ]]; then
  if grep -q "PRIVATE KEY" "$ROOT/installer/keys/publickey.pem"; then echo "ERROR: installer/keys/publickey.pem contains a PRIVATE key. Refusing to build."; exit 1; fi
  KEYARG=(-p:SlmPublicKeyPath="$ROOT/installer/keys/publickey.pem")
  echo "   embedding license PUBLIC key from installer/keys/publickey.pem"
else
  echo "   WARNING: installer/keys/publickey.pem not found: the installed server will report 'public key missing' and block transactions until a build with the key is installed."
fi
dotnet publish "$ROOT/backend/src/SmartBusinessHub.Api" -c Release -r win-x64 --self-contained true "${KEYARG[@]}" -o "$STAGE/app"
rm -f "$STAGE/app/"*.pdb "$STAGE/app/appsettings.Development.json"

echo "== 3/5 Server Manager (self-contained win-x64)"
dotnet publish "$ROOT/backend/src/SmartBusinessHub.Manager" -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o "$STAGE/manager"
rm -f "$STAGE/manager/"*.pdb

echo "== 4/5 PostgreSQL $PG_PKG_VERSION (Windows x64 binaries)"
TGZ="$CACHE/embedded-postgres-windows-x64-$PG_PKG_VERSION.tgz"
if [[ ! -f "$TGZ" ]]; then
  ( cd "$CACHE" && npm pack "@embedded-postgres/windows-x64@$PG_PKG_VERSION" --silent >/dev/null && mv embedded-postgres-windows-x64-*.tgz "$TGZ" )
fi
rm -rf "$CACHE/pg" && mkdir -p "$CACHE/pg" && tar -xzf "$TGZ" -C "$CACHE/pg"
cp -r "$CACHE/pg/package/native/"{bin,lib,share} "$STAGE/pgsql/"
rm -f "$STAGE/pgsql/bin/"wx*.dll   # pgAdmin GUI libraries, not used by the server binaries

echo "== 5/5 Documentation and installer"
cp "$ROOT/docs/"*.md "$STAGE/docs/"
cp "$ROOT/installer/LICENSE-NOTICES.txt" "$STAGE/docs/"
NSIS_DEFS=(-DVERSION="$VERSION" -DSTAGE="$STAGE" -DOUTFILE="$OUT/SmartBusinessHubWebPro-Setup.exe" -DPGMAJOR="$PGMAJOR")
if [[ -f "$ROOT/installer/redist/vc_redist.x64.exe" ]]; then
  NSIS_DEFS+=(-DVCREDIST="$ROOT/installer/redist/vc_redist.x64.exe")
  echo "   bundling Microsoft Visual C++ redistributable"
else
  echo "   NOTE: installer/redist/vc_redist.x64.exe not found: setup will ask the user to install the Visual C++ runtime if it is missing."
fi
makensis -V3 "${NSIS_DEFS[@]}" "$ROOT/installer/SmartBusinessHubWebPro.nsi"
( cd "$OUT" && sha256sum SmartBusinessHubWebPro-Setup.exe > SmartBusinessHubWebPro-Setup.exe.sha256 )
ls -l "$OUT/SmartBusinessHubWebPro-Setup.exe"
cat "$OUT/SmartBusinessHubWebPro-Setup.exe.sha256"
