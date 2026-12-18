import { MigrationInterface, QueryRunner } from 'typeorm';

export class Phase11GSecurityIdempotencyAndConstraints1769000000000 implements MigrationInterface {
  name = 'Phase11GSecurityIdempotencyAndConstraints1769000000000';

  public async up(queryRunner: QueryRunner): Promise<void> {
    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "ad_reward_claims" (
        "nonce" varchar(96) PRIMARY KEY,
        "playerId" varchar(64) NOT NULL REFERENCES "players"("id") ON DELETE CASCADE,
        "adUnitId" varchar(96) NOT NULL,
        "slotsGranted" integer NOT NULL DEFAULT 1,
        "claimedUtc" varchar(48) NOT NULL
      );
      CREATE INDEX IF NOT EXISTS "idx_ad_claims_player" ON "ad_reward_claims" ("playerId");
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "idempotency_records" (
        "compositeKey" varchar(160) PRIMARY KEY,
        "scope" varchar(48) NOT NULL,
        "playerId" varchar(64) NOT NULL,
        "idempotencyKey" varchar(96) NOT NULL,
        "responseJson" text,
        "createdAt" timestamptz NOT NULL DEFAULT now()
      );
      CREATE UNIQUE INDEX IF NOT EXISTS "uq_idem_scope_player_key"
        ON "idempotency_records" ("scope", "playerId", "idempotencyKey");
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "multiplayer_room_members" (
        "id" varchar(140) PRIMARY KEY,
        "roomId" varchar(64) NOT NULL REFERENCES "multiplayer_rooms"("roomId") ON DELETE CASCADE,
        "playerId" varchar(64) NOT NULL REFERENCES "players"("id") ON DELETE CASCADE,
        "displayName" varchar(64) NOT NULL,
        "role" varchar(32) NOT NULL DEFAULT 'Builder',
        "connectionState" varchar(24) NOT NULL DEFAULT 'Connected',
        "x" double precision NOT NULL DEFAULT 0,
        "y" double precision NOT NULL DEFAULT 0,
        "z" double precision NOT NULL DEFAULT 0,
        "lastHeartbeatMs" bigint NOT NULL DEFAULT 0,
        "updatedAt" timestamptz NOT NULL DEFAULT now()
      );
      CREATE INDEX IF NOT EXISTS "idx_room_members_room" ON "multiplayer_room_members" ("roomId");
      CREATE INDEX IF NOT EXISTS "idx_room_members_player" ON "multiplayer_room_members" ("playerId");
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "security_audit_logs" (
        "auditId" varchar(64) PRIMARY KEY,
        "actorId" varchar(64) NOT NULL,
        "category" varchar(48) NOT NULL,
        "severity" varchar(16) NOT NULL DEFAULT 'WARN',
        "summary" varchar(240) NOT NULL,
        "metadataJson" text,
        "createdAt" timestamptz NOT NULL DEFAULT now()
      );
      CREATE INDEX IF NOT EXISTS "idx_sec_audit_actor_created" ON "security_audit_logs" ("actorId", "createdAt");
    `);

    // Missing query indexes for scalability
    await queryRunner.query(`
      CREATE INDEX IF NOT EXISTS "idx_coop_members_player" ON "coop_project_members" ("playerId");
      CREATE INDEX IF NOT EXISTS "idx_rental_bookings_renter" ON "equipment_rental_bookings" ("renterId");
      CREATE INDEX IF NOT EXISTS "idx_rental_bookings_owner" ON "equipment_rental_bookings" ("ownerId");
      CREATE INDEX IF NOT EXISTS "idx_anticheat_player_created" ON "anti_cheat_events" ("playerId", "createdAt");
      CREATE UNIQUE INDEX IF NOT EXISTS "uq_rental_bookings_idem"
        ON "equipment_rental_bookings" ("idempotencyKey") WHERE "idempotencyKey" IS NOT NULL;
      CREATE UNIQUE INDEX IF NOT EXISTS "uq_coop_active_project_plot"
        ON "coop_projects" ("plotId") WHERE "isCompleted" = false;
      CREATE UNIQUE INDEX IF NOT EXISTS "uq_active_worker_contract"
        ON "employment_contracts" ("workerId") WHERE "status" = 'Active';
    `);

    // Integrity CHECK constraints (non-destructive, safely checked with DO block)
    await queryRunner.query(`
      DO $$ BEGIN
        IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'chk_players_cash_nonneg') THEN
          ALTER TABLE "players" ADD CONSTRAINT "chk_players_cash_nonneg" CHECK ("cashBalance" >= 0);
        END IF;
        IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'chk_inv_qty_nonneg') THEN
          ALTER TABLE "player_inventory" ADD CONSTRAINT "chk_inv_qty_nonneg" CHECK ("quantity" >= 0);
        END IF;
        IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'chk_mat_listing_qty_nonneg') THEN
          ALTER TABLE "player_material_listings" ADD CONSTRAINT "chk_mat_listing_qty_nonneg" CHECK ("availableQuantity" >= 0 AND "reservedQuantity" >= 0 AND "unitPrice" > 0);
        END IF;
        IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'chk_reviews_rating_range') THEN
          ALTER TABLE "marketplace_reviews" ADD CONSTRAINT "chk_reviews_rating_range" CHECK ("rating" >= 1 AND "rating" <= 5);
        END IF;
      END $$;
    `);
  }

  public async down(queryRunner: QueryRunner): Promise<void> {
    await queryRunner.query(`
      ALTER TABLE "marketplace_reviews" DROP CONSTRAINT IF EXISTS "chk_reviews_rating_range";
      ALTER TABLE "player_material_listings" DROP CONSTRAINT IF EXISTS "chk_mat_listing_qty_nonneg";
      ALTER TABLE "player_inventory" DROP CONSTRAINT IF EXISTS "chk_inv_qty_nonneg";
      ALTER TABLE "players" DROP CONSTRAINT IF EXISTS "chk_players_cash_nonneg";
    `);
    await queryRunner.query(`
      DROP INDEX IF EXISTS "uq_active_worker_contract";
      DROP INDEX IF EXISTS "uq_coop_active_project_plot";
      DROP INDEX IF EXISTS "uq_rental_bookings_idem";
      DROP INDEX IF EXISTS "idx_anticheat_player_created";
      DROP INDEX IF EXISTS "idx_rental_bookings_owner";
      DROP INDEX IF EXISTS "idx_rental_bookings_renter";
      DROP INDEX IF EXISTS "idx_coop_members_player";
    `);
    await queryRunner.query(`DROP TABLE IF EXISTS "security_audit_logs"`);
    await queryRunner.query(`DROP TABLE IF EXISTS "multiplayer_room_members"`);
    await queryRunner.query(`DROP TABLE IF EXISTS "idempotency_records"`);
    await queryRunner.query(`DROP TABLE IF EXISTS "ad_reward_claims"`);
  }
}
