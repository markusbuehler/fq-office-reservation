#!/usr/bin/env bash
# Builds the app, starts it with in-memory storage and checks the HTTP contract.
set -euo pipefail

cd "$(dirname "$0")/.."
port=${SMOKE_TEST_PORT:-8080}
base="http://127.0.0.1:$port"
out=bin/smoke-publish

dotnet publish FqOfficeReservation.csproj -c Release -o "$out" --configfile NuGet.Config

log=$(mktemp)
ASPNETCORE_ENVIRONMENT=Development Storage__Provider=InMemory Auth__DevLogin=false \
  ASPNETCORE_URLS="http://127.0.0.1:$port" \
  dotnet "$out/FqOfficeReservation.dll" --contentRoot "$out" >"$log" 2>&1 &
pid=$!
trap 'kill $pid 2>/dev/null || true; rm -f "$log"' EXIT

for _ in $(seq 1 60); do
  curl -sf "$base/health" >/dev/null && break
  sleep 0.5
done

fail() { echo "FAIL: $*" >&2; cat "$log" >&2; exit 1; }
status() { curl -s -o /dev/null -w '%{http_code}' "$@"; }

[[ "$(curl -s "$base/health")" == "OK" ]] || fail "/health"
curl -s "$base/" | grep -q '<div id="root">' || fail "/ liefert nicht die React-App"
curl -s "$base/checkin?src=qr" | grep -q '<div id="root">' || fail "/checkin (SPA-Fallback)"
[[ "$(status "$base/manifest.webmanifest")" == 200 ]] || fail "PWA-Manifest"
[[ "$(status "$base/sw.js")" == 200 ]] || fail "Service Worker"
[[ "$(status "$base/api/config")" == 200 ]] || fail "/api/config"
[[ "$(status "$base/api/me")" == 401 ]] || fail "/api/me ohne Login muss 401 sein"
[[ "$(status "$base/api/day")" == 401 ]] || fail "/api/day ohne Login muss 401 sein"
[[ "$(status "$base/api/admin/users")" == 401 ]] || fail "Admin-API ohne Login muss 401 sein"
[[ "$(status "$base/api/does-not-exist")" == 404 ]] || fail "Unbekannte API muss 404 sein"
[[ "$(status -X POST -H 'Content-Type: application/json' -d '{}' "$base/api/auth/guest")" == 400 ]] || fail "POST ohne CSRF-Header muss 400 sein"
[[ "$(status -X POST -H 'Content-Type: application/json' -H 'X-CSRF: 1' -d '{"email":"a@b.ch","name":"Test"}' "$base/api/auth/dev")" == 404 ]] || fail "Dev-Login muss deaktiviert sein"
[[ "$(status -X POST -H 'Content-Type: application/json' -H 'X-CSRF: 1' -d '{"email":"gast@example.ch","name":"Gast Test"}' "$base/api/auth/guest")" == 200 ]] || fail "Gast-Link anfordern"

echo "Smoke test passed."
