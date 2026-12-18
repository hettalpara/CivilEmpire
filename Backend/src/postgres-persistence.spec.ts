import * as fs from 'fs';
import * as path from 'path';
import * as dotenv from 'dotenv';
import { DataSource } from 'typeorm';
const { Client } = require('pg');
import { Test, TestingModule } from '@nestjs/testing';
import {
  AdRewardClaimEntity,
  AntiCheatEventEntity,
  ChatMessageEntity,
  ChatReadCursorEntity,
  ChatReportEntity,
  CompanyInvitationEntity,
  CompanyMembershipEntity,
  ConstructionCompanyEntity,
  ContractEntity,
  CoopActivityEntity,
  CoopConstructionProjectEntity,
  CoopConstructionTaskEntity,
  CoopProjectMemberEntity,
  EmployerJobPostingEntity,
  EmploymentContractEntity,
  EmploymentWorkRecordEntity,
  EquipmentRentalBookingEntity,
  EquipmentRentalListingEntity,
  FriendRequestEntity,
  FriendshipEntity,
  IdempotencyRecordEntity,
  InventoryEntity,
  JobBidApplicationEntity,
  LandPlotEntity,
  LoanEntity,
  MarketplaceReviewEntity,
  MultiplayerRoomEntity,
  MultiplayerRoomMemberEntity,
  OnlineWorkerProfileEntity,
  OwnershipCertificateEntity,
  PlayerBlockEntity,
  PlayerEntity,
  PlayerMaterialListingEntity,
  PlayerNotificationEntity,
  PlayerOnlineProfileEntity,
  PlayerOwnedEquipmentEntity,
  PlayerTradeTransactionEntity,
  RegisteredAccountEntity,
  SecurityAuditLogEntity,
  SessionTokenEntity,
  TransactionRecordEntity,
} from './database/entities';
import { InitialCoreGameplaySchema1765000000000 } from './database/migrations/1765000000000-InitialCoreGameplaySchema';
import { Phase11ETradingAndRentals1766000000000 } from './database/migrations/1766000000000-Phase11ETradingAndRentals';
import { AuthRoomsConstraintsAndIndexes1767000000000 } from './database/migrations/1767000000000-AuthRoomsConstraintsAndIndexes';
import { Phase11FSocialCompaniesChatNotifications1768000000000 } from './database/migrations/1768000000000-Phase11FSocialCompaniesChatNotifications';
import { Phase11GSecurityIdempotencyAndConstraints1769000000000 } from './database/migrations/1769000000000-Phase11GSecurityIdempotencyAndConstraints';

jest.setTimeout(30000);

