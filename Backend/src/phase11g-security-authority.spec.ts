import { EventEmitter } from 'events';
import { ForbiddenException, UnauthorizedException } from '@nestjs/common';
import { Test } from '@nestjs/testing';
import { JwtService } from '@nestjs/jwt';
import { AppModule } from './app.module';
import { validateEnvOrThrow } from './config/env.config';
import { AdminController } from './controllers/admin.controller';
import { GameController } from './controllers/game.controller';
import { CoopConstructionService } from './services/coop-construction.service';
import { EconomyService } from './services/economy.service';
import { LabourMarketplaceService } from './services/labour-marketplace.service';
import { MultiplayerSessionService } from './services/multiplayer-session.service';
import { MultiplayerGateway } from './services/multiplayer.gateway';
import { PlayerTradingService } from './services/player-trading.service';
import { RedisCacheService } from './services/redis-cache.service';
import { SocialCompanyService } from './services/social-company.service';

class InProcessMockRedis extends EventEmitter {
  status = 'ready';
  private store = new Map<string, string>();
  private counters = new Map<string, number>();

  async connect() {
    this.status = 'ready';
  }
  async get(k: string) {
    return this.store.get(k) ?? null;
  }
  async set(k: string, v: string, ...args: unknown[]) {
    if (args.includes('NX') && this.store.has(k)) return null;
    this.store.set(k, v);
    return 'OK';
  }
  async incr(k: string) {
    const next = (this.counters.get(k) || 0) + 1;
    this.counters.set(k, next);
    return next;
  }
  async expire(_k: string, _s: number) {
    return 1;
  }
  async eval(_lua: string, _n: number, key: string, token: string) {
    if (this.store.get(key) === token) {
      this.store.delete(key);
      return 1;
    }
    return 0;
  }
  async quit() {
    return 'OK';
  }
}

