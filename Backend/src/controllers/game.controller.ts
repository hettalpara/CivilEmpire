import {
  BadRequestException,
  Body,
  Controller,
  ForbiddenException,
  Get,
  Headers,
  HttpException,
  HttpStatus,
  Optional,
  Param,
  Patch,
  Post,
  Query,
  Req,
  UnauthorizedException,
} from '@nestjs/common';
import { JwtService } from '@nestjs/jwt';
import { DataSource } from 'typeorm';
import { isPostgresRequired, isProductionMode, JWT_AUDIENCE, JWT_ISSUER } from '../config/env.config';
import { EconomyService } from '../services/economy.service';
import { BASE_MATERIAL_PRICES, SIX_BANKS } from '../services/domain-constants';
import { CoopConstructionService, CoopRole } from '../services/coop-construction.service';
import { CreateJobPostingDto, LabourMarketplaceService, PublishWorkerProfileDto } from '../services/labour-marketplace.service';
import { MultiplayerGateway } from '../services/multiplayer.gateway';
import { MultiplayerSessionService } from '../services/multiplayer-session.service';
import { PlayerTradingService, QualityGrade, RentalPricingMode } from '../services/player-trading.service';
import { RedisCacheService } from '../services/redis-cache.service';
import { ChatChannelType, CompanyRole, SocialCompanyService } from '../services/social-company.service';

@Controller('api/v1')
export class GameController {
  constructor(
    private readonly economy: EconomyService,
    private readonly jwt: JwtService,
    private readonly gateway: MultiplayerGateway,
    private readonly redis: RedisCacheService,
    private readonly mpSessions: MultiplayerSessionService,
    private readonly labourMarket: LabourMarketplaceService,
    private readonly coop: CoopConstructionService,
    private readonly trading: PlayerTradingService,
    private readonly social: SocialCompanyService,
    @Optional() private readonly dataSource?: DataSource,
  ) {}

  @Get('health')
  async health() {
    let databaseConnected = false;
    let databaseError: string | null = null;
    if (this.dataSource && this.dataSource.isInitialized) {
      try {
        await this.dataSource.query('SELECT 1');
        databaseConnected = true;
      } catch (e) {
        databaseError = e instanceof Error ? e.message : 'Database ping failed';
      }
    }
    const databaseRequired = isPostgresRequired();
    const redisStatus = this.redis.getStatus();
    return {
      status: !databaseRequired || databaseConnected ? 'ok' : 'degraded',
      service: 'civil-empire-backend',
      databaseRequired,
      databaseConnected,
      databaseError,
      redisConnected: redisStatus.redisConnected,
      coordinationMode: redisStatus.mode,
      redisStatus,
      timestamp: new Date().toISOString(),
    };
  }

