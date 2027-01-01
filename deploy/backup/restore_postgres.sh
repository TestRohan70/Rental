#!/usr/bin/env bash
# Prmisus360 — Verified PostgreSQL 17 Backup Decryption, Restoration & Integrity Report Script
# Safety rules enforced in code:
#   - Verifies encrypted SHA-256 checksum BEFORE decrypting.
#   - Decrypts strictly inside a locked (chmod 700) temporary directory removed on exit.
#   - NEVER runs pg_restore --clean against any database.
#   - Refuses restoring into protected primary/production database names (prmisus360 / Premisus306 / postgres).
#   - Requires target public schema to contain 0 base tables (fresh database).
#   - Restores public schema and outputs a structured Restore Verification Report.

set -Eeuo pipefail
umask 077

BACKUP_FILE=""
CHECKSUM_FILE=""
MANIFEST_FILE=""
TARGET_DB=""
TARGET_HOST="${PGHOST:-127.0.0.1}"
TARGET_PORT="${PGPORT:-5432}"
TARGET_USER="${PGUSER:-}"
TARGET_SSLMODE="${PGSSLMODE:-prefer}"
TARGET_MODE="host"
POSTGRES_CONTAINER=""
ENCRYPTION_TOOL=""
KEY_FILE=""
PASSPHRASE_FILE=""
PG_PASSWORD_FILE="${PGPASSWORD_FILE:-}"
REPORT_FILE=""
CREATE_TARGET_DB="false"
NO_ACL="true"
TEMP_DIR=""

usage() {
  cat <<'EOF'
Usage:
  restore_postgres.sh \
    --backup-file /path/to/backup.dump.age \
    --target-db prmisus360_restore_verify \
    [--mode host|docker] [--container prmisus360-postgres-1] \
    [--host 127.0.0.1] [--port 5432] [--user premisus_app] \
    [--pg-password-file /etc/prmisus360/pgpassfile] \
    [--encryption age|gpg|openssl] \
    [--key-file /path/to/age-identity.key] [--passphrase-file /path/to/passphrase] \
    [--checksum-file /path/to/backup.sha256] [--manifest-file /path/to/backup.manifest.json] \
    [--create-target-db] [--preserve-acl] \
    [--report-file /tmp/restore-verification-report.md]
EOF
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    --backup-file) BACKUP_FILE="${2:-}"; shift 2 ;;
    --checksum-file) CHECKSUM_FILE="${2:-}"; shift 2 ;;
    --manifest-file) MANIFEST_FILE="${2:-}"; shift 2 ;;
    --target-db) TARGET_DB="${2:-}"; shift 2 ;;
    --mode) TARGET_MODE="${2:-}"; shift 2 ;;
    --container) POSTGRES_CONTAINER="${2:-}"; shift 2 ;;
    --host) TARGET_HOST="${2:-}"; shift 2 ;;
    --port) TARGET_PORT="${2:-}"; shift 2 ;;
    --user) TARGET_USER="${2:-}"; shift 2 ;;
    --pg-password-file) PG_PASSWORD_FILE="${2:-}"; shift 2 ;;
    --encryption) ENCRYPTION_TOOL="${2:-}"; shift 2 ;;
    --key-file) KEY_FILE="${2:-}"; shift 2 ;;
    --passphrase-file) PASSPHRASE_FILE="${2:-}"; shift 2 ;;
    --report-file) REPORT_FILE="${2:-}"; shift 2 ;;
    --create-target-db) CREATE_TARGET_DB="true"; shift ;;
    --preserve-acl) NO_ACL="false"; shift ;;
    -h|--help) usage; exit 0 ;;
    *) echo "ERROR: Unknown option: $1" >&2; usage >&2; exit 2 ;;
  esac
done

cleanup() {
  if [[ -n "$TEMP_DIR" && -d "$TEMP_DIR" ]]; then
    rm -rf "$TEMP_DIR"
  fi
}
trap cleanup EXIT

if [[ -z "$BACKUP_FILE" || -z "$TARGET_DB" ]]; then
  echo "ERROR: --backup-file and --target-db are required." >&2
  usage >&2
  exit 2
