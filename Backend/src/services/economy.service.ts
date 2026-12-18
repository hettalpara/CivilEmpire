import { Optional, Injectable, BadRequestException, ForbiddenException, InternalServerErrorException, Logger, OnModuleInit } from '@nestjs/common';
import { InjectRepository } from '@nestjs/typeorm';
import { Repository, DataSource } from 'typeorm';
import { isPostgresRequired } from '../config/env.config';
import {
  AdRewardClaimEntity,
  AntiCheatEventEntity,
  ContractEntity,
  IdempotencyRecordEntity,
  InventoryEntity,
  LandPlotEntity,
  LoanEntity,
  OwnershipCertificateEntity,
  PlayerEntity,
  SecurityAuditLogEntity,
  TransactionRecordEntity,
} from '../database/entities';
import { BASE_MATERIAL_PRICES, SIX_BANKS, calculateMonthlyEmi } from './domain-constants';
import { RedisCacheService } from './redis-cache.service';

@Injectable()
export class EconomyService implements OnModuleInit {
  private readonly logger = new Logger(EconomyService.name);
  // In-memory store used when TypeORM DB is not attached (e.g. unit tests or offline dev)
  private readonly memPlayers = new Map<string, PlayerEntity>();
  private readonly memPlots = new Map<string, LandPlotEntity>();
  private readonly memLoans = new Map<string, LoanEntity>();
  private readonly memInventory = new Map<string, Map<string, number>>();
  private readonly memContracts = new Map<string, ContractEntity>();
  private readonly memTransactions: TransactionRecordEntity[] = [];
  private readonly memCertificates: OwnershipCertificateEntity[] = [];
  private readonly memAntiCheat: AntiCheatEventEntity[] = [];
  private readonly memAdClaims = new Set<string>();
  private readonly memSecurityAudits: SecurityAuditLogEntity[] = [];
  private readonly memStartingBalance = 150_000;

  constructor(
    private readonly redis: RedisCacheService,
    @Optional() private readonly dataSource?: DataSource,
    @Optional() @InjectRepository(PlayerEntity) private readonly playerRepo?: Repository<PlayerEntity>,
    @Optional() @InjectRepository(LandPlotEntity) private readonly plotRepo?: Repository<LandPlotEntity>,
    @Optional() @InjectRepository(LoanEntity) private readonly loanRepo?: Repository<LoanEntity>,
    @Optional() @InjectRepository(InventoryEntity) private readonly invRepo?: Repository<InventoryEntity>,
    @Optional() @InjectRepository(ContractEntity) private readonly contractRepo?: Repository<ContractEntity>,
    @Optional() @InjectRepository(TransactionRecordEntity) private readonly txRepo?: Repository<TransactionRecordEntity>,
    @Optional() @InjectRepository(OwnershipCertificateEntity) private readonly certRepo?: Repository<OwnershipCertificateEntity>,
    @Optional() @InjectRepository(AntiCheatEventEntity) private readonly antiCheatRepo?: Repository<AntiCheatEventEntity>,
    @Optional() @InjectRepository(AdRewardClaimEntity) private readonly adClaimRepo?: Repository<AdRewardClaimEntity>,
    @Optional() @InjectRepository(IdempotencyRecordEntity) private readonly idemRepo?: Repository<IdempotencyRecordEntity>,
    @Optional() @InjectRepository(SecurityAuditLogEntity) private readonly auditRepo?: Repository<SecurityAuditLogEntity>,
  ) {
    this.seedDefaults();
  }

  private get useDb(): boolean {
    const ready = Boolean(this.dataSource && this.dataSource.isInitialized && this.playerRepo);
    if (!ready && isPostgresRequired()) {
      throw new InternalServerErrorException('USE_POSTGRES=true but EconomyService PostgreSQL repository is uninitialized.');
    }
    if (ready && isPostgresRequired()) {
      // ok
    }
    return ready;
  }

  async onModuleInit(): Promise<void> {
    if (!this.useDb || !this.plotRepo || !this.contractRepo) return;
    await this.seedDatabaseIfMissing();
  }

  async seedDatabaseIfMissing(): Promise<void> {
    if (!this.useDb || !this.plotRepo || !this.contractRepo) return;
    for (const p of this.memPlots.values()) {
      await this.plotRepo
        .createQueryBuilder()
        .insert()
        .into(LandPlotEntity)
        .values(p)
        .orIgnore()
        .execute();
    }
    for (const c of this.memContracts.values()) {
      await this.contractRepo
        .createQueryBuilder()
        .insert()
        .into(ContractEntity)
        .values(c)
        .orIgnore()
        .execute();
    }
    this.logger.log(`Verified seeded civic plots (${this.memPlots.size}) & contracts (${this.memContracts.size}) in PostgreSQL.`);
  }

