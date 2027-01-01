# Prmisus360 — Docker, Compose & Nginx Production Runbook

This directory (`API/Rental/deploy/`) holds the production Docker Compose stack, Nginx reverse-proxy templates, and runtime environment template for **Prmisus360** (.NET 8 API + Angular 21 SPA + optional self-hosted PostgreSQL 17).

> **Scope & Phase 7 Backup Integration:**
> - **Automated CI/CD and PostgreSQL backup/restore tooling are now included:** see `API/Rental/.github/workflows/`, `UI/Rental_UI/.github/workflows/`, and [`backup/README.md`](backup/README.md).
> - **Persistent volumes are NOT backups.** Enable `backup_postgres.sh` + Cloudflare R2 off-site storage (`prmisus-pg-backup.timer`) on any live server rather than relying solely on `prmisus_pgdata` or `prmisus_photos`.

---

## 1. Nested Repository Layout & Build Contexts

The backend and frontend live in sibling Git repositories:

- Backend repository (`API/Rental`): solution and Dockerfile at `API/Rental/RentalAPI/Dockerfile` (build context `API/Rental/RentalAPI`)
- Frontend repository (`UI/Rental_UI`): Angular 21 project and Dockerfile at `UI/Rental_UI/Dockerfile` (build context `UI/Rental_UI`)
- Deployment bundle (`API/Rental/deploy`): Compose & Nginx configs referencing `BACKEND_CONTEXT=../RentalAPI` and `FRONTEND_CONTEXT=../../../UI/Rental_UI`

If cloning both repos into another directory structure, set `BACKEND_CONTEXT` and `FRONTEND_CONTEXT` in `.env` accordingly.

---

## 2. Environment Setup & Secret File Permissions

1. Copy `.env.example` to `.env`:
   ```bash
   cp .env.example .env
   chmod 600 .env
   ```
   On Windows hosts:
   ```powershell
   Copy-Item .env.example .env
   icacls .env /inheritance:r /grant:r "$($env:USERNAME):F"
   ```
2. Populate strong random secrets (`openssl rand -base64 48`):
   - `Jwt__Key` (>= 32 bytes)
   - `PhotoStorage__SigningKey` (>= 32 bytes, **must differ** from `Jwt__Key`)
   - `ConnectionStrings__PostgreSqlConnection` (and `POSTGRES_PASSWORD` if using self-hosted PostgreSQL)
3. Verify Docker bridge subnets (`PROXY_SUBNET=172.28.10.0/24`, `BACKEND_SUBNET=172.28.20.0/24`) do not overlap host LAN or VPN routes (`ip route`), and keep `ForwardedHeaders__KnownNetworks__0` aligned to `PROXY_SUBNET`.

---

## 3. Build Images & Validate Compose (Zero Secrets Baked)

```bash
# Build API image from backend solution root
docker build -t prmisus360-api:1.0.0 -f ../RentalAPI/Dockerfile ../RentalAPI

# Build Angular SPA image from frontend repo root
docker build -t prmisus360-web:1.0.0 -f ../../../UI/Rental_UI/Dockerfile ../../../UI/Rental_UI

# Validate Compose configuration (external DB mode)
docker compose -f docker-compose.prod.yml --env-file .env config

# Validate Compose configuration (self-hosted PostgreSQL 17 mode)
docker compose -f docker-compose.prod.yml -f docker-compose.postgres.yml --env-file .env config
```

---

## 4. Starting the Stack

### Option A — External Managed PostgreSQL (RDS / DO Managed PG / Azure PG / Supabase)
Set `ConnectionStrings__PostgreSqlConnection=Host=<host>;Port=5432;Database=<db>;Username=<user>;Password=<secret>;SSL Mode=Require` in `.env`, then:
```bash
docker compose -f docker-compose.prod.yml --env-file .env up -d --build
```

### Option B — Self-Hosted PostgreSQL 17 on Same VPS
Set `POSTGRES_PASSWORD` and `ConnectionStrings__PostgreSqlConnection=Host=postgres;Port=5432;Database=prmisus360;Username=premisus_app;Password=<same-password>` in `.env`:
```bash
docker compose -f docker-compose.prod.yml -f docker-compose.postgres.yml --env-file .env up -d --build
```
- Port `5432` is never published to the host and sits on `backend_net` (`internal: true`).
- If temporary host inspection is needed on Linux, use an SSH tunnel onto the host or inspect inside the private container network — never bind PostgreSQL to `0.0.0.0:5432`.
- **EF Core migrations are never run automatically on startup.** Schema changes/repairs require explicit operator approval and controlled maintenance execution.

---

## 5. Photo Storage Modes & Legacy Photos

