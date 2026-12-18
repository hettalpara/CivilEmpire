# CivilEmpire — PostgreSQL Database Schema Reference

**Database Engine:** PostgreSQL 19.0 (`postgresql-x64-19`)  
**Target Database:** `civilempire` (`127.0.0.1:5432`)  
**ORM / Migrations:** TypeORM `0.3.20` (`TYPEORM_SYNCHRONIZE=false`)  
**Migrations Applied:**
1. `1765000000000-InitialCoreGameplaySchema.ts` — Core 16 gameplay, economy, construction, coop, and labour tables
2. `1766000000000-Phase11ETradingAndRentals.ts` — 6 Phase 11E P2P material trading & equipment rental tables
3. `1767000000000-AuthRoomsConstraintsAndIndexes.ts` — 5 authentication/profile/session/room/coop-activity tables, unique constraints, performance indexes, and foreign keys

---

## Table Inventory (28 Total: 27 Domain Tables + `migrations`)

### 1. Authentication, Profiles, Sessions & Rooms
| Table | Entity Class | Primary Key | Unique / Constraints / Indexes | Purpose |
|---|---|---|---|---|
| `registered_accounts` | `RegisteredAccountEntity` | `playerId` (`varchar(64)`) | Unique `uq_registered_accounts_email` on `emailNormalized` | Salted `scrypt` player credentials |
| `player_online_profiles` | `PlayerOnlineProfileEntity` | `playerId` (`varchar(64)`) | — | Online identity, profession, XP/level, visibility & active room |
| `auth_sessions` | `SessionTokenEntity` | `sessionId` (`varchar(64)`) | Index `idx_auth_sessions_player` | Persistent JWT session validation & revocation (`expiresAtMs`, `revoked`) |
| `multiplayer_rooms` | `MultiplayerRoomEntity` | `roomId` (`varchar(64)`) | — | Persistent public/private rooms (`CivilCity-Global-01`, `BuildCoop-Plaza-02`, custom rooms) |

### 2. Core Economy, Land, Banking & Integrity
| Table | Entity Class | Primary Key | Key Columns / Indexes / Constraints | Purpose |
|---|---|---|---|---|
| `players` | `PlayerEntity` | `id` (`varchar(64)`) | `cashBalance`, `creditScore`, `xp`, `unlockedWorkerSlots`, `isFrozen` | Server-authoritative player economy wallet & progression |
| `land_plots` | `LandPlotEntity` | `plotId` (`varchar(48)`) | Index `idx_land_plots_owner_status` | Seeded 13 city plots, ownership, deeds, mortgages & construction stage |
| `loans` | `LoanEntity` | `loanId` (`varchar(64)`) | Index `idx_loans_player` | Active bank loans, EMI schedule & principal remaining |
| `player_inventory` | `InventoryEntity` | `id` (`uuid`) | Unique `uq_player_inventory_player_mat` (`playerId`, `materialType`) | Authoritative player material quantities |
| `transactions` | `TransactionRecordEntity` | `transactionId` (`varchar(64)`) | Index `idx_transactions_player`, Unique `uq_transactions_idem_key` (partial where non-null) | Immutable DEBIT/CREDIT wallet ledger |
| `ownership_certificates` | `OwnershipCertificateEntity` | `certificateNumber` (`varchar(64)`) | Index `idx_certs_owner` | Fictional in-game land deeds & verification codes |
| `contracts` | `ContractEntity` | `contractId` (`varchar(64)`) | — | Seeded & player-posted city construction bids |
| `anti_cheat_events` | `AntiCheatEventEntity` | `id` (`uuid`) | Index `idx_anti_cheat_player` | Tamper telemetry, replay & trade price anomaly audit log |

