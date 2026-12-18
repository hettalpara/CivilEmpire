import {
  BadRequestException,
  ConflictException,
  ForbiddenException,
  Injectable,
  InternalServerErrorException,
  NotFoundException,
  Optional,
} from '@nestjs/common';
import { InjectRepository } from '@nestjs/typeorm';
import * as crypto from 'crypto';
import { DataSource, Repository } from 'typeorm';
import { isPostgresRequired, isProductionMode } from '../config/env.config';
import {
  EquipmentRentalBookingEntity,
  EquipmentRentalListingEntity,
  InventoryEntity,
  MarketplaceReviewEntity,
  PlayerEntity,
  PlayerMaterialListingEntity,
  PlayerOwnedEquipmentEntity,
  PlayerTradeTransactionEntity,
  TransactionRecordEntity,
} from '../database/entities';
import { BASE_MATERIAL_PRICES, EQUIPMENT_CATALOG } from './domain-constants';
import { EconomyService } from './economy.service';
import { MultiplayerSessionService } from './multiplayer-session.service';
import { RedisCacheService } from './redis-cache.service';

export type QualityGrade = 'Economy' | 'Standard' | 'Premium';
export type RentalPricingMode = 'Hourly' | 'Daily' | 'ProjectBased';

@Injectable()
export class PlayerTradingService {
  private readonly memMatListings = new Map<string, PlayerMaterialListingEntity>();
  private readonly memTrades = new Map<string, PlayerTradeTransactionEntity>();
  private readonly memOwnedEquip = new Map<string, PlayerOwnedEquipmentEntity>();
  private readonly memRentalListings = new Map<string, EquipmentRentalListingEntity>();
  private readonly memRentalBookings = new Map<string, EquipmentRentalBookingEntity>();
  private readonly memReviews = new Map<string, MarketplaceReviewEntity>();

  private readonly activeLocks = new Set<string>();
  private readonly idempotencyResults = new Map<string, unknown>();

  constructor(
    private readonly economy: EconomyService,
    private readonly mpSessions: MultiplayerSessionService,
    @Optional() private readonly dataSource?: DataSource,
    @Optional() @InjectRepository(PlayerMaterialListingEntity) private readonly matListRepo?: Repository<PlayerMaterialListingEntity>,
    @Optional() @InjectRepository(PlayerTradeTransactionEntity) private readonly tradeRepo?: Repository<PlayerTradeTransactionEntity>,
    @Optional() @InjectRepository(PlayerOwnedEquipmentEntity) private readonly equipRepo?: Repository<PlayerOwnedEquipmentEntity>,
    @Optional() @InjectRepository(EquipmentRentalListingEntity) private readonly rentalListRepo?: Repository<EquipmentRentalListingEntity>,
    @Optional() @InjectRepository(EquipmentRentalBookingEntity) private readonly bookingRepo?: Repository<EquipmentRentalBookingEntity>,
    @Optional() @InjectRepository(MarketplaceReviewEntity) private readonly reviewRepo?: Repository<MarketplaceReviewEntity>,
    @Optional() private readonly redis?: RedisCacheService,
  ) {}

  private get dbConn(): DataSource | undefined {
    return this.dataSource ?? this.matListRepo?.manager?.connection;
  }

  private get useDb(): boolean {
    const ready = Boolean(this.matListRepo && this.matListRepo.manager?.connection?.isInitialized);
    if (!ready && isPostgresRequired()) {
      throw new InternalServerErrorException('USE_POSTGRES=true but PlayerTradingService PostgreSQL repository is uninitialized.');
    }
    return ready;
  }

  private async withLock<T>(key: string, fn: () => Promise<T>): Promise<T> {
    if (this.activeLocks.has(key)) {
      throw new ConflictException(`Resource '${key}' is locked by an active transaction.`);
    }
    this.activeLocks.add(key);
    const rLock = await this.redis?.acquireLock(`trade:${key}`, 10000);
    if (this.redis?.isRedisConnected() && !rLock) {
      this.activeLocks.delete(key);
      throw new ConflictException(`Distributed lock active for '${key}'. Retry momentarily.`);
    }
    try {
      return await fn();
    } finally {
      await this.redis?.releaseLock(rLock ?? null);
      this.activeLocks.delete(key);
    }
  }

  // ===== LISTING HELPERS =====

  private async getMatListing(listingId: string): Promise<PlayerMaterialListingEntity> {
    const l = this.useDb && this.matListRepo
      ? await this.matListRepo.findOne({ where: { listingId } })
      : this.memMatListings.get(listingId);
    if (!l) throw new NotFoundException(`Listing '${listingId}' not found.`);
    return l;
  }

  private async saveMatListing(l: PlayerMaterialListingEntity): Promise<PlayerMaterialListingEntity> {
    l.updatedAt = new Date();
    if (this.useDb && this.matListRepo) return this.matListRepo.save(l);
    this.memMatListings.set(l.listingId, l);
    return l;
  }

  private async getTradeById(transactionId: string): Promise<PlayerTradeTransactionEntity> {
    const t = this.useDb && this.tradeRepo
      ? await this.tradeRepo.findOne({ where: { transactionId } })
      : this.memTrades.get(transactionId);
    if (!t) throw new NotFoundException(`Trade transaction '${transactionId}' not found.`);
    return t;
  }

  private async saveTrade(t: PlayerTradeTransactionEntity): Promise<PlayerTradeTransactionEntity> {
    t.updatedAt = new Date();
    if (this.useDb && this.tradeRepo) return this.tradeRepo.save(t);
    this.memTrades.set(t.transactionId, t);
    return t;
  }

  private async getOwnedEquipment(equipmentId: string): Promise<PlayerOwnedEquipmentEntity> {
    const eq = this.useDb && this.equipRepo
      ? await this.equipRepo.findOne({ where: { equipmentId } })
      : this.memOwnedEquip.get(equipmentId);
    if (!eq) throw new NotFoundException(`Equipment '${equipmentId}' not found.`);
    return eq;
  }

  private async saveOwnedEquipment(eq: PlayerOwnedEquipmentEntity): Promise<PlayerOwnedEquipmentEntity> {
    eq.updatedAt = new Date();
    if (this.useDb && this.equipRepo) return this.equipRepo.save(eq);
    this.memOwnedEquip.set(eq.equipmentId, eq);
    return eq;
  }