Set `PhotoStorage__Provider` in `.env`:
- **`Local`:** Uses named volume `prmisus_photos` mounted at `/var/app-data/prmisus360/photos` (`APP_UID=1654` non-root ownership). On Windows Docker hosts, prefer Docker named volumes over NTFS bind mounts for Linux container UID `1654` permission stability, or map a dedicated non-`wwwroot` host directory.
- **`S3` (DigitalOcean Spaces / AWS S3):** Populate `S3Storage__*` in `.env`. Keep the bucket private (`PublicAccessBlock` enabled). Presigned GET URLs default to 10 minutes (safe maximum 15 minutes).
- **`AzureBlob`:** Populate `AzureStorage__*` in `.env` (private container, no public blob access).
- **Preserving legacy `/uploads/visitors/*` photos:** Include `-f docker-compose.legacy-local.yml` alongside `docker-compose.prod.yml` to mount existing local visitor photo directories strictly **read-only (`:ro`)** into `/app/App_Data/uploads/visitors` and `/app/wwwroot/uploads/visitors`. **Never** mount an empty named volume over an already populated directory. Nginx never serves photo folders statically.

---

## 6. Domain, HTTP Bootstrap & TLS Cutover (Manual After DNS Is Ready)

1. Start initially with `NGINX_MODE=http-bootstrap` in `.env`. Only ports `80` and `443` are exposed by Nginx (`web` listens internally on `8080`/`8443` as non-root UID `101`).
2. Once `app.prmisus360.com` and `api.prmisus360.com` DNS A/AAAA records resolve to your VPS:
   - **Let's Encrypt (Certbot webroot example):** Run Certbot using webroot mapped to `certbot_webroot` (`/.well-known/acme-challenge/`) to issue SAN certs for both hostnames, copy/link `fullchain.pem` and `privkey.pem` into `SSL_CERTS_DIR` readable by UID `101` (`chmod 640 privkey.pem && chown root:101 privkey.pem` via a Certbot `--deploy-hook`), and add a renewal hook to reload `web`.
   - **Cloudflare Origin CA:** Save the Cloudflare Origin certificate (`fullchain.pem`) and private key (`privkey.pem`) in `SSL_CERTS_DIR` (`0640` / UID `101` readable) and set Cloudflare SSL/TLS to **Full (strict)**. If proxying strictly through Cloudflare, enable only official Cloudflare ranges from `nginx/cloudflare-realip.conf.example`.
3. Set `NGINX_MODE=https-prod` in `.env` and apply:
   ```bash
   docker compose -f docker-compose.prod.yml --env-file .env up -d --force-recreate web
   docker compose exec web nginx -t
   ```

---

## 7. Operations, Health Checks & Safe Restarts

```bash
# Container status & health
docker compose -f docker-compose.prod.yml ps

# Live logs (secrets are never printed by appsettings or Startup)
docker compose -f docker-compose.prod.yml logs -f api web

# Internal network/port inspection (verify 5432 and 8080 are NOT published externally)
docker compose -f docker-compose.prod.yml ps --format json
docker network inspect prmisus360_proxy_net prmisus360_backend_net

# Safe stop / restart (PRESERVES named volumes prmisus_photos and prmisus_pgdata)
docker compose -f docker-compose.prod.yml -f docker-compose.postgres.yml stop
docker compose -f docker-compose.prod.yml -f docker-compose.postgres.yml up -d
```

> **WARNING:** **NEVER run `docker compose down -v`** on a server with persistent data — the `-v` flag permanently deletes `prmisus_photos` and `prmisus_pgdata` volumes!

---

## 8. Image Updates, GHCR Registry & Automated Backups (Phase 7)

- **CI & GHCR Publishing:** Pull requests and pushes validate builds/tests via GitHub Actions (`ci.yml`), while `main` and `v*.*.*` release tags publish immutable `ghcr.io/<owner-lowercase>/prmisus360-api` and `ghcr.io/<owner-lowercase>/prmisus360-web` images (`publish-ghcr.yml`). Pin `API_IMAGE` and `WEB_IMAGE` in `.env` to specific immutable `sha-<short>` or version tags (avoid `:latest`) for predictable upgrades and fast rollbacks (`docker compose ... pull && up -d --no-build`).
- **Automated Backups & Disaster Recovery:** Configure `deploy/backup/backup.env.example` -> `/etc/prmisus360/backup.env` and enable `prmisus-pg-backup.timer` on the VPS for encrypted custom-format `pg_dump` archives, SHA-256 verification, and Cloudflare R2 off-site storage. See [`backup/README.md`](backup/README.md) and `docs/deployment/Phase7_CICD_Backups_And_Disaster_Recovery.md`.