fi

if [[ ! -r "$BACKUP_FILE" ]]; then
  echo "ERROR: Backup file is missing or unreadable: $BACKUP_FILE" >&2
  exit 2
fi

# Hard safety guard: never overwrite original/protected database names
case "${TARGET_DB,,}" in
  postgres|template0|template1|prmisus360|premisus306)
    echo "ERROR: Refusing restore into protected/original database '${TARGET_DB}'. Restore into a fresh target database first." >&2
    exit 10
    ;;
esac

if ! [[ "$TARGET_DB" =~ ^[A-Za-z0-9_]+$ ]]; then
  echo "ERROR: Unsafe target database name '${TARGET_DB}'. Use alphanumeric and underscore characters only." >&2
  exit 2
fi

if [[ -z "$CHECKSUM_FILE" && -f "${BACKUP_FILE}.sha256" ]]; then
  CHECKSUM_FILE="${BACKUP_FILE}.sha256"
fi
if [[ -z "$MANIFEST_FILE" && -f "${BACKUP_FILE}.manifest.json" ]]; then
  MANIFEST_FILE="${BACKUP_FILE}.manifest.json"
fi

if [[ -z "$ENCRYPTION_TOOL" ]]; then
  case "$BACKUP_FILE" in
    *.age) ENCRYPTION_TOOL="age" ;;
    *.gpg) ENCRYPTION_TOOL="gpg" ;;
    *.enc) ENCRYPTION_TOOL="openssl" ;;
    *) echo "ERROR: Cannot infer encryption tool from filename; specify --encryption age|gpg|openssl." >&2; exit 2 ;;
  esac
fi

if [[ -z "$REPORT_FILE" ]]; then
  REPORT_FILE="$(dirname "$BACKUP_FILE")/restore_verification_${TARGET_DB}_$(date -u +%Y%m%dT%H%M%SZ).md"
fi

command -v sha256sum >/dev/null 2>&1 || { echo "ERROR: sha256sum not found." >&2; exit 3; }
command -v "$ENCRYPTION_TOOL" >/dev/null 2>&1 || { echo "ERROR: $ENCRYPTION_TOOL not found." >&2; exit 3; }

if [[ "$TARGET_MODE" == "host" && -n "$PG_PASSWORD_FILE" ]]; then
  if [[ ! -r "$PG_PASSWORD_FILE" ]]; then
    echo "ERROR: PG password file unreadable: $PG_PASSWORD_FILE" >&2
    exit 2
  fi
  export PGPASSWORD
  PGPASSWORD="$(<"$PG_PASSWORD_FILE")"
fi

# 1. Verify encrypted archive SHA-256 BEFORE decryption
if [[ -n "$CHECKSUM_FILE" && -r "$CHECKSUM_FILE" ]]; then
  echo "[1/5] Verifying encrypted backup SHA-256 checksum..."
  EXPECTED_HASH="$(awk '{print $1}' "$CHECKSUM_FILE")"
  ACTUAL_HASH="$(sha256sum "$BACKUP_FILE" | awk '{print $1}')"
  if [[ "$EXPECTED_HASH" != "$ACTUAL_HASH" ]]; then
    echo "ERROR: Encrypted archive SHA-256 mismatch! Expected=$EXPECTED_HASH Actual=$ACTUAL_HASH" >&2
    exit 4
  fi
else
  echo "ERROR: Checksum file missing or unreadable (.sha256 required before restore)." >&2
  exit 4
fi

# 2. Decrypt into locked temporary directory
TEMP_DIR="$(mktemp -d "${TMPDIR:-/tmp}/prmisus_pg_restore.XXXXXX")"
chmod 700 "$TEMP_DIR"
DECRYPTED_DUMP="${TEMP_DIR}/restored.dump"