  @Post('auth/register')
  async register(
    @Body() body: { email: string; password: string; username: string; profession?: string },
  ) {
    const rl = await this.redis.consumeRateLimit(`auth:reg:${(body.email || 'anon').toLowerCase()}`, 10, 60);
    if (!rl.allowed) {
      throw new HttpException('Too many registration attempts. Please retry shortly.', HttpStatus.TOO_MANY_REQUESTS);
    }
    const { account, profile } = this.mpSessions.registerAccount(
      body.email,
      body.password,
      body.username,
      body.profession,
      true,
    );
    const player = await this.economy.getOrCreatePlayer(account.playerId, account.username, null, null);
    const session = this.mpSessions.createSessionRecord(player.id, true);
    await this.mpSessions.flushRegistrationAndSession(player.id, session.sessionId);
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
    const rateKey = `auth:login:${provider}:${(body.email || body.deviceId || body.username || 'anon').toLowerCase()}`;
    const rl = await this.redis.consumeRateLimit(rateKey, 25, 60);
    if (!rl.allowed) {
      throw new HttpException('Too many authentication attempts. Try again shortly.', HttpStatus.TOO_MANY_REQUESTS);
    }

    let playerId = '';
    let username = (body.username || 'CivilBuilder').slice(0, 32);
    let firebaseUid: string | null = null;

    if (provider === 'registered') {
      const account = await this.mpSessions.verifyCredentialsAsync(body.email || '', body.password || '');
      playerId = account.playerId;
      username = account.username;
    } else if (provider === 'firebase') {
      if (isProductionMode() || process.env.ALLOW_DEV_FIREBASE_STUB !== 'true') {
        throw new UnauthorizedException('Firebase Admin SDK credentials are not configured on this server.');
      }
      if (!body.idToken || body.idToken.length < 16) {
        throw new BadRequestException('Invalid Firebase ID token.');
      }
      firebaseUid = `fb_${body.idToken.slice(0, 16)}`;
      playerId = firebaseUid;
    } else {
      if (isProductionMode() || process.env.ALLOW_GUEST_LOGIN === 'false') {
        throw new UnauthorizedException('Anonymous guest login is disabled in production; use registered authentication.');
      }
      const cleanSeed = (body.deviceId || username).replace(/[^a-zA-Z0-9_-]/g, '').slice(0, 24) || 'guest';
      playerId = `p_${cleanSeed}`;
    }

    const player = await this.economy.getOrCreatePlayer(playerId, username, firebaseUid, body.deviceId || null);
    if (player.isFrozen) {
      throw new ForbiddenException('Account frozen by administrator.');
    }
    const profile = this.mpSessions.upsertProfile(player.id, player.username, undefined, undefined, player.xp, true);
    const session = this.mpSessions.createSessionRecord(player.id, true);
    await this.mpSessions.flushProfile(player.id);
    await this.mpSessions.flushSession(session.sessionId);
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
      await this.mpSessions.flushSession(authPayload.sessionId);
      await this.mpSessions.flushProfile(authPayload.sub);
      this.gateway.disconnectPlayer(authPayload.sub, 'Logged out');
    }
    return { loggedOut: true };
  }

  @Get('economy/me')
  async getMyAuthoritativeEconomy(@Req() req: { headers: Record<string, string | undefined> }) {
    const playerId = await this.extractPlayerId(req);
    const player = await this.economy.getPlayer(playerId);
    const [plots, inventory] = await Promise.all([
      this.economy.listPlots(),
      this.economy.listInventory(playerId),
    ]);
    return {
      playerId: player.id,
      username: player.username,
      cashBalance: player.cashBalance,
      creditScore: player.creditScore,
      xp: player.xp,
      unlockedWorkerSlots: player.unlockedWorkerSlots,
      gameMode: player.gameMode,
      ownedPlotIds: plots.filter((p) => p.ownerId === playerId).map((p) => p.plotId),
      inventory,
    };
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
    const updated = this.mpSessions.updateProfile(playerId, body || {});
    await this.mpSessions.flushProfile(playerId);
    return updated;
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
    const requesterId = await this.extractPlayerId(req);
    const rooms = this.mpSessions.listSessions({
      search,
      includePrivate: includePrivate === 'true',
      region,
    });
    return rooms.filter((r) => !r.isPrivate || this.mpSessions.canInspectRoom(r.roomId, requesterId));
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
    const room = this.mpSessions.createRoom(playerId, body);
    await this.mpSessions.flushRoom(room.roomId);
    await this.mpSessions.flushProfile(playerId);
    return room;
  }

  @Post('multiplayer/sessions/:roomId/join')
  async joinMultiplayerSession(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('roomId') roomId: string,
    @Body() body?: { joinCode?: string },
  ) {
    const playerId = await this.extractPlayerId(req);
    const summary = this.mpSessions.joinRoom(roomId, playerId, body?.joinCode);
    await this.mpSessions.flushProfile(playerId);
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
    await this.mpSessions.flushRoom(roomId);
    await this.mpSessions.flushProfile(playerId);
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
    const playerId = await this.extractPlayerId(req);
    if (!this.mpSessions.canInspectRoom(roomId, playerId)) {
      throw new ForbiddenException('Access denied: private room roster restricted to joined members.');
    }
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
    const playerId = await this.extractPlayerId(req);
    if (!this.mpSessions.canInspectRoom(roomId, playerId)) {
      throw new ForbiddenException('Access denied: private room presence restricted to joined members.');
    }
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
    const playerId = await this.extractPlayerId(req);
    const roomId = body.room || 'CivilCity-Global-01';
    if (!this.mpSessions.isPlayerInRoom(roomId, playerId)) {
      throw new ForbiddenException('You must join the multiplayer session before broadcasting construction state.');
    }
    const plot = body.plotId ? await this.economy.findPlotById(body.plotId) : null;
    if (plot && plot.ownerId !== playerId) {
      const coopOk = await this.coop.isActiveProjectMemberByPlot(plot.plotId, playerId);
      if (!coopOk) {
        throw new ForbiddenException('Not authorized to broadcast construction progress for another player plot.');
      }
    }
    this.gateway.server?.to(roomId).emit('remote_construction', { ...body, playerId });
    return { synced: true };
  }

  // ===== PHASE 11C: REAL PLAYER HIRING & JOB BIDDING =====

  @Post('hiring/workers/profile')
  async publishWorkerProfile(
    @Req() req: { headers: Record<string, string | undefined> },
    @Body() body: PublishWorkerProfileDto,
  ) {
    const playerId = await this.extractPlayerId(req);
    const profile = await this.labourMarket.publishOrUpdateWorkerProfile(playerId, body || {});
    this.gateway.broadcastWorkerAvailability(profile);
    return profile;
  }

  @Get('hiring/workers')
  async searchOnlineWorkers(
    @Req() req: { headers: Record<string, string | undefined> },
    @Query('username') username?: string,
    @Query('profession') profession?: string,
    @Query('skill') skill?: string,
    @Query('minRating') minRating?: string,
    @Query('maxWage') maxWage?: string,
    @Query('availability') availability?: string,
  ) {
    await this.extractPlayerId(req);
    return this.labourMarket.searchWorkers({
      username,
      profession,
      skill,
      minRating: minRating !== undefined ? Number(minRating) : undefined,
      maxWage: maxWage !== undefined ? Number(maxWage) : undefined,
      availability,
    });
  }

  @Get('hiring/workers/:playerId')
  async getPublicWorkerProfile(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('playerId') targetId: string,
  ) {
    await this.extractPlayerId(req);
    return this.labourMarket.getPublicWorkerProfile(targetId);
  }

  @Post('hiring/jobs')
  async createHiringJob(
    @Req() req: { headers: Record<string, string | undefined> },
    @Body() body: CreateJobPostingDto,
  ) {
    const employerId = await this.extractPlayerId(req);
    const job = await this.labourMarket.createJobPosting(employerId, body);
    this.gateway.server?.emit('job_posting_updated', job);
    return job;
  }

  @Patch('hiring/jobs/:jobId')
  async editHiringJob(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('jobId') jobId: string,
    @Body() body: Partial<CreateJobPostingDto> & { status?: string },
  ) {
    const employerId = await this.extractPlayerId(req);
    const job = await this.labourMarket.editJobPosting(employerId, jobId, body || {});
    this.gateway.server?.emit('job_posting_updated', job);
    return job;
  }

  @Get('hiring/jobs')
  async listHiringJobs(
    @Req() req: { headers: Record<string, string | undefined> },
    @Query('profession') profession?: string,
    @Query('status') status?: string,
    @Query('employerId') employerId?: string,
    @Query('paymentType') paymentType?: string,
    @Query('search') search?: string,
  ) {
    await this.extractPlayerId(req);
    return this.labourMarket.listJobs({ profession, status, employerId, paymentType, search });
  }

  @Get('hiring/jobs/:jobId')
  async getHiringJobDetail(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('jobId') jobId: string,
  ) {
    const requesterId = await this.extractPlayerId(req);
    return this.labourMarket.getJobDetailsWithBids(requesterId, jobId);
  }

  @Get('hiring/bids/mine')
  async listMyHiringBids(@Req() req: { headers: Record<string, string | undefined> }) {
    const playerId = await this.extractPlayerId(req);
    return this.labourMarket.listPlayerBids(playerId);
  }

  @Post('hiring/jobs/:jobId/bids')
  async submitJobBid(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('jobId') jobId: string,
    @Body() body: { proposedWage?: number; coverMessage?: string },
    @Headers('x-idempotency-key') idempotencyKey?: string,
  ) {
    const workerId = await this.extractPlayerId(req);
    const bid = await this.labourMarket.submitBidApplication(workerId, jobId, body || {}, idempotencyKey);
    this.gateway.notifyPlayer(bid.employerId, 'job_application_received', bid);
    this.gateway.notifyPlayer(bid.employerId, 'job_bid_submitted', bid);
    return bid;
  }

  @Post('hiring/bids/:bidId/withdraw')
  async withdrawJobBid(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('bidId') bidId: string,
  ) {
    const workerId = await this.extractPlayerId(req);
    const bid = await this.labourMarket.withdrawBid(workerId, bidId);
    this.gateway.notifyPlayer(bid.employerId, 'job_bid_status_changed', bid);
    this.gateway.notifyPlayer(bid.workerId, 'job_bid_status_changed', bid);
    return bid;
  }

  @Post('hiring/bids/:bidId/counteroffer')
  async counterOfferJobBid(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('bidId') bidId: string,
    @Body() body: { counterWage: number; employerNote?: string },
  ) {
    const employerId = await this.extractPlayerId(req);
    const bid = await this.labourMarket.sendCounterOffer(employerId, bidId, body);
    this.gateway.notifyPlayer(bid.workerId, 'job_counteroffer_received', bid);
    this.gateway.notifyPlayer(bid.employerId, 'job_bid_status_changed', bid);
    return bid;
  }

  @Post('hiring/bids/:bidId/respond')
  async respondToCounterOffer(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('bidId') bidId: string,
    @Body() body: { accept: boolean },
    @Headers('x-idempotency-key') idempotencyKey?: string,
  ) {
    const workerId = await this.extractPlayerId(req);
    const res = await this.labourMarket.respondToCounterOffer(workerId, bidId, Boolean(body?.accept), idempotencyKey);
    this.gateway.notifyPlayer(res.bid.employerId, 'job_bid_status_changed', res.bid);
    this.gateway.notifyPlayer(res.bid.workerId, 'job_bid_status_changed', res.bid);
    if (res.contract) {
      this.gateway.notifyPlayer(res.contract.employerId, 'contract_created', res.contract);
      this.gateway.notifyPlayer(res.contract.workerId, 'contract_created', res.contract);
      const prof = await this.labourMarket.getPublicWorkerProfile(res.contract.workerId);
      this.gateway.broadcastWorkerAvailability(prof);
    }
    return res;
  }

  @Post('hiring/bids/:bidId/accept')
  async acceptJobBid(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('bidId') bidId: string,
    @Headers('x-idempotency-key') idempotencyKey?: string,
  ) {
    const employerId = await this.extractPlayerId(req);
    const res = await this.labourMarket.acceptBidAsEmployer(employerId, bidId, idempotencyKey);
    this.gateway.notifyPlayer(res.bid.workerId, 'job_bid_status_changed', res.bid);
    this.gateway.notifyPlayer(res.bid.employerId, 'job_bid_status_changed', res.bid);
    this.gateway.notifyPlayer(res.contract.employerId, 'contract_created', res.contract);
    this.gateway.notifyPlayer(res.contract.workerId, 'contract_created', res.contract);
    const prof = await this.labourMarket.getPublicWorkerProfile(res.contract.workerId);
    this.gateway.broadcastWorkerAvailability(prof);
    return res;
  }

  @Post('hiring/bids/:bidId/reject')
  async rejectJobBid(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('bidId') bidId: string,
    @Body() body?: { note?: string },
  ) {
    const employerId = await this.extractPlayerId(req);
    const bid = await this.labourMarket.rejectBid(employerId, bidId, body?.note);
    this.gateway.notifyPlayer(bid.workerId, 'job_bid_status_changed', bid);
    this.gateway.notifyPlayer(bid.employerId, 'job_bid_status_changed', bid);
    return bid;
  }

  @Get('hiring/contracts')
  async listMyEmploymentContracts(@Req() req: { headers: Record<string, string | undefined> }) {
    const playerId = await this.extractPlayerId(req);
    return this.labourMarket.listContractsForPlayer(playerId);
  }

  @Get('hiring/contracts/:contractId')
  async getEmploymentContractDetail(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('contractId') contractId: string,
  ) {
    const playerId = await this.extractPlayerId(req);
    const contract = await this.labourMarket.getContractForParty(playerId, contractId);
    const workRecords = await this.labourMarket.listWorkRecordsForContract(playerId, contractId);
    return { contract, workRecords };
  }

  @Post('hiring/contracts/:contractId/cancel')
  async cancelEmploymentContract(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('contractId') contractId: string,
    @Body() body?: { reason?: string },
  ) {
    const playerId = await this.extractPlayerId(req);
    const contract = await this.labourMarket.cancelContract(playerId, contractId, body?.reason);
    this.gateway.notifyPlayer(contract.employerId, 'contract_updated', contract);
    this.gateway.notifyPlayer(contract.workerId, 'contract_updated', contract);
    const prof = await this.labourMarket.getPublicWorkerProfile(contract.workerId);
    this.gateway.broadcastWorkerAvailability(prof);
    return contract;
  }

  @Post('hiring/contracts/:contractId/work')
  async logEmploymentWork(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('contractId') contractId: string,
    @Body() body: { hoursWorked: number; taskSummary: string },
  ) {
    const workerId = await this.extractPlayerId(req);
    const record = await this.labourMarket.logWorkRecord(workerId, contractId, body);
    this.gateway.notifyPlayer(record.employerId, 'payroll_record_updated', record);
    return record;
  }

  @Post('hiring/work-records/:recordId/approve')
  async approveEmploymentWork(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('recordId') recordId: string,
    @Body() body: { approve: boolean },
    @Headers('x-idempotency-key') idempotencyKey?: string,
  ) {
    const employerId = await this.extractPlayerId(req);
    const res = await this.labourMarket.approveWorkRecord(employerId, recordId, body?.approve !== false, idempotencyKey);
    this.gateway.notifyPlayer(res.record.workerId, 'payroll_record_updated', res.record);
    this.gateway.notifyPlayer(res.record.workerId, 'contract_updated', res.contract);
    this.gateway.notifyPlayer(res.record.employerId, 'contract_updated', res.contract);
    return res;
  }

  @Post('hiring/contracts/:contractId/complete')
  async completeEmploymentContract(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('contractId') contractId: string,
    @Body() body?: { rating?: number },
  ) {
    const employerId = await this.extractPlayerId(req);
    const res = await this.labourMarket.completeContract(employerId, contractId, Number(body?.rating ?? 5));
    this.gateway.notifyPlayer(res.contract.workerId, 'contract_updated', res.contract);
    this.gateway.notifyPlayer(res.contract.employerId, 'contract_updated', res.contract);
    this.gateway.broadcastWorkerAvailability(res.workerProfile);
    return res;
  }

  // ===== PHASE 11D: COOPERATIVE MULTIPLAYER CONSTRUCTION =====

  private emitCoopSnapshot(snapshot: { projectId: string; members?: Array<{ playerId: string }> }, eventName: string) {
    const memberIds = (snapshot?.members || []).map((m) => m.playerId);
    this.gateway.broadcastCoopProjectEvent(snapshot.projectId, eventName, snapshot, memberIds);
  }

  @Get('coop/projects')
  async listMyCoopProjects(@Req() req: { headers: Record<string, string | undefined> }) {
    const playerId = await this.extractPlayerId(req);
    return this.coop.listProjectsForPlayer(playerId);
  }

  @Get('coop/projects/:projectId')
  async getCoopProjectSnapshot(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('projectId') projectId: string,
  ) {
    const playerId = await this.extractPlayerId(req);
    return this.coop.buildProjectSnapshotAuthorized(projectId, playerId);
  }

  @Post('coop/projects')
  async createCoopProject(
    @Req() req: { headers: Record<string, string | undefined> },
    @Body() body: { plotId: string; projectName?: string; buildingType?: string; floors?: number },
  ) {
    const ownerId = await this.extractPlayerId(req);
    const snap = await this.coop.createCoopProject(ownerId, body);
    this.emitCoopSnapshot(snap, 'coop_stage_updated');
    return snap;
  }

  @Post('coop/projects/:projectId/invite')
  async inviteCoopMember(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('projectId') projectId: string,
    @Body() body: { targetPlayerId: string; role?: CoopRole; responsibility?: string },
  ) {
    const actorId = await this.extractPlayerId(req);
    const res = await this.coop.invitePlayer(actorId, projectId, body);
    this.gateway.notifyPlayer(body.targetPlayerId, 'coop_member_updated', res.snapshot);
    this.emitCoopSnapshot(res.snapshot, 'coop_member_updated');
    return res.snapshot;
  }

  @Post('coop/projects/:projectId/join')
  async joinCoopProject(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('projectId') projectId: string,
  ) {
    const playerId = await this.extractPlayerId(req);
    const snap = await this.coop.joinProject(playerId, projectId);
    this.emitCoopSnapshot(snap, 'coop_member_updated');
    return snap;
  }

  @Post('coop/projects/:projectId/leave')
  async leaveCoopProject(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('projectId') projectId: string,
  ) {
    const playerId = await this.extractPlayerId(req);
    const snap = await this.coop.leaveProject(playerId, projectId);
    this.emitCoopSnapshot(snap, 'coop_member_updated');
    this.gateway.notifyPlayer(playerId, 'coop_member_updated', snap);
    return snap;
  }

  @Patch('coop/projects/:projectId/members/:targetPlayerId/role')
  async setCoopMemberRole(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('projectId') projectId: string,
    @Param('targetPlayerId') targetPlayerId: string,
    @Body() body: { role: CoopRole; responsibility?: string },
  ) {
    const actorId = await this.extractPlayerId(req);
    const snap = await this.coop.updateMemberRole(actorId, projectId, targetPlayerId, body);
    this.emitCoopSnapshot(snap, 'coop_member_updated');
    return snap;
  }

  @Post('coop/projects/:projectId/pause')
  async pauseOrResumeCoopProject(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('projectId') projectId: string,
    @Body() body: { paused: boolean },
  ) {
    const actorId = await this.extractPlayerId(req);
    const snap = await this.coop.setPauseState(actorId, projectId, Boolean(body?.paused));
    this.emitCoopSnapshot(snap, 'coop_stage_updated');
    return snap;
  }

  @Post('coop/projects/:projectId/tasks/:taskId/assign')
  async assignCoopTask(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('projectId') projectId: string,
    @Param('taskId') taskId: string,
    @Body() body: { assigneePlayerId: string },
  ) {
    const actorId = await this.extractPlayerId(req);
    const snap = await this.coop.assignTask(actorId, projectId, taskId, body.assigneePlayerId);
    this.emitCoopSnapshot(snap, 'coop_task_updated');
    return snap;
  }

  @Post('coop/projects/:projectId/tasks/:taskId/work')
  async performCoopTaskWork(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('projectId') projectId: string,
    @Param('taskId') taskId: string,
    @Body() body: { deltaProgress01: number; summary?: string },
    @Headers('x-idempotency-key') idempotencyKey?: string,
  ) {
    const actorId = await this.extractPlayerId(req);
    const snap = await this.coop.recordTaskProgress(actorId, projectId, taskId, body, idempotencyKey);
    this.emitCoopSnapshot(snap, 'coop_task_updated');
    this.emitCoopSnapshot(snap, 'coop_stage_updated');
    return snap;
  }

  @Post('coop/projects/:projectId/materials/allocate')
  async allocateCoopMaterial(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('projectId') projectId: string,
    @Body() body: { material: string; quantity: number },
    @Headers('x-idempotency-key') idempotencyKey?: string,
  ) {
    const actorId = await this.extractPlayerId(req);
    const snap = await this.coop.allocateSharedMaterial(actorId, projectId, body, idempotencyKey);
    this.emitCoopSnapshot(snap, 'coop_materials_updated');
    return snap;
  }

  @Post('coop/projects/:projectId/materials/consume')
  async consumeCoopMaterial(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('projectId') projectId: string,
    @Body() body: { material: string; quantity: number; reason?: string },
    @Headers('x-idempotency-key') idempotencyKey?: string,
  ) {
    const actorId = await this.extractPlayerId(req);
    const snap = await this.coop.consumeSharedMaterial(actorId, projectId, body, idempotencyKey);
    this.emitCoopSnapshot(snap, 'coop_materials_updated');
    return snap;
  }

  @Post('coop/projects/:projectId/equipment/reserve')
  async reserveCoopEquipment(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('projectId') projectId: string,
    @Body() body: { equipmentId: string; equipmentName: string; requiredProfession?: string; operatorPlayerId?: string },
  ) {
    const actorId = await this.extractPlayerId(req);
    const snap = await this.coop.reserveEquipment(actorId, projectId, body);
    this.emitCoopSnapshot(snap, 'coop_equipment_updated');
    return snap;
  }

  @Post('coop/projects/:projectId/equipment/:equipmentId/release')
  async releaseCoopEquipment(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('projectId') projectId: string,
    @Param('equipmentId') equipmentId: string,
  ) {
    const actorId = await this.extractPlayerId(req);
    const snap = await this.coop.releaseEquipment(actorId, projectId, equipmentId);
    this.emitCoopSnapshot(snap, 'coop_equipment_updated');
    return snap;
  }

  @Post('coop/projects/:projectId/inspect')
  async runCoopInspection(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('projectId') projectId: string,
  ) {
    const actorId = await this.extractPlayerId(req);
    const snap = await this.coop.runAuthorizedInspectionAndCompleteIfReady(actorId, projectId);
    this.emitCoopSnapshot(snap, 'coop_stage_updated');
    return snap;
  }

  // ===== PHASE 11E: PLAYER TRADING & EQUIPMENT RENTALS =====

  @Get('trading/listings')
  async browseMaterialListings(
    @Req() req: { headers: Record<string, string | undefined> },
    @Query('materialType') materialType?: string,
    @Query('qualityGrade') qualityGrade?: string,
    @Query('minQty') minQty?: string,
    @Query('maxPrice') maxPrice?: string,
    @Query('location') location?: string,
    @Query('sellerId') sellerId?: string,
    @Query('includeInactive') includeInactive?: string,
  ) {
    await this.extractPlayerId(req);
    return {
      listings: await this.trading.browseMaterialListings({
        materialType,
        qualityGrade,
        minQty: minQty ? Number(minQty) : undefined,
        maxPrice: maxPrice ? Number(maxPrice) : undefined,
        location,
        sellerId,
        includeInactive: includeInactive === 'true',
      }),
    };
  }

  @Post('trading/listings')
  async createMaterialListing(
    @Req() req: { headers: Record<string, string | undefined> },
    @Body()
    body: {
      materialType: string;
      qualityGrade?: QualityGrade;
      quantity: number;
      unitPrice: number;
      location?: string;
    },
  ) {
    const sellerId = await this.extractPlayerId(req);
    const listing = await this.trading.createMaterialListing(sellerId, body);
    this.gateway.broadcastTradingEvent('trading_listing_created', listing);
    return listing;
  }

  @Patch('trading/listings/:listingId')
  async editOrPauseListing(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('listingId') listingId: string,
    @Body() body: { unitPrice?: number; status?: 'Active' | 'Paused' | 'Cancelled'; location?: string },
  ) {
    const sellerId = await this.extractPlayerId(req);
    const listing = await this.trading.editOrPauseListing(sellerId, listingId, body);
    this.gateway.broadcastTradingEvent('trading_listing_updated', listing);
    return listing;
  }

  @Post('trading/listings/:listingId/purchase')
  async purchaseMaterialListing(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('listingId') listingId: string,
    @Body() body: { quantity: number; targetPlotId?: string },
    @Headers('x-idempotency-key') idempotencyKey?: string,
  ) {
    const buyerId = await this.extractPlayerId(req);
    const tx = await this.trading.purchaseMaterialListing(buyerId, listingId, body, idempotencyKey);
    this.gateway.broadcastTradingEvent('trading_purchase_completed', tx, [tx.sellerId, tx.buyerId]);
    this.gateway.broadcastTradingEvent('trading_listing_updated', { listingId: tx.listingId });
    return tx;
  }

  @Post('trading/orders/:transactionId/dispatch')
  async dispatchTradeOrder(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('transactionId') transactionId: string,
  ) {
    const sellerId = await this.extractPlayerId(req);
    const tx = await this.trading.confirmDispatch(sellerId, transactionId);
    this.gateway.broadcastTradingEvent('trading_delivery_updated', tx, [tx.sellerId, tx.buyerId]);
    return tx;
  }

  @Post('trading/orders/:transactionId/deliver')
  async confirmTradeDelivery(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('transactionId') transactionId: string,
  ) {
    const buyerId = await this.extractPlayerId(req);
    const res = await this.trading.confirmDelivery(buyerId, transactionId);
    this.gateway.broadcastTradingEvent('trading_delivery_updated', res.transaction, [
      res.transaction.sellerId,
      res.transaction.buyerId,
    ]);
    return res;
  }

  @Post('trading/orders/:transactionId/cancel-refund')
  async cancelAndRefundTrade(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('transactionId') transactionId: string,
  ) {
    const actorId = await this.extractPlayerId(req);
    const tx = await this.trading.cancelTradeAndRefund(actorId, transactionId);
    this.gateway.broadcastTradingEvent('trading_delivery_updated', tx, [tx.sellerId, tx.buyerId]);
    return tx;
  }

  @Post('trading/equipment/acquire')
  async acquireOwnedEquipment(
    @Req() req: { headers: Record<string, string | undefined> },
    @Body() body: { equipmentType: string },
  ) {
    const ownerId = await this.extractPlayerId(req);
    return this.trading.acquireOwnedEquipment(ownerId, body.equipmentType);
  }

  @Get('trading/equipment/owned')
  async listOwnedEquipment(@Req() req: { headers: Record<string, string | undefined> }) {
    const ownerId = await this.extractPlayerId(req);
    return { ownedEquipment: await this.trading.listPlayerOwnedEquipment(ownerId) };
  }

  @Get('trading/rentals')
  async browseEquipmentRentals(
    @Req() req: { headers: Record<string, string | undefined> },
    @Query('equipmentType') equipmentType?: string,
    @Query('availableOnly') availableOnly?: string,
    @Query('maxDailyRate') maxDailyRate?: string,
  ) {
    await this.extractPlayerId(req);
    return {
      rentals: await this.trading.browseEquipmentRentals({
        equipmentType,
        availableOnly: availableOnly === 'true',
        maxDailyRate: maxDailyRate ? Number(maxDailyRate) : undefined,
      }),
    };
  }

  @Post('trading/rentals')
  async createRentalListing(
    @Req() req: { headers: Record<string, string | undefined> },
    @Body()
    body: {
      equipmentId: string;
      hourlyRate: number;
      dailyRate: number;
      projectRate: number;
      location?: string;
    },
  ) {
    const ownerId = await this.extractPlayerId(req);
    const listing = await this.trading.createEquipmentRentalListing(ownerId, body);
    this.gateway.broadcastTradingEvent('trading_listing_created', listing);
    return listing;
  }

  @Post('trading/rentals/:rentalListingId/request')
  async requestEquipmentRental(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('rentalListingId') rentalListingId: string,
    @Body() body: { pricingMode: RentalPricingMode; durationUnits: number; targetPlotId?: string },
    @Headers('x-idempotency-key') idempotencyKey?: string,
  ) {
    const renterId = await this.extractPlayerId(req);
    const booking = await this.trading.requestEquipmentRental(renterId, rentalListingId, body, idempotencyKey);
    this.gateway.broadcastTradingEvent('trading_rental_requested', booking, [booking.ownerId, booking.renterId]);
    return booking;
  }

  @Post('trading/rentals/bookings/:rentalId/respond')
  async respondToRentalBooking(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('rentalId') rentalId: string,
    @Body() body: { accept: boolean },
  ) {
    const ownerId = await this.extractPlayerId(req);
    const booking = await this.trading.respondToRentalRequest(ownerId, rentalId, Boolean(body.accept));
    this.gateway.broadcastTradingEvent('trading_rental_updated', booking, [booking.ownerId, booking.renterId]);
    return booking;
  }

  @Post('trading/rentals/bookings/:rentalId/return')
  async returnRentedEquipment(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('rentalId') rentalId: string,
    @Body() body?: { simulateLateHours?: number; conditionWear?: number },
  ) {
    const actorId = await this.extractPlayerId(req);
    const booking = await this.trading.returnRentedEquipment(actorId, rentalId, body);
    this.gateway.broadcastTradingEvent('trading_rental_updated', booking, [booking.ownerId, booking.renterId]);
    return booking;
  }

  @Post('trading/reviews')
  async submitTradingReview(
    @Req() req: { headers: Record<string, string | undefined> },
    @Body() body: { referenceType: 'Trade' | 'Rental'; referenceId: string; rating: number; comment?: string },
  ) {
    const reviewerId = await this.extractPlayerId(req);
    return this.trading.submitVerifiedReview(reviewerId, body);
  }

  @Post('trading/orders/:transactionId/dispute')
  async openTradeDispute(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('transactionId') transactionId: string,
    @Body() body: { reason: string },
  ) {
    const actorId = await this.extractPlayerId(req);
    return this.trading.openDispute(actorId, transactionId, body.reason);
  }

  @Get('trading/reputation/:playerId')
  async getSellerReputation(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('playerId') playerId: string,
  ) {
    await this.extractPlayerId(req);
    return this.trading.getSellerReputation(playerId);
  }

  @Get('trading/history')
  async getMyTradingHistory(@Req() req: { headers: Record<string, string | undefined> }) {
    const playerId = await this.extractPlayerId(req);
    return this.trading.getPlayerHistoryAndRentals(playerId);
  }

  // ===== PHASE 11F: FRIENDS, BLOCKING, COMPANIES, REAL-TIME CHAT & NOTIFICATIONS =====

  @Get('social/search')
  async searchPlayers(
    @Req() req: { headers: Record<string, string | undefined> },
    @Query('q') q?: string,
  ) {
    const actorId = await this.extractPlayerId(req);
    return { players: await this.social.searchPlayers(actorId, q || '') };
  }

  @Get('social/friends')
  async getFriendsOverview(@Req() req: { headers: Record<string, string | undefined> }) {
    const actorId = await this.extractPlayerId(req);
    return this.social.getFriendsOverview(actorId);
  }

  @Post('social/friends/request')
  async sendFriendRequest(
    @Req() req: { headers: Record<string, string | undefined> },
    @Body() body: { targetPlayerId: string },
  ) {
    const actorId = await this.extractPlayerId(req);
    const res = await this.social.sendFriendRequest(actorId, body.targetPlayerId);
    this.gateway.broadcastSocialEvent('friend_updated', res.request, [actorId, res.request.recipientId]);
    this.gateway.broadcastSocialEvent('notification_received', res.notification, [res.request.recipientId]);
    return res.request;
  }

  @Post('social/friends/requests/:requestId/respond')
  async respondFriendRequest(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('requestId') requestId: string,
    @Body() body: { accept: boolean },
  ) {
    const actorId = await this.extractPlayerId(req);
    const res = await this.social.respondFriendRequest(actorId, requestId, Boolean(body.accept));
    this.gateway.broadcastSocialEvent('friend_updated', res.request, [res.request.requesterId, res.request.recipientId]);
    if (res.notification) {
      this.gateway.broadcastSocialEvent('notification_received', res.notification, [res.request.requesterId]);
    }
    return res.request;
  }

  @Post('social/friends/requests/:requestId/cancel')
  async cancelFriendRequest(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('requestId') requestId: string,
  ) {
    const actorId = await this.extractPlayerId(req);
    const cancelled = await this.social.cancelFriendRequest(actorId, requestId);
    this.gateway.broadcastSocialEvent('friend_updated', cancelled, [cancelled.requesterId, cancelled.recipientId]);
    return cancelled;
  }

  @Post('social/friends/:friendId/remove')
  async removeFriend(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('friendId') friendId: string,
  ) {
    const actorId = await this.extractPlayerId(req);
    const res = await this.social.removeFriend(actorId, friendId);
    this.gateway.broadcastSocialEvent('friend_updated', res, [actorId, friendId]);
    return res;
  }

  @Post('social/block')
  async blockPlayer(
    @Req() req: { headers: Record<string, string | undefined> },
    @Body() body: { targetPlayerId: string; reason?: string },
  ) {
    const actorId = await this.extractPlayerId(req);
    const b = await this.social.blockPlayer(actorId, body.targetPlayerId, body.reason);
    this.gateway.broadcastSocialEvent('friend_updated', b, [actorId, body.targetPlayerId]);
    return b;
  }

  @Post('social/unblock')
  async unblockPlayer(
    @Req() req: { headers: Record<string, string | undefined> },
    @Body() body: { targetPlayerId: string },
  ) {
    const actorId = await this.extractPlayerId(req);
    return this.social.unblockPlayer(actorId, body.targetPlayerId);
  }

  @Post('social/invite')
  async inviteFriendToActivity(
    @Req() req: { headers: Record<string, string | undefined> },
    @Body() body: { targetPlayerId: string; inviteType: 'Session' | 'CoopProject'; targetId: string; role?: CoopRole },
  ) {
    const actorId = await this.extractPlayerId(req);
    const prof = this.mpSessions.getOwnProfile(actorId);
    if (body.inviteType === 'CoopProject') {
      const invRes = await this.coop.invitePlayer(actorId, body.targetId, {
        targetPlayerId: body.targetPlayerId,
        role: body.role || 'Worker',
        responsibility: `Invited by friend ${prof.displayName}`,
      });
      const n = await this.social.pushNotification(
        body.targetPlayerId,
        'Project',
        'Co-op Project Invitation',
        `${prof.displayName} invited you to project '${invRes.snapshot.projectName}'.`,
        'CoopProjects',
        invRes.snapshot.projectId,
      );
      this.gateway.broadcastSocialEvent('notification_received', n, [body.targetPlayerId]);
      return { invited: true, projectId: invRes.snapshot.projectId };
    }
    const n = await this.social.pushNotification(
      body.targetPlayerId,
      'Project',
      'Multiplayer Session Invitation',
      `${prof.displayName} invited you to join session '${body.targetId}'.`,
      'SessionBrowser',
      body.targetId,
    );
    this.gateway.broadcastSocialEvent('notification_received', n, [body.targetPlayerId]);
    return { invited: true, roomId: body.targetId };
  }

  @Get('companies/me')
  async getMyCompany(@Req() req: { headers: Record<string, string | undefined> }) {
    const actorId = await this.extractPlayerId(req);
    return this.social.getCompanyDashboard(actorId);
  }

  @Get('companies/:companyId')
  async getCompanyById(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('companyId') companyId: string,
  ) {
    const actorId = await this.extractPlayerId(req);
    return this.social.getCompanyDashboard(actorId, companyId);
  }

  @Post('companies')
  async createCompany(
    @Req() req: { headers: Record<string, string | undefined> },
    @Body() body: { name: string; logoCode?: string; description?: string; specialization?: string },
  ) {
    const actorId = await this.extractPlayerId(req);
    const res = await this.social.createCompany(actorId, body);
    this.gateway.broadcastSocialEvent('company_updated', res, [actorId]);
    return res;
  }

  @Post('companies/:companyId/invite')
  async inviteToCompany(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('companyId') companyId: string,
    @Body() body: { targetPlayerId: string; proposedRole?: CompanyRole },
  ) {
    const actorId = await this.extractPlayerId(req);
    const res = await this.social.inviteToCompany(actorId, companyId, body.targetPlayerId, body.proposedRole);
    this.gateway.broadcastSocialEvent('company_updated', res.invitation, [actorId, body.targetPlayerId]);
    this.gateway.broadcastSocialEvent('notification_received', res.notification, [body.targetPlayerId]);
    return res.invitation;
  }

  @Post('companies/invitations/:invitationId/respond')
  async respondToCompanyInvitation(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('invitationId') invitationId: string,
    @Body() body: { accept: boolean },
  ) {
    const actorId = await this.extractPlayerId(req);
    const res = await this.social.respondToCompanyInvitation(actorId, invitationId, Boolean(body.accept));
    this.gateway.broadcastSocialEvent('company_updated', res, [actorId, res.invitation.inviterId]);
    if (res.notification) {
      this.gateway.broadcastSocialEvent('notification_received', res.notification, [res.notification.playerId]);
    }
    return res;
  }

  @Post('companies/:companyId/members/:targetPlayerId/role')
  async changeCompanyMemberRole(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('companyId') companyId: string,
    @Param('targetPlayerId') targetPlayerId: string,
    @Body() body: { role: CompanyRole },
  ) {
    const actorId = await this.extractPlayerId(req);
    const dash = await this.social.changeMemberRole(actorId, companyId, targetPlayerId, body.role);
    this.gateway.broadcastSocialEvent('company_updated', dash, [actorId, targetPlayerId]);
    return dash;
  }

  @Post('companies/:companyId/members/:targetPlayerId/remove')
  async removeCompanyMember(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('companyId') companyId: string,
    @Param('targetPlayerId') targetPlayerId: string,
  ) {
    const actorId = await this.extractPlayerId(req);
    const dash = await this.social.removeCompanyMember(actorId, companyId, targetPlayerId);
    this.gateway.broadcastSocialEvent('company_updated', dash, [actorId, targetPlayerId]);
    return dash;
  }

  @Post('companies/:companyId/leave')
  async leaveCompany(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('companyId') companyId: string,
  ) {
    const actorId = await this.extractPlayerId(req);
    const res = await this.social.leaveCompany(actorId, companyId);
    this.gateway.broadcastSocialEvent('company_updated', res, [actorId]);
    return res;
  }

  @Post('companies/:companyId/transfer-ownership')
  async transferCompanyOwnership(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('companyId') companyId: string,
    @Body() body: { targetPlayerId: string },
  ) {
    const actorId = await this.extractPlayerId(req);
    const res = await this.social.transferOwnership(actorId, companyId, body.targetPlayerId);
    this.gateway.broadcastSocialEvent('company_updated', res, [actorId, body.targetPlayerId]);
    if (res.notification) {
      this.gateway.broadcastSocialEvent('notification_received', res.notification, [body.targetPlayerId]);
    }
    return res;
  }

  @Post('companies/:companyId/assign-project')
  async assignCompanyMemberToProject(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('companyId') companyId: string,
    @Body() body: { projectId: string; targetPlayerId: string; coopRole?: CoopRole; responsibility?: string },
  ) {
    const actorId = await this.extractPlayerId(req);
    const res = await this.social.assignMemberToCoopProject(
      actorId,
      companyId,
      body.projectId,
      body.targetPlayerId,
      body.coopRole,
      body.responsibility,
    );
    this.gateway.broadcastSocialEvent('notification_received', res.notification, [body.targetPlayerId]);
    this.emitCoopSnapshot(res.project, 'coop_members_updated');
    return res.project;
  }

  @Get('chat/:channelType/:targetId/messages')
  async getChatMessages(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('channelType') channelType: ChatChannelType,
    @Param('targetId') targetId: string,
    @Query('limit') limit?: string,
    @Query('offset') offset?: string,
  ) {
    const actorId = await this.extractPlayerId(req);
    return this.social.getChatHistory(
      actorId,
      channelType,
      targetId,
      limit ? Number(limit) : 40,
      offset ? Number(offset) : 0,
    );
  }

  @Post('chat/send')
  async sendChatMessage(
    @Req() req: { headers: Record<string, string | undefined> },
    @Body() body: { channelType: ChatChannelType; targetId: string; content: string },
  ) {
    const senderId = await this.extractPlayerId(req);
    const res = await this.social.sendChatMessage(senderId, body);
    const targets = Array.from(new Set([senderId, ...res.recipientPlayerIds]));
    this.gateway.broadcastChatMessage(body.channelType, res.message.channelId, res.message, targets);
    if (body.channelType === 'Private' && res.recipientPlayerIds.length > 0) {
      this.gateway.broadcastSocialEvent('notification_received', {
        category: 'Chat',
        title: `Message from ${res.message.senderName}`,
        message: res.message.content,
        targetRoute: 'PrivateChat',
        referenceId: senderId,
      }, res.recipientPlayerIds);
    }
    return res.message;
  }

  @Post('chat/read')
  async markChatRead(
    @Req() req: { headers: Record<string, string | undefined> },
    @Body() body: { channelType: ChatChannelType; targetId: string },
  ) {
    const actorId = await this.extractPlayerId(req);
    return this.social.markChannelRead(actorId, body.channelType, body.targetId);
  }

  @Post('chat/report')
  async reportChatMessage(
    @Req() req: { headers: Record<string, string | undefined> },
    @Body() body: { messageId: string; reason: string },
  ) {
    const actorId = await this.extractPlayerId(req);
    return this.social.reportChatMessage(actorId, body.messageId, body.reason);
  }

  @Get('notifications')
  async getNotifications(
    @Req() req: { headers: Record<string, string | undefined> },
    @Query('limit') limit?: string,
  ) {
    const actorId = await this.extractPlayerId(req);
    return this.social.listNotifications(actorId, limit ? Number(limit) : 50);
  }

  @Post('notifications/:notificationId/read')
  async markNotificationRead(
    @Req() req: { headers: Record<string, string | undefined> },
    @Param('notificationId') notificationId: string,
  ) {
    const actorId = await this.extractPlayerId(req);
    return this.social.markNotificationRead(actorId, notificationId);
  }

  @Post('notifications/read-all')
  async markAllNotificationsRead(@Req() req: { headers: Record<string, string | undefined> }) {
    const actorId = await this.extractPlayerId(req);
    return this.social.markAllNotificationsRead(actorId);
  }

  private async extractPlayerId(req: { headers: Record<string, string | undefined> }): Promise<string> {
    const payload = await this.extractAuthPayload(req);
    const player = await this.economy.getPlayer(payload.sub);
    if (player.isFrozen) {
      throw new ForbiddenException('Account frozen by administrator.');
    }
    return payload.sub;
  }

  private async extractAuthPayload(
    req: { headers: Record<string, string | undefined> },
  ): Promise<{ sub: string; sessionId?: string }> {
    const auth = req.headers.authorization || '';
    const token = auth.startsWith('Bearer ') ? auth.slice(7) : '';
    if (!token) throw new UnauthorizedException('Missing Bearer token');
    try {
      const payload = await this.jwt.verifyAsync<{ sub: string; sessionId?: string }>(token, {
        issuer: JWT_ISSUER,
        audience: JWT_AUDIENCE,
        algorithms: ['HS256'],
      });
      if (!payload?.sub || !(await this.mpSessions.isSessionValidAsync(payload.sessionId))) {
        throw new UnauthorizedException('Session revoked or expired');
      }
      return payload;
    } catch {
      throw new UnauthorizedException('Invalid or expired token');
    }
  }
}