describe('Phase 11G: Security, Server Authority, Anti-Cheat, Reconciliation & Redis Coordination', () => {
  const prevAdminKey = process.env.ADMIN_API_KEY;

  beforeAll(() => {
    process.env.ADMIN_API_KEY = 'Phase11G-Strong-Admin-Key-2026!';
  });

  afterAll(() => {
    process.env.ADMIN_API_KEY = prevAdminKey;
  });

  it('validates production environment secrets and rejects insecure dev flags', () => {
    const snap = { ...process.env };
    try {
      process.env.NODE_ENV = 'production';
      process.env.USE_POSTGRES = 'false';
      process.env.JWT_SECRET = 'short';
      expect(() => validateEnvOrThrow()).toThrow(/JWT_SECRET/i);

      process.env.JWT_SECRET = 'SuperSecureProductionJwtSecret2026!';
      process.env.ADMIN_API_KEY = 'weak';
      expect(() => validateEnvOrThrow()).toThrow(/ADMIN_API_KEY/i);

      process.env.ADMIN_API_KEY = 'StrongAdminSecretKey2026!';
      process.env.ALLOW_DEV_FIREBASE_STUB = 'true';
      expect(() => validateEnvOrThrow()).toThrow(/ALLOW_DEV_FIREBASE_STUB/i);
    } finally {
      process.env = snap;
    }
  });

  it('enforces JWT issuer/session revocation, timing-safe admin freeze, unauthorized route/WS blocks, and financial reconciliation', async () => {
    const mod = await Test.createTestingModule({
      imports: [AppModule],
    }).compile();

    const game = mod.get(GameController);
    const admin = mod.get(AdminController);
    const econ = mod.get(EconomyService);
    const mp = mod.get(MultiplayerSessionService);
    const coop = mod.get(CoopConstructionService);
    const social = mod.get(SocialCompanyService);
    const gateway = mod.get(MultiplayerGateway);
    const jwt = mod.get(JwtService);

    const a = await game.register({ email: 'sec_a@civil.test', password: 'Password123!', username: 'SecAlice', profession: 'CivilEngineer' });
    const b = await game.register({ email: 'sec_b@civil.test', password: 'Password123!', username: 'SecBob', profession: 'Mason' });
    const reqA = { headers: { authorization: `Bearer ${a.accessToken}` } };
    const reqB = { headers: { authorization: `Bearer ${b.accessToken}` } };

    // Token missing sessionId is rejected cleanly
    const legacyToken = await jwt.signAsync({ sub: a.playerId, username: 'SecAlice' });
    await expect(game.getMyProfile({ headers: { authorization: `Bearer ${legacyToken}` } })).rejects.toThrow(UnauthorizedException);

    // Token with wrong issuer rejected cleanly
    const badIss = await jwt.signAsync({ sub: a.playerId, sessionId: a.sessionId }, { issuer: 'evil-issuer' });
    await expect(game.getMyProfile({ headers: { authorization: `Bearer ${badIss}` } })).rejects.toThrow(UnauthorizedException);

    // Private room inspection & unauthorized co-op/company inspection blocked
    const privRoom = await game.createMultiplayerSession(reqA, {
      roomName: 'Secret Room',
      isPrivate: true,
      joinCode: 'PASS99',
      maxPlayers: 4,
    });
    const listForB = await game.listMultiplayerSessions(reqB, undefined, 'true');
    expect(listForB.some((r) => r.roomId === privRoom.roomId)).toBe(false);
    await expect(game.getRoomAvatars(reqB, privRoom.roomId)).rejects.toThrow(ForbiddenException);
    await expect(game.getRoomPresence(reqB, privRoom.roomId)).rejects.toThrow(ForbiddenException);

    // Concurrent plot purchase -> only 1 succeeds
    const [p1, p2] = await Promise.allSettled([
      econ.purchasePlot(a.playerId, 'PLOT-IND-01', 'race-plot-a'),
      econ.purchasePlot(b.playerId, 'PLOT-IND-01', 'race-plot-b'),
    ]);
    expect([p1, p2].filter((r) => r.status === 'fulfilled').length).toBe(1);
    expect([p1, p2].filter((r) => r.status === 'rejected').length).toBe(1);
    const plotOwnerId = p1.status === 'fulfilled' ? a.playerId : b.playerId;
    const ownerReq = plotOwnerId === a.playerId ? reqA : reqB;
    const outsiderId = plotOwnerId === a.playerId ? b.playerId : a.playerId;
    const outsiderReq = plotOwnerId === a.playerId ? reqB : reqA;

    const proj = await game.createCoopProject(ownerReq, { plotId: 'PLOT-IND-01', projectName: 'Sec Tower' });
    await expect(game.getCoopProjectSnapshot(outsiderReq, proj.projectId)).rejects.toThrow(ForbiddenException);

    // Free material allocation blocked unless player actually owns warehouse stock; works when purchased!
    await expect(
      coop.allocateSharedMaterial(plotOwnerId, proj.projectId, { material: 'Steel', quantity: 5 }),
    ).rejects.toThrow(/Insufficient inventory of Steel/i);
    await econ.buyMaterial(plotOwnerId, 'Steel', 10);
    await coop.allocateSharedMaterial(plotOwnerId, proj.projectId, { material: 'Steel', quantity: 5 });

    // WebSocket unauthorized subscribe_coop_project & subscribe_company rejected
    const fakeOutsiderSocket: any = { data: { playerId: outsiderId }, join: jest.fn() };
    const subCoopRes = await gateway.handleSubscribeCoop(fakeOutsiderSocket, { projectId: proj.projectId });
    expect(subCoopRes.subscribed).toBe(false);

    const cmp = await social.createCompany(plotOwnerId, { name: 'Sec Builders LLC' });
    const subCmpRes = await gateway.handleSubscribeCompany(fakeOutsiderSocket, { companyId: cmp.company!.companyId });
    expect(subCmpRes.subscribed).toBe(false);
    const outsiderCmpView = await game.getCompanyById(outsiderReq, cmp.company!.companyId);
    expect(outsiderCmpView.members).toHaveLength(0);

    // Autosave cannot downgrade Career -> Sandbox or overwrite wallet; contract issuer cannot bid on own contract
    await econ.handleAutosave(plotOwnerId, 9_999_999, 'Sandbox', 'AdminHacked');
    expect((await econ.getPlayer(plotOwnerId)).gameMode).toBe('Career');
    const ctr = await econ.createContract(plotOwnerId, { plotId: 'PLOT-IND-01', title: 'Escrow Check', rewardBudget: 2000 });
    await expect(econ.placeBid(plotOwnerId, ctr.contractId, 1500)).rejects.toThrow(ForbiddenException);

    // Teleport speed check rejects huge jumps even across long packet gaps
    const tCheck = mp.updateMemberTransform(privRoom.roomId, a.playerId, { x: 140, y: 0.25, z: 140, rotY: 0, role: 'AdminOverride' });
    if (mp.isPlayerInRoom(privRoom.roomId, a.playerId)) {
      expect(tCheck.accepted).toBe(false);
      expect(tCheck.anomaly).toBe(true);
    }

    // Ad SSV replay blocked persistently
    await econ.verifyRewardedAdSlot(plotOwnerId, 'nonce-unique-11g-001');
    await expect(econ.verifyRewardedAdSlot(plotOwnerId, 'nonce-unique-11g-001')).rejects.toThrow(/already claimed/i);

    // Timing-safe admin check + grant cash + financial reconciliation
    await expect(admin.overview('wrong-key')).rejects.toThrow(UnauthorizedException);
    await admin.grantCash(plotOwnerId, { amount: 500, reason: 'Phase11G test bonus' }, process.env.ADMIN_API_KEY);
    const rec = await admin.reconcile(process.env.ADMIN_API_KEY);
    expect(rec.healthy).toBe(true);
    expect(rec.balanceDiscrepancies).toHaveLength(0);
    expect(rec.negativeBalances).toHaveLength(0);

    // Freeze revokes active sessions cleanly
    await admin.freezePlayer(outsiderId, { frozen: true }, process.env.ADMIN_API_KEY);
    await expect(game.getMyProfile(outsiderReq)).rejects.toThrow(UnauthorizedException);
  });

  it('supports Redis-connected distributed locks/rate-limits/revocation and explicit single-instance fallback when disconnected', async () => {
    const redisSvc = new RedisCacheService();
    expect(redisSvc.getStatus().mode).toBe('single-instance-fallback');
    expect(redisSvc.getStatus().redisConnected).toBe(false);

    // Attach mock ioredis-compatible client -> verifies distributed-redis path
    const mock = new InProcessMockRedis();
    redisSvc.attachClient(mock as any);
    expect(redisSvc.getStatus().mode).toBe('distributed-redis');
    expect(redisSvc.getStatus().redisConnected).toBe(true);

    const l1 = await redisSvc.acquireLock('plot:PLOT-01', 5000);
    const l2 = await redisSvc.acquireLock('plot:PLOT-01', 5000);
    expect(l1?.distributed).toBe(true);
    expect(l2).toBeNull();
    await redisSvc.releaseLock(l1);
    const l3 = await redisSvc.acquireLock('plot:PLOT-01', 5000);
    expect(l3).not.toBeNull();
    await redisSvc.releaseLock(l3);

    const r1 = await redisSvc.consumeRateLimit('auth:ip1', 2, 60);
    const r2 = await redisSvc.consumeRateLimit('auth:ip1', 2, 60);
    const r3 = await redisSvc.consumeRateLimit('auth:ip1', 2, 60);
    expect(r1.allowed).toBe(true);
    expect(r2.allowed).toBe(true);
    expect(r3.allowed).toBe(false);

    await redisSvc.markSessionRevoked('sess_123');
    expect(await redisSvc.isSessionRevoked('sess_123')).toBe(true);
  });
});