  private async getRentalListing(rentalListingId: string): Promise<EquipmentRentalListingEntity> {
    const r = this.useDb && this.rentalListRepo
      ? await this.rentalListRepo.findOne({ where: { rentalListingId } })
      : this.memRentalListings.get(rentalListingId);
    if (!r) throw new NotFoundException(`Rental listing '${rentalListingId}' not found.`);
    return r;
  }

  private async saveRentalListing(r: EquipmentRentalListingEntity): Promise<EquipmentRentalListingEntity> {
    r.updatedAt = new Date();
    if (this.useDb && this.rentalListRepo) return this.rentalListRepo.save(r);
    this.memRentalListings.set(r.rentalListingId, r);
    return r;
  }

  private async getRentalBooking(rentalId: string): Promise<EquipmentRentalBookingEntity> {
    const b = this.useDb && this.bookingRepo
      ? await this.bookingRepo.findOne({ where: { rentalId } })
      : this.memRentalBookings.get(rentalId);
    if (!b) throw new NotFoundException(`Rental booking '${rentalId}' not found.`);
    return b;
  }

  private async saveRentalBooking(b: EquipmentRentalBookingEntity): Promise<EquipmentRentalBookingEntity> {
    if (this.useDb && this.bookingRepo) return this.bookingRepo.save(b);
    this.memRentalBookings.set(b.rentalId, b);
    return b;
  }

  // ===== 1. PLAYER MATERIAL MARKETPLACE =====

  async createMaterialListing(
    sellerId: string,
    dto: {
      materialType: string;
      qualityGrade?: QualityGrade;
      quantity: number;
      unitPrice: number;
      location?: string;
    },
  ): Promise<PlayerMaterialListingEntity> {
    const mat = (dto.materialType || '').trim();
    const basePrice = BASE_MATERIAL_PRICES[mat];
    if (!basePrice) throw new BadRequestException(`Unknown material '${mat}'.`);

    const grade: QualityGrade = dto.qualityGrade && ['Economy', 'Standard', 'Premium'].includes(dto.qualityGrade)
      ? dto.qualityGrade
      : 'Standard';
    const qty = Math.floor(Number(dto.quantity || 0));
    const unitPrice = Math.round(Number(dto.unitPrice || 0) * 100) / 100;
    if (!Number.isFinite(qty) || qty <= 0 || qty > 5000) throw new BadRequestException('Quantity must be 1..5000.');
    if (!Number.isFinite(unitPrice) || unitPrice < 1 || unitPrice > 50000) throw new BadRequestException('Unit price must be 1..50000.');

    return this.withLock(`seller_inv:${sellerId}:${mat}`, async () => {
      const sellerProf = this.mpSessions.getOwnProfile(sellerId);
      const listingId = `LST-${crypto.randomBytes(4).toString('hex').toUpperCase()}`;
      if (this.useDb && this.dbConn?.isInitialized) {
        return this.dbConn.transaction(async (mgr) => {
          const seller = await mgr.findOne(PlayerEntity, { where: { id: sellerId }, lock: { mode: 'pessimistic_write' } });
          if (!seller) throw new BadRequestException('Player not found.');
          if (seller.isFrozen) throw new ForbiddenException('Account frozen by administrator.');

          const inv = await mgr.findOne(InventoryEntity, {
            where: { playerId: sellerId, materialType: mat },
            lock: { mode: 'pessimistic_write' },
          });
          const have = inv ? Math.max(0, inv.quantity) : 0;
          if (have < qty) {
            throw new BadRequestException(`Insufficient inventory to list ${qty}x ${mat} (available: ${have}).`);
          }
          inv!.quantity = have - qty;
          await mgr.save(inv!);

          const entity = mgr.create(PlayerMaterialListingEntity, {
            listingId,
            sellerId,
            sellerName: sellerProf.displayName || sellerProf.username,
            materialType: mat,
            qualityGrade: grade,
            initialQuantity: qty,
            availableQuantity: qty,
            reservedQuantity: 0,
            unitPrice,
            location: (dto.location || 'Central Civic Depot').trim().slice(0, 120),
            status: 'Active',
          });
          return mgr.save(entity);
        });
      }

      await this.economy.getPlayer(sellerId);
      const sellerHave = await this.economy.getPlayerMaterialQty(sellerId, mat);
      if (sellerHave < qty) {
        throw new BadRequestException(`Insufficient inventory to list ${qty}x ${mat} (available: ${sellerHave}).`);
      }

      // Reserve listed units out of free warehouse inventory so seller cannot oversell!
      await this.economy.adjustPlayerInventory(sellerId, mat, -qty);

      const listing: PlayerMaterialListingEntity = {
        listingId,
        sellerId,
        sellerName: sellerProf.displayName || sellerProf.username,
        materialType: mat,
        qualityGrade: grade,
        initialQuantity: qty,
        availableQuantity: qty,
        reservedQuantity: 0,
        unitPrice,
        location: (dto.location || 'Central Civic Depot').trim().slice(0, 120),
        status: 'Active',
        createdAt: new Date(),
        updatedAt: new Date(),
      };
      return this.saveMatListing(listing);
    });
  }

  async editOrPauseListing(
    sellerId: string,
    listingId: string,
    dto: { unitPrice?: number; status?: 'Active' | 'Paused' | 'Cancelled'; location?: string },
  ): Promise<PlayerMaterialListingEntity> {
    return this.withLock(`listing:${listingId}`, async () => {
      const l = await this.getMatListing(listingId);
      if (l.sellerId !== sellerId) {
        throw new ForbiddenException('Only the listing seller can modify or cancel this listing.');
      }
      if (l.status === 'Cancelled' || l.status === 'SoldOut') {
        throw new ConflictException(`Listing cannot be modified in status '${l.status}'.`);
      }
      if (typeof dto.unitPrice === 'number' && Number.isFinite(dto.unitPrice) && dto.unitPrice >= 1 && dto.unitPrice <= 50000) {
        l.unitPrice = Math.round(dto.unitPrice * 100) / 100;
      }
      if (typeof dto.location === 'string' && dto.location.trim().length > 0) {
        l.location = dto.location.trim().slice(0, 120);
      }
      if (dto.status === 'Cancelled') {
        const unsold = Math.max(0, l.availableQuantity);
        l.availableQuantity = 0;
        l.status = 'Cancelled';
        if (unsold > 0) {
          await this.economy.adjustPlayerInventory(sellerId, l.materialType, unsold);
        }
      } else if (dto.status === 'Paused' || dto.status === 'Active') {
        l.status = l.availableQuantity <= 0 ? 'SoldOut' : dto.status;
      }
      return this.saveMatListing(l);
    });
  }