  private seedDefaults(): void {
    const defaultPlots: Array<Partial<LandPlotEntity>> = [
      { plotId: 'PLOT-RES-01', displayName: 'Oakwood Lot 01', district: 'Oakwood Residential District', zone: 'Residential', lengthMeters: 22, widthMeters: 22, price: 42000, maxFloors: 3, status: 'Available' },
      { plotId: 'PLOT-RES-02', displayName: 'Oakwood Lot 02', district: 'Oakwood Residential District', zone: 'Residential', lengthMeters: 24, widthMeters: 22, price: 48000, maxFloors: 4, status: 'Available' },
      { plotId: 'PLOT-RES-03', displayName: 'Oakwood Villa Lot', district: 'Oakwood Residential District', zone: 'Residential', lengthMeters: 26, widthMeters: 24, price: 54000, maxFloors: 4, status: 'Available' },
      { plotId: 'PLOT-COM-01', displayName: 'Metro Plaza 01', district: 'Metro Commercial Plaza', zone: 'Commercial', lengthMeters: 22, widthMeters: 22, price: 86000, maxFloors: 8, status: 'Available' },
      { plotId: 'PLOT-COM-02', displayName: 'Metro Tower Site', district: 'Metro Commercial Plaza', zone: 'Commercial', lengthMeters: 28, widthMeters: 24, price: 115000, maxFloors: 10, status: 'Available' },
      { plotId: 'PLOT-COM-03', displayName: 'Harbor Retail Lot', district: 'Metro Commercial Plaza', zone: 'Commercial', lengthMeters: 22, widthMeters: 22, price: 78000, maxFloors: 6, status: 'Available' },
      { plotId: 'PLOT-IND-01', displayName: 'Ironworks Yard 01', district: 'Ironworks Industrial Park', zone: 'Industrial', lengthMeters: 24, widthMeters: 22, price: 62000, maxFloors: 3, status: 'Available' },
      { plotId: 'PLOT-IND-02', displayName: 'Logistics Hub 02', district: 'Ironworks Industrial Park', zone: 'Industrial', lengthMeters: 26, widthMeters: 22, price: 68000, maxFloors: 3, status: 'Available' },
      { plotId: 'PLOT-IND-03', displayName: 'Foundry Depot 03', district: 'Ironworks Industrial Park', zone: 'Industrial', lengthMeters: 24, widthMeters: 24, price: 74000, maxFloors: 3, status: 'Reserved' },
      { plotId: 'PLOT-AGR-01', displayName: 'Greenbelt Farm Lot 01', district: 'Greenbelt Agricultural Belt', zone: 'Agricultural', lengthMeters: 26, widthMeters: 24, price: 32000, maxFloors: 2, status: 'Available' },
      { plotId: 'PLOT-AGR-02', displayName: 'Riverbend Orchard 02', district: 'Greenbelt Agricultural Belt', zone: 'Agricultural', lengthMeters: 24, widthMeters: 24, price: 36000, maxFloors: 2, status: 'Owned', ownerId: 'rival-corp-01', ownerName: 'Apex Rival Holdings' },
      { plotId: 'PLOT-MIX-01', displayName: 'Crosstown Commons 01', district: 'Crosstown Mixed-Use Corridor', zone: 'MixedUse', lengthMeters: 24, widthMeters: 22, price: 69000, maxFloors: 6, status: 'Available' },
      { plotId: 'PLOT-MIX-02', displayName: 'Civic Transit Reserve', district: 'Crosstown Mixed-Use Corridor', zone: 'MixedUse', lengthMeters: 22, widthMeters: 22, price: 82000, maxFloors: 6, status: 'Unavailable' },
    ];
    for (const p of defaultPlots) {
      const len = p.lengthMeters ?? 22;
      const wid = p.widthMeters ?? 22;
      this.memPlots.set(p.plotId!, {
        plotId: p.plotId!,
        displayName: p.displayName!,
        district: p.district!,
        zone: p.zone!,
        lengthMeters: len,
        widthMeters: wid,
        areaSqm: len * wid,
        basePrice: p.price!,
        price: p.price!,
        maxFloors: p.maxFloors!,
        status: p.status ?? 'Available',
        roadAccess: 'Paved 2-Lane City Avenue',
        restrictions: `Max ${p.maxFloors} floors • ${p.zone} code compliance`,
        ownerId: p.ownerId ?? null,
        ownerName: p.ownerName ?? null,
        deedId: p.ownerId ? 'CE-DEED-2026-0099' : null,
        isMortgaged: false,
        isRented: false,
        currentStage: 0,
        stageProgress01: 0,
        permitStatus: 'NotApplied',
        inspectionStatus: 'None',
      });
    }

    this.memContracts.set('CTR-1001', {
      contractId: 'CTR-1001',
      issuerId: 'system',
      issuerName: 'Metro Civic Authority',
      plotId: 'PLOT-COM-01',
      title: 'Downtown Retail Annex (3 Floors)',
      zone: 'Commercial',
      rewardBudget: 68000,
      requiredFloors: 3,
      winningBidderId: null,
      winningBidderName: null,
      winningBidAmount: 0,
      isCooperative: true,
      isCompleted: false,
    });
  }

  async getOrCreatePlayer(playerId: string, username: string, firebaseUid: string | null, deviceId: string | null): Promise<PlayerEntity> {
    if (this.useDb && this.playerRepo) {
      let existing = await this.playerRepo.findOne({ where: { id: playerId } });
      if (!existing) {
        existing = this.playerRepo.create({
          id: playerId,
          username,
          firebaseUid,
          deviceId,
          cashBalance: 150000,
          creditScore: 640,
          xp: 0,
          unlockedWorkerSlots: 4,
          companyTier: 'SoloContractor',
          role: 'OwnerEngineer',
          gameMode: 'Career',
          isFrozen: false,
        });
        await this.playerRepo.save(existing);
      }
      return existing;
    }

    let p = this.memPlayers.get(playerId);
    if (!p) {
      p = {
        id: playerId,
        username,
        firebaseUid,
        deviceId,
        role: 'OwnerEngineer',
        gameMode: 'Career',
        cashBalance: 150000,
        creditScore: 640,
        xp: 0,
        unlockedWorkerSlots: 4,
        companyTier: 'SoloContractor',
        isFrozen: false,
        createdAt: new Date(),
        updatedAt: new Date(),
      };
      this.memPlayers.set(playerId, p);
    }
    return p;
  }

  async getPlayer(playerId: string): Promise<PlayerEntity> {
    const p = this.useDb && this.playerRepo
      ? await this.playerRepo.findOne({ where: { id: playerId } })
      : this.memPlayers.get(playerId);
    if (!p) throw new BadRequestException('Player not found');
    if (p.isFrozen) throw new ForbiddenException('Account frozen by administrator');
    return p;
  }

  async listPlayers(): Promise<PlayerEntity[]> {
    if (this.useDb && this.playerRepo) return this.playerRepo.find();
    return Array.from(this.memPlayers.values());
  }

  async setPlayerFrozen(playerId: string, frozen: boolean): Promise<PlayerEntity> {
    const p = this.useDb && this.playerRepo
      ? await this.playerRepo.findOne({ where: { id: playerId } })
      : this.memPlayers.get(playerId);
    if (!p) throw new BadRequestException('Player not found');
    p.isFrozen = frozen;
    if (this.useDb && this.playerRepo) await this.playerRepo.save(p);
    return p;
  }

  async adminGrantCash(playerId: string, delta: number, reason = 'Admin balance adjustment'): Promise<PlayerEntity> {
    const cleanDelta = Math.round(Number(delta) * 100) / 100;
    if (!Number.isFinite(cleanDelta) || cleanDelta === 0) {
      throw new BadRequestException('Invalid grant/adjustment amount.');
    }
    const txId = `ADM-${Date.now()}-${Math.floor(1000 + Math.random() * 9000)}`;
    if (this.useDb && this.dataSource) {
      return this.dataSource.transaction(async (mgr) => {
        const p = await mgr.findOne(PlayerEntity, { where: { id: playerId }, lock: { mode: 'pessimistic_write' } });
        if (!p) throw new BadRequestException('Player not found');
        p.cashBalance = Math.max(0, Math.round((p.cashBalance + cleanDelta) * 100) / 100);
        await mgr.save(p);
        await mgr.save(
          TransactionRecordEntity,
          mgr.create(TransactionRecordEntity, {
            transactionId: txId,
            playerId: p.id,
            type: cleanDelta >= 0 ? 'CREDIT' : 'DEBIT',
            amount: Math.abs(cleanDelta),
            balanceAfter: p.cashBalance,
            reason: (reason || 'Admin balance adjustment').slice(0, 120),
            plotId: null,
            idempotencyKey: null,
          }),
        );
        await this.recordSecurityAudit(p.id, 'ADMIN_CASH_ADJUST', 'INFO', `${cleanDelta >= 0 ? '+' : ''}${cleanDelta}: ${reason}`);
        return p;
      });
    }

    const p = await this.getPlayer(playerId);
    p.cashBalance = Math.max(0, Math.round((p.cashBalance + cleanDelta) * 100) / 100);
    this.memTransactions.push({
      transactionId: txId,
      playerId: p.id,
      type: cleanDelta >= 0 ? 'CREDIT' : 'DEBIT',
      amount: Math.abs(cleanDelta),
      balanceAfter: p.cashBalance,
      reason: (reason || 'Admin balance adjustment').slice(0, 120),
      plotId: null,
      idempotencyKey: null,
      createdAt: new Date(),
    });
    await this.recordSecurityAudit(p.id, 'ADMIN_CASH_ADJUST', 'INFO', `${cleanDelta >= 0 ? '+' : ''}${cleanDelta}: ${reason}`);
    return p;
  }

