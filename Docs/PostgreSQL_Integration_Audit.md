# CivilEmpire — PostgreSQL Database Integration Audit (Phase 1 Read-Only)

**Project Path:** `E:\UnityProjects\CivilEmpire`  
**Audit Date:** 2026-12-18  
**Scope:** Strictly read-only inspection of `Backend/` source, configuration, entities, migrations, services, Redis cache usage, and local database/service availability before making modifications.

---

## 1. Executive Summary

The CivilEmpire NestJS backend (`civil-empire-backend@1.0.0`) already declares `@nestjs/typeorm` (`^11.0.0`), `typeorm` (`^0.3.20`), `pg` (`^8.13.1`), `ioredis` (`^5.4.2`), and 22 TypeORM entity classes in `Backend/src/database/entities.ts`. However, **PostgreSQL is not currently active at runtime or safe for production persistence** due to five critical blockers identified below:

1. **`Backend/.env` is never loaded by Node.js or TypeORM CLI** (`dotenv` is absent from `package.json`, `main.ts`, `app.module.ts`, and `data-source.ts`).
2. **Silent fallback to volatile in-memory Maps/Arrays** across all services even when `USE_POSTGRES=true` is configured in `.env`.
3. **16 out of 22 TypeORM entities have no database migrations**, while `TYPEORM_SYNCHRONIZE=false` disables auto-schema creation (`AppModule` & `AppDataSource`). Only the 6 Phase 11E tables have an explicit migration (`1766000000000-Phase11ETradingAndRentals.ts`).
4. **`MultiplayerSessionService` (`auth/register`, `auth/login`, profiles, rooms, session tokens) has zero PostgreSQL persistence**—registered accounts and active JWT sessions are lost on backend restart.
5. **Default plot/contract data (`seedDefaults`) is seeded only into memory**, not into PostgreSQL `land_plots` / `contracts`, and `/api/v1/health` does not verify or report PostgreSQL health.

---

## 2. Current Database & Cache Infrastructure

| Component | Observed Status | Evidence |
|---|---|---|
| PostgreSQL Service | **Running** (`postgresql-x64-19 - PostgreSQL Server 19`) | Windows `Get-Service`, TCP `127.0.0.1:5432` open, `C:\Program Files\PostgreSQL\19\bin\psql.exe` present (not in `PATH`) |
| Backend Runtime Target | NestJS 11 + TypeORM `0.3.20` + `pg 8.13.1` | `Backend/package.json`, `Backend/src/app.module.ts` |
| Migration Status (on disk) | 1 migration file (`Phase11ETradingAndRentals1766000000000`), compiled JS not yet executed against Postgres in this session | `Backend/src/database/migrations/1766000000000-Phase11ETradingAndRentals.ts` |
| Redis (`127.0.0.1:6379`) | **Unavailable / Closed** (`redis_6379_open=False`) | Socket connect check + prior `/api/v1/health` (`"redisConnected": false`) |
| Git Ignore Safety | `.env`, `.env.local`, `.env.*.local` ignored | `E:\UnityProjects\CivilEmpire\.gitignore` lines 62–64 |

---

## 3. Environment Configuration & Missing Wiring

Inspection of `Backend/.env` (keys & non-secret flags only; secrets redacted), `Backend/.env.example`, `Backend/package.json`, `Backend/src/main.ts`, `Backend/src/app.module.ts`, and `Backend/src/database/data-source.ts`:

| Key | `.env` Status | `.env.example` Status | Issue Identified |
|---|---|---|---|
| `PORT` | `4000` | `4000` | Loaded only if shell provides it |
| `USE_POSTGRES` | `true` | **Missing** | Omitted from `.env.example` |
| `DATABASE_URL` | Set (`<REDACTED>`) | `postgresql://postgres:postgres@127.0.0.1:5432/civil_empire` | **Database name mismatch**: `.env.example` & `data-source.ts` fallback use `civil_empire`, whereas target DB is `civilempire` |
| `TYPEORM_SYNCHRONIZE` | `false` | **Missing** | Omitted from `.env.example` |
| `REDIS_URL` | Set (`<REDACTED>`) | `redis://127.0.0.1:6379` | Redis not running locally on `6379` |
| `JWT_SECRET` | Set (`<REDACTED>`) | Dev placeholder | `app.module.ts` still has inline default dev string fallback |
| `ADMIN_API_KEY` | Set (`<REDACTED>`) | Dev placeholder | `admin.controller.ts` still has inline default string fallback + **bug**: `assertAdmin` checks `if (apiKey && ...)` allowing unauthenticated admin calls when header is omitted! |

