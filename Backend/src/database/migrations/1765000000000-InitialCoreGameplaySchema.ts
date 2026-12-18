import { MigrationInterface, QueryRunner } from 'typeorm';

export class InitialCoreGameplaySchema1765000000000 implements MigrationInterface {
  name = 'InitialCoreGameplaySchema1765000000000';

  public async up(queryRunner: QueryRunner): Promise<void> {
    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "players" (
        "id" varchar(64) PRIMARY KEY,
        "username" varchar(64) NOT NULL,
        "firebaseUid" varchar(128),
        "deviceId" varchar(128),
        "role" varchar(32) NOT NULL DEFAULT 'OwnerEngineer',
        "gameMode" varchar(32) NOT NULL DEFAULT 'Career',
        "cashBalance" double precision NOT NULL DEFAULT 150000,
        "creditScore" int NOT NULL DEFAULT 640,
        "xp" int NOT NULL DEFAULT 0,
        "unlockedWorkerSlots" int NOT NULL DEFAULT 4,
        "companyTier" varchar(48) NOT NULL DEFAULT 'SoloContractor',
        "isFrozen" boolean NOT NULL DEFAULT false,
        "createdAt" TIMESTAMP NOT NULL DEFAULT now(),
        "updatedAt" TIMESTAMP NOT NULL DEFAULT now()
      );
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "land_plots" (
        "plotId" varchar(48) PRIMARY KEY,
        "displayName" varchar(96) NOT NULL,
        "district" varchar(64) NOT NULL DEFAULT 'Oakwood Residential District',
        "zone" varchar(32) NOT NULL,
        "lengthMeters" double precision NOT NULL DEFAULT 22,
        "widthMeters" double precision NOT NULL DEFAULT 22,
        "areaSqm" double precision NOT NULL DEFAULT 484,
        "basePrice" double precision NOT NULL,
        "price" double precision NOT NULL,
        "maxFloors" int NOT NULL,
        "status" varchar(24) NOT NULL DEFAULT 'Available',
        "roadAccess" varchar(64) NOT NULL DEFAULT 'Paved Boulevard Frontage',
        "restrictions" varchar(160) NOT NULL DEFAULT 'Standard civic setback & height code',
        "ownerId" varchar(64),
        "ownerName" varchar(96),
        "deedId" varchar(64),
        "isMortgaged" boolean NOT NULL DEFAULT false,
        "isRented" boolean NOT NULL DEFAULT false,
        "currentStage" int NOT NULL DEFAULT 0,
        "stageProgress01" double precision NOT NULL DEFAULT 0,
        "permitStatus" varchar(32) NOT NULL DEFAULT 'NotApplied',
        "inspectionStatus" varchar(32) NOT NULL DEFAULT 'None'
      );
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "loans" (
        "loanId" varchar(64) PRIMARY KEY,
        "playerId" varchar(64) NOT NULL,
        "bankId" varchar(48) NOT NULL,
        "bankName" varchar(96) NOT NULL,
        "principal" double precision NOT NULL,
        "annualInterestRate" double precision NOT NULL,
        "totalMonths" int NOT NULL,
        "remainingMonths" int NOT NULL,
        "monthlyEmi" double precision NOT NULL,
        "remainingPrincipal" double precision NOT NULL,
        "missedPayments" int NOT NULL DEFAULT 0,
        "isClosed" boolean NOT NULL DEFAULT false
      );
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "player_inventory" (
        "id" uuid PRIMARY KEY DEFAULT gen_random_uuid(),
        "playerId" varchar(64) NOT NULL,
        "materialType" varchar(32) NOT NULL,
        "quantity" int NOT NULL DEFAULT 0
      );
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "contracts" (
        "contractId" varchar(64) PRIMARY KEY,
        "issuerId" varchar(64) NOT NULL,
        "issuerName" varchar(96) NOT NULL,
        "plotId" varchar(48) NOT NULL,
        "title" varchar(160) NOT NULL,
        "zone" varchar(32) NOT NULL,
        "rewardBudget" double precision NOT NULL,
        "requiredFloors" int NOT NULL DEFAULT 2,
        "winningBidderId" varchar(64),
        "winningBidderName" varchar(96),
        "winningBidAmount" double precision NOT NULL DEFAULT 0,
        "isCooperative" boolean NOT NULL DEFAULT true,
        "isCompleted" boolean NOT NULL DEFAULT false
      );
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "anti_cheat_events" (
        "id" uuid PRIMARY KEY DEFAULT gen_random_uuid(),
        "playerId" varchar(64) NOT NULL,
        "eventType" varchar(64) NOT NULL,
        "severity" varchar(24) NOT NULL,
        "details" text NOT NULL,
        "createdAt" TIMESTAMP NOT NULL DEFAULT now()
      );
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "transactions" (
        "transactionId" varchar(64) PRIMARY KEY,
        "playerId" varchar(64) NOT NULL,
        "type" varchar(16) NOT NULL,
        "amount" double precision NOT NULL,
        "balanceAfter" double precision NOT NULL,
        "reason" varchar(160) NOT NULL,
        "plotId" varchar(48),
        "idempotencyKey" varchar(96),
        "createdAt" TIMESTAMP NOT NULL DEFAULT now()
      );
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "ownership_certificates" (
        "certificateNumber" varchar(64) PRIMARY KEY,
        "deedId" varchar(64) NOT NULL,
        "ownerId" varchar(64) NOT NULL,
        "ownerName" varchar(96) NOT NULL,
        "plotId" varchar(48) NOT NULL,
        "district" varchar(64) NOT NULL,
        "landAreaSqm" double precision NOT NULL,
        "zone" varchar(32) NOT NULL,
        "purchasePrice" double precision NOT NULL,
        "transactionId" varchar(64) NOT NULL,
        "verificationCode" varchar(48) NOT NULL,
        "verificationStatus" varchar(32) NOT NULL DEFAULT 'VERIFIED (IN-GAME)',
        "issuedAt" TIMESTAMP NOT NULL DEFAULT now()
      );
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "online_worker_profiles" (
        "playerId" varchar(64) PRIMARY KEY,
        "username" varchar(64) NOT NULL,
        "profession" varchar(48) NOT NULL DEFAULT 'CivilEngineer',
        "skillsCsv" varchar(240) NOT NULL DEFAULT 'Site Management, Blueprint Reading',
        "experienceYears" int NOT NULL DEFAULT 1,
        "level" int NOT NULL DEFAULT 1,
        "xp" int NOT NULL DEFAULT 0,
        "rating" double precision NOT NULL DEFAULT 4.5,
        "ratingCount" int NOT NULL DEFAULT 0,
        "completedJobsCount" int NOT NULL DEFAULT 0,
        "availabilityStatus" varchar(24) NOT NULL DEFAULT 'Available',
        "expectedWage" double precision NOT NULL DEFAULT 350,
        "preferredPaymentType" varchar(24) NOT NULL DEFAULT 'Daily',
        "employmentStatus" varchar(32) NOT NULL DEFAULT 'Available',
        "activeContractId" varchar(64),
        "portfolioSummary" text NOT NULL DEFAULT '',
        "workHistoryJson" text NOT NULL DEFAULT '[]',
        "updatedAt" TIMESTAMP NOT NULL DEFAULT now()
      );
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "employer_job_postings" (
        "jobId" varchar(64) PRIMARY KEY,
        "employerId" varchar(64) NOT NULL,
        "employerName" varchar(96) NOT NULL,
        "title" varchar(120) NOT NULL,
        "description" text NOT NULL,
        "projectId" varchar(64) NOT NULL,
        "plotId" varchar(48) NOT NULL,
        "requiredProfession" varchar(48) NOT NULL,
        "requiredSkillLevel" int NOT NULL DEFAULT 1,
        "requiredExperienceYears" int NOT NULL DEFAULT 0,
        "workersNeeded" int NOT NULL DEFAULT 1,
        "workersHiredCount" int NOT NULL DEFAULT 0,
        "paymentType" varchar(24) NOT NULL DEFAULT 'Daily',
        "offeredWage" double precision NOT NULL,
        "estimatedDurationDays" int NOT NULL DEFAULT 3,
        "location" varchar(120) NOT NULL DEFAULT 'CivilCity District',
        "requiredStartDateUtc" varchar(48) NOT NULL,
        "status" varchar(24) NOT NULL DEFAULT 'Open',
        "createdAt" TIMESTAMP NOT NULL DEFAULT now()
      );
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "job_bid_applications" (
        "bidId" varchar(64) PRIMARY KEY,
        "jobId" varchar(64) NOT NULL,
        "employerId" varchar(64) NOT NULL,
        "workerId" varchar(64) NOT NULL,
        "workerName" varchar(96) NOT NULL,
        "workerProfession" varchar(48) NOT NULL,
        "proposedWage" double precision NOT NULL,
        "counterWage" double precision NOT NULL DEFAULT 0,
        "coverMessage" varchar(240) NOT NULL DEFAULT '',
        "employerNote" varchar(240) NOT NULL DEFAULT '',
        "status" varchar(24) NOT NULL DEFAULT 'Submitted',
        "expiresAtUtc" varchar(48) NOT NULL,
        "createdAt" TIMESTAMP NOT NULL DEFAULT now()
      );
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "employment_contracts" (
        "contractId" varchar(64) PRIMARY KEY,
        "jobId" varchar(64) NOT NULL,
        "bidId" varchar(64) NOT NULL,
        "employerId" varchar(64) NOT NULL,
        "employerName" varchar(96) NOT NULL,
        "workerId" varchar(64) NOT NULL,
        "workerName" varchar(96) NOT NULL,
        "projectId" varchar(64) NOT NULL,
        "plotId" varchar(48) NOT NULL,
        "jobTitle" varchar(120) NOT NULL,
        "profession" varchar(48) NOT NULL,
        "paymentType" varchar(24) NOT NULL,
        "agreedWage" double precision NOT NULL,
        "durationDays" int NOT NULL DEFAULT 1,
        "responsibilities" varchar(240) NOT NULL DEFAULT '',
        "status" varchar(24) NOT NULL DEFAULT 'Active',
        "totalHoursWorked" double precision NOT NULL DEFAULT 0,
        "totalPaidAmount" double precision NOT NULL DEFAULT 0,
        "employerRating" int NOT NULL DEFAULT 0,
        "createdAt" TIMESTAMP NOT NULL DEFAULT now(),
        "updatedAt" TIMESTAMP NOT NULL DEFAULT now()
      );
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "employment_work_records" (
        "recordId" varchar(64) PRIMARY KEY,
        "contractId" varchar(64) NOT NULL,
        "employerId" varchar(64) NOT NULL,
        "workerId" varchar(64) NOT NULL,
        "workerName" varchar(96) NOT NULL,
        "plotId" varchar(48) NOT NULL,
        "hoursWorked" double precision NOT NULL,
        "taskSummary" varchar(200) NOT NULL,
        "calculatedWage" double precision NOT NULL DEFAULT 0,
        "approvalStatus" varchar(24) NOT NULL DEFAULT 'PendingApproval',
        "payrollTransactionId" varchar(64),
        "loggedAt" TIMESTAMP NOT NULL DEFAULT now()
      );
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "coop_projects" (
        "projectId" varchar(64) PRIMARY KEY,
        "plotId" varchar(48) NOT NULL,
        "ownerId" varchar(64) NOT NULL,
        "ownerName" varchar(96) NOT NULL,
        "projectName" varchar(120) NOT NULL,
        "buildingType" varchar(32) NOT NULL DEFAULT 'Residential',
        "floors" int NOT NULL DEFAULT 2,
        "currentStageIndex" int NOT NULL DEFAULT 0,
        "currentStageName" varchar(48) NOT NULL DEFAULT 'Site preparation',
        "stageProgress01" double precision NOT NULL DEFAULT 0,
        "isPaused" boolean NOT NULL DEFAULT false,
        "isCompleted" boolean NOT NULL DEFAULT false,
        "seqTick" int NOT NULL DEFAULT 1,
        "sharedMaterialsJson" text NOT NULL DEFAULT '{}',
        "equipmentReservationsJson" text NOT NULL DEFAULT '[]',
        "createdAt" TIMESTAMP NOT NULL DEFAULT now(),
        "updatedAt" TIMESTAMP NOT NULL DEFAULT now()
      );
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "coop_project_members" (
        "id" varchar(96) PRIMARY KEY,
        "projectId" varchar(64) NOT NULL,
        "playerId" varchar(64) NOT NULL,
        "username" varchar(96) NOT NULL,
        "profession" varchar(48) NOT NULL DEFAULT 'CivilEngineer',
        "role" varchar(32) NOT NULL DEFAULT 'Worker',
        "responsibility" varchar(160) NOT NULL DEFAULT 'General construction support',
        "status" varchar(24) NOT NULL DEFAULT 'Active',
        "joinedAt" TIMESTAMP NOT NULL DEFAULT now(),
        "lastActiveAt" TIMESTAMP NOT NULL DEFAULT now()
      );
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "coop_construction_tasks" (
        "taskId" varchar(64) PRIMARY KEY,
        "projectId" varchar(64) NOT NULL,
        "stageIndex" int NOT NULL,
        "stageName" varchar(64) NOT NULL,
        "title" varchar(120) NOT NULL,
        "requiredProfession" varchar(48) NOT NULL,
        "assignedPlayerId" varchar(64),
        "assignedPlayerName" varchar(96),
        "status" varchar(24) NOT NULL DEFAULT 'Pending',
        "progress01" double precision NOT NULL DEFAULT 0,
        "startedAtUtc" varchar(48),
        "completedAtUtc" varchar(48),
        "workRecordsJson" text NOT NULL DEFAULT '[]',
        "seqTick" int NOT NULL DEFAULT 1
      );
    `);
  }

  public async down(queryRunner: QueryRunner): Promise<void> {
    await queryRunner.query(`DROP TABLE IF EXISTS "coop_construction_tasks";`);
    await queryRunner.query(`DROP TABLE IF EXISTS "coop_project_members";`);
    await queryRunner.query(`DROP TABLE IF EXISTS "coop_projects";`);
    await queryRunner.query(`DROP TABLE IF EXISTS "employment_work_records";`);
    await queryRunner.query(`DROP TABLE IF EXISTS "employment_contracts";`);
    await queryRunner.query(`DROP TABLE IF EXISTS "job_bid_applications";`);
    await queryRunner.query(`DROP TABLE IF EXISTS "employer_job_postings";`);
    await queryRunner.query(`DROP TABLE IF EXISTS "online_worker_profiles";`);
    await queryRunner.query(`DROP TABLE IF EXISTS "ownership_certificates";`);
    await queryRunner.query(`DROP TABLE IF EXISTS "transactions";`);
    await queryRunner.query(`DROP TABLE IF EXISTS "anti_cheat_events";`);
    await queryRunner.query(`DROP TABLE IF EXISTS "contracts";`);
    await queryRunner.query(`DROP TABLE IF EXISTS "player_inventory";`);
    await queryRunner.query(`DROP TABLE IF EXISTS "loans";`);
    await queryRunner.query(`DROP TABLE IF EXISTS "land_plots";`);
    await queryRunner.query(`DROP TABLE IF EXISTS "players";`);
  }
}