  async purchasePlot(playerId: string, plotId: string, idempotencyKey?: string): Promise<LandPlotEntity> {
    if (idempotencyKey && !(await this.redis.checkIdempotency(idempotencyKey))) {
      throw new BadRequestException('Duplicate transaction blocked');
    }
    if (idempotencyKey && this.useDb && this.txRepo) {
      const existingTx = await this.txRepo.findOne({ where: { idempotencyKey } });
      if (existingTx) throw new BadRequestException('Duplicate transaction blocked');
    }

    const txId = `TX-${Date.now()}-${Math.floor(1000 + Math.random() * 9000)}`;
    const certNo = `CERT-CE-${new Date().getUTCFullYear()}-${Math.floor(100000 + Math.random() * 899999)}`;
    const deedId = `CE-DEED-${new Date().getUTCFullYear()}-${Math.floor(1000 + Math.random() * 9000)}`;

    if (this.useDb && this.dataSource) {
      return this.dataSource.transaction(async (mgr) => {
        const player = await mgr.findOne(PlayerEntity, { where: { id: playerId }, lock: { mode: 'pessimistic_write' } });
        const plot = await mgr.findOne(LandPlotEntity, { where: { plotId }, lock: { mode: 'pessimistic_write' } });
        if (!player || !plot) throw new BadRequestException('Invalid player or plot');
        if (player.isFrozen) throw new ForbiddenException('Account frozen');
        if (plot.status !== 'Available' || plot.ownerId) throw new BadRequestException(`Plot ${plotId} is ${plot.status}`);
        if (player.cashBalance < plot.price) throw new BadRequestException('Insufficient funds');

        player.cashBalance = Math.round((player.cashBalance - plot.price) * 100) / 100;
        player.xp += 80;
        plot.status = 'Owned';
        plot.ownerId = player.id;
        plot.ownerName = player.username;
        plot.deedId = deedId;

        await mgr.save(player);
        await mgr.save(TransactionRecordEntity, mgr.create(TransactionRecordEntity, {
          transactionId: txId,
          playerId: player.id,
          type: 'DEBIT',
          amount: plot.price,
          balanceAfter: player.cashBalance,
          reason: `Land Purchase: ${plot.plotId}`,
          plotId: plot.plotId,
          idempotencyKey: idempotencyKey || null,
        }));
        await mgr.save(OwnershipCertificateEntity, mgr.create(OwnershipCertificateEntity, {
          certificateNumber: certNo,
          deedId,
          ownerId: player.id,
          ownerName: player.username,
          plotId: plot.plotId,
          district: plot.district,
          landAreaSqm: plot.areaSqm,
          zone: plot.zone,
          purchasePrice: plot.price,
          transactionId: txId,
          verificationCode: `CE-${txId.slice(-6)}`,
          verificationStatus: 'VERIFIED (IN-GAME)',
        }));
        return mgr.save(plot);
      });
    }

    const player = await this.getPlayer(playerId);
    const plot = this.memPlots.get(plotId);
    if (!plot) throw new BadRequestException('Plot not found');
    if (plot.status !== 'Available' || plot.ownerId) throw new BadRequestException(`Plot ${plotId} is ${plot.status}`);
    if (player.cashBalance < plot.price) throw new BadRequestException('Insufficient funds');

    player.cashBalance = Math.round((player.cashBalance - plot.price) * 100) / 100;
    player.xp += 80;
    plot.status = 'Owned';
    plot.ownerId = player.id;
    plot.ownerName = player.username;
    plot.deedId = deedId;

    this.memTransactions.push({
      transactionId: txId,
      playerId: player.id,
      type: 'DEBIT',
      amount: plot.price,
      balanceAfter: player.cashBalance,
      reason: `Land Purchase: ${plot.plotId}`,
      plotId: plot.plotId,
      idempotencyKey: idempotencyKey || null,
      createdAt: new Date(),
    });
    this.memCertificates.push({
      certificateNumber: certNo,
      deedId,
      ownerId: player.id,
      ownerName: player.username,
      plotId: plot.plotId,
      district: plot.district,
      landAreaSqm: plot.areaSqm,
      zone: plot.zone,
      purchasePrice: plot.price,
      transactionId: txId,
      verificationCode: `CE-${txId.slice(-6)}`,
      verificationStatus: 'VERIFIED (IN-GAME)',
      issuedAt: new Date(),
    });
    return plot;
  }

  async listTransactions(playerId: string): Promise<TransactionRecordEntity[]> {
    if (this.useDb && this.txRepo) {
      return this.txRepo.find({ where: { playerId }, order: { createdAt: 'DESC' } });
    }
    return this.memTransactions.filter((t) => t.playerId === playerId).reverse();
  }

  async listCertificates(playerId: string): Promise<OwnershipCertificateEntity[]> {
    if (this.useDb && this.certRepo) {
      return this.certRepo.find({ where: { ownerId: playerId }, order: { issuedAt: 'DESC' } });
    }
    return this.memCertificates.filter((c) => c.ownerId === playerId).reverse();
  }

