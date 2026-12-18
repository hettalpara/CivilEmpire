import { Test } from '@nestjs/testing';
import { AppModule } from './app.module';
import { GameController } from './controllers/game.controller';
import { AdminController } from './controllers/admin.controller';
import { calculateMonthlyEmi, SIX_BANKS } from './services/domain-constants';

describe('Civil Empire Backend Authoritative Economy & Anti-Cheat', () => {
  let gameController: GameController;
  let adminController: AdminController;

  beforeAll(async () => {
    process.env.ADMIN_API_KEY = 'test-admin-key-2026';
    const moduleRef = await Test.createTestingModule({
      imports: [AppModule],
    }).compile();
    gameController = moduleRef.get(GameController);
    adminController = moduleRef.get(AdminController);
  });

  it('exposes 6 fictional banks and calculates exact EMI', () => {
    expect(gameController.listBanks()).toHaveLength(6);
    expect(SIX_BANKS[0].bankName).toBe('Apex Civic Bank');
    const emi = calculateMonthlyEmi(100000, 6.0, 12);
    expect(emi).toBeGreaterThan(8606);
    expect(emi).toBeLessThan(8607);
  });

  it('authenticates, purchases plot, takes loan, buys material, unlocks ad slot, and flags cash tampering', async () => {
    const auth = await gameController.login({ provider: 'guest', username: 'TestArchitect', deviceId: 'dev-001' });
    expect(auth.accessToken).toBeTruthy();
    expect(auth.unlockedWorkerSlots).toBe(4);

    const req = { headers: { authorization: `Bearer ${auth.accessToken}` } };

    // Purchase plot
    const plot = await gameController.purchasePlot(req, 'PLOT-RES-01', 'idem-plot-1');
    expect(plot.ownerId).toBe(auth.playerId);
    expect(plot.deedId).toContain('CE-DEED-');

    // Take loan
    const loan = await gameController.takeLoan(req, { bankId: 'apex_civic', amount: 50000, months: 24 });
    expect(loan.monthlyEmi).toBeGreaterThan(2200);

    // Buy cement
    const matRes = await gameController.buyMaterial(req, { materialType: 'Cement', quantity: 25 });
    expect(matRes.quantity).toBe(25);

    // Verify AdMob Rewarded Slot unlock
    const adRes = await gameController.verifyAdSlot(req, { adUnitId: 'test-unit', ssvNonce: 'nonce-12345678' });
    expect(adRes.unlockedWorkerSlots).toBe(5);

    // Anti-cheat: replay same ad nonce fails and logs alert
    await expect(
      gameController.verifyAdSlot(req, { adUnitId: 'test-unit', ssvNonce: 'nonce-12345678' }),
    ).rejects.toThrow();

    // Anti-cheat: inflated cash tampering triggers CRITICAL alert
    await gameController.autosave(req, {
      clientCashEstimate: 99_999_999,
      gameMode: 'Career',
      role: 'OwnerEngineer',
    });

    // Admin key missing or invalid must be rejected cleanly
    await expect(adminController.antiCheat()).rejects.toThrow();
    await expect(adminController.antiCheat('wrong-key')).rejects.toThrow();

    const alerts = await adminController.antiCheat('test-admin-key-2026');
    expect(alerts.some((a) => a.eventType === 'CASH_TAMPER_SUSPECTED')).toBe(true);

    const overview = await adminController.overview('test-admin-key-2026');
    expect(overview.totalPlayers).toBeGreaterThanOrEqual(1);
    expect(overview.ownedPlots).toBeGreaterThanOrEqual(1);
  });
});
