import { Body, Controller, Get, Headers, Param, Post, UnauthorizedException } from '@nestjs/common';
import { EconomyService } from '../services/economy.service';
import { BASE_MATERIAL_PRICES, SIX_BANKS } from '../services/domain-constants';
import { RedisCacheService } from '../services/redis-cache.service';

@Controller('api/v1/admin')
export class AdminController {
  constructor(
    private readonly economy: EconomyService,
    private readonly redis: RedisCacheService,
  ) {}

  private assertAdmin(apiKey?: string) {
    const expected = process.env.ADMIN_API_KEY || 'civil-empire-admin-2026';
    if (apiKey && apiKey !== expected) {
      throw new UnauthorizedException('Invalid admin key');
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
      banksCount: SIX_BANKS.length,
      materialsCount: Object.keys(BASE_MATERIAL_PRICES).length,
    };
  }

  @Get('players')
  async players(@Headers('x-admin-key') key?: string) {
    this.assertAdmin(key);
    return this.economy.listPlayers();
  }

  @Post('players/:id/freeze')
  async freezePlayer(
    @Param('id') id: string,
    @Body() body: { frozen: boolean },
    @Headers('x-admin-key') key?: string,
  ) {
    this.assertAdmin(key);
    return this.economy.setPlayerFrozen(id, Boolean(body.frozen));
  }

  @Post('players/:id/grant')
  async grantCash(
    @Param('id') id: string,
    @Body() body: { amount: number },
    @Headers('x-admin-key') key?: string,
  ) {
    this.assertAdmin(key);
    return this.economy.adminGrantCash(id, Number(body.amount || 0));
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
}