  async takeLoan(playerId: string, bankId: string, amount: number, months: number): Promise<LoanEntity> {
    const bank = SIX_BANKS.find((b) => b.bankId === bankId);
    if (!bank) throw new BadRequestException('Unknown bank');
    if (!Number.isFinite(amount) || amount <= 0 || amount > bank.maxLoanAmount) {
      throw new BadRequestException('Invalid loan amount');
    }
    if (!Number.isInteger(months) || months <= 0 || months > bank.maxTenorMonths) {
      throw new BadRequestException('Invalid tenor');
    }

    const emi = calculateMonthlyEmi(amount, bank.annualInterestRatePercent, months);
    const loanId = `LN-${Date.now()}-${Math.floor(Math.random() * 999)}`;

    if (this.useDb && this.dataSource) {
      return this.dataSource.transaction(async (mgr) => {
        const player = await mgr.findOne(PlayerEntity, { where: { id: playerId }, lock: { mode: 'pessimistic_write' } });
        if (!player) throw new BadRequestException('Player not found');
        if (player.isFrozen) throw new ForbiddenException('Account frozen by administrator');
        if (player.creditScore < bank.minCreditScore) {
          throw new BadRequestException(`Credit score ${player.creditScore} below ${bank.minCreditScore}`);
        }
        const activeCount = await mgr.count(LoanEntity, { where: { playerId, isClosed: false } });
        if (activeCount >= 5) {
          throw new BadRequestException('Maximum active loan limit (5) reached.');
        }
        player.cashBalance = Math.round((player.cashBalance + amount) * 100) / 100;
        await mgr.save(player);

        const loan = mgr.create(LoanEntity, {
          loanId,
          playerId,
          bankId: bank.bankId,
          bankName: bank.bankName,
          principal: amount,
          annualInterestRate: bank.annualInterestRatePercent,
          totalMonths: months,
          remainingMonths: months,
          monthlyEmi: emi,
          remainingPrincipal: amount,
          missedPayments: 0,
          isClosed: false,
        });
        await mgr.save(loan);

        await mgr.save(TransactionRecordEntity, mgr.create(TransactionRecordEntity, {
          transactionId: `TX-${loanId}`,
          playerId,
          type: 'CREDIT',
          amount,
          balanceAfter: player.cashBalance,
          reason: `Loan Disbursement: ${bank.bankName}`,
          plotId: null,
          idempotencyKey: null,
        }));
        return loan;
      });
    }

    const player = await this.getPlayer(playerId);
    if (player.creditScore < bank.minCreditScore) {
      throw new BadRequestException(`Credit score ${player.creditScore} below ${bank.minCreditScore}`);
    }
    const loan: LoanEntity = {
      loanId,
      playerId,
      bankId: bank.bankId,
      bankName: bank.bankName,
      principal: amount,
      annualInterestRate: bank.annualInterestRatePercent,
      totalMonths: months,
      remainingMonths: months,
      monthlyEmi: emi,
      remainingPrincipal: amount,
      missedPayments: 0,
      isClosed: false,
    };
    player.cashBalance += amount;
    this.memLoans.set(loan.loanId, loan);
    this.memTransactions.push({
      transactionId: `TX-${loanId}`,
      playerId,
      type: 'CREDIT',
      amount,
      balanceAfter: player.cashBalance,
      reason: `Loan Disbursement: ${bank.bankName}`,
      plotId: null,
      idempotencyKey: null,
      createdAt: new Date(),
    });
    return loan;
  }

  async buyMaterial(playerId: string, materialType: string, quantity: number): Promise<{ cashBalance: number; quantity: number }> {
    const basePrice = BASE_MATERIAL_PRICES[materialType];
    if (!basePrice || !Number.isInteger(quantity) || quantity <= 0 || quantity > 5000) {
      throw new BadRequestException('Invalid material or integer quantity (1..5000)');
    }
    const totalCost = Math.round(basePrice * quantity * 100) / 100;

    if (this.useDb && this.dataSource) {
      return this.dataSource.transaction(async (mgr) => {
        const player = await mgr.findOne(PlayerEntity, { where: { id: playerId }, lock: { mode: 'pessimistic_write' } });
        if (!player) throw new BadRequestException('Player not found');
        if (player.isFrozen) throw new ForbiddenException('Account frozen by administrator');
        if (player.cashBalance < totalCost) throw new BadRequestException('Insufficient funds');

        player.cashBalance = Math.round((player.cashBalance - totalCost) * 100) / 100;
        await mgr.save(player);

        let inv = await mgr.findOne(InventoryEntity, {
          where: { playerId, materialType },
          lock: { mode: 'pessimistic_write' },
        });
        if (!inv) {
          inv = mgr.create(InventoryEntity, { playerId, materialType, quantity: 0 });
        }
        inv.quantity += quantity;
        await mgr.save(inv);

        await mgr.save(TransactionRecordEntity, mgr.create(TransactionRecordEntity, {
          transactionId: `MAT-${Date.now()}-${Math.floor(1000 + Math.random() * 9000)}`,
          playerId,
          type: 'DEBIT',
          amount: totalCost,
          balanceAfter: player.cashBalance,
          reason: `Official Supply Purchase: ${quantity}x ${materialType}`,
          plotId: null,
          idempotencyKey: null,
        }));
        return { cashBalance: player.cashBalance, quantity: inv.quantity };
      });
    }

    const player = await this.getPlayer(playerId);
    if (player.cashBalance < totalCost) throw new BadRequestException('Insufficient funds');
    player.cashBalance = Math.round((player.cashBalance - totalCost) * 100) / 100;

    let map = this.memInventory.get(playerId);
    if (!map) {
      map = new Map<string, number>();
      this.memInventory.set(playerId, map);
    }
    const nextQty = (map.get(materialType) || 0) + quantity;
    map.set(materialType, nextQty);
    this.memTransactions.push({
      transactionId: `MAT-${Date.now()}-${Math.floor(1000 + Math.random() * 9000)}`,
      playerId,
      type: 'DEBIT',
      amount: totalCost,
      balanceAfter: player.cashBalance,
      reason: `Official Supply Purchase: ${quantity}x ${materialType}`,
      plotId: null,
      idempotencyKey: null,
      createdAt: new Date(),
    });
    return { cashBalance: player.cashBalance, quantity: nextQty };
  }

  async verifyRewardedAdSlot(playerId: string, ssvNonce: string, adUnitId = 'rewarded-slot'): Promise<{ unlockedWorkerSlots: number }> {
    const cleanNonce = (ssvNonce || '').trim();
    if (!cleanNonce || cleanNonce.length < 8 || cleanNonce.length > 96) {
      throw new BadRequestException('Invalid SSV nonce');
    }
    if (process.env.ADMOB_STRICT_SSV === 'true') {
      throw new ForbiddenException('Rewarded slot verification requires external Google AdMob SSV callback when ADMOB_STRICT_SSV=true.');
    }

    if (this.useDb && this.dataSource) {
      return this.dataSource.transaction(async (mgr) => {
        const existingClaim = await mgr.findOne(AdRewardClaimEntity, { where: { nonce: cleanNonce } });
        if (existingClaim) {
          await this.recordAntiCheat(playerId, 'AD_REPLAY_ATTEMPT', 'HIGH', `Duplicate persistent ad SSV nonce ${cleanNonce}`);
          throw new BadRequestException('Reward already claimed');
        }
        const player = await mgr.findOne(PlayerEntity, { where: { id: playerId }, lock: { mode: 'pessimistic_write' } });
        if (!player) throw new BadRequestException('Player not found');
        if (player.isFrozen) throw new ForbiddenException('Account frozen by administrator');
        if (player.unlockedWorkerSlots >= 12) {
          throw new BadRequestException('Maximum 12 worker slots reached');
        }
        await mgr.save(
          AdRewardClaimEntity,
          mgr.create(AdRewardClaimEntity, {
            nonce: cleanNonce,
            playerId,
            adUnitId: (adUnitId || 'rewarded-slot').slice(0, 96),
            slotsGranted: 1,
            claimedUtc: new Date().toISOString(),
          }),
        );
        player.unlockedWorkerSlots += 1;
        await mgr.save(player);
        return { unlockedWorkerSlots: player.unlockedWorkerSlots };
      });
    }

    if (this.memAdClaims.has(cleanNonce) || !(await this.redis.checkIdempotencyScoped('ad', cleanNonce, 86400))) {
      await this.recordAntiCheat(playerId, 'AD_REPLAY_ATTEMPT', 'HIGH', `Duplicate ad SSV nonce ${cleanNonce}`);
      throw new BadRequestException('Reward already claimed');
    }
    const player = await this.getPlayer(playerId);
    if (player.unlockedWorkerSlots >= 12) {
      throw new BadRequestException('Maximum 12 worker slots reached');
    }
    this.memAdClaims.add(cleanNonce);
    player.unlockedWorkerSlots += 1;
    return { unlockedWorkerSlots: player.unlockedWorkerSlots };
  }