### 3. Labour Marketplace & Contracts (Phase 11C)
| Table | Entity Class | Primary Key | Constraints / Indexes | Purpose |
|---|---|---|---|---|
| `online_worker_profiles` | `OnlineWorkerProfileEntity` | `playerId` (`varchar(64)`) | Index `idx_worker_prof_avail` | Player skills, hourly/daily/project rates, availability & history |
| `employer_job_postings` | `EmployerJobPostingEntity` | `jobId` (`varchar(64)`) | Index `idx_job_postings_emp_status` | Employer construction job postings |
| `job_bid_applications` | `JobBidApplicationEntity` | `bidId` (`varchar(64)`) | FK `fk_job_bids_job` -> `employer_job_postings(jobId)`, Index `idx_job_bids_job_worker` | Worker bids & counteroffers |
| `employment_contracts` | `EmploymentContractEntity` | `contractId` (`varchar(64)`) | Index `idx_emp_contracts_worker_status` | Accepted employment contracts & wage totals |
| `employment_work_records` | `EmploymentWorkRecordEntity` | `recordId` (`varchar(64)`) | FK `fk_work_records_contract` -> `employment_contracts(contractId)`, Index `idx_work_records_contract` | Logged work hours, approvals & payroll links |

### 4. Cooperative Construction (Phase 11D)
| Table | Entity Class | Primary Key | Constraints / Indexes | Purpose |
|---|---|---|---|---|
| `coop_projects` | `CoopConstructionProjectEntity` | `projectId` (`varchar(64)`) | Index `idx_coop_proj_owner` | Shared project stage progression, materials JSON & equipment reservations |
| `coop_project_members` | `CoopProjectMemberEntity` | `id` (`varchar(96)`) | FK `fk_coop_members_project` -> `coop_projects(projectId)`, Index `idx_coop_members_proj_player` | Team member roles & active status |
| `coop_construction_tasks` | `CoopConstructionTaskEntity` | `taskId` (`varchar(64)`) | FK `fk_coop_tasks_project` -> `coop_projects(projectId)`, Index `idx_coop_tasks_proj_stage` | Per-stage tasks & work log records |
| `coop_activities` | `CoopActivityEntity` | `activityId` (`varchar(64)`) | FK `fk_coop_activities_project` -> `coop_projects(projectId)`, Index `idx_coop_activities_proj` | Persistent chronological project activity feed |

### 5. Player Trading & Equipment Rentals (Phase 11E)
| Table | Entity Class | Primary Key | Constraints / Indexes | Purpose |
|---|---|---|---|---|
| `player_material_listings` | `PlayerMaterialListingEntity` | `listingId` (`varchar(64)`) | Indexes `idx_mat_listings_status_mat`, `idx_mat_listings_seller` | Active/paused/cancelled P2P material listings with reserved inventory |
| `player_trade_transactions` | `PlayerTradeTransactionEntity` | `transactionId` (`varchar(64)`) | FK `fk_trade_tx_listing` -> `player_material_listings(listingId)`, Unique `uq_trade_idempotency`, Index `idx_trade_tx_participants` | Atomic P2P material trades, taxes, fees & delivery status |
| `player_owned_equipment` | `PlayerOwnedEquipmentEntity` | `equipmentId` (`varchar(64)`) | Index `idx_owned_eq_owner` | Verified machinery ownership ledger |
| `equipment_rental_listings` | `EquipmentRentalListingEntity` | `rentalListingId` (`varchar(64)`) | FK `fk_rental_listing_equipment` -> `player_owned_equipment(equipmentId)`, Index `idx_rental_list_equip_status` | Hourly/daily/project rental rate listings |
| `equipment_rental_bookings` | `EquipmentRentalBookingEntity` | `rentalId` (`varchar(64)`) | FK `fk_rental_booking_listing` -> `equipment_rental_listings(rentalListingId)`, Index `idx_rental_equip_status`, Partial Unique `uq_rental_active_equipment` (`status = 'Active'`) | Rental lifecycle, late-return penalties & DB-enforced single-active-rental guarantee |
| `marketplace_reviews` | `MarketplaceReviewEntity` | `reviewId` (`varchar(64)`) | Unique `uq_review_ref_reviewer`, Index `idx_marketplace_reviews_seller` | One verified review per completed trade or returned rental |
