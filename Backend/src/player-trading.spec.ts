import {
  BadRequestException,
  ConflictException,
  ForbiddenException,
} from '@nestjs/common';
import { JwtModule } from '@nestjs/jwt';
import { Test } from '@nestjs/testing';
import { EconomyService } from './services/economy.service';
import { MultiplayerSessionService } from './services/multiplayer-session.service';
import { PlayerTradingService } from './services/player-trading.service';
import { RedisCacheService } from './services/redis-cache.service';

describe('Phase 11E: Player Trading Marketplace, Atomic Escrow & Equipment Rentals', () => {
  let economy: EconomyService;
  let mpSessions: MultiplayerSessionService;
  let trading: PlayerTradingService;

  beforeEach(async () => {
    const mod = await Test.createTestingModule({
      imports: [JwtModule.register({ secret: 'test-secret' })],
      providers: [RedisCacheService, EconomyService, MultiplayerSessionService, PlayerTradingService],
    }).compile();

    economy = mod.get(EconomyService);
    mpSessions = mod.get(MultiplayerSessionService);
    trading = mod.get(PlayerTradingService);

    await economy.getOrCreatePlayer('seller_A', 'AliceSupplier', null, 'dev_seller');
    mpSessions.upsertProfile('seller_A', 'AliceSupplier', 'AliceSupplier', 'SiteSupervisor');

    await economy.getOrCreatePlayer('buyer_B', 'BobContractor', null, 'dev_buyer');
    mpSessions.upsertProfile('buyer_B', 'BobContractor', 'BobContractor', 'CivilEngineer');

    await economy.getOrCreatePlayer('buyer_C', 'CharlieBuilder', null, 'dev_charlie');
    mpSessions.upsertProfile('buyer_C', 'CharlieBuilder', 'CharlieBuilder', 'Mason');

    // Seed initial Cement for seller_A from official market (uses starting cash $150,000)
    await economy.buyMaterial('seller_A', 'Cement', 40);
  });

  it('handles valid listing, atomic purchase, dispatch, delivery, verified reviews, and seller stats', async () => {
    const buyerCashBefore = (await economy.getPlayer('buyer_B')).cashBalance;
    const sellerCashBefore = (await economy.getPlayer('seller_A')).cashBalance;
    const sellerCementBefore = await economy.getPlayerMaterialQty('seller_A', 'Cement');
    expect(sellerCementBefore).toBeGreaterThanOrEqual(40);

    const listing = await trading.createMaterialListing('seller_A', {
      materialType: 'Cement',
      qualityGrade: 'Premium',
      quantity: 20,
      unitPrice: 200,
      location: 'West Industrial Depot',
    });
    expect(listing.availableQuantity).toBe(20);
    // Inventory reserved immediately upon listing
    expect(await economy.getPlayerMaterialQty('seller_A', 'Cement')).toBe(sellerCementBefore - 20);

    const tx = await trading.purchaseMaterialListing('buyer_B', listing.listingId, { quantity: 10 }, 'idem-valid-1');
    expect(tx.subtotal).toBe(2000);
    expect(tx.taxAmount).toBe(100);
    expect(tx.platformFee).toBe(60);
    expect(tx.totalBuyerCharged).toBe(2100);
    expect(tx.netSellerPayout).toBe(1940);
    expect(tx.deliveryStatus).toBe('PendingDispatch');

    const buyerAfterPay = await economy.getPlayer('buyer_B');
    const sellerAfterPay = await economy.getPlayer('seller_A');
    expect(buyerAfterPay.cashBalance).toBeCloseTo(buyerCashBefore - 2100, 2);
    expect(sellerAfterPay.cashBalance).toBeCloseTo(sellerCashBefore + 1940, 2);

    // Buyer cannot review before delivery confirmation
    await expect(
      trading.submitVerifiedReview('buyer_B', { referenceType: 'Trade', referenceId: tx.transactionId, rating: 5 }),
    ).rejects.toThrow(ConflictException);

    await trading.confirmDispatch('seller_A', tx.transactionId);
    const delivered = await trading.confirmDelivery('buyer_B', tx.transactionId);
    expect(delivered.transaction.deliveryStatus).toBe('Delivered');
    expect(delivered.buyerQuantity).toBe(10);

    // Duplicate delivery confirmation blocked (prevents material duplication!)
    await expect(trading.confirmDelivery('buyer_B', tx.transactionId)).rejects.toThrow(ConflictException);

    const review = await trading.submitVerifiedReview('buyer_B', {
      referenceType: 'Trade',
      referenceId: tx.transactionId,
      rating: 5,
      comment: 'Fast premium cement delivery',
    });
    expect(review.rating).toBe(5);

    const rep = await trading.getSellerReputation('seller_A');
    expect(rep.completedSalesCount).toBe(1);
    expect(rep.averageRating).toBe(5);
    expect(rep.totalTradeRevenue).toBe(1940);
  });

  it('rejects insufficient funds, insufficient inventory, self-purchase, and unauthorized modifications', async () => {
    const listing = await trading.createMaterialListing('seller_A', {
      materialType: 'Cement',
      qualityGrade: 'Standard',
      quantity: 10,
      unitPrice: 25000, // 10 units -> $262,500
    });

    // Cannot list more than owned
    await expect(
      trading.createMaterialListing('seller_A', { materialType: 'Cement', quantity: 999, unitPrice: 150 }),
    ).rejects.toThrow(BadRequestException);

    // Seller cannot purchase own listing
    await expect(
      trading.purchaseMaterialListing('seller_A', listing.listingId, { quantity: 1 }, 'self-1'),
    ).rejects.toThrow(BadRequestException);

    // Insufficient inventory on listing
    await expect(
      trading.purchaseMaterialListing('buyer_B', listing.listingId, { quantity: 15 }, 'over-1'),
    ).rejects.toThrow(ConflictException);

    // Unauthorized edit/cancel by non-owner
    await expect(
      trading.editOrPauseListing('buyer_B', listing.listingId, { status: 'Cancelled' }),
    ).rejects.toThrow(ForbiddenException);

    // Insufficient buyer funds -> drain buyer_C down to $1,000 first (starting cash = $150,000)
    await economy.debitPlayerDirect('buyer_C', 149000, 'Drain wallet for test');
    await expect(
      trading.purchaseMaterialListing('buyer_C', listing.listingId, { quantity: 5 }, 'poor-1'),
    ).rejects.toThrow(BadRequestException);

    // Seller cancels listing -> unsold inventory restored!
    const beforeCancelQty = await economy.getPlayerMaterialQty('seller_A', 'Cement');
    await trading.editOrPauseListing('seller_A', listing.listingId, { status: 'Cancelled' });
    expect(await economy.getPlayerMaterialQty('seller_A', 'Cement')).toBe(beforeCancelQty + 10);
  });

  it('prevents concurrent overselling, enforces idempotency keys, and atomically rolls back failed checkout', async () => {
    const listing = await trading.createMaterialListing('seller_A', {
      materialType: 'Cement',
      qualityGrade: 'Economy',
      quantity: 5,
      unitPrice: 180,
    });

    const buyerCashBefore = (await economy.getPlayer('buyer_B')).cashBalance;
    const sellerCashBefore = (await economy.getPlayer('seller_A')).cashBalance;

    // Injected mid-transfer failure triggers full atomic rollback of wallet + listing stock
    await expect(
      trading.purchaseMaterialListing(
        'buyer_B',
        listing.listingId,
        { quantity: 5, simulateFailAfterDebit: true },
        'fail-rollback-1',
      ),
    ).rejects.toThrow(/Simulated failure triggering atomic rollback/i);

    expect((await economy.getPlayer('buyer_B')).cashBalance).toBeCloseTo(buyerCashBefore, 2);
    expect((await economy.getPlayer('seller_A')).cashBalance).toBeCloseTo(sellerCashBefore, 2);
    const afterRollback = (await trading.browseMaterialListings({ sellerId: 'seller_A' })).find(
      (l) => l.listingId === listing.listingId,
    );
    expect(afterRollback?.availableQuantity).toBe(5);
    expect(afterRollback?.status).toBe('Active');

    // Concurrent race on last 5 units: Buyer B vs Buyer C
    const [r1, r2] = await Promise.allSettled([
      trading.purchaseMaterialListing('buyer_B', listing.listingId, { quantity: 5 }, 'race-b'),
      trading.purchaseMaterialListing('buyer_C', listing.listingId, { quantity: 5 }, 'race-c'),
    ]);
    const wins = [r1, r2].filter((r) => r.status === 'fulfilled');
    const losses = [r1, r2].filter((r) => r.status === 'rejected');
    expect(wins.length).toBe(1);
    expect(losses.length).toBe(1);

    // Duplicate idempotency retry returns original tx without double charging
    const winningTx = (wins[0] as PromiseFulfilledResult<any>).value;
    const retryKey = winningTx.buyerId === 'buyer_B' ? 'race-b' : 'race-c';
    const walletBeforeRetry = (await economy.getPlayer(winningTx.buyerId)).cashBalance;
    const retryTx = await trading.purchaseMaterialListing(
      winningTx.buyerId,
      listing.listingId,
      { quantity: 5 },
      retryKey,
    );
    expect(retryTx.transactionId).toBe(winningTx.transactionId);
    expect((await economy.getPlayer(winningTx.buyerId)).cashBalance).toBe(walletBeforeRetry);

    // Cancel & refund pre-dispatch reverses wallet balances cleanly back to $150,000
    await trading.cancelTradeAndRefund(winningTx.buyerId, winningTx.transactionId);
    expect((await economy.getPlayer(winningTx.buyerId)).cashBalance).toBeCloseTo(150000, 1);
  });

  it('enforces verified equipment ownership, double-booking prevention, return, and late-return penalty', async () => {
    const ownedEq = await trading.acquireOwnedEquipment('seller_A', 'Excavator');

    // Unauthorized non-owner cannot list equipment
    await expect(
      trading.createEquipmentRentalListing('buyer_B', {
        equipmentId: ownedEq.equipmentId,
        hourlyRate: 80,
        dailyRate: 450,
        projectRate: 2500,
      }),
    ).rejects.toThrow(ForbiddenException);

    const rList = await trading.createEquipmentRentalListing('seller_A', {
      equipmentId: ownedEq.equipmentId,
      hourlyRate: 100,
      dailyRate: 500,
      projectRate: 3000,
    });

    const reqB = await trading.requestEquipmentRental('buyer_B', rList.rentalListingId, {
      pricingMode: 'Daily',
      durationUnits: 2,
      targetPlotId: 'PLOT-COM-01',
    });
    const reqC = await trading.requestEquipmentRental('buyer_C', rList.rentalListingId, {
      pricingMode: 'Daily',
      durationUnits: 2,
      targetPlotId: 'PLOT-COM-02',
    });

    // Concurrent approval of competing requests -> only ONE active booking allowed (zero double-booking!)
    const [a1, a2] = await Promise.allSettled([
      trading.respondToRentalRequest('seller_A', reqB.rentalId, true),
      trading.respondToRentalRequest('seller_A', reqC.rentalId, true),
    ]);
    const accepted = [a1, a2].filter((x) => x.status === 'fulfilled');
    const blocked = [a1, a2].filter((x) => x.status === 'rejected');
    expect(accepted.length).toBe(1);
    expect(blocked.length).toBe(1);

    const activeBooking = (accepted[0] as PromiseFulfilledResult<any>).value;
    const renterBeforeReturn = (await economy.getPlayer(activeBooking.renterId)).cashBalance;

    // Simulate return 50 hours overdue -> applies late penalty & restores availability
    const returned = await trading.returnRentedEquipment(activeBooking.renterId, activeBooking.rentalId, {
      simulateLateHours: 50,
      conditionWear: 0.05,
    });
    expect(returned.status).toBe('LateReturned');
    expect(returned.latePenaltyFee).toBeGreaterThan(0);
    expect((await economy.getPlayer(activeBooking.renterId)).cashBalance).toBeCloseTo(
      renterBeforeReturn - returned.latePenaltyFee,
      2,
    );

    const availableAgain = await trading.browseEquipmentRentals({ availableOnly: true });
    expect(availableAgain.some((x) => x.rentalListingId === rList.rentalListingId)).toBe(true);
  });
});
