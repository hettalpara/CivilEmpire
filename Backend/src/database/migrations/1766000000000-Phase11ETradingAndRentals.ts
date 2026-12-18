import { MigrationInterface, QueryRunner } from 'typeorm';

export class Phase11ETradingAndRentals1766000000000 implements MigrationInterface {
  name = 'Phase11ETradingAndRentals1766000000000';

  public async up(queryRunner: QueryRunner): Promise<void> {
    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "player_material_listings" (
        "listingId" varchar(64) PRIMARY KEY,
        "sellerId" varchar(64) NOT NULL,
        "sellerName" varchar(96) NOT NULL,
        "materialType" varchar(32) NOT NULL,
        "qualityGrade" varchar(24) NOT NULL DEFAULT 'Standard',
        "initialQuantity" int NOT NULL,
        "availableQuantity" int NOT NULL,
        "reservedQuantity" int NOT NULL DEFAULT 0,
        "unitPrice" double precision NOT NULL,
        "location" varchar(120) NOT NULL DEFAULT 'Central Civic Depot',
        "status" varchar(24) NOT NULL DEFAULT 'Active',
        "createdAt" TIMESTAMP NOT NULL DEFAULT now(),
        "updatedAt" TIMESTAMP NOT NULL DEFAULT now()
      );
      CREATE INDEX IF NOT EXISTS "idx_mat_listings_status_mat" ON "player_material_listings" ("status", "materialType");
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "player_trade_transactions" (
        "transactionId" varchar(64) PRIMARY KEY,
        "listingId" varchar(64) NOT NULL,
        "sellerId" varchar(64) NOT NULL,
        "sellerName" varchar(96) NOT NULL,
        "buyerId" varchar(64) NOT NULL,
        "buyerName" varchar(96) NOT NULL,
        "materialType" varchar(32) NOT NULL,
        "qualityGrade" varchar(24) NOT NULL,
        "quantity" int NOT NULL,
        "unitPrice" double precision NOT NULL,
        "subtotal" double precision NOT NULL,
        "taxAmount" double precision NOT NULL,
        "platformFee" double precision NOT NULL,
        "totalBuyerCharged" double precision NOT NULL,
        "netSellerPayout" double precision NOT NULL,
        "targetPlotId" varchar(48) NOT NULL DEFAULT 'WAREHOUSE',
        "deliveryStatus" varchar(32) NOT NULL DEFAULT 'PendingDispatch',
        "disputeStatus" varchar(24) NOT NULL DEFAULT 'None',
        "disputeReason" varchar(240) NOT NULL DEFAULT '',
        "idempotencyKey" varchar(96),
        "fraudFlag" boolean NOT NULL DEFAULT false,
        "createdAt" TIMESTAMP NOT NULL DEFAULT now(),
        "updatedAt" TIMESTAMP NOT NULL DEFAULT now()
      );
      CREATE UNIQUE INDEX IF NOT EXISTS "uq_trade_idempotency" ON "player_trade_transactions" ("idempotencyKey") WHERE "idempotencyKey" IS NOT NULL;
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "player_owned_equipment" (
        "equipmentId" varchar(64) PRIMARY KEY,
        "ownerId" varchar(64) NOT NULL,
        "ownerName" varchar(96) NOT NULL,
        "equipmentType" varchar(48) NOT NULL,
        "displayName" varchar(96) NOT NULL,
        "purchasePrice" double precision NOT NULL,
        "condition01" double precision NOT NULL DEFAULT 1.0,
        "isListedForRent" boolean NOT NULL DEFAULT false,
        "activeRentalId" varchar(64),
        "createdAt" TIMESTAMP NOT NULL DEFAULT now(),
        "updatedAt" TIMESTAMP NOT NULL DEFAULT now()
      );
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "equipment_rental_listings" (
        "rentalListingId" varchar(64) PRIMARY KEY,
        "equipmentId" varchar(64) NOT NULL,
        "ownerId" varchar(64) NOT NULL,
        "ownerName" varchar(96) NOT NULL,
        "equipmentType" varchar(48) NOT NULL,
        "equipmentName" varchar(96) NOT NULL,
        "condition01" double precision NOT NULL DEFAULT 1.0,
        "hourlyRate" double precision NOT NULL,
        "dailyRate" double precision NOT NULL,
        "projectRate" double precision NOT NULL,
        "location" varchar(120) NOT NULL DEFAULT 'CivilCity Yard',
        "status" varchar(24) NOT NULL DEFAULT 'Available',
        "createdAt" TIMESTAMP NOT NULL DEFAULT now(),
        "updatedAt" TIMESTAMP NOT NULL DEFAULT now()
      );
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "equipment_rental_bookings" (
        "rentalId" varchar(64) PRIMARY KEY,
        "rentalListingId" varchar(64) NOT NULL,
        "equipmentId" varchar(64) NOT NULL,
        "ownerId" varchar(64) NOT NULL,
        "ownerName" varchar(96) NOT NULL,
        "renterId" varchar(64) NOT NULL,
        "renterName" varchar(96) NOT NULL,
        "equipmentName" varchar(96) NOT NULL,
        "pricingMode" varchar(24) NOT NULL DEFAULT 'Daily',
        "durationUnits" int NOT NULL DEFAULT 1,
        "rateApplied" double precision NOT NULL,
        "totalFee" double precision NOT NULL,
        "latePenaltyFee" double precision NOT NULL DEFAULT 0,
        "targetPlotId" varchar(48) NOT NULL DEFAULT 'WAREHOUSE',
        "status" varchar(24) NOT NULL DEFAULT 'Requested',
        "requestedAtUtc" varchar(48) NOT NULL,
        "startedAtUtc" varchar(48),
        "expectedEndAtUtc" varchar(48),
        "returnedAtUtc" varchar(48),
        "idempotencyKey" varchar(96)
      );
      CREATE INDEX IF NOT EXISTS "idx_rental_equip_status" ON "equipment_rental_bookings" ("equipmentId", "status");
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "marketplace_reviews" (
        "reviewId" varchar(64) PRIMARY KEY,
        "referenceType" varchar(24) NOT NULL,
        "referenceId" varchar(64) NOT NULL,
        "reviewerId" varchar(64) NOT NULL,
        "reviewerName" varchar(96) NOT NULL,
        "sellerId" varchar(64) NOT NULL,
        "rating" int NOT NULL,
        "comment" varchar(240) NOT NULL DEFAULT '',
        "createdAt" TIMESTAMP NOT NULL DEFAULT now()
      );
      CREATE UNIQUE INDEX IF NOT EXISTS "uq_review_ref_reviewer" ON "marketplace_reviews" ("referenceId", "reviewerId");
    `);
  }

  public async down(queryRunner: QueryRunner): Promise<void> {
    await queryRunner.query(`DROP TABLE IF EXISTS "marketplace_reviews";`);
    await queryRunner.query(`DROP TABLE IF EXISTS "equipment_rental_bookings";`);
    await queryRunner.query(`DROP TABLE IF EXISTS "equipment_rental_listings";`);
    await queryRunner.query(`DROP TABLE IF EXISTS "player_owned_equipment";`);
    await queryRunner.query(`DROP TABLE IF EXISTS "player_trade_transactions";`);
    await queryRunner.query(`DROP TABLE IF EXISTS "player_material_listings";`);
  }
}