  async browseMaterialListings(filters: {
    materialType?: string;
    qualityGrade?: string;
    minQty?: number;
    maxPrice?: number;
    location?: string;
    sellerId?: string;
    includeInactive?: boolean;
  }) {
    const all = this.useDb && this.matListRepo
      ? await this.matListRepo.find()
      : Array.from(this.memMatListings.values());
    const mat = (filters.materialType || '').trim().toLowerCase();
    const grade = (filters.qualityGrade || '').trim().toLowerCase();
    const loc = (filters.location || '').trim().toLowerCase();
    const minQty = Number.isFinite(filters.minQty) ? Number(filters.minQty) : 0;
    const maxPrice = Number.isFinite(filters.maxPrice) && Number(filters.maxPrice) > 0 ? Number(filters.maxPrice) : Number.MAX_SAFE_INTEGER;

    return all
      .filter((l) => {
        if (!filters.includeInactive && l.status !== 'Active') return false;
        if (filters.sellerId && l.sellerId !== filters.sellerId) return false;
        if (mat && l.materialType.toLowerCase() !== mat) return false;
        if (grade && l.qualityGrade.toLowerCase() !== grade) return false;
        if (l.availableQuantity < minQty) return false;
        if (l.unitPrice > maxPrice) return false;
        if (loc && !l.location.toLowerCase().includes(loc)) return false;
        return true;
      })
      .sort((a, b) => a.unitPrice - b.unitPrice);
  }

  // ===== 2. SECURE ATOMIC CHECKOUT & DELIVERY =====

