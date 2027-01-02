#!/usr/bin/env bash
# Prmisus360 — Automated Encrypted PostgreSQL 17 Backup Script
# Creates a custom-format pg_dump archive, verifies archive readability, computes SHA-256 checksums,
# encrypts at rest (age recommended; gpg/openssl supported), optionally uploads to Cloudflare R2,
# records structured audit logs without secrets, and prunes expired local backups only on success.

set -Eeuo pipefail
umask 077

SCRIPT_NAME="backup_postgres.sh"
ENV_FILE=""
TEMP_DIR=""
START_EPOCH="$(date -u +%s)"
TIMESTAMP_UTC="$(date -u +%Y%m%dT%H%M%SZ)"
STATUS="INIT"
FINAL_ARTIFACT=""

usage() {
  cat <<'EOF'
Usage: backup_postgres.sh [--env-file /etc/prmisus360/backup.env]

Environment variables (loaded from --env-file if provided):
  BACKUP_SOURCE_MODE      docker | host (default: host)
  POSTGRES_CONTAINER      Container name when BACKUP_SOURCE_MODE=docker
  PGDATABASE              Target PostgreSQL database name (required)
  PGUSER                  PostgreSQL username (required)
  PGHOST / PGPORT         Host/port when BACKUP_SOURCE_MODE=host
  PGPASSFILE / PGPASSWORD_FILE  Protected credential file (chmod 600)
  BACKUP_DIR              Destination directory for encrypted backups
  BACKUP_LOG_FILE         Audit log file path
  BACKUP_PREFIX           Filename prefix (default: prmisus360)
  BACKUP_RETENTION_DAYS   Local retention in days (default: 30; 0 disables pruning)
  BACKUP_ENCRYPTION_TOOL  age | gpg | openssl (default: age)
  AGE_RECIPIENT / AGE_RECIPIENT_FILE
  GPG_RECIPIENT / BACKUP_PASSPHRASE_FILE
  R2_ENABLED              true | false (default: false)
  R2_UPLOAD_TOOL          aws | rclone (default: aws)
  R2_BUCKET / R2_PREFIX / R2_ENDPOINT / AWS_SHARED_CREDENTIALS_FILE
EOF
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    --env-file)
      ENV_FILE="${2:-}"
      shift 2
      ;;
    -h|--help)
      usage
      exit 0
      ;;
    *)
      echo "ERROR: Unknown argument: $1" >&2
      usage >&2
      exit 2
      ;;
  esac
done

if [[ -n "$ENV_FILE" ]]; then
  if [[ ! -f "$ENV_FILE" ]]; then
    echo "ERROR: Environment file not found: $ENV_FILE" >&2
    exit 2
  fi
  set -a
  # shellcheck disable=SC1090
  source "$ENV_FILE"
  set +a
fi

BACKUP_SOURCE_MODE="${BACKUP_SOURCE_MODE:-host}"
BACKUP_PREFIX="${BACKUP_PREFIX:-prmisus360}"
BACKUP_DIR="${BACKUP_DIR:-/var/backups/prmisus360/postgres}"
BACKUP_LOG_FILE="${BACKUP_LOG_FILE:-/var/log/prmisus360/pg-backup.log}"
BACKUP_RETENTION_DAYS="${BACKUP_RETENTION_DAYS:-30}"
BACKUP_ENCRYPTION_TOOL="${BACKUP_ENCRYPTION_TOOL:-age}"
R2_ENABLED="${R2_ENABLED:-false}"
R2_UPLOAD_TOOL="${R2_UPLOAD_TOOL:-aws}"
R2_REGION="${R2_REGION:-auto}"
PGHOST="${PGHOST:-127.0.0.1}"
PGPORT="${PGPORT:-5432}"
PGSSLMODE="${PGSSLMODE:-prefer}"

require_var() {
  local name="$1"
  if [[ -z "${!name:-}" ]]; then
    echo "ERROR: Required configuration variable '$name' is not set." >&2
    exit 2
  fi
}

require_cmd() {
  local cmd="$1"
  if ! command -v "$cmd" >/dev/null 2>&1; then
    echo "ERROR: Required command '$cmd' not found in PATH." >&2
    exit 3
  fi
}

