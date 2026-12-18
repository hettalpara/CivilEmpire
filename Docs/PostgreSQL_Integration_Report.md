# CivilEmpire — PostgreSQL Database Integration & Verification Report

**Project Path:** `E:\UnityProjects\CivilEmpire`  
**Database Engine:** PostgreSQL 19.0 (`postgresql-x64-19` on `x86_64-windows`, MSVC 19.44, 64-bit)  
**Target Database:** `civilempire` (`127.0.0.1:5432`)  
**ORM / Runtime:** NestJS 11 + TypeORM `0.3.20` (`pg 8.13.1`, `TYPEORM_SYNCHRONIZE=false`)  
**Audit / Deliverables:**
1. [PostgreSQL_Integration_Audit.md](file:///E:/UnityProjects/CivilEmpire/Docs/PostgreSQL_Integration_Audit.md)
2. [PostgreSQL_Integration_Report.md](file:///E:/UnityProjects/CivilEmpire/Docs/PostgreSQL_Integration_Report.md)
3. [Database_Schema_Reference.md](file:///E:/UnityProjects/CivilEmpire/Docs/Database_Schema_Reference.md)
4. [Database_Operations_Guide.md](file:///E:/UnityProjects/CivilEmpire/Docs/Database_Operations_Guide.md)

---

## 1. Status Matrix (Strictly Verified Results)

| Check / Component | Result | Notes & Observed Evidence |
|---|---|---|
| PostgreSQL 19 Service (`postgresql-x64-19`) | **PASSED** | Running on `127.0.0.1:5432`; queried `PostgreSQL 19.0` & `current_database() = 'civilempire'` |
| `.env` Loading & Config Validation (`dotenv`) | **PASSED** | `env.config.ts`, `main.ts`, `app.module.ts`, `data-source.ts` load `Backend/.env`; passwords redacted cleanly via `redactDatabaseUrl` |
| Fail-Fast Mandatory Postgres Mode | **PASSED** | When `USE_POSTGRES=true`, `AppModule.onModuleInit` runs `SELECT 1` and services throw `InternalServerErrorException` instead of falling back to memory |
| Pre-Migration SQL Backup | **PASSED** | Created `Backend/backups/civilempire_pre_migration.sql` via `pg_dump.exe` (`pg_dump_ok=True`) |
| TypeORM Migrations Execution | **PASSED** | All 3 migrations executed cleanly (`InitialCoreGameplaySchema1765000000000`, `Phase11ETradingAndRentals1766000000000`, `AuthRoomsConstraintsAndIndexes1767000000000`) |
| Entity Registration | **PASSED** | All 27 domain entities registered in `AppModule` & `AppDataSource` (`entityMetadatas.length === 27`; 28 public tables incl. `migrations`) |
| Seeded Data Idempotency | **PASSED** | `EconomyService.onModuleInit` & `MultiplayerSessionService.onModuleInit` idempotently seeded 13 `land_plots`, 1 `contracts`, and 2 civic `multiplayer_rooms` via `ON CONFLICT DO NOTHING` (`orIgnore`) |
| Atomic Transactions & Rollback | **PASSED** | Single-TX `DataSource.transaction` + `pessimistic_write` verified in Jest & live DB (`simulateFailAfterDebit` rolled back buyer wallet & listing stock identically) |
| Idempotency & Double-Booking Guards | **PASSED** | DB `uq_trade_idempotency`, `uq_transactions_idem_key`, `uq_rental_active_equipment`, `uq_player_inventory_player_mat` enforced across restarts |
| Admin Auth Fix (`AdminController`) | **PASSED** | `assertAdmin` rejects missing or invalid `x-admin-key` (`economy.spec.ts` verifies missing & wrong keys throw `UnauthorizedException`) |
| Backend TypeScript Build (`npm run build`) | **PASSED** | Clean `tsc -p tsconfig.json` build (`exit code 0`) |
| Backend Jest Suites (`npm test`) | **PASSED** | **6 / 6 suites, 13 / 13 tests passed** (5 unit suites + `postgres-persistence.spec.ts` against isolated `civilempire_test` DB) |
| Live Restart Persistence (Boot 1 -> Boot 2) | **PASSED** | Accounts, JWT sessions, wallets, `PLOT-RES-03`, `Cement` inventory, listings, trades, equipment, and zero duplicate trades persisted across full process restart on `civilempire` |
| Unity EditMode & PlayMode Regression | **PASSED** | **31 / 31 EditMode** & **15 / 15 PlayMode** passed (`consoleErrors: 0`), plus live Unity <-> PostgreSQL Boot 2 HUD verification |
| Redis (`127.0.0.1:6379`) | **NOT CONNECTED (OPTIONAL)** | Port `6379` closed locally; `/api/v1/health` truthfully reports `"redisConnected": false`; `RedisCacheService` falls back cleanly to TTL memory cache without breaking persistence |
| pgAdmin 4 GUI Screenshot | **BLOCKED (Not Captured)** | `pgAdmin 4` process running locally (`C:\Program Files\pgAdmin 4`), but no UI automation tool exists to isolate `pgAdmin` safely without capturing unrelated desktop areas; Unity Live HUD screenshot captured instead |

---

## 2. Live Restart Verification Evidence (`civilempire`)

- **Boot 1 (`node dist/main.js`)**:
  - `GET /api/v1/health` -> `{"status":"ok","databaseRequired":true,"databaseConnected":true,"redisConnected":false}`
  - Registered `PgLiveSeller` (`reg_71134bbe89ccc70e`) and `PgLiveBuyer` (`reg_d318f0e4a27f8c55`), bought `20x Cement`, bought `PLOT-RES-03`, created listing `LST-6E1BE587`, bought `4x Cement` with idempotency key -> `TRD-1797610462112-7001`, acquired `Excavator` (`PEQ-...`) & created rental `RLST-DC799679`.
  - Balances after Boot 1: Seller `$58,691.20`, Buyer `$148,992.00`.
- **Full Process Shutdown & Boot 2 Restart (`node dist/main.js`)**:
  - Existing Boot 1 JWT authenticated `/players/me` successfully (`reg_71134bbe89ccc70e`).
  - Registered login (`/auth/login`, `provider: 'registered'`) succeeded with `$58,691.20` preserved.
  - `PLOT-RES-03` remained owned by `reg_71134bbe89ccc70e`; `13` plots present in PostgreSQL.
  - Re-sending the exact `X-Idempotency-Key` to `POST /api/v1/trading/listings/LST-6E1BE587/purchase` returned the identical `TRD-1797610462112-7001` with Buyer wallet unchanged (`$148,992.00`).
  - Direct SQL check on `civilempire`: `player_trade_transactions` count for `TRD-1797610462112-7001` = `1` row; `players` = `2`; `land_plots` = `13`; Buyer `transactions` = `1`.

---

## 3. Unity Regression & Screenshot Evidence

- Live Unity PlayMode (`NestBackendRestWs`) signed into Boot 2 PostgreSQL account `reg_71134bbe89ccc70e`, hydrated inventory (`cementInv=10`), sales (`1`), material listings (`1`), and equipment rentals (`1`), rendering the green `[LIVE BACKEND]` banner in `CivilEmpireHUD`:
  - Screenshot: `Docs/screenshots/unity_live_postgres_hud.png`
- Simulated sandbox offline isolation verified cleanly via `Phase11EPlayerTradingPlayTests` (`[SIMULATED SANDBOX]` banner, zero overwriting of PostgreSQL state).

---

## 4. Remaining Infrastructure Notes

1. **Redis Server (Optional)**: Start a local Redis instance on `127.0.0.1:6379` (or set `REDIS_URL`) to switch `redisConnected` from `false` to `true` for distributed cross-instance cache/idempotency locking (`SET ... NX EX`).
2. **Pre-Migration Backup Artifact**: `Backend/backups/civilempire_pre_migration.sql` was generated prior to migration execution. Consider excluding `Backend/backups/` in `.gitignore` if future binary/SQL backups are kept locally.