echo "[2/5] Decrypting backup into protected temporary directory using ${ENCRYPTION_TOOL}..."
case "$ENCRYPTION_TOOL" in
  age)
    if [[ -z "$KEY_FILE" || ! -r "$KEY_FILE" ]]; then
      echo "ERROR: --key-file (age private identity) is required for age decryption." >&2
      exit 2
    fi
    age --decrypt -i "$KEY_FILE" -o "$DECRYPTED_DUMP" "$BACKUP_FILE"
    ;;
  gpg)
    if [[ -n "$PASSPHRASE_FILE" ]]; then
      if [[ ! -r "$PASSPHRASE_FILE" ]]; then
        echo "ERROR: --passphrase-file is unreadable." >&2
        exit 2
      fi
      gpg --batch --yes --pinentry-mode loopback --passphrase-file "$PASSPHRASE_FILE" --output "$DECRYPTED_DUMP" --decrypt "$BACKUP_FILE"
    else
      gpg --batch --yes --output "$DECRYPTED_DUMP" --decrypt "$BACKUP_FILE"
    fi
    ;;
  openssl)
    if [[ -z "$PASSPHRASE_FILE" || ! -r "$PASSPHRASE_FILE" ]]; then
      echo "ERROR: --passphrase-file is required for openssl decryption." >&2
      exit 2
    fi
    openssl enc -d -aes-256-cbc -pbkdf2 -iter 600000 -pass "file:${PASSPHRASE_FILE}" -in "$BACKUP_FILE" -out "$DECRYPTED_DUMP"
    ;;
  *)
    echo "ERROR: Unsupported encryption tool: $ENCRYPTION_TOOL" >&2
    exit 2
    ;;
esac

chmod 600 "$DECRYPTED_DUMP"
DECRYPTED_SHA256="$(sha256sum "$DECRYPTED_DUMP" | awk '{print $1}')"

if [[ -n "$MANIFEST_FILE" && -r "$MANIFEST_FILE" ]]; then
  MANIFEST_PLAINTEXT_HASH="$(sed -n 's/.*"plaintextDumpSha256"[[:space:]]*:[[:space:]]*"\([0-9a-fA-F]*\)".*/\1/p' "$MANIFEST_FILE" | head -n 1)"
  if [[ -n "$MANIFEST_PLAINTEXT_HASH" && "$MANIFEST_PLAINTEXT_HASH" != "$DECRYPTED_SHA256" ]]; then
    echo "ERROR: Decrypted dump SHA-256 does not match manifest plaintextDumpSha256!" >&2
    exit 4
  fi
fi

run_psql_stdin() {
  local db="$1"
  if [[ "$TARGET_MODE" == "docker" ]]; then
    docker exec -i "$POSTGRES_CONTAINER" sh -c '
      if [ -n "${POSTGRES_PASSWORD:-}" ]; then export PGPASSWORD="$POSTGRES_PASSWORD"; fi
      psql -U "'"$TARGET_USER"'" -d "'"$db"'" -v ON_ERROR_STOP=1 -t -A
    '
  else
    PGHOST="$TARGET_HOST" PGPORT="$TARGET_PORT" PGUSER="$TARGET_USER" PGSSLMODE="$TARGET_SSLMODE" \
      psql -d "$db" -v ON_ERROR_STOP=1 -t -A
  fi
}

if [[ "$TARGET_MODE" == "docker" ]]; then
  if [[ -z "$POSTGRES_CONTAINER" ]]; then
    echo "ERROR: --container is required when --mode docker." >&2
    exit 2
  fi
  if [[ -z "$TARGET_USER" ]]; then
    TARGET_USER="$(docker exec "$POSTGRES_CONTAINER" sh -c 'printf "%s" "$POSTGRES_USER"')"
  fi
  docker exec -i "$POSTGRES_CONTAINER" pg_restore --list < "$DECRYPTED_DUMP" >/dev/null
else
  command -v psql >/dev/null 2>&1 || { echo "ERROR: psql not found." >&2; exit 3; }
  command -v pg_restore >/dev/null 2>&1 || { echo "ERROR: pg_restore not found." >&2; exit 3; }
  if [[ -z "$TARGET_USER" ]]; then
    echo "ERROR: --user is required when --mode host." >&2
    exit 2
  fi
  pg_restore --list "$DECRYPTED_DUMP" >/dev/null
fi

