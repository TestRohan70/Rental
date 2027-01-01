# Prmisus360 — PostgreSQL 17 Backup, Encryption & Recovery Runbook

This directory (`API/Rental/deploy/backup/`) contains the automated PostgreSQL 17 backup, integrity verification, encryption, Cloudflare R2 upload, and verified recovery scripts for Prmisus360.

---

## 1. Files Included

- [`backup.env.example`](backup.env.example) — environment template (copy to `/etc/prmisus360/backup.env`, `chmod 600`; **never commit secrets**)
- [`backup_postgres.sh`](backup_postgres.sh) — creates custom-format `pg_dump`, verifies archive structure (`pg_restore --list`), generates SHA-256 + JSON metadata, encrypts (`age` recommended; `gpg` and `openssl` supported), optionally uploads to Cloudflare R2, logs outcomes without secrets, and enforces local retention only after success
- [`restore_postgres.sh`](restore_postgres.sh) — verifies encrypted SHA-256 before decryption, decrypts into a `0700` temp directory, verifies plaintext SHA-256, refuses restoring into protected databases (`prmisus360`, `Premisus306`, `postgres`), **never passes `--clean`**, restores `public` into a fresh target database, and outputs a Restore Verification Report
- [`prmisus-pg-backup.service`](prmisus-pg-backup.service) & [`prmisus-pg-backup.timer`](prmisus-pg-backup.timer) — systemd units running `backup_postgres.sh` every 6 hours (`00/6:15:00 UTC` + jitter)

---

## 2. Linux VPS Setup (Manual When Provisioning VPS)

```bash
# 1. Install PostgreSQL 17 client tools (for host mode), age encryption, and AWS CLI v2 (or rclone)
sudo apt-get update
sudo apt-get install -y age postgresql-client-17 awscli

# 2. Generate age keypair on an OFFLINE admin workstation (NOT on the VPS!)
age-keygen -o prmisus360-backup-private.agekey
chmod 600 prmisus360-backup-private.agekey
# Store prmisus360-backup-private.agekey ONLY in an offline vault / team password manager.
# Extract the public key (age1...) and place ONLY the public key on the VPS:

sudo install -d -m 700 /etc/prmisus360 /var/backups/prmisus360/postgres /var/log/prmisus360
sudo sh -c 'printf "%s\n" "age1<YOUR_PUBLIC_RECIPIENT_KEY>" > /etc/prmisus360/backup-age-recipient.pub'
sudo chmod 600 /etc/prmisus360/backup-age-recipient.pub

# 3. Configure backup.env and lock permissions
sudo cp backup.env.example /etc/prmisus360/backup.env
sudo chmod 600 /etc/prmisus360/backup.env
sudo chmod 700 backup_postgres.sh restore_postgres.sh

# 4. Install and enable systemd timer (runs every 6 hours)
sudo cp prmisus-pg-backup.service prmisus-pg-backup.timer /etc/systemd/system/
sudo systemctl daemon-reload
sudo systemctl enable --now prmisus-pg-backup.timer
sudo systemctl status prmisus-pg-backup.timer
```

> **Security Rules:**
> - **Port `5432` must NEVER be published publicly.** Leave `docker-compose.postgres.yml` bound strictly to internal `backend_net` and use `BACKUP_SOURCE_MODE=docker` (or private host socket/tunnel in `host` mode).
> - Never store the `age` private identity key (`AGE-SECRET-KEY-...`) on the production VPS. Compromising the VPS must not allow attackers to decrypt historical off-site backups.

---

## 3. Cloudflare R2 Configuration (Off-Site Storage)

1. Create a private Cloudflare R2 bucket (e.g. `prmisus360-db-backups`) in the nearest region (`APAC` / auto). Keep public access disabled.
2. Create an R2 API Token restricted strictly to `prmisus360-db-backups` with **Object Read & Write** permissions (**omit Delete/Admin permissions** so a compromised VPS cannot wipe historical off-site backups).
3. Save credentials on the VPS at `/etc/prmisus360/r2-credentials` (`chmod 600`):
   ```ini
   [default]
   aws_access_key_id = <R2_ACCESS_KEY_ID>
   aws_secret_access_key = <R2_SECRET_ACCESS_KEY>
   ```
4. Configure an **R2 Bucket Lifecycle Rule** on prefix `postgres/daily/` to expire old backups (e.g., 30 days for regular dumps, or move monthly snapshots to a separate prefix retained 180–365 days).
5. Enable in `/etc/prmisus360/backup.env`:
   - `R2_ENABLED=true`
   - `R2_ENDPOINT=https://<CLOUDFLARE_ACCOUNT_ID>.r2.cloudflarestorage.com`
   - `R2_BUCKET=prmisus360-db-backups`

---

## 4. Database Restoration & Roles Handling

Always restore into a **fresh empty PostgreSQL 17 database** (`--create-target-db`), never over an active database using `--clean`:

```bash
# Example using Docker PostgreSQL container and offline age private key:
./restore_postgres.sh \
  --backup-file /var/backups/prmisus360/postgres/prmisus360_prmisus360_20270102T001500Z.dump.age \
  --target-db prmisus360_restored_20270102 \
  --mode docker \
  --container prmisus360-postgres-1 \
  --encryption age \
  --key-file /secure/usb-or-temp/prmisus360-backup-private.agekey \
  --create-target-db \
  --report-file /tmp/restore-verification-report.md
```

### Handling Roles & Permissions During Restore
- `backup_postgres.sh` captures the full schema & data in PostgreSQL custom archive format (`--format=custom`).
- By default, `restore_postgres.sh` runs `pg_restore --schema=public --no-owner --no-privileges --exit-on-error` so objects restore cleanly under the target database owner (`TARGET_USER`, e.g., `premisus_app`) even when restoring across servers/environments without identical Supabase/legacy roles.
- **If least-privilege roles from `03_Phase3_LeastPrivilege_Roles_And_Permissions.sql` are active on production:**
  1. Provision database roles (`premisus_app`, read-only audit role, etc.) at the cluster level **before** restoring (`CREATE ROLE` / grants live at cluster or post-restore ACL level).
  2. Pass `--preserve-acl` (or re-apply `GRANT SELECT, INSERT, UPDATE, DELETE` / sequence `USAGE, SELECT` grants from `03_Phase3_LeastPrivilege_Roles_And_Permissions.sql`) after verifying the restored tables and sequences.
- Delete temporary decrypted key files (`shred -u` / `rm -f`) from the operator terminal immediately after restoration completes.
