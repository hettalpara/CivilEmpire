import {
  Body,
  Controller,
  Get,
  Headers,
  Param,
  Post,
  Req,
  UnauthorizedException,
} from '@nestjs/common';
import { JwtService } from '@nestjs/jwt';
import { EconomyService } from '../services/economy.service';
import { BASE_MATERIAL_PRICES, SIX_BANKS } from '../services/domain-constants';
import { MultiplayerGateway } from '../services/multiplayer.gateway';
import { RedisCacheService } from '../services/redis-cache.service';

@Controller('api/v1')
export class GameController {
  constructor(
    private readonly economy: EconomyService,
    private readonly jwt: JwtService,
    private readonly gateway: MultiplayerGateway,
    private readonly redis: RedisCacheService,
  ) {}

  @Get('health')
  health() {
    return {
      status: 'ok',
      service: 'civil-empire-backend',
      redisConnected: this.redis.isRedisConnected(),
      timestamp: new Date().toISOString(),
    };
  }

  @Post('auth/login')
  async login(@Body() body: { provider: string; idToken?: string; username?: string; deviceId?: string }) {
    const username = (body.username || 'CivilBuilder').slice(0, 32);
    const firebaseUid = body.provider === 'firebase' && body.idToken ? `fb_${body.idToken.slice(0, 16)}` : null;
    const playerId = firebaseUid || `p_${(body.deviceId || username).replace(/[^a-zA-Z0-9_-]/g, '').slice(0, 24)}`;

    const player = await this.economy.getOrCreatePlayer(playerId, username, firebaseUid, body.deviceId || null);
    const accessToken = await this.jwt.signAsync({ sub: player.id, username: player.username });

    return {
      accessToken,
      playerId: player.id,
      username: player.username,
      cashBalance: player.cashBalance,
      creditScore: player.creditScore,
      xp: player.xp,
      unlockedWorkerSlots: player.unlockedWorkerSlots,
    };
  }

  @Get('banks')
  listBanks() {
    return SIX_BANKS;
  }

  @Get('market/prices')
  async marketPrices() {
    const cached = await this.redis.get('market:prices');
    if (cached) return JSON.parse(cached);
    await this.redis.set('market:prices', JSON.stringify(BASE_MATERIAL_PRICES), 30);
    return BASE_MATERIAL_PRICES;
  }

  @Get('plots')
  listPlots() {
    return this.economy.listPlots();
  }

  @Get('transactions')
  async listTransactions(@Req() req: { headers: Record<string, string | undefined> }) {
    const playerId = await this.extractPlayerId(req);
    return this.economy.listTransactions(playerId);
  }

  @Get('certificates')
  async listCertificates(@Req() req: { headers: Record<string, string | undefined> }) {
    const playerId = await this.extractPlayerId(req);
    return this.economy.listCertificates(playerId);
  }

  @Post('plots/:plotId/purchase')
  async purchasePlot(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('plotId') plotId: string,
    @Headers('x-idempotency-key') idempotencyKey?: string,
  ) {
    const playerId = await this.extractPlayerId(req);
    return this.economy.purchasePlot(playerId, plotId, idempotencyKey);
  }

  @Post('loans')
  async takeLoan(
    @Req() req: { headers: Record<string, string | undefined> },
    @Body() body: { bankId: string; amount: number; months: number },
  ) {
    const playerId = await this.extractPlayerId(req);
    return this.economy.takeLoan(playerId, body.bankId, Number(body.amount), Number(body.months));
  }

  @Post('market/buy')
  async buyMaterial(
    @Req() req: { headers: Record<string, string | undefined> },
    @Body() body: { materialType: string; quantity: number },
  ) {
    const playerId = await this.extractPlayerId(req);
    return this.economy.buyMaterial(playerId, body.materialType, Number(body.quantity));
  }

  @Post('ads/rewarded-slot')
  async verifyAdSlot(
    @Req() req: { headers: Record<string, string | undefined> },
    @Body() body: { adUnitId: string; ssvNonce: string },
  ) {
    const playerId = await this.extractPlayerId(req);
    return this.economy.verifyRewardedAdSlot(playerId, body.ssvNonce);
  }

  @Post('player/autosave')
  async autosave(
    @Req() req: { headers: Record<string, string | undefined> },
    @Body() body: { clientCashEstimate: number; gameMode: string; role: string },
  ) {
    const playerId = await this.extractPlayerId(req);
    const player = await this.economy.handleAutosave(
      playerId,
      Number(body.clientCashEstimate || 0),
      body.gameMode || 'Career',
      body.role || 'OwnerEngineer',
    );
    return {
      cashBalance: player.cashBalance,
      creditScore: player.creditScore,
      xp: player.xp,
      unlockedWorkerSlots: player.unlockedWorkerSlots,
    };
  }

  @Get('contracts')
  listContracts() {
    return this.economy.listContracts();
  }

  @Post('contracts')
  async createContract(
    @Req() req: { headers: Record<string, string | undefined> },
    @Body() body: Record<string, unknown>,
  ) {
    const playerId = await this.extractPlayerId(req);
    const created = await this.economy.createContract(playerId, body);
    this.gateway.broadcastContractUpdate(created);
    return created;
  }

  @Post('contracts/:contractId/bid')
  async bidContract(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('contractId') contractId: string,
    @Body() body: { bidAmount: number },
  ) {
    const playerId = await this.extractPlayerId(req);
    const updated = await this.economy.placeBid(playerId, contractId, Number(body.bidAmount));
    this.gateway.broadcastContractUpdate(updated);
    return updated;
  }

  @Post('multiplayer/progress')
  async syncProgress(
    @Req() req: { headers: Record<string, string | undefined> },
    @Body() body: { room: string; plotId: string; stage: number; progress: number; completed: boolean },
  ) {
    await this.extractPlayerId(req);
    this.gateway.server?.to(body.room || 'CivilCity-Global-01').emit('remote_construction', body);
    return { synced: true };
  }

  private async extractPlayerId(req: { headers: Record<string, string | undefined> }): Promise<string> {
    const auth = req.headers.authorization || '';
    const token = auth.startsWith('Bearer ') ? auth.slice(7) : '';
    if (!token) throw new UnauthorizedException('Missing Bearer token');
    try {
      const payload = await this.jwt.verifyAsync<{ sub: string }>(token);
      return payload.sub;
    } catch {
      throw new UnauthorizedException('Invalid or expired token');
    }
  }
}