### Critical Runtime Loader Bug
- Neither `package.json` scripts (`start`, `start:dev`, `migration:run`) nor `main.ts` / `app.module.ts` / `data-source.ts` load `.env` (`dotenv` is not installed).
- When starting with `node dist/main.js`, `process.env.USE_POSTGRES` is `undefined`, causing `AppModule` (`dbImports`) to skip `TypeOrmModule.forRoot(...)` completely without error.
- Running `npm run migration:run` (`typeorm -d dist/database/data-source.js migration:run`) falls back to the hardcoded `data-source.ts` default `civil_empire` URL instead of `Backend/.env`.

---

## 4. Entity Registration & Migration Audit

### 4.1 Registered TypeORM Entities (`entities.ts` -> `app.module.ts` & `data-source.ts`)
All **22** existing classes in `Backend/src/database/entities.ts` are listed in both `AppModule` (`TypeOrmModule.forRoot` + `TypeOrmModule.forFeature`) and `AppDataSource`:

| Table Name | Entity Class | Migration Exists? | Missing Constraints / Indexes |
|---|---|---|---|
| `players` | `PlayerEntity` | **NO** | No index on `firebaseUid` / `username` |
| `land_plots` | `LandPlotEntity` | **NO** | No FK `ownerId -> players(id)`, no index on `ownerId` / `status` |
| `loans` | `LoanEntity` | **NO** | No FK `playerId -> players(id)`, no index on `playerId` |
| `player_inventory` | `InventoryEntity` | **NO** | **No unique index on `("playerId", "materialType")`** — concurrent inserts could duplicate rows |
| `contracts` | `ContractEntity` | **NO** | No index on `plotId` / `issuerId` |
| `anti_cheat_events` | `AntiCheatEventEntity` | **NO** | No index on `playerId` / `createdAt` |
| `transactions` | `TransactionRecordEntity` | **NO** | **No unique index on `idempotencyKey`** (partial unique index needed for DB-level duplicate protection) |
| `ownership_certificates` | `OwnershipCertificateEntity` | **NO** | No index on `ownerId`, `plotId` |
| `online_worker_profiles` | `OnlineWorkerProfileEntity` | **NO** | No index on `profession`, `availabilityStatus` |
| `employer_job_postings` | `EmployerJobPostingEntity` | **NO** | No index on `employerId`, `status`, `requiredProfession` |
| `job_bid_applications` | `JobBidApplicationEntity` | **NO** | No index on `jobId`, `workerId` |
| `employment_contracts` | `EmploymentContractEntity` | **NO** | No index on `employerId`, `workerId`, `status` |
| `employment_work_records` | `EmploymentWorkRecordEntity` | **NO** | No index on `contractId`, `approvalStatus` |
| `coop_projects` | `CoopConstructionProjectEntity` | **NO** | No index on `plotId`, `ownerId` |
| `coop_project_members` | `CoopProjectMemberEntity` | **NO** | No index on `projectId`, `playerId` |
| `coop_construction_tasks` | `CoopConstructionTaskEntity` | **NO** | No index on `projectId`, `stageIndex` |
| `player_material_listings` | `PlayerMaterialListingEntity` | **YES** (Phase 11E) | Index `idx_mat_listings_status_mat` exists; no FK/index on `sellerId` |
| `player_trade_transactions` | `PlayerTradeTransactionEntity` | **YES** (Phase 11E) | Partial unique `uq_trade_idempotency` exists; no index on `buyerId`/`sellerId` |
| `player_owned_equipment` | `PlayerOwnedEquipmentEntity` | **YES** (Phase 11E) | No index on `ownerId` |
| `equipment_rental_listings` | `EquipmentRentalListingEntity` | **YES** (Phase 11E) | No index on `equipmentId`, `ownerId`, `status` |
| `equipment_rental_bookings` | `EquipmentRentalBookingEntity` | **YES** (Phase 11E) | Index `idx_rental_equip_status` exists; missing partial unique index preventing concurrent `Active` rows for same `equipmentId` |
| `marketplace_reviews` | `MarketplaceReviewEntity` | **YES** (Phase 11E) | Unique index `uq_review_ref_reviewer` exists; no index on `sellerId` |

