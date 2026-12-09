#!/usr/bin/env bash
# One-command local development start (P1-4 of the 8 December 2026 code architecture review).
#
#   tools/dev.sh            # prepare .env, start SQL Server, enable RCSI on the dev database, start API + web
#   tools/dev.sh --down     # stop the containers (the database volume is kept)
#
# What it does, in order:
#   1. .env: created from .env.example when missing; a random SA password replaces the placeholder; missing local
#      cursor signing keys and the synthetic Product issuer ids are generated with random values. Existing values are
#      never overwritten. .env is git-ignored; nothing generated here is committed.
#   2. docker compose up sqlserver, wait until healthy.
#   3. ONLY on this local compose SQL Server: create the GoymenErp database if missing and switch
#      READ_COMMITTED_SNAPSHOT on (the API refuses to start without it; ARCHITECTURE.md §6).
#   4. docker compose up api + web (with infra/docker-compose.dev.yml), wait for /health/live.
# The API code is unchanged: Production never reads these keys from here and stays fail-closed without them.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
# GOYMEN_DEV_ENV_FILE points the script at another local env file (for example a throw-away one for a trial run).
ENV_FILE="${GOYMEN_DEV_ENV_FILE:-$ROOT/.env}"
EXAMPLE_FILE="$ROOT/.env.example"
DATABASE="GoymenErp"
API_HEALTH_URL="http://localhost:5080/health/live"
WEB_URL="http://localhost:5173"
COMPOSE=(docker compose --env-file "$ENV_FILE" -f "$ROOT/infra/docker-compose.yml" -f "$ROOT/infra/docker-compose.dev.yml")

fail() { echo "dev.sh: $*" >&2; exit 1; }
info() { echo "==> $*"; }

command -v docker >/dev/null 2>&1 || fail "docker bulunamadı."
docker compose version >/dev/null 2>&1 || fail "docker compose (v2) bulunamadı."
docker info >/dev/null 2>&1 || fail "Docker daemon çalışmıyor."

if [[ "${1:-}" == "--down" ]]; then
  [[ -f "$ENV_FILE" ]] || fail ".env yok; durdurulacak bir şey yok."
  # Base file only: stopping must work even when the dev keys are missing from .env.
  docker compose --env-file "$ENV_FILE" -f "$ROOT/infra/docker-compose.yml" down
  exit 0
fi
command -v curl >/dev/null 2>&1 || fail "curl bulunamadı (sağlık kontrolü için gerekli)."
[[ $# -eq 0 ]] || fail "bilinmeyen argüman: $1 (kullanım: tools/dev.sh [--down])"

random_base64() { head -c 32 /dev/urandom | base64 | tr -d '\n'; }
random_uuid() {
  local hex
  hex="$(head -c 16 /dev/urandom | od -An -tx1 | tr -d ' \n')"
  # RFC 4122 version 4, variant 10xx.
  printf '%s-%s-4%s-%x%s-%s' "${hex:0:8}" "${hex:8:4}" "${hex:13:3}" \
    $(( (16#${hex:16:1} & 0x3) | 0x8 )) "${hex:17:3}" "${hex:20:12}"
}
random_password() { printf 'Dev-%s-9a' "$(head -c 24 /dev/urandom | base64 | tr -dc 'A-Za-z0-9' | head -c 28)"; }

env_value() { grep -E "^$1=" "$ENV_FILE" | tail -n 1 | cut -d= -f2- || true; }
set_env_value() {
  local key="$1" value="$2" temp
  temp="$(mktemp "$ENV_FILE.XXXXXX")"
  grep -v -E "^$key=" "$ENV_FILE" > "$temp" || true
  printf '%s=%s\n' "$key" "$value" >> "$temp"
  mv "$temp" "$ENV_FILE"
}
ensure_env_value() {
  local key="$1" generator="$2" current
  current="$(env_value "$key")"
  if [[ -z "$current" || "$current" == CHANGE_ME* ]]; then
    set_env_value "$key" "$("$generator")"
    info ".env: $key üretildi"
  fi
}

info ".env kontrolü"
if [[ ! -f "$ENV_FILE" ]]; then
  [[ -f "$EXAMPLE_FILE" ]] || fail ".env.example bulunamadı."
  cp "$EXAMPLE_FILE" "$ENV_FILE"
  chmod 600 "$ENV_FILE"
  info ".env, .env.example'dan oluşturuldu"
fi
ensure_env_value MSSQL_SA_PASSWORD random_password
ensure_env_value Inventory__StockPositionCursorSigningKeyBase64 random_base64
ensure_env_value Counterparty__CursorSigningKey random_base64
ensure_env_value ProductRuntime__CursorSigningKeyBase64 random_base64
ensure_env_value ProductRuntime__IssuerLocalUserId random_uuid
ensure_env_value ProductRuntime__IssuerExternalIdentityId random_uuid

info "SQL Server başlatılıyor"
"${COMPOSE[@]}" up -d --wait sqlserver

info "Yalnız yerel geliştirme veritabanı: $DATABASE oluşturma ve READ_COMMITTED_SNAPSHOT ON"
# The password is read inside the container from its own environment (SQLCMDPASSWORD), never from a command line.
"${COMPOSE[@]}" exec -T sqlserver bash -c 'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -Q "
IF DB_ID(N'"'"'$0'"'"') IS NULL CREATE DATABASE [$0];
IF (SELECT is_read_committed_snapshot_on FROM sys.databases WHERE name = N'"'"'$0'"'"') = 0
  ALTER DATABASE [$0] SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE;
SELECT name, is_read_committed_snapshot_on FROM sys.databases WHERE name = N'"'"'$0'"'"';"' "$DATABASE"

info "API ve web başlatılıyor"
"${COMPOSE[@]}" up -d --build api web

info "API sağlık kontrolü: $API_HEALTH_URL"
for _ in $(seq 1 90); do
  if curl -fsS "$API_HEALTH_URL" >/dev/null 2>&1; then
    info "Hazır. Web: $WEB_URL · API: http://localhost:5080"
    exit 0
  fi
  sleep 2
done
"${COMPOSE[@]}" logs --tail 50 api >&2 || true
fail "API 180 saniyede sağlıklı olmadı; yukarıdaki API günlüğüne bakın."