log_event() {
  local level="$1"
  local message="$2"
  local ts
  ts="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
  local line="${ts} [${level}] [${SCRIPT_NAME}] db=${PGDATABASE:-unknown} mode=${BACKUP_SOURCE_MODE} ${message}"
  echo "$line"
  mkdir -p "$(dirname "$BACKUP_LOG_FILE")"
  chmod 700 "$(dirname "$BACKUP_LOG_FILE")" 2>/dev/null || true
  printf '%s\n' "$line" >> "$BACKUP_LOG_FILE"
}

cleanup() {
  if [[ -n "$TEMP_DIR" && -d "$TEMP_DIR" ]]; then
    rm -rf "$TEMP_DIR"
  fi
}

on_error() {
  local exit_code=$?
  local line_no="${1:-unknown}"
  STATUS="FAILED"
  log_event "ERROR" "status=FAILED line=${line_no} exit_code=${exit_code} msg=\"Backup failed before completion; existing backups preserved.\""
  cleanup
  exit "$exit_code"
}

trap 'on_error $LINENO' ERR
trap cleanup EXIT

require_var "PGDATABASE"
require_var "PGUSER"

if ! [[ "$BACKUP_RETENTION_DAYS" =~ ^[0-9]+$ ]]; then
  echo "ERROR: BACKUP_RETENTION_DAYS must be a non-negative integer." >&2
  exit 2
fi

require_cmd "sha256sum"
require_cmd "$BACKUP_ENCRYPTION_TOOL"

if [[ "$BACKUP_SOURCE_MODE" == "docker" ]]; then
  require_var "POSTGRES_CONTAINER"
  require_cmd "docker"
elif [[ "$BACKUP_SOURCE_MODE" == "host" ]]; then
  require_cmd "pg_dump"
  require_cmd "pg_restore"
  if [[ -n "${PGPASSWORD_FILE:-}" ]]; then
    if [[ ! -r "$PGPASSWORD_FILE" ]]; then
      echo "ERROR: PGPASSWORD_FILE is unreadable: $PGPASSWORD_FILE" >&2
      exit 2
    fi
    export PGPASSWORD
    PGPASSWORD="$(<"$PGPASSWORD_FILE")"
  elif [[ -n "${PGPASSFILE:-}" && -r "${PGPASSFILE:-}" ]]; then
    export PGPASSFILE
  fi
else
  echo "ERROR: Invalid BACKUP_SOURCE_MODE='$BACKUP_SOURCE_MODE' (expected 'docker' or 'host')." >&2
  exit 2
fi

mkdir -p "$BACKUP_DIR"
chmod 700 "$BACKUP_DIR"
TEMP_DIR="$(mktemp -d "${TMPDIR:-/tmp}/prmisus_pg_backup.XXXXXX")"
chmod 700 "$TEMP_DIR"

BASE_NAME="${BACKUP_PREFIX}_${PGDATABASE}_${TIMESTAMP_UTC}"
RAW_DUMP="${TEMP_DIR}/${BASE_NAME}.dump"

log_event "INFO" "status=STARTED timestamp=${TIMESTAMP_UTC} encryption=${BACKUP_ENCRYPTION_TOOL}"

if [[ "$BACKUP_SOURCE_MODE" == "docker" ]]; then
  PG_SERVER_VERSION="$(docker exec "$POSTGRES_CONTAINER" sh -c 'psql -U "$POSTGRES_USER" -d "'"$PGDATABASE"'" -t -A -c "SHOW server_version;"')"
  docker exec "$POSTGRES_CONTAINER" sh -c '
    if [ -n "${POSTGRES_PASSWORD:-}" ]; then export PGPASSWORD="$POSTGRES_PASSWORD"; fi
    pg_dump -U "'"$PGUSER"'" -d "'"$PGDATABASE"'" --format=custom --compress=6 --no-password
  ' > "$RAW_DUMP"
  docker exec -i "$POSTGRES_CONTAINER" pg_restore --list < "$RAW_DUMP" >/dev/null
else
  export PGHOST PGPORT PGUSER PGSSLMODE
  PG_SERVER_VERSION="$(psql -d "$PGDATABASE" -t -A -c "SHOW server_version;")"
  pg_dump -d "$PGDATABASE" --format=custom --compress=6 --no-password --file="$RAW_DUMP"
  pg_restore --list "$RAW_DUMP" >/dev/null
fi

RAW_SIZE_BYTES="$(wc -c < "$RAW_DUMP" | tr -d ' ')"
RAW_SHA256="$(sha256sum "$RAW_DUMP" | awk '{print $1}')"

if [[ "$RAW_SIZE_BYTES" -eq 0 ]]; then
  echo "ERROR: Produced pg_dump archive is empty." >&2
  exit 4