describe('Phase 6: PostgreSQL Integration, Migrations, Atomic Rollback & Restart Persistence', () => {
  const envPath = path.resolve(__dirname, '../.env');
  const testDbName = 'civilempire_test';
  let testDbUrl = '';
  let maintenanceUrl = '';

  beforeAll(async () => {
    if (fs.existsSync(envPath)) {
      dotenv.config({ path: envPath, override: false, quiet: true } as dotenv.DotenvConfigOptions);
    }
    const baseUrl = process.env.DATABASE_URL;
    if (!baseUrl) {
      throw new Error('DATABASE_URL missing from environment / Backend/.env for PostgreSQL integration test.');
    }

    const uTest = new URL(baseUrl);
    uTest.pathname = `/${testDbName}`;
    testDbUrl = uTest.toString();

    const uMaint = new URL(baseUrl);
    uMaint.pathname = '/postgres';
    maintenanceUrl = uMaint.toString();

    // Ensure isolated test database exists without touching production civilempire DB
    const maintClient = new Client({ connectionString: maintenanceUrl });
    await maintClient.connect();
    const existsRes = await maintClient.query('SELECT 1 FROM pg_database WHERE datname = $1', [testDbName]);
    if (existsRes.rowCount === 0) {
      await maintClient.query(`CREATE DATABASE "${testDbName}"`);
    }
    await maintClient.end();

    // Isolate test DB schema for clean repeatable run on civilempire_test ONLY
    const ds = new DataSource({
      type: 'postgres',
      url: testDbUrl,
      synchronize: false,
      entities: [
        PlayerEntity, LandPlotEntity, LoanEntity, InventoryEntity, ContractEntity,
        AntiCheatEventEntity, TransactionRecordEntity, OwnershipCertificateEntity,
        OnlineWorkerProfileEntity, EmployerJobPostingEntity, JobBidApplicationEntity,
        EmploymentContractEntity, EmploymentWorkRecordEntity,
        CoopConstructionProjectEntity, CoopProjectMemberEntity, CoopConstructionTaskEntity, CoopActivityEntity,
        PlayerMaterialListingEntity, PlayerTradeTransactionEntity, PlayerOwnedEquipmentEntity,
        EquipmentRentalListingEntity, EquipmentRentalBookingEntity, MarketplaceReviewEntity,
        RegisteredAccountEntity, PlayerOnlineProfileEntity, MultiplayerRoomEntity, SessionTokenEntity,
        FriendRequestEntity, FriendshipEntity, PlayerBlockEntity, ConstructionCompanyEntity,
        CompanyMembershipEntity, CompanyInvitationEntity, ChatMessageEntity, ChatReadCursorEntity,
        ChatReportEntity, PlayerNotificationEntity,
        AdRewardClaimEntity, IdempotencyRecordEntity, MultiplayerRoomMemberEntity, SecurityAuditLogEntity,
      ],
      migrations: [
        InitialCoreGameplaySchema1765000000000,
        Phase11ETradingAndRentals1766000000000,
        AuthRoomsConstraintsAndIndexes1767000000000,
        Phase11FSocialCompaniesChatNotifications1768000000000,
        Phase11GSecurityIdempotencyAndConstraints1769000000000,
      ],
    });
    await ds.initialize();
    await ds.runMigrations();

    // Clean only test rows inside isolated civilempire_test DB (preserving tables & migrations history)
    await ds.query(`
      TRUNCATE TABLE
        "security_audit_logs",
        "multiplayer_room_members",
        "idempotency_records",
        "ad_reward_claims",
        "marketplace_reviews",
        "player_notifications",
        "chat_reports",
        "chat_read_cursors",
        "chat_messages",
        "company_invitations",
        "company_memberships",
        "construction_companies",
        "player_blocks",
        "friendships",
        "friend_requests",
        "equipment_rental_bookings",
        "equipment_rental_listings",
        "player_owned_equipment",
        "player_trade_transactions",
        "player_material_listings",
        "coop_activities",
        "coop_construction_tasks",
        "coop_project_members",
        "coop_projects",
        "employment_work_records",
        "employment_contracts",
        "job_bid_applications",
        "employer_job_postings",
        "online_worker_profiles",
        "ownership_certificates",
        "transactions",
        "anti_cheat_events",
        "player_inventory",
        "loans",
        "contracts",
        "land_plots",
        "auth_sessions",
        "multiplayer_rooms",
        "player_online_profiles",
        "registered_accounts",
        "players"
      CASCADE;
    `);
    await ds.destroy();

    process.env.USE_POSTGRES = 'true';
    process.env.DATABASE_URL = testDbUrl;
    process.env.TYPEORM_SYNCHRONIZE = 'false';
    process.env.PG_INTEGRATION_TEST = 'true';
    process.env.ADMIN_API_KEY = 'pg-test-admin-key-2026';
  });

  it('persists accounts, sessions, wallets, plots, listings, atomic rollback, concurrency locks, and rentals across NestJS restarts', async () => {
    const { AppModule } = require('./app.module');
    const { GameController } = require('./controllers/game.controller');
    const { EconomyService } = require('./services/economy.service');
    const { PlayerTradingService } = require('./services/player-trading.service');

    // === BOOT INSTANCE 1 ===
    const mod1: TestingModule = await Test.createTestingModule({ imports: [AppModule] }).compile();
    await mod1.init();

    const ds1 = mod1.get(DataSource) as DataSource;
    expect(ds1.isInitialized).toBe(true);
    expect(ds1.entityMetadatas.length).toBe(41);

    const game1 = mod1.get(GameController);
    const econ1 = mod1.get(EconomyService);
    const trading1 = mod1.get(PlayerTradingService);

    const health1 = await game1.health();
    expect(health1.databaseRequired).toBe(true);
    expect(health1.databaseConnected).toBe(true);

    // Seeded plots exist in PostgreSQL
    const plots1 = await game1.listPlots();
    expect(plots1.length).toBeGreaterThanOrEqual(13);

    // Register Seller A, Buyer B, Buyer C
    const regA = await game1.register({
      email: 'pgseller@civilempire.test',
      password: 'Password123!',
      username: 'PgSellerA',
      profession: 'SiteSupervisor',
    });
    const regB = await game1.register({
      email: 'pgbuyer@civilempire.test',
      password: 'Password123!',
      username: 'PgBuyerB',
      profession: 'CivilEngineer',
    });
    const regC = await game1.register({
      email: 'pgcharlie@civilempire.test',
      password: 'Password123!',
      username: 'PgCharlieC',
      profession: 'Mason',
    });

    const reqA = { headers: { authorization: `Bearer ${regA.accessToken}` } };
    const reqB = { headers: { authorization: `Bearer ${regB.accessToken}` } };
    const reqC = { headers: { authorization: `Bearer ${regC.accessToken}` } };

    // Plot purchase & loan & official material buy persisted in PostgreSQL
    const boughtPlot = await game1.purchasePlot(reqA, 'PLOT-RES-01', 'pg-plot-1');
    expect(boughtPlot.ownerId).toBe(regA.playerId);

    await game1.buyMaterial(reqA, { materialType: 'Cement', quantity: 25 });
    const listing = await trading1.createMaterialListing(regA.playerId, {
      materialType: 'Cement',
      qualityGrade: 'Premium',
      quantity: 10,
      unitPrice: 220,
      location: 'PG Civic Depot',
    });

    // Rollback test: simulateFailAfterDebit must roll back BOTH buyer wallet and listing stock in PostgreSQL
    const buyerBalBeforeFail = (await econ1.getPlayer(regB.playerId)).cashBalance;
    await expect(
      trading1.purchaseMaterialListing(regB.playerId, listing.listingId, { quantity: 5, simulateFailAfterDebit: true }, 'pg-fail-1'),
    ).rejects.toThrow(/rollback/i);
    expect((await econ1.getPlayer(regB.playerId)).cashBalance).toBeCloseTo(buyerBalBeforeFail, 2);
    const listingAfterFail = (await trading1.browseMaterialListings({ sellerId: regA.playerId })).find((x: any) => x.listingId === listing.listingId);
    expect(listingAfterFail?.availableQuantity).toBe(10);

    // Purchase 6 units with idempotency key
    const idemKey = 'pg-idem-buy-6';
    const tx1 = await trading1.purchaseMaterialListing(regB.playerId, listing.listingId, { quantity: 6 }, idemKey);
    expect(tx1.totalBuyerCharged).toBeCloseTo(6 * 220 * 1.05, 2);

    // Concurrent race on remaining 4 units (Buyer B vs Buyer C)
    const [raceB, raceC] = await Promise.allSettled([
      trading1.purchaseMaterialListing(regB.playerId, listing.listingId, { quantity: 4 }, 'pg-race-b'),
      trading1.purchaseMaterialListing(regC.playerId, listing.listingId, { quantity: 4 }, 'pg-race-c'),
    ]);
    expect([raceB, raceC].filter((r) => r.status === 'fulfilled')).toHaveLength(1);
    expect([raceB, raceC].filter((r) => r.status === 'rejected')).toHaveLength(1);

    // Equipment acquire, rental listing, and DB-backed rental double-booking prevention
    const eq = await trading1.acquireOwnedEquipment(regA.playerId, 'Excavator');
    const rList = await trading1.createEquipmentRentalListing(regA.playerId, {
      equipmentId: eq.equipmentId,
      hourlyRate: 90,
      dailyRate: 500,
      projectRate: 2800,
    });
    const reqRentB = await trading1.requestEquipmentRental(regB.playerId, rList.rentalListingId, {
      pricingMode: 'Daily',
      durationUnits: 1,
    });
    const reqRentC = await trading1.requestEquipmentRental(regC.playerId, rList.rentalListingId, {
      pricingMode: 'Daily',
      durationUnits: 1,
    });

    const [acc1, acc2] = await Promise.allSettled([
      trading1.respondToRentalRequest(regA.playerId, reqRentB.rentalId, true),
      trading1.respondToRentalRequest(regA.playerId, reqRentC.rentalId, true),
    ]);
    expect([acc1, acc2].filter((r) => r.status === 'fulfilled')).toHaveLength(1);
    expect([acc1, acc2].filter((r) => r.status === 'rejected')).toHaveLength(1);

    const sellerExpectedWallet = (await econ1.getPlayer(regA.playerId)).cashBalance;
    const buyerExpectedWallet = (await econ1.getPlayer(regB.playerId)).cashBalance;

    // === SHUT DOWN INSTANCE 1 COMPLETELY ===
    await mod1.close();

    // === BOOT BRAND-NEW INSTANCE 2 CONNECTED TO SAME POSTGRES DB ===
    const mod2: TestingModule = await Test.createTestingModule({ imports: [AppModule] }).compile();
    await mod2.init();

    const game2 = mod2.get(GameController);
    const econ2 = mod2.get(EconomyService);
    const trading2 = mod2.get(PlayerTradingService);

    // 1. Registered login & existing JWT token still work after restart!
    const reloginA = await game2.login({
      provider: 'registered',
      email: 'pgseller@civilempire.test',
      password: 'Password123!',
    });
    expect(reloginA.playerId).toBe(regA.playerId);
    const profileViaOldToken = await game2.getMyProfile(reqB);
    expect(profileViaOldToken.playerId).toBe(regB.playerId);

    // 2. Wallets, plot ownership, listings, trades, equipment, and active rental survived restart!
    expect((await econ2.getPlayer(regA.playerId)).cashBalance).toBeCloseTo(sellerExpectedWallet, 2);
    expect((await econ2.getPlayer(regB.playerId)).cashBalance).toBeCloseTo(buyerExpectedWallet, 2);

    const plotAfterRestart = await econ2.findPlotById('PLOT-RES-01');
    expect(plotAfterRestart?.ownerId).toBe(regA.playerId);

    const histB = await trading2.getPlayerHistoryAndRentals(regB.playerId);
    expect(histB.purchases.some((p: any) => p.transactionId === tx1.transactionId)).toBe(true);

    const histA = await trading2.getPlayerHistoryAndRentals(regA.playerId);
    expect(histA.ownedEquipment.some((e: any) => e.equipmentId === eq.equipmentId && Boolean(e.activeRentalId))).toBe(true);

    // 3. Replaying the same idempotencyKey after restart returns original tx and does NOT double-charge!
    const replayTx = await trading2.purchaseMaterialListing(regB.playerId, listing.listingId, { quantity: 6 }, idemKey);
    expect(replayTx.transactionId).toBe(tx1.transactionId);
    expect((await econ2.getPlayer(regB.playerId)).cashBalance).toBeCloseTo(buyerExpectedWallet, 2);

    // Confirm delivery persists buyer Cement inventory cleanly
    await trading2.confirmDispatch(regA.playerId, tx1.transactionId);
    const deliv = await trading2.confirmDelivery(regB.playerId, tx1.transactionId);
    expect(deliv.buyerQuantity).toBe(6);

    await mod2.close();
  });
});
