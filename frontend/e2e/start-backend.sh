#!/usr/bin/env bash
# Started by playwright.config.ts (webServer). Recreates the dedicated musicweb_e2e database and media
# folder, lets the backend migrate it and seed the admin (`seed-admin`), inserts the catalog rows from
# seed.sql, then runs the API on port 5080 with its output in e2e/.logs/backend.log.
set -euo pipefail
# ROOT is frontend/ (where e2e/ lives); REPO is the repository root that holds the backend and compose file.
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
REPO="$(cd "$ROOT/.." && pwd)"
COMPOSE=(docker compose -f "$REPO/docker-compose.yml")
LOG="$ROOT/e2e/.logs/backend.log"
DB="${E2E_DB_NAME:-musicweb_e2e}"

mkdir -p "$ROOT/e2e/.logs"
: > "$LOG"
rm -rf "$ROOT/e2e/.media"
mkdir -p "$ROOT/e2e/.media"

"${COMPOSE[@]}" up -d --wait db >> "$LOG" 2>&1
psql() { "${COMPOSE[@]}" exec -T db psql -v ON_ERROR_STOP=1 -q -U musicweb "$@"; }
psql -d postgres -c "DROP DATABASE IF EXISTS $DB WITH (FORCE);" -c "CREATE DATABASE $DB;" >> "$LOG" 2>&1

cd "$REPO"
dotnet build backend/MusicWeb.Api -v quiet -nologo >> "$LOG" 2>&1
dotnet run --project backend/MusicWeb.Api --no-build -- seed-admin >> "$LOG" 2>&1
psql -d "$DB" < "$ROOT/e2e/seed.sql" >> "$LOG" 2>&1
exec dotnet run --project backend/MusicWeb.Api --no-build >> "$LOG" 2>&1
