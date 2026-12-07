#!/usr/bin/env bash
# End-to-end browser test of 1.1.0 (Smart PDF menu import, bulk images, cafeteria POS, licensing) against a real server
# and a scratch PostgreSQL database. Test data only: it never touches a production database.
# Needs: PostgreSQL test role sbh_test (as for the backend tests), Chromium/Playwright, the SLM source (for the test license).
set -euo pipefail
ROOT=$(cd "$(dirname "$0")/.." && pwd)
WORK=${E2E_WORK:-/var/tmp/sbh-e2e}
SLM=${SLM_SOURCE:-/home/user/smart-license-manager-pro}
PORT=${E2E_PORT:-5191}
DB=sbh_e2e
export ASPNETCORE_ENVIRONMENT=Development ConnectionStrings__Main="Host=127.0.0.1;Port=5432;Database=$DB;Username=sbh_test;Password=sbh_test_pw"
export Storage__DataRoot="$WORK/data" Licensing__PublicKeyPath="$WORK/publickey.pem" Server__Port=$PORT ASPNETCORE_URLS="http://127.0.0.1:$PORT"
start() { (cd "$WORK/app" && ./SmartBusinessHub.Api > "$WORK/server.log" 2>&1 &) ; for i in $(seq 1 60); do curl -sf "http://127.0.0.1:$PORT/api/health" >/dev/null && return 0; sleep 1; done; cat "$WORK/server.log"; exit 1; }
stop() { pkill -f "^./SmartBusinessHub.Api" || true; sleep 1; }
REUSE=${E2E_REUSE:-0}   # 1 = keep the built app, Installation ID and test license from the last run (fresh database)
if [[ "$REUSE" == 1 && -f "$WORK/publickey.pem" ]]; then
  find "$WORK/data" -mindepth 1 -maxdepth 1 ! -name license -exec rm -rf {} +
else
  REUSE=0; rm -rf "$WORK"; mkdir -p "$WORK/data"
fi
PGPASSWORD=sbh_test_pw psql -h 127.0.0.1 -U sbh_test -d postgres -qc "DROP DATABASE IF EXISTS $DB WITH (FORCE)" -c "CREATE DATABASE $DB"
[[ "$REUSE" == 1 && "${E2E_REBUILD_UI:-0}" == 1 ]] && (cd "$ROOT/frontend" && npm run build >/dev/null && cp -r dist/. "$WORK/app/wwwroot/")
if [[ "$REUSE" == 0 ]]; then
(cd "$ROOT/frontend" && npm run build >/dev/null)
rm -rf "$ROOT/backend/src/SmartBusinessHub.Api/wwwroot" && cp -r "$ROOT/frontend/dist" "$ROOT/backend/src/SmartBusinessHub.Api/wwwroot"
dotnet build "$ROOT/backend/src/SmartBusinessHub.Api" -c Release -o "$WORK/app" -v q >/dev/null
cp -r "$ROOT/frontend/dist/." "$WORK/app/wwwroot/"


fi

# 1) Fresh server: read its Installation ID, then issue a test license for it with SLM's own signing code (throw-away key).
if [[ "$REUSE" == 0 ]]; then
start
INSTALL=$(curl -sf "http://127.0.0.1:$PORT/api/license/public" | python3 -c 'import sys,json; print(json.load(sys.stdin)["installationId"])')
echo "Installation ID: $INSTALL"
stop
(cd "$ROOT/tools/slm-fixture-generator" && dotnet run -c Release -p:SlmSource="$SLM" -- "$WORK/slm" "$INSTALL" >/dev/null)
cp "$WORK/slm/publickey.pem" "$WORK/publickey.pem"
fi
start

# 2) Browser tests
E2E_BASE="http://127.0.0.1:$PORT" E2E_WORK="$WORK" E2E_SHOTS="${E2E_SHOTS:-$ROOT/docs/manuals/screenshots}" node "$ROOT/e2e/e2e.cjs" && RC=0 || RC=$?
stop
exit $RC