fi

case "$BACKUP_ENCRYPTION_TOOL" in
  age)
    RECIPIENT_VALUE="${AGE_RECIPIENT:-}"
    if [[ -z "$RECIPIENT_VALUE" && -n "${AGE_RECIPIENT_FILE:-}" ]]; then
      if [[ ! -r "$AGE_RECIPIENT_FILE" ]]; then
        echo "ERROR: AGE_RECIPIENT_FILE is unreadable: $AGE_RECIPIENT_FILE" >&2
        exit 2
      fi
      RECIPIENT_VALUE="$(grep -Ev '^\s*(#|$)' "$AGE_RECIPIENT_FILE" | head -n 1 | tr -d '\r\n')"
    fi
    if [[ -z "$RECIPIENT_VALUE" ]]; then
      echo "ERROR: AGE_RECIPIENT or AGE_RECIPIENT_FILE must be configured for age encryption." >&2
      exit 2
    fi
    FINAL_ARTIFACT="${BACKUP_DIR}/${BASE_NAME}.dump.age"
    age -r "$RECIPIENT_VALUE" -o "$FINAL_ARTIFACT" "$RAW_DUMP"
    ;;

  gpg)
    FINAL_ARTIFACT="${BACKUP_DIR}/${BASE_NAME}.dump.gpg"
    if [[ -n "${GPG_RECIPIENT:-}" ]]; then
      gpg --batch --yes --trust-model always --recipient "$GPG_RECIPIENT" --output "$FINAL_ARTIFACT" --encrypt "$RAW_DUMP"
    else
      require_var "BACKUP_PASSPHRASE_FILE"
      if [[ ! -r "$BACKUP_PASSPHRASE_FILE" ]]; then
        echo "ERROR: BACKUP_PASSPHRASE_FILE is unreadable." >&2
        exit 2
      fi
      gpg --batch --yes --pinentry-mode loopback --cipher-algo AES256 --passphrase-file "$BACKUP_PASSPHRASE_FILE" --symmetric --output "$FINAL_ARTIFACT" "$RAW_DUMP"
    fi
    ;;

  openssl)
    require_var "BACKUP_PASSPHRASE_FILE"
    if [[ ! -r "$BACKUP_PASSPHRASE_FILE" ]]; then
      echo "ERROR: BACKUP_PASSPHRASE_FILE is unreadable." >&2
      exit 2
    fi
    FINAL_ARTIFACT="${BACKUP_DIR}/${BASE_NAME}.dump.enc"
    openssl enc -aes-256-cbc -salt -pbkdf2 -iter 600000 -pass "file:${BACKUP_PASSPHRASE_FILE}" -in "$RAW_DUMP" -out "$FINAL_ARTIFACT"
    ;;

  *)
    echo "ERROR: Unsupported BACKUP_ENCRYPTION_TOOL='$BACKUP_ENCRYPTION_TOOL' (expected age|gpg|openssl)." >&2
    exit 2
    ;;
esac

chmod 600 "$FINAL_ARTIFACT"
# Remove unencrypted staging dump promptly once encrypted output exists
rm -f "$RAW_DUMP"

ENCRYPTED_SIZE_BYTES="$(wc -c < "$FINAL_ARTIFACT" | tr -d ' ')"
CHECKSUM_FILE="${FINAL_ARTIFACT}.sha256"
(
  cd "$BACKUP_DIR"
  sha256sum "$(basename "$FINAL_ARTIFACT")" > "$(basename "$CHECKSUM_FILE")"
)
chmod 600 "$CHECKSUM_FILE"
ENCRYPTED_SHA256="$(awk '{print $1}' "$CHECKSUM_FILE")"

MANIFEST_FILE="${FINAL_ARTIFACT}.manifest.json"
cat > "$MANIFEST_FILE" <<EOF
{
  "application": "Prmisus360",
  "database": "${PGDATABASE}",
  "timestampUtc": "${TIMESTAMP_UTC}",
  "postgresServerVersion": "${PG_SERVER_VERSION}",
  "dumpFormat": "custom",
  "encryptionTool": "${BACKUP_ENCRYPTION_TOOL}",
  "archiveFile": "$(basename "$FINAL_ARTIFACT")",
  "archiveSizeBytes": ${ENCRYPTED_SIZE_BYTES},
  "archiveSha256": "${ENCRYPTED_SHA256}",
  "plaintextDumpSizeBytes": ${RAW_SIZE_BYTES},
  "plaintextDumpSha256": "${RAW_SHA256}"
}
EOF
chmod 600 "$MANIFEST_FILE"