# 3. Ensure fresh target database exists and public schema is empty (NO --clean!)
echo "[3/5] Checking target database '${TARGET_DB}' freshness..."
DB_EXISTS="$(printf "SELECT 1 FROM pg_database WHERE datname='%s';\n" "$TARGET_DB" | run_psql_stdin postgres)"
if [[ "$DB_EXISTS" != "1" ]]; then
  if [[ "$CREATE_TARGET_DB" == "true" ]]; then
    printf 'CREATE DATABASE "%s" OWNER "%s";\n' "$TARGET_DB" "$TARGET_USER" | run_psql_stdin postgres >/dev/null
  else
    echo "ERROR: Target database '${TARGET_DB}' does not exist. Create it or pass --create-target-db." >&2
    exit 5
  fi
fi

EXISTING_TABLES="$(printf '%s\n' "SELECT count(*) FROM information_schema.tables WHERE table_schema='public' AND table_type='BASE TABLE';" | run_psql_stdin "$TARGET_DB")"
if [[ "$EXISTING_TABLES" -ne 0 ]]; then
  echo "ERROR: Target database '${TARGET_DB}' already contains ${EXISTING_TABLES} table(s) in schema 'public'. Refusing overwrite; provision a fresh empty database instead of using --clean." >&2
  exit 5
fi

# 4. Restore public schema cleanly without --clean
echo "[4/5] Restoring schema 'public' into fresh target database '${TARGET_DB}'..."
RESTORE_FLAGS=(--schema=public --no-owner --exit-on-error)
if [[ "$NO_ACL" == "true" ]]; then
  RESTORE_FLAGS+=(--no-privileges)
fi

if [[ "$TARGET_MODE" == "docker" ]]; then
  docker exec -i "$POSTGRES_CONTAINER" sh -c '
    if [ -n "${POSTGRES_PASSWORD:-}" ]; then export PGPASSWORD="$POSTGRES_PASSWORD"; fi
    pg_restore -U "'"$TARGET_USER"'" -d "'"$TARGET_DB"'" '"${RESTORE_FLAGS[*]}"'
  ' < "$DECRYPTED_DUMP"
else
  PGHOST="$TARGET_HOST" PGPORT="$TARGET_PORT" PGUSER="$TARGET_USER" PGSSLMODE="$TARGET_SSLMODE" \
    pg_restore -d "$TARGET_DB" "${RESTORE_FLAGS[@]}" "$DECRYPTED_DUMP"
fi

# 5. Collect verification metrics & write Restore Verification Report
echo "[5/5] Running post-restore schema, sequence, foreign-key, and data verification..."
PG_VERSION="$(printf '%s\n' "SHOW server_version;" | run_psql_stdin "$TARGET_DB")"
TABLE_COUNT="$(printf '%s\n' "SELECT count(*) FROM information_schema.tables WHERE table_schema='public' AND table_type='BASE TABLE';" | run_psql_stdin "$TARGET_DB")"
SEQ_COUNT="$(printf '%s\n' "SELECT count(*) FROM pg_sequences WHERE schemaname='public';" | run_psql_stdin "$TARGET_DB")"
FK_COUNT="$(printf '%s\n' "SELECT count(*) FROM information_schema.table_constraints WHERE constraint_schema='public' AND constraint_type='FOREIGN KEY';" | run_psql_stdin "$TARGET_DB")"
PK_COUNT="$(printf '%s\n' "SELECT count(*) FROM information_schema.table_constraints WHERE constraint_schema='public' AND constraint_type='PRIMARY KEY';" | run_psql_stdin "$TARGET_DB")"
INDEX_COUNT="$(printf '%s\n' "SELECT count(*) FROM pg_indexes WHERE schemaname='public';" | run_psql_stdin "$TARGET_DB")"

EXACT_TABLE_SUMMARY="$(run_psql_stdin "$TARGET_DB" <<'SQL'
CREATE TEMP TABLE _rc(tbl text, cnt bigint);
DO $$
DECLARE r record; c bigint;
BEGIN
  FOR r IN SELECT tablename FROM pg_tables WHERE schemaname='public' ORDER BY tablename LOOP
    EXECUTE format('SELECT count(*) FROM public.%I', r.tablename) INTO c;
    INSERT INTO _rc VALUES (r.tablename, c);
  END LOOP;