  async handleAutosave(playerId: string, clientCashEstimate: number, gameMode: string, role: string): Promise<PlayerEntity> {
    const player = await this.getPlayer(playerId);
    // Server-authoritative anti-cheat check: reject cash tampering and NEVER let client switch mode out of Career
    if (Number.isFinite(clientCashEstimate) && player.gameMode === 'Career' && clientCashEstimate > player.cashBalance + 500_000) {
      await this.recordAntiCheat(
        playerId,
        'CASH_TAMPER_SUSPECTED',
        'CRITICAL',
        `Client reported $${clientCashEstimate} vs authoritative $${player.cashBalance}`,
      );
    } else if (player.gameMode === 'Career' && gameMode && gameMode !== 'Career') {
      await this.recordAntiCheat(
        playerId,
        'MODE_DOWNGRADE_ATTEMPT',
        'HIGH',
        `Client attempted to switch mode from '${player.gameMode}' to '${gameMode}' via autosave`,
      );
    }
    if (!player.gameMode && gameMode) {
      player.gameMode = String(gameMode).slice(0, 32);
    }
    if (role && !player.role) {
      player.role = String(role).slice(0, 32);
    }
    if (this.useDb && this.playerRepo) await this.playerRepo.save(player);
    return player;
  }

  async listContracts(): Promise<ContractEntity[]> {
    if (this.useDb && this.contractRepo) return this.contractRepo.find();
    return Array.from(this.memContracts.values());
  }

  async createContract(playerId: string, body: Partial<ContractEntity>): Promise<ContractEntity> {
    const budget = Math.round(Number(body.rewardBudget || 0) * 100) / 100;
    if (!Number.isFinite(budget) || budget <= 0) {
      throw new BadRequestException('Invalid escrow budget');
    }
    const contractId = `CTR-${Date.now().toString(36).toUpperCase()}-${Math.floor(100 + Math.random() * 899)}`;
    const plotId = (body.plotId || 'PLOT-COM-01').trim();

    if (this.useDb && this.dataSource) {
      return this.dataSource.transaction(async (mgr) => {
        const player = await mgr.findOne(PlayerEntity, { where: { id: playerId }, lock: { mode: 'pessimistic_write' } });
        if (!player) throw new BadRequestException('Player not found');
        if (player.isFrozen) throw new ForbiddenException('Account frozen by administrator');
        if (player.cashBalance < budget) throw new BadRequestException('Insufficient escrow funds');

        const plot = await mgr.findOne(LandPlotEntity, { where: { plotId } });
        if (plot && plot.ownerId && plot.ownerId !== playerId) {
          throw new ForbiddenException('Cannot publish construction contract for a plot owned by another player.');
        }

        player.cashBalance = Math.round((player.cashBalance - budget) * 100) / 100;
        await mgr.save(player);
        await mgr.save(
          TransactionRecordEntity,
          mgr.create(TransactionRecordEntity, {
            transactionId: `TX-${contractId}`,
            playerId,
            type: 'DEBIT',
            amount: budget,
            balanceAfter: player.cashBalance,
            reason: `Contract Escrow: ${(body.title || 'Co-op Contract').slice(0, 64)}`,
            plotId,
            idempotencyKey: null,
          }),
        );

        const c = mgr.create(ContractEntity, {
          contractId,
          issuerId: playerId,
          issuerName: player.username,
          plotId,
          title: String(body.title || 'Cooperative Construction Contract').slice(0, 120),
          zone: String(body.zone || 'Commercial').slice(0, 32),
          rewardBudget: budget,
          requiredFloors: Math.max(1, Math.min(20, Math.floor(Number(body.requiredFloors || 2)))),
          winningBidderId: null,
          winningBidderName: null,
          winningBidAmount: 0,
          isCooperative: body.isCooperative ?? true,
          isCompleted: false,
        });
        return mgr.save(ContractEntity, c);
      });
    }

    const player = await this.getPlayer(playerId);
    if (player.cashBalance < budget) throw new BadRequestException('Insufficient escrow funds');
    const memPlot = this.memPlots.get(plotId);
    if (memPlot && memPlot.ownerId && memPlot.ownerId !== playerId) {
      throw new ForbiddenException('Cannot publish construction contract for a plot owned by another player.');
    }
    player.cashBalance = Math.round((player.cashBalance - budget) * 100) / 100;
    this.memTransactions.push({
      transactionId: `TX-${contractId}`,
      playerId,
      type: 'DEBIT',
      amount: budget,
      balanceAfter: player.cashBalance,
      reason: `Contract Escrow: ${body.title || 'Co-op Contract'}`,
      plotId,
      idempotencyKey: null,
      createdAt: new Date(),
    });
    const c: ContractEntity = {
      contractId,
      issuerId: playerId,
      issuerName: player.username,
      plotId,
      title: String(body.title || 'Cooperative Construction Contract').slice(0, 120),
      zone: String(body.zone || 'Commercial').slice(0, 32),
      rewardBudget: budget,
      requiredFloors: Math.max(1, Math.min(20, Math.floor(Number(body.requiredFloors || 2)))),
      winningBidderId: null,
      winningBidderName: null,
      winningBidAmount: 0,
      isCooperative: body.isCooperative ?? true,
      isCompleted: false,
    };
    this.memContracts.set(c.contractId, c);
    return c;
  }

  async placeBid(playerId: string, contractId: string, bidAmount: number): Promise<ContractEntity> {
    const cleanBid = Math.round(Number(bidAmount) * 100) / 100;
    if (!Number.isFinite(cleanBid) || cleanBid <= 0) {
      throw new BadRequestException('Invalid bid amount');
    }
    const player = await this.getPlayer(playerId);
    const c = this.useDb && this.contractRepo
      ? await this.contractRepo.findOne({ where: { contractId } })
      : this.memContracts.get(contractId);
    if (!c || c.isCompleted) throw new BadRequestException('Contract unavailable');
    if (c.issuerId === playerId) throw new ForbiddenException('Contract issuer cannot bid on own contract');
    if (cleanBid > c.rewardBudget) throw new BadRequestException('Invalid bid amount');

    c.winningBidderId = player.id;
    c.winningBidderName = player.username;
    c.winningBidAmount = cleanBid;
    if (this.useDb && this.contractRepo) return this.contractRepo.save(c);
    return c;
  }

  async listPlots(): Promise<LandPlotEntity[]> {
    if (this.useDb && this.plotRepo) return this.plotRepo.find();
    return Array.from(this.memPlots.values());
  }

  async findPlotById(plotId: string): Promise<LandPlotEntity | null> {
    if (this.useDb && this.plotRepo) {
      return this.plotRepo.findOne({ where: { plotId } });
    }
    return this.memPlots.get(plotId) ?? null;
  }