R2_STATUS="disabled"
if [[ "${R2_ENABLED,,}" == "true" ]]; then
  require_var "R2_BUCKET"
  require_var "R2_ENDPOINT"
  R2_PREFIX_CLEAN="${R2_PREFIX#/}"
  R2_PREFIX_CLEAN="${R2_PREFIX_CLEAN%/}"
  REMOTE_KEY="${R2_PREFIX_CLEAN}/${PGDATABASE}/$(basename "$FINAL_ARTIFACT")"
  case "$R2_UPLOAD_TOOL" in
    aws)
      require_cmd "aws"
      if [[ -n "${AWS_SHARED_CREDENTIALS_FILE:-}" ]]; then
        export AWS_SHARED_CREDENTIALS_FILE
      fi
      # Prevent EC2 IMDS lookup delays on non-AWS VPS hosts and ensure S3v4 R2 compatibility
      export AWS_EC2_METADATA_DISABLED="${AWS_EC2_METADATA_DISABLED:-true}"
      export AWS_REQUEST_CHECKSUM_CALCULATION="${AWS_REQUEST_CHECKSUM_CALCULATION:-when_required}"
      export AWS_RESPONSE_CHECKSUM_VALIDATION="${AWS_RESPONSE_CHECKSUM_VALIDATION:-when_required}"
      aws s3 cp "$FINAL_ARTIFACT" "s3://${R2_BUCKET}/${REMOTE_KEY}" --endpoint-url "$R2_ENDPOINT" --region "$R2_REGION" --only-show-errors
      aws s3 cp "$CHECKSUM_FILE" "s3://${R2_BUCKET}/${REMOTE_KEY}.sha256" --endpoint-url "$R2_ENDPOINT" --region "$R2_REGION" --only-show-errors
      aws s3 cp "$MANIFEST_FILE" "s3://${R2_BUCKET}/${REMOTE_KEY}.manifest.json" --endpoint-url "$R2_ENDPOINT" --region "$R2_REGION" --only-show-errors
      aws s3api head-object --bucket "$R2_BUCKET" --key "$REMOTE_KEY" --endpoint-url "$R2_ENDPOINT" --region "$R2_REGION" >/dev/null
      R2_STATUS="uploaded:${REMOTE_KEY}"
      ;;
    rclone)
      require_cmd "rclone"
      require_var "R2_REMOTE_NAME"
      rclone copyto "$FINAL_ARTIFACT" "${R2_REMOTE_NAME}:${R2_BUCKET}/${REMOTE_KEY}"
      rclone copyto "$CHECKSUM_FILE" "${R2_REMOTE_NAME}:${R2_BUCKET}/${REMOTE_KEY}.sha256"
      rclone copyto "$MANIFEST_FILE" "${R2_REMOTE_NAME}:${R2_BUCKET}/${REMOTE_KEY}.manifest.json"
      R2_STATUS="uploaded:${REMOTE_KEY}"
      ;;
    *)
      echo "ERROR: Unsupported R2_UPLOAD_TOOL='$R2_UPLOAD_TOOL' (expected aws|rclone)." >&2
      exit 2
      ;;
  esac
fi

PRUNED_COUNT=0
if [[ "$BACKUP_RETENTION_DAYS" -gt 0 ]]; then
  while IFS= read -r -d '' old_file; do
    rm -f "$old_file"
    PRUNED_COUNT=$((PRUNED_COUNT + 1))
  done < <(find "$BACKUP_DIR" -maxdepth 1 -type f \( -name "${BACKUP_PREFIX}_*.dump.age*" -o -name "${BACKUP_PREFIX}_*.dump.gpg*" -o -name "${BACKUP_PREFIX}_*.dump.enc*" \) -mtime +"$BACKUP_RETENTION_DAYS" -print0)
fi

DURATION_SEC="$(( $(date -u +%s) - START_EPOCH ))"
STATUS="SUCCESS"
log_event "INFO" "status=SUCCESS artifact=$(basename "$FINAL_ARTIFACT") encrypted_bytes=${ENCRYPTED_SIZE_BYTES} sha256=${ENCRYPTED_SHA256} r2=${R2_STATUS} pruned=${PRUNED_COUNT} duration_sec=${DURATION_SEC}"
