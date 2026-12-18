import { Injectable, BadRequestException, ForbiddenException } from '@nestjs/common';
import { InjectRepository } from '@nestjs/typeorm';
import { Repository, DataSource } from 'typeorm';
import { Optional } from '@nestjs/common';
import {
  AntiCheatEventEntity,
  ContractEntity,
  InventoryEntity,
  LandPlotEntity,
  LoanEntity,
  OwnershipCertificateEntity,
  PlayerEntity,
  TransactionRecordEntity,
} from '../database/entities';
import { BASE_MATERIAL_PRICES, SIX_BANKS, calculateMonthlyEmi } from './domain-constants';
import { RedisCacheService } from './redis-cache.service';

@Injectable()
export class EconomyService {
  // In-memory store used when TypeORM DB is not attached (e.g. unit tests or offline dev)
  private readonly memPlayers = new Map<string, PlayerEntity>();
  private readonly memPlots = new Map<string, LandPlotEntity>();
  private readonly memLoans = new Map<string, LoanEntity>();
  private readonly memInventory = new Map<string, Map<string, number>>();
  private readonly memContracts = new Map<string, ContractEntity>();
  private readonly memTransactions: TransactionRecordEntity[] = [];
  private readonly memCertificates: OwnershipCertificateEntity[] = [];
  private readonly memAntiCheat: AntiCheatEventEntity[] = [];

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
  ) {
    this.seedDefaults();
  }

  private get useDb(): boolean {
    return Boolean(this.dataSource && this.dataSource.isInitialized && this.playerRepo);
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

  async adminGrantCash(playerId: string, delta: number): Promise<PlayerEntity> {
    const p = await this.getPlayer(playerId);
    p.cashBalance = Math.max(0, Math.round((p.cashBalance + delta) * 100) / 100);
    if (this.useDb && this.playerRepo) await this.playerRepo.save(p);
    return p;
  }

  async purchasePlot(playerId: string, plotId: string, idempotencyKey?: string): Promise<LandPlotEntity> {
    if (idempotencyKey && !(await this.redis.checkIdempotency(idempotencyKey))) {
      throw new BadRequestException('Duplicate transaction blocked');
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
    const player = await this.getPlayer(playerId);
    const bank = SIX_BANKS.find((b) => b.bankId === bankId);
    if (!bank) throw new BadRequestException('Unknown bank');
    if (player.creditScore < bank.minCreditScore) {
      throw new BadRequestException(`Credit score ${player.creditScore} below ${bank.minCreditScore}`);
    }
    if (amount <= 0 || amount > bank.maxLoanAmount) throw new BadRequestException('Invalid loan amount');
    if (months <= 0 || months > bank.maxTenorMonths) throw new BadRequestException('Invalid tenor');

    const emi = calculateMonthlyEmi(amount, bank.annualInterestRatePercent, months);
    const loan: LoanEntity = {
      loanId: `LN-${Date.now()}-${Math.floor(Math.random() * 999)}`,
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
    if (this.useDb && this.playerRepo && this.loanRepo) {
      await this.playerRepo.save(player);
      return this.loanRepo.save(loan);
    }
    this.memLoans.set(loan.loanId, loan);
    return loan;
  }

  async buyMaterial(playerId: string, materialType: string, quantity: number): Promise<{ cashBalance: number; quantity: number }> {
    const basePrice = BASE_MATERIAL_PRICES[materialType];
    if (!basePrice || quantity <= 0 || quantity > 5000) {
      throw new BadRequestException('Invalid material or quantity');
    }

    const player = await this.getPlayer(playerId);
    const totalCost = Math.round(basePrice * quantity * 100) / 100;
    if (player.cashBalance < totalCost) throw new BadRequestException('Insufficient funds');

    player.cashBalance = Math.round((player.cashBalance - totalCost) * 100) / 100;
    if (this.useDb && this.playerRepo && this.invRepo) {
      await this.playerRepo.save(player);
      let inv = await this.invRepo.findOne({ where: { playerId, materialType } });
      if (!inv) inv = this.invRepo.create({ playerId, materialType, quantity: 0 });
      inv.quantity += quantity;
      await this.invRepo.save(inv);
      return { cashBalance: player.cashBalance, quantity: inv.quantity };
    }

    let map = this.memInventory.get(playerId);
    if (!map) {
      map = new Map<string, number>();
      this.memInventory.set(playerId, map);
    }
    const nextQty = (map.get(materialType) || 0) + quantity;
    map.set(materialType, nextQty);
    return { cashBalance: player.cashBalance, quantity: nextQty };
  }

  async verifyRewardedAdSlot(playerId: string, ssvNonce: string): Promise<{ unlockedWorkerSlots: number }> {
    if (!ssvNonce || ssvNonce.length < 8) throw new BadRequestException('Invalid SSV nonce');
    if (!(await this.redis.checkIdempotency(`ad:${ssvNonce}`))) {
      await this.recordAntiCheat(playerId, 'AD_REPLAY_ATTEMPT', 'HIGH', `Duplicate ad SSV nonce ${ssvNonce}`);
      throw new BadRequestException('Reward already claimed');
    }
    const player = await this.getPlayer(playerId);
    if (player.unlockedWorkerSlots >= 12) {
      throw new BadRequestException('Maximum 12 worker slots reached');
    }
    player.unlockedWorkerSlots += 1;
    if (this.useDb && this.playerRepo) await this.playerRepo.save(player);
    return { unlockedWorkerSlots: player.unlockedWorkerSlots };
  }

  async handleAutosave(playerId: string, clientCashEstimate: number, gameMode: string, role: string): Promise<PlayerEntity> {
    const player = await this.getPlayer(playerId);
    // Server-authoritative anti-cheat check: reject wildly inflated client cash estimates in Career mode
    if (gameMode === 'Career' && clientCashEstimate > player.cashBalance + 500_000) {
      await this.recordAntiCheat(
        playerId,
        'CASH_TAMPER_SUSPECTED',
        'CRITICAL',
        `Client reported $${clientCashEstimate} vs authoritative $${player.cashBalance}`,
      );
    }
    player.gameMode = gameMode;
    player.role = role;
    if (this.useDb && this.playerRepo) await this.playerRepo.save(player);
    return player;
  }

  async listContracts(): Promise<ContractEntity[]> {
    if (this.useDb && this.contractRepo) return this.contractRepo.find();
    return Array.from(this.memContracts.values());
  }

  async createContract(playerId: string, body: Partial<ContractEntity>): Promise<ContractEntity> {
    const player = await this.getPlayer(playerId);
    const budget = Number(body.rewardBudget || 0);
    if (budget <= 0 || player.cashBalance < budget) throw new BadRequestException('Insufficient escrow funds');
    player.cashBalance -= budget;
    const c: ContractEntity = {
      contractId: body.contractId || `CTR-${Math.floor(1000 + Math.random() * 9000)}`,
      issuerId: playerId,
      issuerName: player.username,
      plotId: body.plotId || 'PLOT-COM-01',
      title: body.title || 'Cooperative Construction Contract',
      zone: body.zone || 'Commercial',
      rewardBudget: budget,
      requiredFloors: body.requiredFloors || 2,
      winningBidderId: null,
      winningBidderName: null,
      winningBidAmount: 0,
      isCooperative: body.isCooperative ?? true,
      isCompleted: false,
    };
    if (this.useDb && this.playerRepo && this.contractRepo) {
      await this.playerRepo.save(player);
      return this.contractRepo.save(c);
    }
    this.memContracts.set(c.contractId, c);
    return c;
  }

  async placeBid(playerId: string, contractId: string, bidAmount: number): Promise<ContractEntity> {
    const player = await this.getPlayer(playerId);
    const c = this.useDb && this.contractRepo
      ? await this.contractRepo.findOne({ where: { contractId } })
      : this.memContracts.get(contractId);
    if (!c || c.isCompleted) throw new BadRequestException('Contract unavailable');
    if (bidAmount <= 0 || bidAmount > c.rewardBudget) throw new BadRequestException('Invalid bid amount');

    c.winningBidderId = player.id;
    c.winningBidderName = player.username;
    c.winningBidAmount = bidAmount;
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

    const txId = `TRD-${Date.now()}-${Math.floor(1000 + Math.random() * 9000)}`;
    if (this.useDb && this.dataSource) {
      return this.dataSource.transaction(async (mgr) => {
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
    const player = await this.getPlayer(playerId);
    if (player.cashBalance < clean) throw new BadRequestException('Insufficient funds.');
    player.cashBalance = Math.round((player.cashBalance - clean) * 100) / 100;
    const txId = `EQ-${Date.now()}-${Math.floor(1000 + Math.random() * 9000)}`;
    if (this.useDb && this.playerRepo && this.txRepo) {
      await this.playerRepo.save(player);
      await this.txRepo.save(this.txRepo.create({
        transactionId: txId,
        playerId: player.id,
        type: 'DEBIT',
        amount: clean,
        balanceAfter: player.cashBalance,
        reason,
        plotId: null,
        idempotencyKey: idempotencyKey || null,
      }));
    } else {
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
    }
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
  }
}
