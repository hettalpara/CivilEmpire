import {
  BadRequestException,
  Body,
  Controller,
  Get,
  Headers,
  Param,
  Patch,
  Post,
  Query,
  Req,
  UnauthorizedException,
} from '@nestjs/common';
import { JwtService } from '@nestjs/jwt';
import { EconomyService } from '../services/economy.service';
import { BASE_MATERIAL_PRICES, SIX_BANKS } from '../services/domain-constants';
import { MultiplayerGateway } from '../services/multiplayer.gateway';
import { MultiplayerSessionService } from '../services/multiplayer-session.service';
import { RedisCacheService } from '../services/redis-cache.service';

@Controller('api/v1')
export class GameController {
  constructor(
    private readonly economy: EconomyService,
    private readonly jwt: JwtService,
    private readonly gateway: MultiplayerGateway,
    private readonly redis: RedisCacheService,
    private readonly mpSessions: MultiplayerSessionService,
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

  @Post('auth/register')
  async register(
    @Body() body: { email: string; password: string; username: string; profession?: string },
  ) {
    const { account, profile } = this.mpSessions.registerAccount(
      body.email,
      body.password,
      body.username,
      body.profession,
    );
    const player = await this.economy.getOrCreatePlayer(account.playerId, account.username, null, null);
    const session = this.mpSessions.createSessionRecord(player.id);
    const accessToken = await this.jwt.signAsync({
      sub: player.id,
      username: player.username,
      sessionId: session.sessionId,
      provider: 'registered',
    });

    return {
      accessToken,
      sessionId: session.sessionId,
      provider: 'registered',
      playerId: player.id,
      username: player.username,
      cashBalance: player.cashBalance,
      creditScore: player.creditScore,
      xp: player.xp,
      unlockedWorkerSlots: player.unlockedWorkerSlots,
      profile,
    };
  }

  @Post('auth/login')
  async login(
    @Body()
    body: {
      provider: string;
      idToken?: string;
      username?: string;
      deviceId?: string;
      email?: string;
      password?: string;
    },
  ) {
    const provider = (body.provider || 'guest').toLowerCase();
    let playerId = '';
    let username = (body.username || 'CivilBuilder').slice(0, 32);
    let firebaseUid: string | null = null;

    if (provider === 'registered') {
      const account = this.mpSessions.verifyCredentials(body.email || '', body.password || '');
      playerId = account.playerId;
      username = account.username;
    } else if (provider === 'firebase') {
      if (process.env.ALLOW_DEV_FIREBASE_STUB !== 'true') {
        throw new UnauthorizedException('Firebase Admin SDK credentials are not configured on this server.');
      }
      if (!body.idToken || body.idToken.length < 16) {
        throw new BadRequestException('Invalid Firebase ID token.');
      }
      firebaseUid = `fb_${body.idToken.slice(0, 16)}`;
      playerId = firebaseUid;
    } else {
      playerId = `p_${(body.deviceId || username).replace(/[^a-zA-Z0-9_-]/g, '').slice(0, 24) || 'guest'}`;
    }

    const player = await this.economy.getOrCreatePlayer(playerId, username, firebaseUid, body.deviceId || null);
    const profile = this.mpSessions.upsertProfile(player.id, player.username, undefined, undefined, player.xp);
    const session = this.mpSessions.createSessionRecord(player.id);
    const accessToken = await this.jwt.signAsync({
      sub: player.id,
      username: player.username,
      sessionId: session.sessionId,
      provider,
    });

    return {
      accessToken,
      sessionId: session.sessionId,
      provider,
      playerId: player.id,
      username: player.username,
      cashBalance: player.cashBalance,
      creditScore: player.creditScore,
      xp: player.xp,
      unlockedWorkerSlots: player.unlockedWorkerSlots,
      profile,
    };
  }

  @Post('auth/logout')
  async logout(@Req() req: { headers: Record<string, string | undefined> }) {
    const authPayload = await this.extractAuthPayload(req);
    if (authPayload.sessionId) {
      this.mpSessions.revokeSession(authPayload.sessionId, authPayload.sub);
    }
    return { loggedOut: true };
  }

  @Get('players/me')
  async getMyProfile(@Req() req: { headers: Record<string, string | undefined> }) {
    const playerId = await this.extractPlayerId(req);
    return this.mpSessions.getOwnProfile(playerId);
  }

  @Patch('players/me')
  async updateMyProfile(
    @Req() req: { headers: Record<string, string | undefined> },
    @Body()
    body: {
      displayName?: string;
      companyName?: string;
      primaryProfession?: string;
      bio?: string;
      isPublicProfile?: boolean;
    },
  ) {
    const playerId = await this.extractPlayerId(req);
    return this.mpSessions.updateProfile(playerId, body || {});
  }

  @Get('players/:playerId/profile')
  async getPublicProfile(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('playerId') targetId: string,
  ) {
    await this.extractPlayerId(req);
    return this.mpSessions.getPublicProfile(targetId);
  }

  @Get('multiplayer/sessions')
  async listMultiplayerSessions(
    @Req() req: { headers: Record<string, string | undefined> },
    @Query('search') search?: string,
    @Query('includePrivate') includePrivate?: string,
    @Query('region') region?: string,
  ) {
    await this.extractPlayerId(req);
    return this.mpSessions.listSessions({
      search,
      includePrivate: includePrivate === 'true',
      region,
    });
  }

  @Post('multiplayer/sessions')
  async createMultiplayerSession(
    @Req() req: { headers: Record<string, string | undefined> },
    @Body()
    body: {
      roomName: string;
      isPrivate?: boolean;
      joinCode?: string;
      maxPlayers?: number;
      region?: string;
      gameMode?: string;
      providerKind?: string;
    },
  ) {
    const playerId = await this.extractPlayerId(req);
    return this.mpSessions.createRoom(playerId, body);
  }

  @Post('multiplayer/sessions/:roomId/join')
  async joinMultiplayerSession(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('roomId') roomId: string,
    @Body() body?: { joinCode?: string },
  ) {
    const playerId = await this.extractPlayerId(req);
    const summary = this.mpSessions.joinRoom(roomId, playerId, body?.joinCode);
    const members = this.mpSessions.getRoomPresence(roomId);
    const selfMember = this.mpSessions.getMemberInRoom(roomId, playerId);
    if (selfMember) this.gateway.broadcastPlayerJoined(roomId, selfMember);
    this.gateway.broadcastRoomPresence(roomId, members);
    return summary;
  }

  @Post('multiplayer/sessions/:roomId/leave')
  async leaveMultiplayerSession(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('roomId') roomId: string,
  ) {
    const playerId = await this.extractPlayerId(req);
    const res = this.mpSessions.leaveRoom(roomId, playerId);
    this.gateway.broadcastPlayerLeft(roomId, playerId);
    if (!res.roomClosed) {
      try {
        this.gateway.broadcastRoomPresence(roomId, this.mpSessions.getRoomPresence(roomId));
      } catch {
        // Room already closed
      }
    }
    return res;
  }

  @Get('multiplayer/sessions/:roomId/avatars')
  async getRoomAvatars(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('roomId') roomId: string,
  ) {
    await this.extractPlayerId(req);
    return this.mpSessions.getRoomPresence(roomId);
  }

  @Post('multiplayer/sessions/:roomId/sync')
  async syncTransformRest(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('roomId') roomId: string,
    @Body()
    body: {
      x: number;
      y: number;
      z: number;
      rotY: number;
      vx?: number;
      vy?: number;
      vz?: number;
      speed?: number;
      grounded?: boolean;
      animState?: string;
      role?: string;
      seqTick?: number;
    },
  ) {
    const playerId = await this.extractPlayerId(req);
    const res = this.mpSessions.updateMemberTransform(roomId, playerId, body);
    if (res.accepted && res.state) {
      this.gateway.server?.to(roomId).emit('remote_transform', {
        roomId,
        playerId,
        displayName: res.state.displayName,
        profession: res.state.profession,
        role: res.state.role,
        level: res.state.level,
        x: res.state.x,
        y: res.state.y,
        z: res.state.z,
        rotY: res.state.rotY,
        vx: res.state.vx,
        vy: res.state.vy,
        vz: res.state.vz,
        speed: res.state.speed,
        grounded: res.state.grounded,
        animState: res.state.animState,
        seqTick: res.state.seqTick,
        serverTs: Date.now(),
      });
    }
    return res;
  }

  @Post('multiplayer/sessions/:roomId/heartbeat')
  async heartbeatMultiplayerSession(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('roomId') roomId: string,
    @Body() body?: { pingMs?: number },
  ) {
    const playerId = await this.extractPlayerId(req);
    return this.mpSessions.heartbeat(roomId, playerId, body?.pingMs);
  }

  @Get('multiplayer/sessions/:roomId/presence')
  async getRoomPresence(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('roomId') roomId: string,
  ) {
    await this.extractPlayerId(req);
    return this.mpSessions.getRoomPresence(roomId);
  }

  @Post('multiplayer/reconnect')
  async reconnectMultiplayer(
    @Req() req: { headers: Record<string, string | undefined> },
    @Body() body?: { roomId?: string },
  ) {
    const playerId = await this.extractPlayerId(req);
    return this.mpSessions.reconnectPlayer(playerId, body?.roomId);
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
    const payload = await this.extractAuthPayload(req);
    return payload.sub;
  }

  private async extractAuthPayload(
    req: { headers: Record<string, string | undefined> },
  ): Promise<{ sub: string; sessionId?: string }> {
    const auth = req.headers.authorization || '';
    const token = auth.startsWith('Bearer ') ? auth.slice(7) : '';
    if (!token) throw new UnauthorizedException('Missing Bearer token');
    try {
      const payload = await this.jwt.verifyAsync<{ sub: string; sessionId?: string }>(token);
      if (!this.mpSessions.isSessionValid(payload.sessionId)) {
        throw new UnauthorizedException('Session revoked or expired');
      }
      return payload;
    } catch {
      throw new UnauthorizedException('Invalid or expired token');
    }
  }
}