### 4.2 Unpersisted Domain Data (No Entities Yet)
1. **`MultiplayerSessionService`** (`multiplayer-session.service.ts`):
   - `accountsByEmail` & `accountsByPlayerId` (`RegisteredAccountRecord`: email, salted PBKDF2/scrypt hash, username) — **in-memory `Map` only**
   - `profiles` (`PlayerOnlineProfileRecord`) — **in-memory `Map` only**
   - `rooms` (`MultiplayerRoomRecord`) — **in-memory `Map` only**
   - `sessions` (`SessionTokenRecord`: `sessionId`, `playerId`, `revoked`, `expiresAtMs`) — **in-memory `Map` only**
   - *Impact*: Restarting the backend invalidates every issued JWT (`mpSessions.isSessionValid(payload.sessionId)` returns `false`) and erases all registered player logins.
2. **`CoopConstructionService` activities** (`memActivities`) — in-memory only; activity feeds vanish on restart.

---

## 5. Service Database Fallback & Transaction Risks

### 5.1 Silent In-Memory Fallback
Every TypeORM-aware service computes a runtime getter:
- `EconomyService`: `useDb` -> `Boolean(this.dataSource && this.dataSource.isInitialized && this.playerRepo)`
- `LabourMarketplaceService`: `dbWorkersAvailable` -> `Boolean(this.workerRepo && this.workerRepo.manager?.connection?.isInitialized)`
- `CoopConstructionService`: `useDb` -> `Boolean(this.dataSource && this.dataSource.isInitialized && this.projectRepo && ...)`
- `PlayerTradingService`: `useDb` -> `Boolean(this.matListRepo && this.matListRepo.manager?.connection?.isInitialized)`

If `USE_POSTGRES=true` is requested but TypeORM fails to connect or wasn't imported, services silently read/write volatile `mem*` Maps instead of failing fast with a clear startup/connection error. (Note: unit specs that intentionally omit TypeORM `DataSource` should remain supported only when `USE_POSTGRES !== 'true'` / `NODE_ENV === 'test'`.)

### 5.2 Non-Atomic Multi-Step DB Writes & Lost Memory Caches
1. **`EconomyService`**:
   - `seedDefaults()` populates only `memPlots` / `memContracts`; PostgreSQL `land_plots` / `contracts` are never seeded automatically on initialization when empty.
   - `purchasePlot` & `settleEmploymentPayroll` & `executeAtomicPlayerTransfer` properly use `dataSource.transaction` + `pessimistic_write` locks.
   - However, `takeLoan`, `buyMaterial`, and `debitPlayerDirect` do NOT wrap wallet update + child record/inventory save in `dataSource.transaction`.
   - `buyMaterial` writes `invRepo` rows without transactional `pessimistic_write` locking.
2. **`PlayerTradingService`**:
   - `createMaterialListing`, `editOrPauseListing`, `purchaseMaterialListing`, `confirmDelivery`, `cancelTradeAndRefund`, `acquireOwnedEquipment`, `createEquipmentRentalListing`, `respondToRentalRequest`, and `returnRentedEquipment` rely on in-process `activeLocks` (`Set<string>`) and in-memory `idempotencyResults` (`Map`) rather than unified DB transactions + DB idempotency lookups.
   - In `purchaseMaterialListing`, saving the updated `PlayerMaterialListingEntity`, calling `executeAtomicPlayerTransfer` (nested separate transaction), and saving `PlayerTradeTransactionEntity` happen across separate DB calls instead of one single atomic TypeORM `QueryRunner` / `transaction`. Similarly, `idempotencyResults` is lost on backend restart instead of querying `PlayerTradeTransactionEntity` / `EquipmentRentalBookingEntity` by `idempotencyKey`.
3. **`LabourMarketplaceService` & `CoopConstructionService`**:
   - Idempotency caches (`processedIdempotency`, `idempotencyCache`) are memory-only `Map`s.
   - Multi-entity updates (accepting a bid across `JobBidApplicationEntity` + `EmployerJobPostingEntity` + `EmploymentContractEntity` + `OnlineWorkerProfileEntity`; updating task + project in Co-op) are not wrapped inside single `DataSource.transaction` blocks with row-level locks.

---

## 6. Redis Cache & Locking Audit