  async purchaseMaterialListing(
    buyerId: string,
    listingId: string,
    dto: { quantity: number; targetPlotId?: string; simulateFailAfterDebit?: boolean },
    idempotencyKey?: string,
  ): Promise<PlayerTradeTransactionEntity> {
    const cleanKey = idempotencyKey ? `trade:${buyerId}:${idempotencyKey}` : null;
    if (cleanKey && this.idempotencyResults.has(cleanKey)) {
      return this.idempotencyResults.get(cleanKey) as PlayerTradeTransactionEntity;
    }
    if (cleanKey && this.useDb && this.tradeRepo) {
      const existingDbTx = await this.tradeRepo.findOne({ where: { idempotencyKey: cleanKey } });
      if (existingDbTx) {
        this.idempotencyResults.set(cleanKey, existingDbTx);
        return existingDbTx;
      }
    }

    const qty = Math.floor(Number(dto.quantity || 0));
    if (!Number.isFinite(qty) || qty <= 0) throw new BadRequestException('Requested purchase quantity must be positive.');

    return this.withLock(`listing:${listingId}`, async () => {
      if (cleanKey && this.idempotencyResults.has(cleanKey)) {
        return this.idempotencyResults.get(cleanKey) as PlayerTradeTransactionEntity;
      }
      if (cleanKey && this.useDb && this.tradeRepo) {
        const existingDbTx = await this.tradeRepo.findOne({ where: { idempotencyKey: cleanKey } });
        if (existingDbTx) {
          this.idempotencyResults.set(cleanKey, existingDbTx);
          return existingDbTx;
        }
      }

      if (this.useDb && this.dbConn?.isInitialized) {
        const buyerProf = this.mpSessions.getOwnProfile(buyerId);
        const committedTx = await this.dbConn.transaction(async (mgr) => {
          const l = await mgr.findOne(PlayerMaterialListingEntity, {
            where: { listingId },
            lock: { mode: 'pessimistic_write' },
          });
          if (!l) throw new NotFoundException(`Listing '${listingId}' not found.`);
          if (l.status !== 'Active') {
            throw new ConflictException(`Listing '${l.listingId}' is not active (${l.status}).`);
          }
          if (l.sellerId === buyerId) {
            throw new BadRequestException('Seller cannot purchase their own listing.');
          }
          if (qty > l.availableQuantity) {
            throw new ConflictException(`Insufficient listing stock (${l.availableQuantity} available, requested ${qty}).`);
          }

          const subtotal = Math.round(l.unitPrice * qty * 100) / 100;
          const taxAmount = Math.round(subtotal * 0.05 * 100) / 100;
          const platformFee = Math.round(subtotal * 0.03 * 100) / 100;
          const totalBuyerCharged = Math.round((subtotal + taxAmount) * 100) / 100;
          const netSellerPayout = Math.round((subtotal - platformFee) * 100) / 100;

          const baseRef = BASE_MATERIAL_PRICES[l.materialType] || l.unitPrice;
          const fraudFlag = l.unitPrice > baseRef * 5 || l.unitPrice < baseRef * 0.1;

          // Deterministic wallet lock order prevents PostgreSQL deadlocks under concurrent cross-trades
          for (const pid of [buyerId, l.sellerId].sort()) {
            await mgr.findOne(PlayerEntity, { where: { id: pid }, lock: { mode: 'pessimistic_write' } });
          }
          const buyer = await mgr.findOne(PlayerEntity, { where: { id: buyerId }, lock: { mode: 'pessimistic_write' } });
          const seller = await mgr.findOne(PlayerEntity, { where: { id: l.sellerId }, lock: { mode: 'pessimistic_write' } });
          if (!buyer || !seller) throw new BadRequestException('Buyer or seller wallet missing.');
          if (buyer.isFrozen || seller.isFrozen) throw new ForbiddenException('Account frozen.');
          if (buyer.cashBalance < totalBuyerCharged) {
            throw new BadRequestException(`Insufficient funds ($${buyer.cashBalance} < $${totalBuyerCharged}).`);
          }

          l.availableQuantity -= qty;
          l.reservedQuantity += qty;
          if (l.availableQuantity === 0) l.status = 'SoldOut';
          l.updatedAt = new Date();
          await mgr.save(l);

          buyer.cashBalance = Math.round((buyer.cashBalance - totalBuyerCharged) * 100) / 100;
          if (dto.simulateFailAfterDebit) {
            throw new BadRequestException('Simulated failure triggering atomic rollback.');
          }
          seller.cashBalance = Math.round((seller.cashBalance + netSellerPayout) * 100) / 100;
          await mgr.save([buyer, seller]);

          const txId = `TRD-${Date.now()}-${Math.floor(1000 + Math.random() * 9000)}`;
          await mgr.save(TransactionRecordEntity, mgr.create(TransactionRecordEntity, {
            transactionId: `${txId}-D`,
            playerId: buyerId,
            type: 'DEBIT',
            amount: totalBuyerCharged,
            balanceAfter: buyer.cashBalance,
            reason: `Player Trade: ${qty}x ${l.materialType} (${l.qualityGrade}) from ${l.sellerName}`,
            plotId: dto.targetPlotId || 'WAREHOUSE',
            idempotencyKey: cleanKey ? `${cleanKey}:D` : null,
          }));
          if (netSellerPayout > 0) {
            await mgr.save(TransactionRecordEntity, mgr.create(TransactionRecordEntity, {
              transactionId: `${txId}-C`,
              playerId: l.sellerId,
              type: 'CREDIT',
              amount: netSellerPayout,
              balanceAfter: seller.cashBalance,
              reason: `Player Trade Sale: ${qty}x ${l.materialType} (${l.qualityGrade})`,
              plotId: dto.targetPlotId || 'WAREHOUSE',
              idempotencyKey: cleanKey ? `${cleanKey}:C` : null,
            }));
          }

          const txEntity = mgr.create(PlayerTradeTransactionEntity, {
            transactionId: txId,
            listingId: l.listingId,
            sellerId: l.sellerId,
            sellerName: l.sellerName,
            buyerId,
            buyerName: buyerProf.displayName || buyerProf.username,
            materialType: l.materialType,
            qualityGrade: l.qualityGrade,
            quantity: qty,
            unitPrice: l.unitPrice,
            subtotal,
            taxAmount,
            platformFee,
            totalBuyerCharged,
            netSellerPayout,
            targetPlotId: (dto.targetPlotId || 'WAREHOUSE').trim().slice(0, 48),
            deliveryStatus: 'PendingDispatch',
            disputeStatus: 'None',
            disputeReason: '',
            idempotencyKey: cleanKey,
            fraudFlag,
          });
          return mgr.save(txEntity);
        });

        if (committedTx.fraudFlag) {
          await this.economy.recordAntiCheat(
            buyerId,
            'TRADE_PRICE_ANOMALY',
            'MEDIUM',
            `Listing ${committedTx.listingId} unitPrice=${committedTx.unitPrice}`,
          );
        }
        if (cleanKey) this.idempotencyResults.set(cleanKey, committedTx);
        return committedTx;
      }

      const l = await this.getMatListing(listingId);
      if (l.status !== 'Active') {
        throw new ConflictException(`Listing '${l.listingId}' is not active (${l.status}).`);
      }
      if (l.sellerId === buyerId) {
        throw new BadRequestException('Seller cannot purchase their own listing.');
      }
      if (qty > l.availableQuantity) {
        throw new ConflictException(`Insufficient listing stock (${l.availableQuantity} available, requested ${qty}).`);
      }

      // Server-side authoritative pricing, tax (5%), and marketplace fee (3%)
      const subtotal = Math.round(l.unitPrice * qty * 100) / 100;
      const taxAmount = Math.round(subtotal * 0.05 * 100) / 100;
      const platformFee = Math.round(subtotal * 0.03 * 100) / 100;
      const totalBuyerCharged = Math.round((subtotal + taxAmount) * 100) / 100;
      const netSellerPayout = Math.round((subtotal - platformFee) * 100) / 100;

      // Suspicious/fraud telemetry check
      const baseRef = BASE_MATERIAL_PRICES[l.materialType] || l.unitPrice;
      const fraudFlag = l.unitPrice > baseRef * 5 || l.unitPrice < baseRef * 0.1;
      if (fraudFlag) {
        await this.economy.recordAntiCheat(
          buyerId,
          'TRADE_PRICE_ANOMALY',
          'MEDIUM',
          `Listing ${l.listingId} unitPrice=${l.unitPrice} vs ref=${baseRef}`,
        );
      }

      const prevAvail = l.availableQuantity;
      const prevRes = l.reservedQuantity;
      const prevStatus = l.status;

      // Step A: Lock & reserve listing units
      l.availableQuantity -= qty;
      l.reservedQuantity += qty;
      if (l.availableQuantity === 0) l.status = 'SoldOut';
      await this.saveMatListing(l);

      try {
        // Step B: Atomic wallet transfer (buyer debit + seller payout; auto-rolls back on insufficient funds or injected failure)
        const transfer = await this.economy.executeAtomicPlayerTransfer({
          payerId: buyerId,
          recipientId: l.sellerId,
          debitAmount: totalBuyerCharged,
          creditAmount: netSellerPayout,
          plotId: dto.targetPlotId || 'WAREHOUSE',
          reason: `Player Trade: ${qty}x ${l.materialType} (${l.qualityGrade}) from ${l.sellerName}`,
          idempotencyKey: cleanKey || undefined,
          simulateFailAfterDebit: dto.simulateFailAfterDebit,
        });

        const buyerProf = this.mpSessions.getOwnProfile(buyerId);
        const tx: PlayerTradeTransactionEntity = {
          transactionId: transfer.transactionId,
          listingId: l.listingId,
          sellerId: l.sellerId,
          sellerName: l.sellerName,
          buyerId,
          buyerName: buyerProf.displayName || buyerProf.username,
          materialType: l.materialType,
          qualityGrade: l.qualityGrade,
          quantity: qty,
          unitPrice: l.unitPrice,
          subtotal,
          taxAmount,
          platformFee,
          totalBuyerCharged,
          netSellerPayout,
          targetPlotId: (dto.targetPlotId || 'WAREHOUSE').trim().slice(0, 48),
          deliveryStatus: 'PendingDispatch',
          disputeStatus: 'None',
          disputeReason: '',
          idempotencyKey: cleanKey,
          fraudFlag,
          createdAt: new Date(),
          updatedAt: new Date(),
        };

        await this.saveTrade(tx);
        if (cleanKey) this.idempotencyResults.set(cleanKey, tx);
        return tx;
      } catch (err) {
        // Explicit listing state rollback if payment/settlement fails!
        l.availableQuantity = prevAvail;
        l.reservedQuantity = prevRes;
        l.status = prevStatus;
        await this.saveMatListing(l);
        throw err;
      }
    });
  }