  async settleEmploymentPayroll(
    employerId: string,
    workerId: string,
    amount: number,
    plotId: string,
    reason: string,
    workerXpReward: number,
    idempotencyKey?: string,
  ): Promise<{ transactionId: string; employerBalance: number; workerBalance: number }> {
    const cleanAmount = Math.round(Number(amount) * 100) / 100;
    if (!Number.isFinite(cleanAmount) || cleanAmount <= 0) {
      throw new BadRequestException('Invalid payroll settlement amount.');
    }
    if (idempotencyKey && !(await this.redis.checkIdempotency(`payroll:${idempotencyKey}`))) {
      throw new BadRequestException('Duplicate payroll settlement blocked.');
    }

    const txId = `PAY-${Date.now()}-${Math.floor(1000 + Math.random() * 9000)}`;
    if (this.useDb && this.dataSource) {
      return this.dataSource.transaction(async (mgr) => {
        const employer = await mgr.findOne(PlayerEntity, { where: { id: employerId }, lock: { mode: 'pessimistic_write' } });
        const worker = await mgr.findOne(PlayerEntity, { where: { id: workerId }, lock: { mode: 'pessimistic_write' } });
        if (!employer || !worker) throw new BadRequestException('Employer or worker wallet record not found.');
        if (employer.isFrozen || worker.isFrozen) throw new ForbiddenException('Account frozen.');
        if (employer.cashBalance < cleanAmount) throw new BadRequestException('Employer has insufficient funds for payroll.');

        employer.cashBalance = Math.round((employer.cashBalance - cleanAmount) * 100) / 100;
        worker.cashBalance = Math.round((worker.cashBalance + cleanAmount) * 100) / 100;
        worker.xp += Math.max(0, Math.floor(workerXpReward));
        await mgr.save([employer, worker]);

        await mgr.save(TransactionRecordEntity, mgr.create(TransactionRecordEntity, {
          transactionId: `${txId}-D`,
          playerId: employerId,
          type: 'DEBIT',
          amount: cleanAmount,
          balanceAfter: employer.cashBalance,
          reason,
          plotId: plotId || null,
          idempotencyKey: idempotencyKey || null,
        }));
        await mgr.save(TransactionRecordEntity, mgr.create(TransactionRecordEntity, {
          transactionId: `${txId}-C`,
          playerId: workerId,
          type: 'CREDIT',
          amount: cleanAmount,
          balanceAfter: worker.cashBalance,
          reason,
          plotId: plotId || null,
          idempotencyKey: idempotencyKey ? `${idempotencyKey}-C` : null,
        }));
        return { transactionId: txId, employerBalance: employer.cashBalance, workerBalance: worker.cashBalance };
      });
    }

    const employer = await this.getPlayer(employerId);
    const worker = await this.getPlayer(workerId);
    if (employer.cashBalance < cleanAmount) {
      throw new BadRequestException('Employer has insufficient funds for payroll.');
    }

    employer.cashBalance = Math.round((employer.cashBalance - cleanAmount) * 100) / 100;
    worker.cashBalance = Math.round((worker.cashBalance + cleanAmount) * 100) / 100;
    worker.xp += Math.max(0, Math.floor(workerXpReward));

    const now = new Date();
    this.memTransactions.push({
      transactionId: `${txId}-D`,
      playerId: employerId,
      type: 'DEBIT',
      amount: cleanAmount,
      balanceAfter: employer.cashBalance,
      reason,
      plotId: plotId || null,
      idempotencyKey: idempotencyKey || null,
      createdAt: now,
    });
    this.memTransactions.push({
      transactionId: `${txId}-C`,
      playerId: workerId,
      type: 'CREDIT',
      amount: cleanAmount,
      balanceAfter: worker.cashBalance,
      reason,
      plotId: plotId || null,
      idempotencyKey: idempotencyKey ? `${idempotencyKey}-C` : null,
      createdAt: now,
    });
    return { transactionId: txId, employerBalance: employer.cashBalance, workerBalance: worker.cashBalance };
  }

  async getPlayerInventorySnapshot(playerId: string): Promise<Record<string, number>> {
    if (this.useDb && this.invRepo) {
      const rows = await this.invRepo.find({ where: { playerId } });
      const out: Record<string, number> = {};
      for (const r of rows) out[r.materialType] = Math.max(0, r.quantity);
      return out;
    }
    const map = this.memInventory.get(playerId);
    const out: Record<string, number> = {};
    if (map) {
      for (const [k, v] of map.entries()) out[k] = Math.max(0, v);
    }
    return out;
  }

  async getPlayerMaterialQty(playerId: string, materialType: string): Promise<number> {
    if (this.useDb && this.invRepo) {
      const row = await this.invRepo.findOne({ where: { playerId, materialType } });
      return row ? Math.max(0, row.quantity) : 0;
    }
    return Math.max(0, this.memInventory.get(playerId)?.get(materialType) || 0);
  }

  async adjustPlayerInventory(playerId: string, materialType: string, delta: number): Promise<number> {
    if (!Number.isFinite(delta) || delta === 0) {
      return this.getPlayerMaterialQty(playerId, materialType);
    }
    if (this.useDb && this.invRepo) {
      let row = await this.invRepo.findOne({ where: { playerId, materialType } });
      if (!row) row = this.invRepo.create({ playerId, materialType, quantity: 0 });
      const next = row.quantity + Math.trunc(delta);
      if (next < 0) throw new BadRequestException(`Insufficient inventory of ${materialType}.`);
      row.quantity = next;
      await this.invRepo.save(row);
      return row.quantity;
    }

    let map = this.memInventory.get(playerId);
    if (!map) {
      map = new Map<string, number>();
      this.memInventory.set(playerId, map);
    }
    const curr = map.get(materialType) || 0;
    const next = curr + Math.trunc(delta);
    if (next < 0) throw new BadRequestException(`Insufficient inventory of ${materialType} (${curr} < ${Math.abs(delta)}).`);
    map.set(materialType, next);
    return next;
  }

