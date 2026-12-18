import * as crypto from 'crypto';
import { Body, Controller, Get, Headers, Optional, Param, Post, UnauthorizedException } from '@nestjs/common';
import { EconomyService } from '../services/economy.service';
import { BASE_MATERIAL_PRICES, SIX_BANKS } from '../services/domain-constants';
import { RedisCacheService } from '../services/redis-cache.service';
import { MultiplayerSessionService } from '../services/multiplayer-session.service';
import { MultiplayerGateway } from '../services/multiplayer.gateway';

@Controller('api/v1/admin')
export class AdminController {
  constructor(
    private readonly economy: EconomyService,
    private readonly redis: RedisCacheService,
    @Optional() private readonly mpSessions?: MultiplayerSessionService,
    @Optional() private readonly gateway?: MultiplayerGateway,
  ) {}

  private assertAdmin(apiKey?: string) {
    const expected = (process.env.ADMIN_API_KEY || '').trim();
    if (!expected || expected.length < 16) {
      throw new UnauthorizedException('ADMIN_API_KEY is missing or weaker than 16 characters on server.');
    }
    const provided = (apiKey || '').trim();
    const expectedBuf = Buffer.from(expected, 'utf8');
    const providedBuf = Buffer.from(provided, 'utf8');
    if (expectedBuf.length !== providedBuf.length || !crypto.timingSafeEqual(expectedBuf, providedBuf)) {
      throw new UnauthorizedException('Invalid or missing x-admin-key header.');
    }
  }

  @Get('overview')
  async overview(@Headers('x-admin-key') key?: string) {
    this.assertAdmin(key);
    const [players, plots, contracts, antiCheat] = await Promise.all([
      this.economy.listPlayers(),
      this.economy.listPlots(),
      this.economy.listContracts(),
      this.economy.listAntiCheatEvents(),
    ]);
    return {
      totalPlayers: players.length,
      frozenPlayers: players.filter((p) => p.isFrozen).length,
      totalPlots: plots.length,
      ownedPlots: plots.filter((p) => Boolean(p.ownerId)).length,
      activeContracts: contracts.filter((c) => !c.isCompleted).length,
      antiCheatAlerts: antiCheat.length,
      redisConnected: this.redis.isRedisConnected(),
      redisStatus: this.redis.getStatus(),
      banksCount: SIX_BANKS.length,
      materialsCount: Object.keys(BASE_MATERIAL_PRICES).length,
    };
  }

  @Get('players')
  async players(@Headers('x-admin-key') key?: string) {
    this.assertAdmin(key);
    const list = await this.economy.listPlayers();
    return list.map((p) => ({
      id: p.id,
      username: p.username,
      gameMode: p.gameMode,
      role: p.role,
      cashBalance: p.cashBalance,
      creditScore: p.creditScore,
      xp: p.xp,
      unlockedWorkerSlots: p.unlockedWorkerSlots,
      isFrozen: p.isFrozen,
    }));
  }

  @Post('players/:id/freeze')
  async freezePlayer(
    @Param('id') id: string,
    @Body() body: { frozen: boolean },
    @Headers('x-admin-key') key?: string,
  ) {
    this.assertAdmin(key);
    const frozen = Boolean(body.frozen);
    const updated = await this.economy.setPlayerFrozen(id, frozen);
    if (frozen) {
      await this.mpSessions?.revokeAllSessionsForPlayer(id);
      this.gateway?.disconnectPlayer(id, 'Account frozen by administrator');
    }
    await this.economy.recordSecurityAudit(
      id,
      'ADMIN_FREEZE',
      frozen ? 'HIGH' : 'INFO',
      `Administrator set player frozen=${frozen}`,
    );
    return {
      id: updated.id,
      username: updated.username,
      isFrozen: updated.isFrozen,
    };
  }

  @Post('players/:id/grant')
  async grantCash(
    @Param('id') id: string,
    @Body() body: { amount: number; reason?: string },
    @Headers('x-admin-key') key?: string,
  ) {
    this.assertAdmin(key);
    return this.economy.adminGrantCash(id, Number(body.amount || 0), body.reason);
  }

  @Get('plots')
  async plots(@Headers('x-admin-key') key?: string) {
    this.assertAdmin(key);
    return this.economy.listPlots();
  }

  @Get('contracts')
  async contracts(@Headers('x-admin-key') key?: string) {
    this.assertAdmin(key);
    return this.economy.listContracts();
  }

  @Get('anti-cheat')
  async antiCheat(@Headers('x-admin-key') key?: string) {
    this.assertAdmin(key);
    return this.economy.listAntiCheatEvents();
  }

  @Get('security-audit')
  async securityAudit(@Headers('x-admin-key') key?: string) {
    this.assertAdmin(key);
    return this.economy.listSecurityAudits();
  }

  @Get('reconcile')
  async reconcile(@Headers('x-admin-key') key?: string) {
    this.assertAdmin(key);
    return this.economy.getFinancialReconciliationReport();
  }
}