  async confirmDispatch(sellerId: string, transactionId: string): Promise<PlayerTradeTransactionEntity> {
    return this.withLock(`trade:${transactionId}`, async () => {
      const tx = await this.getTradeById(transactionId);
      if (tx.sellerId !== sellerId) throw new ForbiddenException('Only the seller can dispatch this order.');
      if (tx.deliveryStatus !== 'PendingDispatch') {
        throw new ConflictException(`Cannot dispatch order in status '${tx.deliveryStatus}'.`);
      }
      tx.deliveryStatus = 'Dispatched';
      return this.saveTrade(tx);
    });
  }

  async confirmDelivery(buyerId: string, transactionId: string): Promise<{ transaction: PlayerTradeTransactionEntity; buyerQuantity: number }> {
    return this.withLock(`trade:${transactionId}`, async () => {
      const tx = await this.getTradeById(transactionId);
      if (tx.buyerId !== buyerId) throw new ForbiddenException('Only the buyer can confirm receipt of delivery.');
      if (tx.deliveryStatus === 'Delivered') {
        throw new ConflictException('Delivery already confirmed (duplicate material claim blocked).');
      }
      if (tx.deliveryStatus === 'CancelledRefunded') {
        throw new ConflictException('Cancelled order cannot be delivered.');
      }

      const l = await this.getMatListing(tx.listingId);
      l.reservedQuantity = Math.max(0, l.reservedQuantity - tx.quantity);
      await this.saveMatListing(l);

      const newQty = await this.economy.adjustPlayerInventory(buyerId, tx.materialType, tx.quantity);
      tx.deliveryStatus = 'Delivered';
      await this.saveTrade(tx);
      return { transaction: tx, buyerQuantity: newQty };
    });
  }

  async cancelTradeAndRefund(actorId: string, transactionId: string): Promise<PlayerTradeTransactionEntity> {
    return this.withLock(`trade:${transactionId}`, async () => {
      const tx = await this.getTradeById(transactionId);
      if (tx.buyerId !== actorId && tx.sellerId !== actorId) {
        throw new ForbiddenException('Not a party to this trade.');
      }
      if (tx.deliveryStatus !== 'PendingDispatch') {
        throw new ConflictException(`Cancellation only permitted before dispatch (current: '${tx.deliveryStatus}').`);
      }

      // Reverse funds cleanly (seller returns payout -> buyer refunded subtotal + tax)
      await this.economy.executeAtomicPlayerTransfer({
        payerId: tx.sellerId,
        recipientId: tx.buyerId,
        debitAmount: tx.netSellerPayout,
        creditAmount: tx.totalBuyerCharged,
        reason: `Trade Cancellation Refund: ${tx.transactionId}`,
        idempotencyKey: `refund:${tx.transactionId}`,
      });

      const l = await this.getMatListing(tx.listingId);
      l.reservedQuantity = Math.max(0, l.reservedQuantity - tx.quantity);
      if (l.status !== 'Cancelled') {
        l.availableQuantity += tx.quantity;
        l.status = 'Active';
      } else {
        await this.economy.adjustPlayerInventory(tx.sellerId, tx.materialType, tx.quantity);
      }
      await this.saveMatListing(l);

      tx.deliveryStatus = 'CancelledRefunded';
      return this.saveTrade(tx);
    });
  }

  // ===== 3. EQUIPMENT OWNERSHIP & RENTALS =====

  async acquireOwnedEquipment(ownerId: string, equipmentType: string): Promise<PlayerOwnedEquipmentEntity> {
    const spec = EQUIPMENT_CATALOG[equipmentType];
    if (!spec) throw new BadRequestException(`Unknown equipment type '${equipmentType}'.`);

    await this.economy.debitPlayerDirect(ownerId, spec.purchasePrice, `Acquire Equipment: ${spec.displayName}`);
    const prof = this.mpSessions.getOwnProfile(ownerId);
    const eq: PlayerOwnedEquipmentEntity = {
      equipmentId: `PEQ-${crypto.randomBytes(4).toString('hex').toUpperCase()}`,
      ownerId,
      ownerName: prof.displayName || prof.username,
      equipmentType: spec.equipmentType,
      displayName: spec.displayName,
      purchasePrice: spec.purchasePrice,
      condition01: 1.0,
      isListedForRent: false,
      activeRentalId: null,
      createdAt: new Date(),
      updatedAt: new Date(),
    };
    return this.saveOwnedEquipment(eq);
  }

  async listPlayerOwnedEquipment(ownerId: string): Promise<PlayerOwnedEquipmentEntity[]> {
    const all = this.useDb && this.equipRepo ? await this.equipRepo.find({ where: { ownerId } }) : Array.from(this.memOwnedEquip.values());
    return all.filter((e) => e.ownerId === ownerId);
  }

  async createEquipmentRentalListing(
    ownerId: string,
    dto: {
      equipmentId: string;
      hourlyRate: number;
      dailyRate: number;
      projectRate: number;
      location?: string;
    },
  ): Promise<EquipmentRentalListingEntity> {
    return this.withLock(`equip:${dto.equipmentId}`, async () => {
      const eq = await this.getOwnedEquipment(dto.equipmentId);
      if (eq.ownerId !== ownerId) {
        throw new ForbiddenException('Only the verified equipment owner can create a rental listing.');
      }
      if (eq.activeRentalId) {
        throw new ConflictException('Equipment is currently rented out.');
      }
      const existing = (this.useDb && this.rentalListRepo
        ? await this.rentalListRepo.find({ where: { equipmentId: eq.equipmentId } })
        : Array.from(this.memRentalListings.values())).find((x) => x.equipmentId === eq.equipmentId && x.status !== 'Cancelled');
      if (existing) {
        throw new ConflictException('An active rental listing already exists for this equipment.');
      }

      const h = Math.round(Number(dto.hourlyRate || 0) * 100) / 100;
      const d = Math.round(Number(dto.dailyRate || 0) * 100) / 100;
      const p = Math.round(Number(dto.projectRate || 0) * 100) / 100;
      if (h < 10 || d < 50 || p < 100) {
        throw new BadRequestException('Rental rates must be at least $10/hr, $50/day, $100/project.');
      }

      eq.isListedForRent = true;
      await this.saveOwnedEquipment(eq);

      const listing: EquipmentRentalListingEntity = {
        rentalListingId: `RLST-${crypto.randomBytes(4).toString('hex').toUpperCase()}`,
        equipmentId: eq.equipmentId,
        ownerId: eq.ownerId,
        ownerName: eq.ownerName,
        equipmentType: eq.equipmentType,
        equipmentName: eq.displayName,
        condition01: eq.condition01,
        hourlyRate: h,
        dailyRate: d,
        projectRate: p,
        location: (dto.location || 'CivilCity Equipment Yard').trim().slice(0, 120),
        status: 'Available',
        createdAt: new Date(),
        updatedAt: new Date(),
      };
      return this.saveRentalListing(listing);
    });
  }