  async executeAtomicPlayerTransfer(params: {
    payerId: string;
    recipientId: string;
    debitAmount: number;
    creditAmount: number;
    plotId?: string;
    reason: string;
    idempotencyKey?: string;
    simulateFailAfterDebit?: boolean;
  }): Promise<{ transactionId: string; payerBalance: number; recipientBalance: number }> {
    const cleanDebit = Math.round(Number(params.debitAmount) * 100) / 100;
    const cleanCredit = Math.round(Number(params.creditAmount) * 100) / 100;
    if (!Number.isFinite(cleanDebit) || cleanDebit <= 0 || !Number.isFinite(cleanCredit) || cleanCredit < 0) {
      throw new BadRequestException('Invalid transfer amounts.');
    }
    if (params.payerId === params.recipientId) {
      throw new BadRequestException('Cannot execute self-transfer.');
    }
    if (params.idempotencyKey && !(await this.redis.checkIdempotency(`ptrans:${params.idempotencyKey}`))) {
      throw new BadRequestException('Duplicate financial transaction blocked.');
    }
    if (params.idempotencyKey && this.useDb && this.txRepo) {
      const existing = await this.txRepo.findOne({ where: { idempotencyKey: params.idempotencyKey } });
      if (existing) throw new BadRequestException('Duplicate financial transaction blocked.');
    }

    const txId = `TRD-${Date.now()}-${Math.floor(1000 + Math.random() * 9000)}`;
    if (this.useDb && this.dataSource) {
      return this.dataSource.transaction(async (mgr) => {
        const ordered = [params.payerId, params.recipientId].sort();
        for (const pid of ordered) {
          await mgr.findOne(PlayerEntity, { where: { id: pid }, lock: { mode: 'pessimistic_write' } });
        }
        const payer = await mgr.findOne(PlayerEntity, { where: { id: params.payerId }, lock: { mode: 'pessimistic_write' } });
        const recip = await mgr.findOne(PlayerEntity, { where: { id: params.recipientId }, lock: { mode: 'pessimistic_write' } });
        if (!payer || !recip) throw new BadRequestException('Player account missing.');
        if (payer.isFrozen || recip.isFrozen) throw new ForbiddenException('Account frozen.');
        if (payer.cashBalance < cleanDebit) throw new BadRequestException('Insufficient buyer/renter funds.');

        payer.cashBalance = Math.round((payer.cashBalance - cleanDebit) * 100) / 100;
        if (params.simulateFailAfterDebit) {
          throw new BadRequestException('Simulated failure triggering atomic rollback.');
        }
        recip.cashBalance = Math.round((recip.cashBalance + cleanCredit) * 100) / 100;
        await mgr.save([payer, recip]);

        await mgr.save(TransactionRecordEntity, mgr.create(TransactionRecordEntity, {
          transactionId: `${txId}-D`,
          playerId: payer.id,
          type: 'DEBIT',
          amount: cleanDebit,
          balanceAfter: payer.cashBalance,
          reason: params.reason,
          plotId: params.plotId || null,
          idempotencyKey: params.idempotencyKey || null,
        }));
        if (cleanCredit > 0) {
          await mgr.save(TransactionRecordEntity, mgr.create(TransactionRecordEntity, {
            transactionId: `${txId}-C`,
            playerId: recip.id,
            type: 'CREDIT',
            amount: cleanCredit,
            balanceAfter: recip.cashBalance,
            reason: params.reason,
            plotId: params.plotId || null,
            idempotencyKey: params.idempotencyKey ? `${params.idempotencyKey}-C` : null,
          }));
        }
        return { transactionId: txId, payerBalance: payer.cashBalance, recipientBalance: recip.cashBalance };
      });
    }

    const payer = await this.getPlayer(params.payerId);
    const recip = await this.getPlayer(params.recipientId);
    if (payer.cashBalance < cleanDebit) throw new BadRequestException('Insufficient funds.');

    const prevPayerBal = payer.cashBalance;
    const prevRecipBal = recip.cashBalance;
    try {
      payer.cashBalance = Math.round((payer.cashBalance - cleanDebit) * 100) / 100;
      if (params.simulateFailAfterDebit) {
        throw new BadRequestException('Simulated failure triggering atomic rollback.');
      }
      recip.cashBalance = Math.round((recip.cashBalance + cleanCredit) * 100) / 100;
      const now = new Date();
      this.memTransactions.push({
        transactionId: `${txId}-D`,
        playerId: payer.id,
        type: 'DEBIT',
        amount: cleanDebit,
        balanceAfter: payer.cashBalance,
        reason: params.reason,
        plotId: params.plotId || null,
        idempotencyKey: params.idempotencyKey || null,
        createdAt: now,
      });
      if (cleanCredit > 0) {
        this.memTransactions.push({
          transactionId: `${txId}-C`,
          playerId: recip.id,
          type: 'CREDIT',
          amount: cleanCredit,
          balanceAfter: recip.cashBalance,
          reason: params.reason,
          plotId: params.plotId || null,
          idempotencyKey: params.idempotencyKey ? `${params.idempotencyKey}-C` : null,
          createdAt: now,
        });
      }
      return { transactionId: txId, payerBalance: payer.cashBalance, recipientBalance: recip.cashBalance };
    } catch (err) {
      // Explicit in-memory atomic rollback on failure
      payer.cashBalance = prevPayerBal;
      recip.cashBalance = prevRecipBal;
      throw err;
    }
  }

  async debitPlayerDirect(playerId: string, amount: number, reason: string, idempotencyKey?: string): Promise<number> {
    const clean = Math.round(Number(amount) * 100) / 100;
    if (!Number.isFinite(clean) || clean <= 0) throw new BadRequestException('Invalid debit amount.');
    if (idempotencyKey && !(await this.redis.checkIdempotency(`pdeb:${idempotencyKey}`))) {
      throw new BadRequestException('Duplicate transaction blocked.');
    }
    const txId = `EQ-${Date.now()}-${Math.floor(1000 + Math.random() * 9000)}`;
    if (this.useDb && this.dataSource) {
      return this.dataSource.transaction(async (mgr) => {
        if (idempotencyKey) {
          const dup = await mgr.findOne(TransactionRecordEntity, { where: { idempotencyKey } });
          if (dup) throw new BadRequestException('Duplicate transaction blocked.');
        }
        const player = await mgr.findOne(PlayerEntity, { where: { id: playerId }, lock: { mode: 'pessimistic_write' } });
        if (!player) throw new BadRequestException('Player not found.');
        if (player.isFrozen) throw new ForbiddenException('Account frozen by administrator.');
        if (player.cashBalance < clean) throw new BadRequestException('Insufficient funds.');
        player.cashBalance = Math.round((player.cashBalance - clean) * 100) / 100;
        await mgr.save(player);
        await mgr.save(TransactionRecordEntity, mgr.create(TransactionRecordEntity, {
          transactionId: txId,
          playerId: player.id,
          type: 'DEBIT',
          amount: clean,
          balanceAfter: player.cashBalance,
          reason,
          plotId: null,
          idempotencyKey: idempotencyKey || null,
        }));
        return player.cashBalance;
      });
    }

    const player = await this.getPlayer(playerId);
    if (player.cashBalance < clean) throw new BadRequestException('Insufficient funds.');
    player.cashBalance = Math.round((player.cashBalance - clean) * 100) / 100;
    this.memTransactions.push({
      transactionId: txId,
      playerId: player.id,
      type: 'DEBIT',
      amount: clean,
      balanceAfter: player.cashBalance,
      reason,
      plotId: null,
      idempotencyKey: idempotencyKey || null,
      createdAt: new Date(),
    });
    return player.cashBalance;
  }

  async listAntiCheatEvents(): Promise<AntiCheatEventEntity[]> {
    if (this.useDb && this.antiCheatRepo) {
      return this.antiCheatRepo.find({ order: { createdAt: 'DESC' }, take: 50 });
    }
    return this.memAntiCheat.slice(-50).reverse();
  }

