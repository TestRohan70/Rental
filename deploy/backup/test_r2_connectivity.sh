#!/usr/bin/env bash
# Prmisus360 — Safe Cloudflare R2 Connectivity, Upload & Retrieval Verification Test
# Does NOT require DeleteObject permissions and NEVER prints credentials or secrets.
# Usage:
#   ./test_r2_connectivity.sh --env-file /etc/prmisus360/backup.env

set -Eeuo pipefail
umask 077

ENV_FILE=""
TEMP_DIR=""

while [[ $# -gt 0 ]]; do
  case "$1" in
    --env-file) ENV_FILE="${2:-}"; shift 2 ;;
    -h|--help)
      echo "Usage: test_r2_connectivity.sh [--env-file /etc/prmisus360/backup.env]"
      exit 0
      ;;
    *) echo "ERROR: Unknown argument: $1" >&2; exit 2 ;;
  esac
done

cleanup() {
  if [[ -n "$TEMP_DIR" && -d "$TEMP_DIR" ]]; then
    rm -rf "$TEMP_DIR"
  fi
}
trap cleanup EXIT

if [[ -n "$ENV_FILE" ]]; then
  if [[ ! -r "$ENV_FILE" ]]; then
    echo "ERROR: Environment file not found or unreadable: $ENV_FILE" >&2
    exit 2
  fi
  set -a
  # shellcheck disable=SC1090
  source "$ENV_FILE"
  set +a
fi

R2_ENABLED="${R2_ENABLED:-false}"
R2_BUCKET="${R2_BUCKET:-}"
R2_ENDPOINT="${R2_ENDPOINT:-}"
R2_REGION="${R2_REGION:-auto}"
R2_PREFIX="${R2_PREFIX:-postgres/daily}"

if [[ "${R2_ENABLED,,}" != "true" ]]; then
  echo "SKIPPED: R2_ENABLED is '${R2_ENABLED}'. Provision Cloudflare R2, configure credentials outside Git, and set R2_ENABLED=true before running this check."
  exit 0
fi

for req in R2_BUCKET R2_ENDPOINT AWS_SHARED_CREDENTIALS_FILE; do
  if [[ -z "${!req:-}" ]]; then
    echo "ERROR: Required variable '$req' is unset." >&2
    exit 2
  fi
done

if [[ ! -r "$AWS_SHARED_CREDENTIALS_FILE" ]]; then
  echo "ERROR: Credentials file missing or unreadable: $AWS_SHARED_CREDENTIALS_FILE" >&2
  exit 2
fi

if [[ "$R2_ENDPOINT" == *"<"* ]]; then
  echo "ERROR: R2_ENDPOINT still contains placeholder value." >&2
  exit 2
fi

PERMS="$(stat -c '%a' "$AWS_SHARED_CREDENTIALS_FILE" 2>/dev/null || echo 'unknown')"
if [[ "$PERMS" != "600" && "$PERMS" != "400" && "$PERMS" != "unknown" ]]; then
  echo "WARNING: Expected restrictive permissions (600) on $AWS_SHARED_CREDENTIALS_FILE, found $PERMS" >&2
fi

command -v aws >/dev/null 2>&1 || { echo "ERROR: aws CLI not installed." >&2; exit 3; }
command -v sha256sum >/dev/null 2>&1 || { echo "ERROR: sha256sum not installed." >&2; exit 3; }

export AWS_SHARED_CREDENTIALS_FILE
export AWS_EC2_METADATA_DISABLED="true"
export AWS_REQUEST_CHECKSUM_CALCULATION="${AWS_REQUEST_CHECKSUM_CALCULATION:-when_required}"
export AWS_RESPONSE_CHECKSUM_VALIDATION="${AWS_RESPONSE_CHECKSUM_VALIDATION:-when_required}"

TEMP_DIR="$(mktemp -d "${TMPDIR:-/tmp}/prmisus_r2_probe.XXXXXX")"
chmod 700 "$TEMP_DIR"

PROBE_TS="$(date -u +%Y%m%dT%H%M%SZ)"
PROBE_FILE="${TEMP_DIR}/r2_probe_${PROBE_TS}.txt"
DOWNLOAD_FILE="${TEMP_DIR}/r2_probe_${PROBE_TS}.downloaded.txt"
printf 'Prmisus360 R2 connectivity & integrity probe at %s\n' "$PROBE_TS" > "$PROBE_FILE"
PROBE_SHA="$(sha256sum "$PROBE_FILE" | awk '{print $1}')"

R2_PREFIX_CLEAN="${R2_PREFIX#/}"
R2_PREFIX_CLEAN="${R2_PREFIX_CLEAN%/}"
PROBE_KEY="${R2_PREFIX_CLEAN}/_probes/r2_probe_${PROBE_TS}.txt"

echo "[1/3] Uploading non-sensitive probe object to s3://${R2_BUCKET}/${PROBE_KEY} ..."
aws s3 cp "$PROBE_FILE" "s3://${R2_BUCKET}/${PROBE_KEY}" --endpoint-url "$R2_ENDPOINT" --region "$R2_REGION" --only-show-errors

echo "[2/3] Verifying remote metadata via head-object ..."
aws s3api head-object --bucket "$R2_BUCKET" --key "$PROBE_KEY" --endpoint-url "$R2_ENDPOINT" --region "$R2_REGION" --query '{ContentLength:ContentLength,ETag:ETag}' --output json

echo "[3/3] Downloading probe object and verifying SHA-256 ..."
aws s3 cp "s3://${R2_BUCKET}/${PROBE_KEY}" "$DOWNLOAD_FILE" --endpoint-url "$R2_ENDPOINT" --region "$R2_REGION" --only-show-errors
DL_SHA="$(sha256sum "$DOWNLOAD_FILE" | awk '{print $1}')"

if [[ "$PROBE_SHA" != "$DL_SHA" ]]; then
  echo "ERROR: Downloaded probe SHA-256 mismatch!" >&2
  exit 4
fi

echo "SUCCESS: Cloudflare R2 upload, head-object, retrieval, and SHA-256 match verified (sha256=${DL_SHA})."
echo "Note: Probe object resides under '${R2_PREFIX_CLEAN}/_probes/' (or expires automatically via bucket lifecycle rule) without requiring DeleteObject permission."