  async browseEquipmentRentals(filters: { equipmentType?: string; availableOnly?: boolean; maxDailyRate?: number }) {
    const all = this.useDb && this.rentalListRepo
      ? await this.rentalListRepo.find()
      : Array.from(this.memRentalListings.values());
    const t = (filters.equipmentType || '').trim().toLowerCase();
    const maxD = Number.isFinite(filters.maxDailyRate) && Number(filters.maxDailyRate) > 0 ? Number(filters.maxDailyRate) : Number.MAX_SAFE_INTEGER;
    return all.filter((r) => {
      if (r.status === 'Cancelled') return false;
      if (filters.availableOnly && r.status !== 'Available') return false;
      if (t && r.equipmentType.toLowerCase() !== t) return false;
      if (r.dailyRate > maxD) return false;
      return true;
    });
  }

  async requestEquipmentRental(
    renterId: string,
    rentalListingId: string,
    dto: { pricingMode: RentalPricingMode; durationUnits: number; targetPlotId?: string },
    idempotencyKey?: string,
  ): Promise<EquipmentRentalBookingEntity> {
    const cleanKey = idempotencyKey ? `rreq:${renterId}:${idempotencyKey}` : null;
    if (cleanKey && this.idempotencyResults.has(cleanKey)) {
      return this.idempotencyResults.get(cleanKey) as EquipmentRentalBookingEntity;
    }
    if (cleanKey && this.useDb && this.bookingRepo) {
      const existingB = await this.bookingRepo.findOne({ where: { idempotencyKey: cleanKey } });
      if (existingB) {
        this.idempotencyResults.set(cleanKey, existingB);
        return existingB;
      }
    }

    const r = await this.getRentalListing(rentalListingId);
    if (r.ownerId === renterId) throw new BadRequestException('Owner cannot rent their own equipment.');
    if (r.status !== 'Available') throw new ConflictException(`Equipment is currently '${r.status}'.`);

    const mode: RentalPricingMode = ['Hourly', 'Daily', 'ProjectBased'].includes(dto.pricingMode) ? dto.pricingMode : 'Daily';
    const units = Math.min(60, Math.max(1, Math.floor(Number(dto.durationUnits || 1))));
    const rate = mode === 'Hourly' ? r.hourlyRate : (mode === 'ProjectBased' ? r.projectRate : r.dailyRate);
    const totalFee = Math.round(rate * units * 100) / 100;

    const renter = await this.economy.getPlayer(renterId);
    if (renter.cashBalance < totalFee) {
      throw new BadRequestException(`Insufficient funds for rental request ($${totalFee}).`);
    }

    const renterProf = this.mpSessions.getOwnProfile(renterId);
    const booking: EquipmentRentalBookingEntity = {
      rentalId: `RENT-${crypto.randomBytes(4).toString('hex').toUpperCase()}`,
      rentalListingId: r.rentalListingId,
      equipmentId: r.equipmentId,
      ownerId: r.ownerId,
      ownerName: r.ownerName,
      renterId,
      renterName: renterProf.displayName || renterProf.username,
      equipmentName: r.equipmentName,
      pricingMode: mode,
      durationUnits: units,
      rateApplied: rate,
      totalFee,
      latePenaltyFee: 0,
      targetPlotId: (dto.targetPlotId || 'WAREHOUSE').trim().slice(0, 48),
      status: 'Requested',
      requestedAtUtc: new Date().toISOString(),
      startedAtUtc: null,
      expectedEndAtUtc: null,
      returnedAtUtc: null,
      idempotencyKey: cleanKey,
    };

    const saved = await this.saveRentalBooking(booking);
    if (cleanKey) this.idempotencyResults.set(cleanKey, saved);
    return saved;
  }