Inspection of `Backend/src/services/redis-cache.service.ts` and callers:
- **Graceful fallback**: When Redis is unreachable (`127.0.0.1:6379` is currently down) or `NODE_ENV === 'test'`, `RedisCacheService` logs a warning (`Redis unavailable; using in-memory cache fallback.`) and falls back to `memoryFallback` `Map` with manual TTL expiry.
- **Health reporting**: `GET /api/v1/health` reports `redisConnected: this.redis.isRedisConnected()` accurately (boolean flag, currently `false`), and `AdminController.overview` includes `redisConnected`. However, `/api/v1/health` does **not** verify or report PostgreSQL connectivity (`SELECT 1` / `databaseConnected`).
- **Distributed locking & idempotency gaps**:
  - `checkIdempotency(key)` uses non-atomic `get` + `set` instead of Redis atomic `SET key '1' EX 300 NX`, and falls back to process-local memory when Redis is offline.
  - Service locks (`activeLocks` / `activeAcceptLocks` `Set<string>`) are process-local only, not Redis or PostgreSQL advisory/row locks.
  - `EconomySchedulerWorker` (`scheduler.worker.ts`) is gated by `ENABLE_BULLMQ === 'true'` and safely skips when disabled or Redis is absent.

---

## 7. Security & Hygiene Findings

- `.env` is ignored in root `.gitignore` (line 62).
- **Secrets redaction**: `Backend/.env` must never be committed or printed in logs/responses.
- **Startup connection error clarity**: Need safe URL redaction helper (`postgresql://postgres:***@127.0.0.1:5432/civilempire`) if logging connection diagnostics on startup failure.
- **Admin endpoint check bug** (observed in `AdminController.assertAdmin` line 15): `if (apiKey && apiKey !== expected)` skips validation if `x-admin-key` header is completely omitted.

---

## 8. Recommended Phased Implementation Plan (Awaiting Approval)

1. **Phase 2 — Env & Fail-Fast Config**: Add `dotenv` loading cleanly in `main.ts` & `data-source.ts`; validate `USE_POSTGRES`, `DATABASE_URL`, `TYPEORM_SYNCHRONIZE=false`, `PORT`; reject startup if `USE_POSTGRES=true` and Postgres fails to initialize (never silently fall back to memory when `USE_POSTGRES=true`); fix `.env.example` placeholders (`civilempire`, `USE_POSTGRES`, `TYPEORM_SYNCHRONIZE`) and redact passwords in logs; add `databaseConnected` check to `/api/v1/health`.
2. **Phase 3 — Entities, Missing Migrations & Constraints**: Add TypeORM entities for registered accounts, profiles, sessions, and rooms (`MultiplayerSessionService` DB persistence); create clean additive migration(s) (`1766000001000-CoreAndMultiplayerSchema.ts`, plus constraints/indexes on `player_inventory`, `transactions`, `equipment_rental_bookings`); preserve `1766000000000-Phase11ETradingAndRentals.ts` intact if already clean; inspect live `civilempire` DB before running migrations.
3. **Phase 4 — DB Persistence & Atomic Transactions**: Seed default `land_plots` & `contracts` idempotently into PostgreSQL on startup (`onModuleInit`); unify `EconomyService`, `PlayerTradingService`, `LabourMarketplaceService`, and `CoopConstructionService` multi-table mutations inside `DataSource.transaction` with `pessimistic_write` locks and DB-backed idempotency key lookup across restarts.
4. **Phase 5 — Redis Hardening**: Switch `RedisCacheService.checkIdempotency` to atomic `SET ... NX EX` when connected, keep Redis gracefully optional without pretending it is connected or replacing Postgres.
5. **Phase 6 & 7 — Automated & Live PostgreSQL Restart Persistence Tests**: Run existing unit specs + dedicated PostgreSQL integration suite (`USE_POSTGRES=true` against an isolated schema/test DB or verified non-destructive teardown), verify migration execution, pgAdmin/PostgreSQL tables & constraints, restart the NestJS server (`dist/main.js`), confirm player, login session, wallet, listing, purchase, and rental data survive restarts with zero duplicates.
6. **Phase 8 — Unity Regression Check**: Verify live Unity Client <-> NestJS+PostgreSQL (`[LIVE BACKEND]`) and offline `[SIMULATED SANDBOX]` separation, then complete remaining docs (`PostgreSQL_Integration_Report.md`, `Database_Schema_Reference.md`, `Database_Operations_Guide.md`).
