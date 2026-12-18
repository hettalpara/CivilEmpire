import { MigrationInterface, QueryRunner } from 'typeorm';

export class AuthRoomsConstraintsAndIndexes1767000000000 implements MigrationInterface {
  name = 'AuthRoomsConstraintsAndIndexes1767000000000';

  public async up(queryRunner: QueryRunner): Promise<void> {
    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "registered_accounts" (
        "playerId" varchar(64) PRIMARY KEY,
        "emailNormalized" varchar(160) NOT NULL,
        "username" varchar(64) NOT NULL,
        "passwordSalt" varchar(64) NOT NULL,
        "passwordHash" varchar(160) NOT NULL,
        "createdUtc" varchar(48) NOT NULL
      );
      CREATE UNIQUE INDEX IF NOT EXISTS "uq_registered_accounts_email" ON "registered_accounts" ("emailNormalized");
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "player_online_profiles" (
        "playerId" varchar(64) PRIMARY KEY,
        "username" varchar(64) NOT NULL,
        "displayName" varchar(96) NOT NULL,
        "companyName" varchar(120) NOT NULL DEFAULT '',
        "primaryProfession" varchar(48) NOT NULL DEFAULT 'CivilEngineer',
        "bio" text NOT NULL DEFAULT '',
        "level" int NOT NULL DEFAULT 1,
        "xp" int NOT NULL DEFAULT 0,
        "presenceState" varchar(24) NOT NULL DEFAULT 'Online',
        "activeRoomId" varchar(64),
        "lastHeartbeatUtc" varchar(48) NOT NULL,
        "isPublicProfile" boolean NOT NULL DEFAULT true,
        "updatedAt" TIMESTAMP NOT NULL DEFAULT now()
      );
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "multiplayer_rooms" (
        "roomId" varchar(64) PRIMARY KEY,
        "roomName" varchar(120) NOT NULL,
        "hostPlayerId" varchar(64) NOT NULL,
        "hostDisplayName" varchar(96) NOT NULL,
        "privacy" varchar(16) NOT NULL DEFAULT 'Public',
        "joinCodeHash" varchar(128),
        "maxPlayers" int NOT NULL DEFAULT 8,
        "region" varchar(32) NOT NULL DEFAULT 'global',
        "gameMode" varchar(32) NOT NULL DEFAULT 'Multiplayer',
        "providerKind" varchar(32) NOT NULL DEFAULT 'NestBackend',
        "state" varchar(24) NOT NULL DEFAULT 'Lobby',
        "isSystemPersistent" boolean NOT NULL DEFAULT false,
        "createdUtc" varchar(48) NOT NULL
      );
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "auth_sessions" (
        "sessionId" varchar(64) PRIMARY KEY,
        "playerId" varchar(64) NOT NULL,
        "issuedUtc" varchar(48) NOT NULL,
        "expiresAtMs" bigint NOT NULL,
        "revoked" boolean NOT NULL DEFAULT false
      );
      CREATE INDEX IF NOT EXISTS "idx_auth_sessions_player" ON "auth_sessions" ("playerId");
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "coop_activities" (
        "activityId" varchar(64) PRIMARY KEY,
        "projectId" varchar(64) NOT NULL,
        "actorId" varchar(64) NOT NULL,
        "actorName" varchar(96) NOT NULL,
        "message" text NOT NULL,
        "timestampUtc" varchar(48) NOT NULL,
        "createdAt" TIMESTAMP NOT NULL DEFAULT now()
      );
      CREATE INDEX IF NOT EXISTS "idx_coop_activities_proj" ON "coop_activities" ("projectId", "createdAt" DESC);
    `);

    // Unique constraints & performance indexes on core & Phase 11E tables
    await queryRunner.query(`
      CREATE UNIQUE INDEX IF NOT EXISTS "uq_player_inventory_player_mat" ON "player_inventory" ("playerId", "materialType");
      CREATE UNIQUE INDEX IF NOT EXISTS "uq_transactions_idem_key" ON "transactions" ("idempotencyKey") WHERE "idempotencyKey" IS NOT NULL;
      CREATE UNIQUE INDEX IF NOT EXISTS "uq_rental_active_equipment" ON "equipment_rental_bookings" ("equipmentId") WHERE "status" = 'Active';

      CREATE INDEX IF NOT EXISTS "idx_land_plots_owner_status" ON "land_plots" ("ownerId", "status");
      CREATE INDEX IF NOT EXISTS "idx_loans_player" ON "loans" ("playerId");
      CREATE INDEX IF NOT EXISTS "idx_transactions_player" ON "transactions" ("playerId", "createdAt" DESC);
      CREATE INDEX IF NOT EXISTS "idx_certs_owner" ON "ownership_certificates" ("ownerId");
      CREATE INDEX IF NOT EXISTS "idx_anti_cheat_player" ON "anti_cheat_events" ("playerId", "createdAt" DESC);
      CREATE INDEX IF NOT EXISTS "idx_worker_prof_avail" ON "online_worker_profiles" ("profession", "availabilityStatus");
      CREATE INDEX IF NOT EXISTS "idx_job_postings_emp_status" ON "employer_job_postings" ("employerId", "status");
      CREATE INDEX IF NOT EXISTS "idx_job_bids_job_worker" ON "job_bid_applications" ("jobId", "workerId");
      CREATE INDEX IF NOT EXISTS "idx_emp_contracts_worker_status" ON "employment_contracts" ("workerId", "status");
      CREATE INDEX IF NOT EXISTS "idx_work_records_contract" ON "employment_work_records" ("contractId");
      CREATE INDEX IF NOT EXISTS "idx_coop_proj_owner" ON "coop_projects" ("ownerId", "plotId");
      CREATE INDEX IF NOT EXISTS "idx_coop_members_proj_player" ON "coop_project_members" ("projectId", "playerId");
      CREATE INDEX IF NOT EXISTS "idx_coop_tasks_proj_stage" ON "coop_construction_tasks" ("projectId", "stageIndex");
      CREATE INDEX IF NOT EXISTS "idx_mat_listings_seller" ON "player_material_listings" ("sellerId", "status");
      CREATE INDEX IF NOT EXISTS "idx_trade_tx_participants" ON "player_trade_transactions" ("buyerId", "sellerId");
      CREATE INDEX IF NOT EXISTS "idx_owned_eq_owner" ON "player_owned_equipment" ("ownerId");
      CREATE INDEX IF NOT EXISTS "idx_rental_list_equip_status" ON "equipment_rental_listings" ("equipmentId", "ownerId", "status");
      CREATE INDEX IF NOT EXISTS "idx_marketplace_reviews_seller" ON "marketplace_reviews" ("sellerId");
    `);

    // Referential integrity constraints (idempotent DO blocks)
    await queryRunner.query(`
      DO $$
      BEGIN
        IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'fk_coop_members_project') THEN
          ALTER TABLE "coop_project_members" ADD CONSTRAINT "fk_coop_members_project" FOREIGN KEY ("projectId") REFERENCES "coop_projects"("projectId") ON DELETE CASCADE;
        END IF;
        IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'fk_coop_tasks_project') THEN
          ALTER TABLE "coop_construction_tasks" ADD CONSTRAINT "fk_coop_tasks_project" FOREIGN KEY ("projectId") REFERENCES "coop_projects"("projectId") ON DELETE CASCADE;
        END IF;
        IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'fk_coop_activities_project') THEN
          ALTER TABLE "coop_activities" ADD CONSTRAINT "fk_coop_activities_project" FOREIGN KEY ("projectId") REFERENCES "coop_projects"("projectId") ON DELETE CASCADE;
        END IF;
        IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'fk_trade_tx_listing') THEN
          ALTER TABLE "player_trade_transactions" ADD CONSTRAINT "fk_trade_tx_listing" FOREIGN KEY ("listingId") REFERENCES "player_material_listings"("listingId") ON DELETE RESTRICT;
        END IF;
        IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'fk_rental_listing_equipment') THEN
          ALTER TABLE "equipment_rental_listings" ADD CONSTRAINT "fk_rental_listing_equipment" FOREIGN KEY ("equipmentId") REFERENCES "player_owned_equipment"("equipmentId") ON DELETE CASCADE;
        END IF;
        IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'fk_rental_booking_listing') THEN
          ALTER TABLE "equipment_rental_bookings" ADD CONSTRAINT "fk_rental_booking_listing" FOREIGN KEY ("rentalListingId") REFERENCES "equipment_rental_listings"("rentalListingId") ON DELETE RESTRICT;
        END IF;
        IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'fk_job_bids_job') THEN
          ALTER TABLE "job_bid_applications" ADD CONSTRAINT "fk_job_bids_job" FOREIGN KEY ("jobId") REFERENCES "employer_job_postings"("jobId") ON DELETE CASCADE;
        END IF;
        IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'fk_work_records_contract') THEN
          ALTER TABLE "employment_work_records" ADD CONSTRAINT "fk_work_records_contract" FOREIGN KEY ("contractId") REFERENCES "employment_contracts"("contractId") ON DELETE CASCADE;
        END IF;
      END $$;
    `);
  }

  public async down(queryRunner: QueryRunner): Promise<void> {
    await queryRunner.query(`
      ALTER TABLE IF EXISTS "employment_work_records" DROP CONSTRAINT IF EXISTS "fk_work_records_contract";
      ALTER TABLE IF EXISTS "job_bid_applications" DROP CONSTRAINT IF EXISTS "fk_job_bids_job";
      ALTER TABLE IF EXISTS "equipment_rental_bookings" DROP CONSTRAINT IF EXISTS "fk_rental_booking_listing";
      ALTER TABLE IF EXISTS "equipment_rental_listings" DROP CONSTRAINT IF EXISTS "fk_rental_listing_equipment";
      ALTER TABLE IF EXISTS "player_trade_transactions" DROP CONSTRAINT IF EXISTS "fk_trade_tx_listing";
      ALTER TABLE IF EXISTS "coop_activities" DROP CONSTRAINT IF EXISTS "fk_coop_activities_project";
      ALTER TABLE IF EXISTS "coop_construction_tasks" DROP CONSTRAINT IF EXISTS "fk_coop_tasks_project";
      ALTER TABLE IF EXISTS "coop_project_members" DROP CONSTRAINT IF EXISTS "fk_coop_members_project";

      DROP INDEX IF EXISTS "uq_rental_active_equipment";
      DROP INDEX IF EXISTS "uq_transactions_idem_key";
      DROP INDEX IF EXISTS "uq_player_inventory_player_mat";

      DROP TABLE IF EXISTS "coop_activities";
      DROP TABLE IF EXISTS "auth_sessions";
      DROP TABLE IF EXISTS "multiplayer_rooms";
      DROP TABLE IF EXISTS "player_online_profiles";
      DROP TABLE IF EXISTS "registered_accounts";
    `);
  }
}