  async respondToRentalRequest(
    ownerId: string,
    rentalId: string,
    accept: boolean,
  ): Promise<EquipmentRentalBookingEntity> {
    const bPre = await this.getRentalBooking(rentalId);
    return this.withLock(`equip:${bPre.equipmentId}`, async () => {
      if (this.useDb && this.dbConn?.isInitialized) {
        try {
          return await this.dbConn.transaction(async (mgr) => {
            const b = await mgr.findOne(EquipmentRentalBookingEntity, { where: { rentalId }, lock: { mode: 'pessimistic_write' } });
            if (!b) throw new NotFoundException(`Rental booking '${rentalId}' not found.`);
            if (b.ownerId !== ownerId) throw new ForbiddenException('Only the equipment owner can accept or reject rental requests.');
            if (b.status !== 'Requested') throw new ConflictException(`Rental request is already '${b.status}'.`);

            if (!accept) {
              b.status = 'Rejected';
              return mgr.save(b);
            }

            const eq = await mgr.findOne(PlayerOwnedEquipmentEntity, { where: { equipmentId: b.equipmentId }, lock: { mode: 'pessimistic_write' } });
            if (!eq) throw new NotFoundException(`Equipment '${b.equipmentId}' not found.`);
            if (eq.activeRentalId) {
              throw new ConflictException(`Double booking blocked: '${b.equipmentName}' already has an Active rental.`);
            }
            const activeInDb = await mgr.findOne(EquipmentRentalBookingEntity, {
              where: { equipmentId: b.equipmentId, status: 'Active' },
            });
            if (activeInDb) {
              throw new ConflictException(`Double booking blocked: '${b.equipmentName}' already has an Active rental.`);
            }

            for (const pid of [b.renterId, b.ownerId].sort()) {
              await mgr.findOne(PlayerEntity, { where: { id: pid }, lock: { mode: 'pessimistic_write' } });
            }
            const renter = await mgr.findOne(PlayerEntity, { where: { id: b.renterId }, lock: { mode: 'pessimistic_write' } });
            const owner = await mgr.findOne(PlayerEntity, { where: { id: b.ownerId }, lock: { mode: 'pessimistic_write' } });
            if (!renter || !owner) throw new BadRequestException('Renter or owner wallet missing.');
            if (renter.cashBalance < b.totalFee) throw new BadRequestException('Insufficient renter funds.');

            const ownerPayout = Math.round(b.totalFee * 0.97 * 100) / 100;
            renter.cashBalance = Math.round((renter.cashBalance - b.totalFee) * 100) / 100;
            owner.cashBalance = Math.round((owner.cashBalance + ownerPayout) * 100) / 100;
            await mgr.save([renter, owner]);

            const txId = `RNT-${Date.now()}-${Math.floor(1000 + Math.random() * 9000)}`;
            await mgr.save(TransactionRecordEntity, mgr.create(TransactionRecordEntity, {
              transactionId: `${txId}-D`,
              playerId: b.renterId,
              type: 'DEBIT',
              amount: b.totalFee,
              balanceAfter: renter.cashBalance,
              reason: `Equipment Rental (${b.pricingMode} x${b.durationUnits}): ${b.equipmentName}`,
              plotId: b.targetPlotId,
              idempotencyKey: `rental_accept:${b.rentalId}:D`,
            }));
            await mgr.save(TransactionRecordEntity, mgr.create(TransactionRecordEntity, {
              transactionId: `${txId}-C`,
              playerId: b.ownerId,
              type: 'CREDIT',
              amount: ownerPayout,
              balanceAfter: owner.cashBalance,
              reason: `Equipment Rental Payout: ${b.equipmentName}`,
              plotId: b.targetPlotId,
              idempotencyKey: `rental_accept:${b.rentalId}:C`,
            }));

            const now = new Date();
            const durationMs = b.pricingMode === 'Hourly'
              ? b.durationUnits * 3600 * 1000
              : (b.pricingMode === 'Daily' ? b.durationUnits * 24 * 3600 * 1000 : b.durationUnits * 7 * 24 * 3600 * 1000);
            b.status = 'Active';
            b.startedAtUtc = now.toISOString();
            b.expectedEndAtUtc = new Date(now.getTime() + durationMs).toISOString();

            eq.activeRentalId = b.rentalId;
            await mgr.save(eq);

            const listing = await mgr.findOne(EquipmentRentalListingEntity, { where: { rentalListingId: b.rentalListingId }, lock: { mode: 'pessimistic_write' } });
            if (listing) {
              listing.status = 'Rented';
              await mgr.save(listing);
            }

            return mgr.save(b);
          });
        } catch (err: unknown) {
          const code = (err as { code?: string })?.code;
          if (code === '23505') {
            throw new ConflictException(`Double booking blocked by PostgreSQL constraint: '${bPre.equipmentName}' already has an Active rental.`);
          }
          throw err;
        }
      }

      const b = await this.getRentalBooking(rentalId);
      if (b.ownerId !== ownerId) throw new ForbiddenException('Only the equipment owner can accept or reject rental requests.');
      if (b.status !== 'Requested') throw new ConflictException(`Rental request is already '${b.status}'.`);

      if (!accept) {
        b.status = 'Rejected';
        return this.saveRentalBooking(b);
      }

      // Double-booking prevention check inside exclusive equipment lock!
      const allBookings = Array.from(this.memRentalBookings.values());
      if (allBookings.some((other) => other.equipmentId === b.equipmentId && other.status === 'Active')) {
        throw new ConflictException(`Double booking blocked: '${b.equipmentName}' already has an Active rental.`);
      }

      const eq = await this.getOwnedEquipment(b.equipmentId);
      if (eq.activeRentalId) {
        throw new ConflictException(`Equipment '${b.equipmentName}' is already actively rented.`);
      }

      await this.economy.executeAtomicPlayerTransfer({
        payerId: b.renterId,
        recipientId: b.ownerId,
        debitAmount: b.totalFee,
        creditAmount: Math.round(b.totalFee * 0.97 * 100) / 100,
        plotId: b.targetPlotId,
        reason: `Equipment Rental (${b.pricingMode} x${b.durationUnits}): ${b.equipmentName}`,
        idempotencyKey: `rental_accept:${b.rentalId}`,
      });

      const now = new Date();
      const durationMs = b.pricingMode === 'Hourly'
        ? b.durationUnits * 3600 * 1000
        : (b.pricingMode === 'Daily' ? b.durationUnits * 24 * 3600 * 1000 : b.durationUnits * 7 * 24 * 3600 * 1000);
      b.status = 'Active';
      b.startedAtUtc = now.toISOString();
      b.expectedEndAtUtc = new Date(now.getTime() + durationMs).toISOString();

      eq.activeRentalId = b.rentalId;
      await this.saveOwnedEquipment(eq);

      const listing = await this.getRentalListing(b.rentalListingId);
      listing.status = 'Rented';
      await this.saveRentalListing(listing);

      return this.saveRentalBooking(b);
    });
  }

  async returnRentedEquipment(
    actorId: string,
    rentalId: string,
    dto?: { simulateLateHours?: number; conditionWear?: number },
  ): Promise<EquipmentRentalBookingEntity> {
    const bPre = await this.getRentalBooking(rentalId);
    return this.withLock(`equip:${bPre.equipmentId}`, async () => {
      const b = await this.getRentalBooking(rentalId);
      if (b.renterId !== actorId && b.ownerId !== actorId) {
        throw new ForbiddenException('Only renter or owner can finalize equipment return.');
      }
      if (b.status !== 'Active') {
        throw new ConflictException(`Only Active rentals can be returned (current: '${b.status}').`);
      }

      const now = Date.now();
      const expectedMs = b.expectedEndAtUtc ? new Date(b.expectedEndAtUtc).getTime() : now;
      const allowSimOverrides = !isProductionMode();
      const simulatedExtraMs = allowSimOverrides ? Math.max(0, Number(dto?.simulateLateHours || 0)) * 3600 * 1000 : 0;
      const overdueHours = Math.max(0, (now + simulatedExtraMs - expectedMs) / (3600 * 1000));

      let penalty = 0;
      if (overdueHours > 0.1) {
        // Agreed game late-return penalty: 25% of base rate per late period (capped at 1x totalFee)
        penalty = Math.min(b.totalFee, Math.round(Math.max(50, (b.rateApplied * 0.25) * Math.ceil(overdueHours / 4)) * 100) / 100);
        try {
          await this.economy.executeAtomicPlayerTransfer({
            payerId: b.renterId,
            recipientId: b.ownerId,
            debitAmount: penalty,
            creditAmount: penalty,
            plotId: b.targetPlotId,
            reason: `Late Equipment Return Penalty: ${b.equipmentName} (${b.rentalId})`,
            idempotencyKey: `late_pen:${b.rentalId}`,
          });
        } catch {
          // Record penalty even if renter balance dropped below fee cleanly (no crash)
        }
      }

      b.latePenaltyFee = penalty;
      b.returnedAtUtc = new Date().toISOString();
      b.status = penalty > 0 ? 'LateReturned' : 'Returned';

      const eq = await this.getOwnedEquipment(b.equipmentId);
      eq.activeRentalId = null;
      const wear = allowSimOverrides ? Math.max(0.02, Math.min(0.2, Number(dto?.conditionWear || 0.03))) : 0.03;
      eq.condition01 = Math.max(0.25, Number((eq.condition01 - wear).toFixed(2)));
      await this.saveOwnedEquipment(eq);

      const listing = await this.getRentalListing(b.rentalListingId);
      listing.condition01 = eq.condition01;
      listing.status = 'Available';
      await this.saveRentalListing(listing);

      return this.saveRentalBooking(b);
    });
  }

