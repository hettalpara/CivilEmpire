# CivilEmpire — Database Operations Guide

## 1. Environment Configuration (`Backend/.env`)
Keep `Backend/.env` local-only (gitignored) and copy placeholders from `Backend/.env.example`:

- `USE_POSTGRES=true` — Enables PostgreSQL via TypeORM and enforces fail-fast startup (no in-memory fallback).
- `DATABASE_URL=postgresql://postgres:<PASSWORD>@127.0.0.1:5432/civilempire` — Never commit or print credentials.
- `TYPEORM_SYNCHRONIZE=false` — Always disabled; schema changes flow strictly through migrations.
- `PORT=4000` — Backend HTTP + Socket.IO listen port.
- `JWT_SECRET` & `ADMIN_API_KEY` — Server auth & `x-admin-key` admin secrets (`admin/*` endpoints reject missing/invalid keys).
- `REDIS_URL=redis://127.0.0.1:6379` — Optional cache/idempotency accelerator; backend degrades safely to in-process cache if Redis is unavailable without altering `redisConnected` reporting.

---

## 2. Backup Before Schema Changes
Always create a SQL backup prior to running migrations on any non-empty database (never hardcode credentials in shell history or logs):

```powershell
cd E:\UnityProjects\CivilEmpire\Backend
# Load .env variables into process scope, then dump safely:
& "C:\Program Files\PostgreSQL\19\bin\pg_dump.exe" --dbname="$env:DATABASE_URL" --file=".\backups\civilempire_$(Get-Date -Format yyyyMMdd_HHmmss).sql"
```

---

## 3. Running & Inspecting TypeORM Migrations
```powershell
cd E:\UnityProjects\CivilEmpire\Backend
npm run build
npm run migration:run
```

Check applied migrations via TypeORM CLI:
```powershell
npx typeorm -d dist/database/data-source.js migration:show
```

To add a future schema change, create a new timestamped `MigrationInterface` under `Backend/src/database/migrations/`, compile (`npm run build`), and execute `npm run migration:run`. Never modify previously applied migrations or re-enable `synchronize`.

---

## 4. Starting & Health-Checking the Backend
```powershell
cd E:\UnityProjects\CivilEmpire\Backend
npm run build
npm run start
```

Verify health without exposing credentials:
```powershell
Invoke-RestMethod http://127.0.0.1:4000/api/v1/health
```
Expected fields:
- `status`: `"ok"` when `databaseRequired === true && databaseConnected === true` (otherwise `"degraded"`).
- `databaseConnected`: Verified via live `SELECT 1` query.
- `redisConnected`: `true` only when Redis handshake succeeds (`false` when offline locally).

---

## 5. Running Automated & PostgreSQL Integration Tests
- **Full Backend Jest Suite** (unit specs + PostgreSQL integration suite targeting isolated `civilempire_test`):
  ```powershell
  cd E:\UnityProjects\CivilEmpire\Backend
  npm test
  ```
- **Safe Isolation Guarantee**: `postgres-persistence.spec.ts` runs exclusively against the isolated `civilempire_test` database and never truncates or alters `civilempire`.

---

## 6. Incident & Recovery Notes
- If PostgreSQL stops while `USE_POSTGRES=true`, startup aborts cleanly with a redacted connection error (`redactDatabaseUrl`) rather than silently storing player wallets in RAM.
- Restart PostgreSQL service (`postgresql-x64-19`), verify `SELECT 1`, and restart `node dist/main.js`; persisted accounts, JWT sessions (`auth_sessions`), wallets, plots, listings, trades, equipment, and rentals hydrate automatically via `onModuleInit`.