END $$;
SELECT tbl || '|' || cnt FROM _rc ORDER BY tbl;
SQL
)"

SEQ_SUMMARY="$(printf '%s\n' "SELECT sequencename || '|' || COALESCE(last_value::text, 'NULL') FROM pg_sequences WHERE schemaname='public' ORDER BY sequencename;" | run_psql_stdin "$TARGET_DB")"
FK_VALIDATION="$(printf '%s\n' "SELECT count(*) FROM pg_constraint con JOIN pg_namespace n ON n.oid=con.connamespace WHERE n.nspname='public' AND con.contype='f' AND NOT con.convalidated;" | run_psql_stdin "$TARGET_DB")"

SAMPLE_CHECKS="$(run_psql_stdin "$TARGET_DB" <<'SQL'
SELECT 'Role_count|' || count(*) FROM public."Role"
UNION ALL SELECT 'FlatCategory_count|' || count(*) FROM public."FlatCategory"
UNION ALL SELECT 'VisitorStatus_count|' || count(*) FROM public."VisitorStatus"
UNION ALL SELECT 'PmAccount_active|' || count(*) FROM public."PmAccount" WHERE COALESCE("IsActive", false) = true
UNION ALL SELECT 'PmAdminAccounts_active|' || count(*) FROM public."PmAdminAccounts" WHERE COALESCE("IsActive", false) = true
UNION ALL SELECT 'SysmUser_active|' || count(*) FROM public."SysmUser" WHERE COALESCE("IsActive", false) = true
UNION ALL SELECT 'Resident_count|' || count(*) FROM public."Resident"
UNION ALL SELECT 'VisitorRequest_count|' || count(*) FROM public."VisitorRequest"
UNION ALL SELECT 'Notifications_count|' || count(*) FROM public."Notifications";
SQL
)"

cat > "$REPORT_FILE" <<EOF
# Prmisus360 PostgreSQL Restore Verification Report

- **Timestamp (UTC):** $(date -u +%Y-%m-%dT%H:%M:%SZ)
- **Target Database:** \`${TARGET_DB}\` (PostgreSQL ${PG_VERSION})
- **Backup Artifact:** \`$(basename "$BACKUP_FILE")\`
- **Encrypted Archive SHA-256:** \`${ACTUAL_HASH}\` (verified)
- **Decrypted Dump SHA-256:** \`${DECRYPTED_SHA256}\`
- **Encryption Tool:** \`${ENCRYPTION_TOOL}\`
- **pg_restore Flags:** \`${RESTORE_FLAGS[*]}\` (zero \`--clean\`)

## Schema & Constraint Totals

| Metric | Restored Value |
|---|---:|
| Base Tables (\`public\`) | ${TABLE_COUNT} |
| Sequences (\`pg_sequences\`) | ${SEQ_COUNT} |
| Primary Keys | ${PK_COUNT} |
| Foreign Keys | ${FK_COUNT} |
| Unvalidated Foreign Keys | ${FK_VALIDATION} |
| Indexes (\`pg_indexes\`) | ${INDEX_COUNT} |

## Exact Table Row Counts

| Table | Rows |
|---|---:|
$(printf '%s\n' "$EXACT_TABLE_SUMMARY" | awk -F'|' 'NF==2 {printf "| `%s` | %s |\n", $1, $2}')

## Sequence Values (\`pg_sequences\`)

| Sequence | \`last_value\` |
|---|---:|
$(printf '%s\n' "$SEQ_SUMMARY" | awk -F'|' 'NF==2 {printf "| `%s` | %s |\n", $1, $2}')

## Representative Application Data Checks

| Check | Result |
|---|---:|
$(printf '%s\n' "$SAMPLE_CHECKS" | awk -F'|' 'NF==2 {printf "| `%s` | %s |\n", $1, $2}')
EOF

chmod 600 "$REPORT_FILE"
echo "Restore and verification completed successfully. Report written to: $REPORT_FILE"
