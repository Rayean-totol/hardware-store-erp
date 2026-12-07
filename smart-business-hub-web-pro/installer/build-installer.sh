#!/usr/bin/env bash
# Builds SmartBusinessHubWebPro-<version>-Setup.exe on Linux (needs: .NET 8 SDK, Node.js 18+/npm, NSIS 3 "makensis").
#
# License verification key (PUBLIC key only; the private signing key never enters this tree or the installer):
#   installer/vendor-publickey.pem     the software owner's Smart License Manager Pro PUBLIC key for SBH-001 (committed);
#                                      embedded into the API at build time.
#   installer/keys/publickey.pem       optional override (not committed), e.g. a test key for a test build.
# Optional inputs (never committed to the repository):
#   installer/redist/vc_redist.x64.exe Microsoft Visual C++ 2015-2022 x64 redistributable; installed silently when missing.
#
# Usage: installer/build-installer.sh            (output: artifacts/SmartBusinessHubWebPro-<version>-Setup.exe)
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${OUT:-$ROOT/artifacts}"
STAGE="$OUT/stage"
CACHE="$OUT/cache"
VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$ROOT/backend/Directory.Build.props")"
EXE="SmartBusinessHubWebPro-$VERSION-Setup.exe"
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
KEYFILE="$ROOT/installer/keys/publickey.pem"
[[ -f "$KEYFILE" ]] || KEYFILE="$ROOT/installer/vendor-publickey.pem"
if [[ -f "$KEYFILE" ]]; then
  if grep -q "PRIVATE KEY" "$KEYFILE"; then echo "ERROR: $KEYFILE contains a PRIVATE key. Refusing to build."; exit 1; fi
  if ! openssl pkey -pubin -in "$KEYFILE" -noout -text 2>/dev/null | grep -q "P-256"; then echo "ERROR: $KEYFILE is not a P-256 public key."; exit 1; fi
  KEYID="$(openssl pkey -pubin -in "$KEYFILE" -outform DER | sha256sum | cut -c1-16 | tr a-f A-F)"
  KEYARG=(-p:SlmPublicKeyPath="$KEYFILE")
  echo "   embedding license PUBLIC key ${KEYFILE#$ROOT/} (SLM key ID $KEYID)"
else
  echo "   WARNING: no license public key: the installed server will report 'public key missing' and block transactions."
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
  ( cd "$CACHE" && npm pack "@embedded-postgres/windows-x64@$PG_PKG_VERSION" --silent >/dev/null )
  [[ -f "$TGZ" ]] || { echo "ERROR: npm pack did not produce $TGZ" >&2; exit 1; }
fi
rm -rf "$CACHE/pg" && mkdir -p "$CACHE/pg" && tar -xzf "$TGZ" -C "$CACHE/pg"
cp -r "$CACHE/pg/package/native/"{bin,lib,share} "$STAGE/pgsql/"
rm -f "$STAGE/pgsql/bin/"wx*.dll   # pgAdmin GUI libraries, not used by the server binaries

echo "== 5/5 Documentation and installer"
cp "$ROOT/docs/"*.md "$STAGE/docs/"
cp "$ROOT/installer/LICENSE-NOTICES.txt" "$STAGE/docs/"
NSIS_DEFS=(-DVERSION="$VERSION" -DSTAGE="$STAGE" -DOUTFILE="$OUT/$EXE" -DPGMAJOR="$PGMAJOR")
if [[ -f "$ROOT/installer/redist/vc_redist.x64.exe" ]]; then
  NSIS_DEFS+=(-DVCREDIST="$ROOT/installer/redist/vc_redist.x64.exe")
  echo "   bundling Microsoft Visual C++ redistributable"
else
  echo "   NOTE: installer/redist/vc_redist.x64.exe not found: setup will ask the user to install the Visual C++ runtime if it is missing."
fi
makensis -V3 "${NSIS_DEFS[@]}" "$ROOT/installer/SmartBusinessHubWebPro.nsi"
( cd "$OUT" && sha256sum "$EXE" > "$EXE.sha256" )
ls -l "$OUT/$EXE"
cat "$OUT/$EXE.sha256"