  async recordAntiCheat(
    playerId: string,
    eventType: string,
    severity: 'LOW' | 'MEDIUM' | 'HIGH' | 'CRITICAL',
    details: string,
  ): Promise<void> {
    if (this.useDb && this.antiCheatRepo) {
      await this.antiCheatRepo.save(this.antiCheatRepo.create({ playerId, eventType, severity, details }));
      await this.recordSecurityAudit(playerId, eventType, severity === 'CRITICAL' || severity === 'HIGH' ? 'HIGH' : 'WARN', details);

      // Evidence-based enforcement: never freeze on a single anomaly; require >= 5 HIGH/CRITICAL events in 15 minutes
      if (severity === 'HIGH' || severity === 'CRITICAL') {
        const recent = await this.antiCheatRepo.find({ where: { playerId }, order: { createdAt: 'DESC' }, take: 20 });
        const cutoff = Date.now() - 15 * 60 * 1000;
        const severeRecent = recent.filter(
          (r) => (r.severity === 'HIGH' || r.severity === 'CRITICAL') && new Date(r.createdAt).getTime() >= cutoff,
        );
        if (severeRecent.length >= 5) {
          await this.setPlayerFrozen(playerId, true);
          await this.recordSecurityAudit(playerId, 'AUTO_FREEZE_THRESHOLD', 'HIGH', `Froze player after ${severeRecent.length} severe anti-cheat violations in 15m.`);
        }
      }
      return;
    }
    this.memAntiCheat.push({
      id: `ac-${Date.now()}`,
      playerId,
      eventType,
      severity,
      details,
      createdAt: new Date(),
    });
    await this.recordSecurityAudit(playerId, eventType, severity === 'CRITICAL' || severity === 'HIGH' ? 'HIGH' : 'WARN', details);
  }

  async recordSecurityAudit(
    actorId: string,
    category: string,
    severity: 'INFO' | 'WARN' | 'HIGH',
    summary: string,
    metadata?: unknown,
  ): Promise<void> {
    const entry: SecurityAuditLogEntity = {
      auditId: `AUD-${Date.now().toString(36)}-${Math.floor(1000 + Math.random() * 8999)}`,
      actorId: (actorId || 'system').slice(0, 64),
      category: (category || 'GENERAL').slice(0, 48),
      severity,
      summary: (summary || '').slice(0, 240),
      metadataJson: metadata ? JSON.stringify(metadata) : null,
      createdAt: new Date(),
    };
    if (this.useDb && this.auditRepo) {
      await this.auditRepo.save(this.auditRepo.create(entry)).catch(() => undefined);
      return;
    }
    this.memSecurityAudits.push(entry);
  }

  async listSecurityAudits(): Promise<SecurityAuditLogEntity[]> {
    if (this.useDb && this.auditRepo) {
      return this.auditRepo.find({ order: { createdAt: 'DESC' }, take: 100 });
    }
    return this.memSecurityAudits.slice(-100).reverse();
  }

  async consumeInventoryForCoop(playerId: string, materialType: string, quantity: number): Promise<number> {
    const cleanQty = Math.floor(Number(quantity || 0));
    if (!materialType || cleanQty <= 0) throw new BadRequestException('Invalid material quantity');
    return this.adjustPlayerInventory(playerId, materialType, -cleanQty);
  }

  async listInventory(playerId: string): Promise<Array<{ materialType: string; quantity: number }>> {
    if (this.useDb && this.invRepo) {
      const rows = await this.invRepo.find({ where: { playerId } });
      return rows.map((r) => ({ materialType: r.materialType, quantity: r.quantity }));
    }
    const map = this.memInventory.get(playerId);
    if (!map) return [];
    return Array.from(map.entries()).map(([materialType, quantity]) => ({ materialType, quantity }));
  }

  async claimPersistentIdempotency(
    scope: string,
    playerId: string,
    idempotencyKey?: string,
  ): Promise<{ isNew: boolean; cachedResponseJson?: string | null }> {
    if (!idempotencyKey) return { isNew: true };
    const cleanScope = scope.slice(0, 48);
    const cleanKey = idempotencyKey.slice(0, 96);
    const compositeKey = `${cleanScope}:${playerId}:${cleanKey}`;
    if (this.useDb && this.idemRepo) {
      try {
        await this.idemRepo.insert({
          compositeKey,
          scope: cleanScope,
          playerId,
          idempotencyKey: cleanKey,
          responseJson: null,
        });
        return { isNew: true };
      } catch (err: unknown) {
        if ((err as { code?: string })?.code === '23505') {
          const existing = await this.idemRepo.findOne({ where: { compositeKey } });
          return { isNew: false, cachedResponseJson: existing?.responseJson ?? null };
        }
        throw err;
      }
    }
    const ok = await this.redis.checkIdempotencyScoped(cleanScope, `${playerId}:${cleanKey}`, 3600);
    return { isNew: ok };
  }

  async saveIdempotencyResponse(scope: string, playerId: string, idempotencyKey: string | undefined, payload: unknown): Promise<void> {
    if (!idempotencyKey || !this.useDb || !this.idemRepo) return;
    const compositeKey = `${scope.slice(0, 48)}:${playerId}:${idempotencyKey.slice(0, 96)}`;
    await this.idemRepo.update({ compositeKey }, { responseJson: JSON.stringify(payload) }).catch(() => undefined);
  }

  async getFinancialReconciliationReport() {
    const players = await this.listPlayers();
    const txs = this.useDb && this.txRepo ? await this.txRepo.find() : this.memTransactions;
    const plots = await this.listPlots();
    const acEvents = await this.listAntiCheatEvents();

    const byPlayer = new Map<string, { credits: number; debits: number; txCount: number }>();
    for (const t of txs) {
      const stat = byPlayer.get(t.playerId) || { credits: 0, debits: 0, txCount: 0 };
      if (t.type === 'CREDIT') stat.credits += Number(t.amount || 0);
      else stat.debits += Number(t.amount || 0);
      stat.txCount += 1;
      byPlayer.set(t.playerId, stat);
    }

    const balanceDiscrepancies: Array<{
      playerId: string;
      recordedCash: number;
      expectedFromLedger: number;
      delta: number;
      txCount: number;
    }> = [];
    const negativeBalances: string[] = [];

    for (const p of players) {
      if (p.cashBalance < 0) negativeBalances.push(p.id);
      const stat = byPlayer.get(p.id) || { credits: 0, debits: 0, txCount: 0 };
      const expected = Math.round((this.memStartingBalance + stat.credits - stat.debits) * 100) / 100;
      const recorded = Math.round(p.cashBalance * 100) / 100;
      const delta = Math.round((recorded - expected) * 100) / 100;
      if (Math.abs(delta) > 0.05) {
        balanceDiscrepancies.push({
          playerId: p.id,
          recordedCash: recorded,
          expectedFromLedger: expected,
          delta,
          txCount: stat.txCount,
        });
      }
    }

    return {
      generatedAtUtc: new Date().toISOString(),
      silentAutoCorrectionApplied: false,
      playersAudited: players.length,
      transactionsAudited: txs.length,
      plotsAudited: plots.length,
      negativeBalances,
      balanceDiscrepancies,
      recentAntiCheatCount: acEvents.length,
      healthy: negativeBalances.length === 0 && balanceDiscrepancies.length === 0,
    };
  }
}