  // ===== 4. REVIEWS, DISPUTES, STATS & HISTORY =====

  async submitVerifiedReview(
    reviewerId: string,
    dto: { referenceType: 'Trade' | 'Rental'; referenceId: string; rating: number; comment?: string },
  ): Promise<MarketplaceReviewEntity> {
    const refId = (dto.referenceId || '').trim();
    if (!refId) throw new BadRequestException('referenceId required.');
    const rating = Math.min(5, Math.max(1, Math.round(Number(dto.rating || 5))));

    let targetSellerId = '';
    if (dto.referenceType === 'Rental') {
      const b = await this.getRentalBooking(refId);
      if (b.renterId !== reviewerId) throw new ForbiddenException('Only the renter can review this rental.');
      if (b.status !== 'Returned' && b.status !== 'LateReturned') {
        throw new ConflictException('Reviews are permitted only after completed equipment return.');
      }
      targetSellerId = b.ownerId;
    } else {
      const tx = await this.getTradeById(refId);
      if (tx.buyerId !== reviewerId) throw new ForbiddenException('Only the buyer can review this trade.');
      if (tx.deliveryStatus !== 'Delivered') {
        throw new ConflictException('Reviews are permitted only after verified delivery completion.');
      }
      targetSellerId = tx.sellerId;
    }

    const allReviews = this.useDb && this.reviewRepo ? await this.reviewRepo.find() : Array.from(this.memReviews.values());
    if (allReviews.some((r) => r.referenceId === refId && r.reviewerId === reviewerId)) {
      throw new ConflictException('You have already reviewed this transaction.');
    }

    const prof = this.mpSessions.getOwnProfile(reviewerId);
    const rev: MarketplaceReviewEntity = {
      reviewId: `REV-${crypto.randomBytes(4).toString('hex').toUpperCase()}`,
      referenceType: dto.referenceType === 'Rental' ? 'Rental' : 'Trade',
      referenceId: refId,
      reviewerId,
      reviewerName: prof.displayName || prof.username,
      sellerId: targetSellerId,
      rating,
      comment: (dto.comment || '').trim().slice(0, 240),
      createdAt: new Date(),
    };

    if (this.useDb && this.reviewRepo) return this.reviewRepo.save(rev);
    this.memReviews.set(rev.reviewId, rev);
    return rev;
  }

  async openDispute(actorId: string, transactionId: string, reason: string): Promise<PlayerTradeTransactionEntity> {
    const tx = await this.getTradeById(transactionId);
    if (tx.buyerId !== actorId && tx.sellerId !== actorId) {
      throw new ForbiddenException('Only transaction participants can open a dispute.');
    }
    const cleanReason = (reason || '').trim().slice(0, 240);
    if (cleanReason.length < 4) throw new BadRequestException('Dispute reason must be at least 4 characters.');
    tx.disputeStatus = 'Open';
    tx.disputeReason = cleanReason;
    return this.saveTrade(tx);
  }

  async getSellerReputation(sellerId: string) {
    const prof = this.mpSessions.getOwnProfile(sellerId);
    const allReviews = this.useDb && this.reviewRepo ? await this.reviewRepo.find({ where: { sellerId } }) : Array.from(this.memReviews.values());
    const reviews = allReviews.filter((r) => r.sellerId === sellerId);
    const allTrades = this.useDb && this.tradeRepo ? await this.tradeRepo.find() : Array.from(this.memTrades.values());
    const allRentals = this.useDb && this.bookingRepo ? await this.bookingRepo.find() : Array.from(this.memRentalBookings.values());

    const completedSales = allTrades.filter((t) => t.sellerId === sellerId && t.deliveryStatus === 'Delivered');
    const completedRentals = allRentals.filter((r) => r.ownerId === sellerId && (r.status === 'Returned' || r.status === 'LateReturned'));
    const disputedCount = allTrades.filter((t) => t.sellerId === sellerId && t.disputeStatus !== 'None').length;
    const fraudFlagsCount = allTrades.filter((t) => (t.sellerId === sellerId || t.buyerId === sellerId) && t.fraudFlag).length;
    const avg = reviews.length > 0 ? reviews.reduce((s, r) => s + r.rating, 0) / reviews.length : 5.0;

    return {
      playerId: sellerId,
      username: prof.displayName || prof.username,
      averageRating: Number(avg.toFixed(2)),
      reviewCount: reviews.length,
      completedSalesCount: completedSales.length,
      completedRentalsCount: completedRentals.length,
      disputedCount,
      fraudFlagsCount,
      totalTradeRevenue: Math.round(completedSales.reduce((s, t) => s + t.netSellerPayout, 0) * 100) / 100,
      reviews: reviews.slice(0, 20),
    };
  }

  async getPlayerHistoryAndRentals(playerId: string) {
    const allTrades = this.useDb && this.tradeRepo ? await this.tradeRepo.find() : Array.from(this.memTrades.values());
    const allRentals = this.useDb && this.bookingRepo ? await this.bookingRepo.find() : Array.from(this.memRentalBookings.values());

    return {
      purchases: allTrades.filter((t) => t.buyerId === playerId).sort((a, b) => new Date(b.createdAt).getTime() - new Date(a.createdAt).getTime()),
      sales: allTrades.filter((t) => t.sellerId === playerId).sort((a, b) => new Date(b.createdAt).getTime() - new Date(a.createdAt).getTime()),
      rentals: allRentals.filter((r) => r.renterId === playerId || r.ownerId === playerId),
      ownedEquipment: await this.listPlayerOwnedEquipment(playerId),
      inventory: await this.economy.getPlayerInventorySnapshot(playerId),
    };
  }
}
