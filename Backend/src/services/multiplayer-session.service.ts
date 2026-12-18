import {
  BadRequestException,
  ConflictException,
  ForbiddenException,
  Injectable,
  InternalServerErrorException,
  Logger,
  NotFoundException,
  OnModuleInit,
  Optional,
  UnauthorizedException,
} from '@nestjs/common';
import { InjectRepository } from '@nestjs/typeorm';
import * as crypto from 'crypto';
import { DataSource, Repository } from 'typeorm';
import { isPostgresRequired } from '../config/env.config';
import {
  MultiplayerRoomEntity,
  MultiplayerRoomMemberEntity,
  PlayerOnlineProfileEntity,
  RegisteredAccountEntity,
  SessionTokenEntity,
} from '../database/entities';
import { RedisCacheService } from './redis-cache.service';

export type PresenceStatus = 'Offline' | 'Online' | 'InSession' | 'Reconnecting';
export type SessionPrivacy = 'Public' | 'Private';
export type RoomLifecycleState = 'Lobby' | 'Active' | 'Closing';

export interface RegisteredAccountRecord {
  playerId: string;
  emailNormalized: string;
  username: string;
  passwordSalt: string;
  passwordHash: string;
  createdUtc: string;
}

export interface PlayerOnlineProfileRecord {
  playerId: string;
  username: string;
  displayName: string;
  companyName: string;
  primaryProfession: string;
  bio: string;
  level: number;
  xp: number;
  presenceState: PresenceStatus;
  activeRoomId: string | null;
  lastHeartbeatUtc: string;
  isPublicProfile: boolean;
}

export interface SessionMemberPresence {
  playerId: string;
  username: string;
  displayName: string;
  profession: string;
  role: string;
  level: number;
  isHost: boolean;
  connectionState: 'Connected' | 'Reconnecting' | 'Disconnected';
  pingMs: number;
  joinedUtc: string;
  lastHeartbeatUtc: string;
  x: number;
  y: number;
  z: number;
  rotY: number;
  vx: number;
  vy: number;
  vz: number;
  speed: number;
  grounded: boolean;
  animState: string;
  seqTick: number;
  lastSyncAtMs: number;
}

export interface MultiplayerRoomRecord {
  roomId: string;
  roomName: string;
  hostPlayerId: string;
  hostDisplayName: string;
  privacy: SessionPrivacy;
  joinCodeHash: string | null;
  maxPlayers: number;
  region: string;
  gameMode: string;
  providerKind: string;
  state: RoomLifecycleState;
  isSystemPersistent: boolean;
  createdUtc: string;
  members: Map<string, SessionMemberPresence>;
}

export interface PublicRoomSummary {
  roomId: string;
  roomName: string;
  hostPlayerId: string;
  hostDisplayName: string;
  isPrivate: boolean;
  memberCount: number;
  maxPlayers: number;
  region: string;
  gameMode: string;
  providerKind: string;
  state: RoomLifecycleState;
  isFull: boolean;
}

export interface SessionTokenRecord {
  sessionId: string;
  playerId: string;
  issuedUtc: string;
  expiresAtMs: number;
  revoked: boolean;
}

@Injectable()
export class MultiplayerSessionService implements OnModuleInit {
  private readonly logger = new Logger(MultiplayerSessionService.name);
  private readonly accountsByEmail = new Map<string, RegisteredAccountRecord>();
  private readonly accountsByPlayerId = new Map<string, RegisteredAccountRecord>();
  private readonly profiles = new Map<string, PlayerOnlineProfileRecord>();
  private readonly rooms = new Map<string, MultiplayerRoomRecord>();
  private readonly sessions = new Map<string, SessionTokenRecord>();

  private readonly reconnectGraceMs = 45_000;

  constructor(
    @Optional() private readonly dataSource?: DataSource,
    @Optional() @InjectRepository(RegisteredAccountEntity) private readonly accountRepo?: Repository<RegisteredAccountEntity>,
    @Optional() @InjectRepository(PlayerOnlineProfileEntity) private readonly profileRepo?: Repository<PlayerOnlineProfileEntity>,
    @Optional() @InjectRepository(MultiplayerRoomEntity) private readonly roomRepo?: Repository<MultiplayerRoomEntity>,
    @Optional() @InjectRepository(SessionTokenEntity) private readonly sessionRepo?: Repository<SessionTokenEntity>,
    @Optional() @InjectRepository(MultiplayerRoomMemberEntity) private readonly memberRepo?: Repository<MultiplayerRoomMemberEntity>,
    @Optional() private readonly redis?: RedisCacheService,
  ) {
    this.seedDefaultRooms();
  }

  private get useDb(): boolean {
    const ready = Boolean(
      this.dataSource &&
      this.dataSource.isInitialized &&
      this.accountRepo &&
      this.profileRepo &&
      this.roomRepo &&
      this.sessionRepo,
    );
    if (!ready && isPostgresRequired()) {
      throw new InternalServerErrorException('USE_POSTGRES=true but MultiplayerSessionService repositories are uninitialized.');
    }
    return ready;
  }

  async onModuleInit(): Promise<void> {
    if (!this.useDb) return;
    await this.hydrateFromDatabase();
  }

  async hydrateFromDatabase(): Promise<void> {
    if (!this.useDb || !this.accountRepo || !this.profileRepo || !this.roomRepo || !this.sessionRepo) return;

    // Seed persistent civic rooms idempotently
    for (const r of this.rooms.values()) {
      if (r.isSystemPersistent) {
        await this.roomRepo
          .createQueryBuilder()
          .insert()
          .into(MultiplayerRoomEntity)
          .values({
            roomId: r.roomId,
            roomName: r.roomName,
            hostPlayerId: r.hostPlayerId,
            hostDisplayName: r.hostDisplayName,
            privacy: r.privacy,
            joinCodeHash: r.joinCodeHash,
            maxPlayers: r.maxPlayers,
            region: r.region,
            gameMode: r.gameMode,
            providerKind: r.providerKind,
            state: r.state,
            isSystemPersistent: true,
            createdUtc: r.createdUtc,
          })
          .orIgnore()
          .execute();
      }
    }

    const [accounts, profs, dbRooms, dbSessions, dbMembers] = await Promise.all([
      this.accountRepo.find(),
      this.profileRepo.find(),
      this.roomRepo.find(),
      this.sessionRepo.find({ where: { revoked: false } }),
      this.memberRepo ? this.memberRepo.find() : Promise.resolve([]),
    ]);

    for (const a of accounts) {
      this.accountsByEmail.set(a.emailNormalized, a);
      this.accountsByPlayerId.set(a.playerId, a);
    }
    for (const p of profs) {
      this.profiles.set(p.playerId, {
        playerId: p.playerId,
        username: p.username,
        displayName: p.displayName,
        companyName: p.companyName,
        primaryProfession: p.primaryProfession,
        bio: p.bio,
        level: p.level,
        xp: p.xp,
        presenceState: (p.presenceState as PresenceStatus) || 'Offline',
        activeRoomId: p.activeRoomId,
        lastHeartbeatUtc: p.lastHeartbeatUtc,
        isPublicProfile: p.isPublicProfile,
      });
    }
    for (const rm of dbRooms) {
      if (rm.state === 'Closing') continue;
      if (!this.rooms.has(rm.roomId)) {
        this.rooms.set(rm.roomId, {
          roomId: rm.roomId,
          roomName: rm.roomName,
          hostPlayerId: rm.hostPlayerId,
          hostDisplayName: rm.hostDisplayName,
          privacy: rm.privacy,
          joinCodeHash: rm.joinCodeHash,
          maxPlayers: rm.maxPlayers,
          region: rm.region,
          gameMode: rm.gameMode,
          providerKind: rm.providerKind,
          state: rm.state,
          isSystemPersistent: rm.isSystemPersistent,
          createdUtc: rm.createdUtc,
          members: new Map(),
        });
      }
    }
    const nowMs = Date.now();
    for (const mb of dbMembers) {
      const rm = this.rooms.get(mb.roomId);
      const prof = this.profiles.get(mb.playerId);
      if (rm && prof && nowMs - Number(mb.lastHeartbeatMs || 0) < this.reconnectGraceMs * 4) {
        rm.members.set(mb.playerId, {
          playerId: mb.playerId,
          username: prof.username,
          displayName: mb.displayName || prof.displayName,
          profession: prof.primaryProfession,
          role: mb.role || 'Builder',
          level: prof.level,
          isHost: rm.hostPlayerId === mb.playerId,
          connectionState: 'Reconnecting',
          pingMs: 35,
          joinedUtc: new Date(Number(mb.lastHeartbeatMs || nowMs)).toISOString(),
          lastHeartbeatUtc: new Date(Number(mb.lastHeartbeatMs || nowMs)).toISOString(),
          x: mb.x,
          y: mb.y,
          z: mb.z,
          rotY: 0,
          vx: 0,
          vy: 0,
          vz: 0,
          speed: 0,
          grounded: true,
          animState: 'Idle',
          seqTick: 0,
          lastSyncAtMs: nowMs,
        });
      }
    }
    for (const s of dbSessions) {
      const exp = Number(s.expiresAtMs);
      if (!s.revoked && exp > nowMs) {
        this.sessions.set(s.sessionId, {
          sessionId: s.sessionId,
          playerId: s.playerId,
          issuedUtc: s.issuedUtc,
          expiresAtMs: exp,
          revoked: s.revoked,
        });
      }
    }
    this.logger.log(`Hydrated ${accounts.length} accounts, ${profs.length} profiles, ${dbRooms.length} rooms, ${dbMembers.length} room members, ${this.sessions.size} active sessions from PostgreSQL.`);
  }

  private async persistAccount(account: RegisteredAccountRecord): Promise<void> {
    if (!this.useDb || !this.accountRepo) return;
    await this.accountRepo.upsert(account, ['playerId']);
  }

  private async persistProfile(prof: PlayerOnlineProfileRecord): Promise<void> {
    if (!this.useDb || !this.profileRepo) return;
    await this.profileRepo.upsert({
      playerId: prof.playerId,
      username: prof.username,
      displayName: prof.displayName,
      companyName: prof.companyName,
      primaryProfession: prof.primaryProfession,
      bio: prof.bio,
      level: prof.level,
      xp: prof.xp,
      presenceState: prof.presenceState,
      activeRoomId: prof.activeRoomId,
      lastHeartbeatUtc: prof.lastHeartbeatUtc,
      isPublicProfile: prof.isPublicProfile,
    }, ['playerId']);
  }

  private async persistSession(session: SessionTokenRecord): Promise<void> {
    if (!this.useDb || !this.sessionRepo) return;
    await this.sessionRepo.upsert(session, ['sessionId']);
  }

  private async persistRoom(room: MultiplayerRoomRecord): Promise<void> {
    if (!this.useDb || !this.roomRepo) return;
    await this.roomRepo.upsert({
      roomId: room.roomId,
      roomName: room.roomName,
      hostPlayerId: room.hostPlayerId,
      hostDisplayName: room.hostDisplayName,
      privacy: room.privacy,
      joinCodeHash: room.joinCodeHash,
      maxPlayers: room.maxPlayers,
      region: room.region,
      gameMode: room.gameMode,
      providerKind: room.providerKind,
      state: room.state,
      isSystemPersistent: room.isSystemPersistent,
      createdUtc: room.createdUtc,
    }, ['roomId']);
  }

  private async deleteRoomFromDb(roomId: string): Promise<void> {
    if (!this.useDb || !this.roomRepo) return;
    await this.roomRepo.delete({ roomId });
  }

  async flushRegistrationAndSession(playerId: string, sessionId: string): Promise<void> {
    const acc = this.accountsByPlayerId.get(playerId);
    const prof = this.profiles.get(playerId);
    const sess = this.sessions.get(sessionId);
    if (acc) await this.persistAccount(acc);
    if (prof) await this.persistProfile(prof);
    if (sess) await this.persistSession(sess);
  }

  async flushProfile(playerId: string): Promise<void> {
    const prof = this.profiles.get(playerId);
    if (prof) await this.persistProfile(prof);
  }

  async flushSession(sessionId: string): Promise<void> {
    const sess = this.sessions.get(sessionId);
    if (sess) await this.persistSession(sess);
  }

  async flushRoom(roomId: string): Promise<void> {
    const r = this.rooms.get(roomId);
    if (r) await this.persistRoom(r);
    else await this.deleteRoomFromDb(roomId);
  }

  listAllProfiles(): PlayerOnlineProfileRecord[] {
    return Array.from(this.profiles.values());
  }

  hasProfile(playerId: string): boolean {
    return this.profiles.has(playerId);
  }

  private seedDefaultRooms(): void {
    const now = new Date().toISOString();
    this.rooms.set('CivilCity-Global-01', {
      roomId: 'CivilCity-Global-01',
      roomName: 'CivilCity Public District #1',
      hostPlayerId: 'system-city-host',
      hostDisplayName: 'CivilEmpire Relay',
      privacy: 'Public',
      joinCodeHash: null,
      maxPlayers: 16,
      region: 'global',
      gameMode: 'Multiplayer',
      providerKind: 'NestBackend',
      state: 'Active',
      isSystemPersistent: true,
      createdUtc: now,
      members: new Map(),
    });

    this.rooms.set('BuildCoop-Plaza-02', {
      roomId: 'BuildCoop-Plaza-02',
      roomName: 'Metro Co-op Builders Hub',
      hostPlayerId: 'system-city-host',
      hostDisplayName: 'Metro Authority',
      privacy: 'Public',
      joinCodeHash: null,
      maxPlayers: 8,
      region: 'asia-south',
      gameMode: 'Multiplayer',
      providerKind: 'NestBackend',
      state: 'Lobby',
      isSystemPersistent: true,
      createdUtc: now,
      members: new Map(),
    });
  }

  registerAccount(
    emailRaw: string,
    passwordRaw: string,
    usernameRaw: string,
    professionRaw?: string,
    deferDbFlush = false,
  ): {
    account: RegisteredAccountRecord;
    profile: PlayerOnlineProfileRecord;
  } {
    const email = (emailRaw || '').trim().toLowerCase();
    if (!email || !email.includes('@') || email.length > 96) {
      throw new BadRequestException('Valid email address is required.');
    }
    if (!passwordRaw || passwordRaw.length < 6) {
      throw new BadRequestException('Password must be at least 6 characters.');
    }
    if (this.accountsByEmail.has(email)) {
      throw new ConflictException('Account with this email already exists.');
    }

    const cleanUsername = this.sanitizeName(usernameRaw || email.split('@')[0], 'Builder');
    const playerId = `reg_${crypto.createHash('sha256').update(email).digest('hex').slice(0, 16)}`;
    const salt = crypto.randomBytes(16).toString('hex');
    const hash = crypto.scryptSync(passwordRaw, salt, 32).toString('hex');
    const now = new Date().toISOString();

    const account: RegisteredAccountRecord = {
      playerId,
      emailNormalized: email,
      username: cleanUsername,
      passwordSalt: salt,
      passwordHash: hash,
      createdUtc: now,
    };
    this.accountsByEmail.set(email, account);
    this.accountsByPlayerId.set(playerId, account);

    if (this.useDb && !deferDbFlush) {
      this.persistAccount(account).catch((e) => this.logger.error(`Account save failed: ${e instanceof Error ? e.message : e}`));
    }
    const profile = this.upsertProfile(playerId, cleanUsername, cleanUsername, professionRaw || 'CivilEngineer', undefined, deferDbFlush);
    return { account, profile };
  }

  async verifyCredentialsAsync(emailRaw: string, passwordRaw: string): Promise<RegisteredAccountRecord> {
    const email = (emailRaw || '').trim().toLowerCase();
    if (this.useDb && this.accountRepo && !this.accountsByEmail.has(email)) {
      const fromDb = await this.accountRepo.findOne({ where: { emailNormalized: email } });
      if (fromDb) {
        this.accountsByEmail.set(fromDb.emailNormalized, fromDb);
        this.accountsByPlayerId.set(fromDb.playerId, fromDb);
      }
    }
    return this.verifyCredentials(emailRaw, passwordRaw);
  }

  verifyCredentials(emailRaw: string, passwordRaw: string): RegisteredAccountRecord {
    const email = (emailRaw || '').trim().toLowerCase();
    const account = this.accountsByEmail.get(email);
    if (!account) {
      throw new UnauthorizedException('Invalid email or password.');
    }
    const candidateHash = crypto.scryptSync(passwordRaw || '', account.passwordSalt, 32).toString('hex');
    const a = Buffer.from(candidateHash, 'hex');
    const b = Buffer.from(account.passwordHash, 'hex');
    if (a.length !== b.length || !crypto.timingSafeEqual(a, b)) {
      throw new UnauthorizedException('Invalid email or password.');
    }
    return account;
  }

  createSessionRecord(playerId: string, deferDbFlush = false): SessionTokenRecord {
    const session: SessionTokenRecord = {
      sessionId: `sess_${crypto.randomBytes(12).toString('hex')}`,
      playerId,
      issuedUtc: new Date().toISOString(),
      expiresAtMs: Date.now() + 7 * 24 * 60 * 60 * 1000,
      revoked: false,
    };
    this.sessions.set(session.sessionId, session);
    if (this.useDb && !deferDbFlush) {
      this.persistSession(session).catch((e) => this.logger.error(`Session save failed: ${e instanceof Error ? e.message : e}`));
    }
    return session;
  }

  async isSessionValidAsync(sessionId?: string): Promise<boolean> {
    if (!sessionId) return false;
    if (this.redis && (await this.redis.isSessionRevoked(sessionId))) {
      const s = this.sessions.get(sessionId);
      if (s) s.revoked = true;
      return false;
    }
    if (this.useDb && this.sessionRepo) {
      const fromDb = await this.sessionRepo.findOne({ where: { sessionId } });
      if (!fromDb) return false;
      const rec: SessionTokenRecord = {
        sessionId: fromDb.sessionId,
        playerId: fromDb.playerId,
        issuedUtc: fromDb.issuedUtc,
        expiresAtMs: Number(fromDb.expiresAtMs),
        revoked: fromDb.revoked,
      };
      this.sessions.set(rec.sessionId, rec);
      if (rec.revoked || rec.expiresAtMs <= Date.now()) {
        await this.redis?.markSessionRevoked(sessionId);
        return false;
      }
      return true;
    }
    const cached = this.sessions.get(sessionId);
    return Boolean(cached && !cached.revoked && cached.expiresAtMs > Date.now());
  }

  isSessionValid(sessionId?: string): boolean {
    if (!sessionId) return false;
    const s = this.sessions.get(sessionId);
    return Boolean(s && !s.revoked && s.expiresAtMs > Date.now());
  }

  revokeSession(sessionId: string, playerId: string): void {
    const s = this.sessions.get(sessionId);
    if (s && s.playerId === playerId) {
      s.revoked = true;
      if (this.useDb) this.persistSession(s).catch(() => undefined);
    }
    if (this.redis) this.redis.markSessionRevoked(sessionId).catch(() => undefined);
    const prof = this.profiles.get(playerId);
    if (prof) {
      if (prof.activeRoomId) {
        this.leaveRoom(prof.activeRoomId, playerId);
      }
      prof.presenceState = 'Offline';
      prof.lastHeartbeatUtc = new Date().toISOString();
      if (this.useDb) this.persistProfile(prof).catch(() => undefined);
    }
  }

  async revokeAllSessionsForPlayer(playerId: string): Promise<void> {
    for (const s of this.sessions.values()) {
      if (s.playerId === playerId && !s.revoked) {
        s.revoked = true;
        await this.redis?.markSessionRevoked(s.sessionId);
      }
    }
    if (this.useDb && this.sessionRepo) {
      const dbRows = await this.sessionRepo.find({ where: { playerId, revoked: false } });
      for (const r of dbRows) {
        r.revoked = true;
        await this.sessionRepo.save(r);
        await this.redis?.markSessionRevoked(r.sessionId);
      }
    }
    const prof = this.profiles.get(playerId);
    if (prof?.activeRoomId) {
      this.leaveRoom(prof.activeRoomId, playerId);
    }
  }

  upsertProfile(
    playerId: string,
    username: string,
    displayName?: string,
    profession?: string,
    xp?: number,
    deferDbFlush = false,
  ): PlayerOnlineProfileRecord {
    const now = new Date().toISOString();
    let prof = this.profiles.get(playerId);
    if (!prof) {
      prof = {
        playerId,
        username: this.sanitizeName(username, 'CivilBuilder'),
        displayName: this.sanitizeName(displayName || username, 'CivilBuilder'),
        companyName: `${this.sanitizeName(username, 'Civil')} Builders`,
        primaryProfession: profession || 'CivilEngineer',
        bio: 'Civil Empire contractor & builder.',
        level: this.computeLevel(xp ?? 0),
        xp: xp ?? 0,
        presenceState: 'Online',
        activeRoomId: null,
        lastHeartbeatUtc: now,
        isPublicProfile: true,
      };
      this.profiles.set(playerId, prof);
    } else {
      if (username) prof.username = this.sanitizeName(username, prof.username);
      if (displayName) prof.displayName = this.sanitizeName(displayName, prof.displayName);
      if (profession) prof.primaryProfession = profession;
      if (typeof xp === 'number' && Number.isFinite(xp)) {
        prof.xp = Math.max(0, Math.floor(xp));
        prof.level = this.computeLevel(prof.xp);
      }
      if (prof.presenceState === 'Offline') prof.presenceState = 'Online';
      prof.lastHeartbeatUtc = now;
    }
    if (this.useDb && !deferDbFlush) {
      this.persistProfile(prof).catch(() => undefined);
    }
    return prof;
  }

  updateProfile(
    playerId: string,
    patch: {
      displayName?: string;
      companyName?: string;
      primaryProfession?: string;
      bio?: string;
      isPublicProfile?: boolean;
    },
  ): PlayerOnlineProfileRecord {
    const prof = this.profiles.get(playerId) ?? this.upsertProfile(playerId, playerId);
    if (patch.displayName) prof.displayName = this.sanitizeName(patch.displayName, prof.displayName);
    if (patch.companyName) prof.companyName = this.sanitizeName(patch.companyName, prof.companyName);
    if (patch.primaryProfession) prof.primaryProfession = String(patch.primaryProfession).slice(0, 32);
    if (typeof patch.bio === 'string') prof.bio = patch.bio.trim().slice(0, 180);
    if (typeof patch.isPublicProfile === 'boolean') prof.isPublicProfile = patch.isPublicProfile;
    prof.lastHeartbeatUtc = new Date().toISOString();
    if (this.useDb) this.persistProfile(prof).catch(() => undefined);
    return prof;
  }

  getOwnProfile(playerId: string): PlayerOnlineProfileRecord {
    return this.profiles.get(playerId) ?? this.upsertProfile(playerId, playerId);
  }

  getPublicProfile(targetPlayerId: string): Partial<PlayerOnlineProfileRecord> {
    const prof = this.profiles.get(targetPlayerId);
    if (!prof) throw new NotFoundException('Player profile not found.');
    if (!prof.isPublicProfile) {
      return {
        playerId: prof.playerId,
        displayName: prof.displayName,
        presenceState: prof.presenceState,
        isPublicProfile: false,
      };
    }
    return {
      playerId: prof.playerId,
      username: prof.username,
      displayName: prof.displayName,
      companyName: prof.companyName,
      primaryProfession: prof.primaryProfession,
      bio: prof.bio,
      level: prof.level,
      presenceState: prof.presenceState,
      activeRoomId: prof.activeRoomId,
      isPublicProfile: true,
    };
  }

  listSessions(query?: { search?: string; includePrivate?: boolean; region?: string }): PublicRoomSummary[] {
    this.pruneExpiredMembers();
    const q = (query?.search || '').trim().toLowerCase();
    const includePrivate = Boolean(query?.includePrivate);
    const region = (query?.region || '').trim().toLowerCase();
    const out: PublicRoomSummary[] = [];

    for (const r of this.rooms.values()) {
      if (r.state === 'Closing') continue;
      if (r.privacy === 'Private' && !includePrivate) continue;
      if (region && r.region.toLowerCase() !== region) continue;
      if (q && !r.roomName.toLowerCase().includes(q) && !r.roomId.toLowerCase().includes(q)) continue;
      out.push(this.toRoomSummary(r));
    }
    return out;
  }

  createRoom(
    hostPlayerId: string,
    body: {
      roomName: string;
      isPrivate?: boolean;
      joinCode?: string;
      maxPlayers?: number;
      region?: string;
      gameMode?: string;
      providerKind?: string;
    },
  ): PublicRoomSummary {
    const cleanName = (body.roomName || '').trim().slice(0, 48);
    if (cleanName.length < 3) {
      throw new BadRequestException('Room name must be at least 3 characters.');
    }

    const isPrivate = Boolean(body.isPrivate);
    const joinCode = (body.joinCode || '').trim();
    if (isPrivate && joinCode.length < 4) {
      throw new BadRequestException('Private rooms require a join code of at least 4 characters.');
    }

    const maxPlayersRaw = Number(body.maxPlayers ?? 8);
    const maxPlayers = Number.isFinite(maxPlayersRaw) ? Math.min(32, Math.max(2, Math.floor(maxPlayersRaw))) : 8;
    const prof = this.getOwnProfile(hostPlayerId);

    const roomId = `ROOM-${crypto.randomBytes(4).toString('hex').toUpperCase()}`;
    const room: MultiplayerRoomRecord = {
      roomId,
      roomName: cleanName,
      hostPlayerId,
      hostDisplayName: prof.displayName,
      privacy: isPrivate ? 'Private' : 'Public',
      joinCodeHash: isPrivate ? this.hashJoinCode(joinCode) : null,
      maxPlayers,
      region: (body.region || 'global').slice(0, 24),
      gameMode: (body.gameMode || 'Multiplayer').slice(0, 24),
      providerKind: (body.providerKind || 'NestBackend').slice(0, 32),
      state: 'Lobby',
      isSystemPersistent: false,
      createdUtc: new Date().toISOString(),
      members: new Map(),
    };
    this.rooms.set(roomId, room);
    const summary = this.joinRoom(roomId, hostPlayerId, joinCode);
    if (this.useDb) this.persistRoom(room).catch(() => undefined);
    return summary;
  }

  joinRoom(roomId: string, playerId: string, joinCode?: string): PublicRoomSummary {
    this.pruneExpiredMembers();
    const room = this.rooms.get(roomId);
    if (!room || room.state === 'Closing') {
      throw new NotFoundException(`Multiplayer room '${roomId}' not found.`);
    }

    const existingMember = room.members.get(playerId);
    if (!existingMember) {
      if (room.privacy === 'Private') {
        const providedHash = this.hashJoinCode((joinCode || '').trim());
        if (!joinCode || providedHash !== room.joinCodeHash) {
          throw new ForbiddenException('Invalid private room join code.');
        }
      }
      if (room.members.size >= room.maxPlayers) {
        throw new ConflictException(`Room '${room.roomName}' is full (${room.maxPlayers}/${room.maxPlayers}).`);
      }
    }

    const prof = this.getOwnProfile(playerId);
    if (prof.activeRoomId && prof.activeRoomId !== roomId) {
      this.leaveRoom(prof.activeRoomId, playerId);
    }

    const now = new Date().toISOString();
    const spawnSlot = room.members.size;
    const spawnAngle = (spawnSlot % 8) * (Math.PI / 4);
    const spawnRadius = existingMember ? 0 : 2.5 + (spawnSlot % 4) * 1.4;
    const spawnX = existingMember ? existingMember.x : Number((Math.cos(spawnAngle) * spawnRadius).toFixed(2));
    const spawnZ = existingMember ? existingMember.z : Number((-2 + Math.sin(spawnAngle) * spawnRadius).toFixed(2));

    room.members.set(playerId, {
      playerId,
      username: prof.username,
      displayName: prof.displayName,
      profession: prof.primaryProfession,
      role: 'OwnerEngineer',
      level: prof.level,
      isHost: room.hostPlayerId === playerId,
      connectionState: 'Connected',
      pingMs: existingMember ? existingMember.pingMs : 35,
      joinedUtc: existingMember ? existingMember.joinedUtc : now,
      lastHeartbeatUtc: now,
      x: spawnX,
      y: existingMember ? existingMember.y : 0.25,
      z: spawnZ,
      rotY: existingMember ? existingMember.rotY : 0,
      vx: 0,
      vy: 0,
      vz: 0,
      speed: 0,
      grounded: true,
      animState: 'Idle',
      seqTick: existingMember ? existingMember.seqTick : 0,
      lastSyncAtMs: Date.now(),
    });
    room.state = 'Active';

    prof.activeRoomId = roomId;
    prof.presenceState = 'InSession';
    prof.lastHeartbeatUtc = now;
    if (this.useDb && this.memberRepo) {
      this.persistRoomMember(roomId, room.members.get(playerId)!).catch(() => undefined);
    }
    this.redis?.setPresence(playerId, { presenceState: 'InSession', activeRoomId: roomId, updatedUtc: now }).catch(() => undefined);
    return this.toRoomSummary(room);
  }

  canInspectRoom(roomId: string, requesterId: string): boolean {
    const room = this.rooms.get(roomId);
    if (!room) return false;
    if (room.privacy === 'Public') return true;
    return room.hostPlayerId === requesterId || room.members.has(requesterId);
  }

  reconnectPlayer(playerId: string, roomId?: string): {
    profile: PlayerOnlineProfileRecord;
    rejoinedRoom: PublicRoomSummary | null;
    presence: SessionMemberPresence[];
  } {
    this.pruneExpiredMembers();
    const prof = this.getOwnProfile(playerId);
    const targetRoomId = roomId || prof.activeRoomId;
    let rejoined: PublicRoomSummary | null = null;
    let presence: SessionMemberPresence[] = [];

    if (targetRoomId && this.rooms.has(targetRoomId)) {
      const room = this.rooms.get(targetRoomId)!;
      const member = room.members.get(playerId);
      if (member || room.privacy === 'Public') {
        const now = new Date().toISOString();
        if (member) {
          member.connectionState = 'Connected';
          member.lastHeartbeatUtc = now;
          prof.activeRoomId = targetRoomId;
          prof.presenceState = 'InSession';
          rejoined = this.toRoomSummary(room);
        } else if (room.members.size < room.maxPlayers) {
          rejoined = this.joinRoom(targetRoomId, playerId);
        }
        presence = this.getRoomPresence(targetRoomId);
      }
    } else {
      prof.activeRoomId = null;
      prof.presenceState = 'Online';
    }
    return { profile: prof, rejoinedRoom: rejoined, presence };
  }

  markDisconnected(playerId: string, roomId?: string): void {
    const prof = this.profiles.get(playerId);
    const targetRoom = roomId || prof?.activeRoomId;
    if (targetRoom && this.rooms.has(targetRoom)) {
      const member = this.rooms.get(targetRoom)!.members.get(playerId);
      if (member) {
        member.connectionState = 'Reconnecting';
        member.lastHeartbeatUtc = new Date().toISOString();
      }
    }
    if (prof) {
      prof.presenceState = 'Reconnecting';
      prof.lastHeartbeatUtc = new Date().toISOString();
    }
  }

  leaveRoom(roomId: string, playerId: string): { left: boolean; roomClosed: boolean } {
    const room = this.rooms.get(roomId);
    const prof = this.profiles.get(playerId);
    if (prof && prof.activeRoomId === roomId) {
      prof.activeRoomId = null;
      prof.presenceState = 'Online';
    }
    if (!room) return { left: false, roomClosed: false };

    const removed = room.members.delete(playerId);
    let roomClosed = false;
    if (room.members.size === 0 && !room.isSystemPersistent) {
      room.state = 'Closing';
      this.rooms.delete(roomId);
      roomClosed = true;
      if (this.useDb) this.deleteRoomFromDb(roomId).catch(() => undefined);
    } else if (room.hostPlayerId === playerId && room.members.size > 0) {
      const nextHost = room.members.values().next().value as SessionMemberPresence;
      room.hostPlayerId = nextHost.playerId;
      room.hostDisplayName = nextHost.displayName;
      nextHost.isHost = true;
      if (this.useDb) this.persistRoom(room).catch(() => undefined);
    }
    if (this.useDb && this.memberRepo) {
      this.memberRepo.delete({ roomId, playerId }).catch(() => undefined);
    }
    if (this.useDb && prof) this.persistProfile(prof).catch(() => undefined);
    return { left: removed, roomClosed };
  }

  private async persistRoomMember(roomId: string, member: SessionMemberPresence): Promise<void> {
    if (!this.useDb || !this.memberRepo) return;
    await this.memberRepo.upsert(
      {
        id: `${roomId}:${member.playerId}`,
        roomId,
        playerId: member.playerId,
        displayName: member.displayName.slice(0, 64),
        role: member.role.slice(0, 32),
        connectionState: member.connectionState.slice(0, 24),
        x: member.x,
        y: member.y,
        z: member.z,
        lastHeartbeatMs: member.lastSyncAtMs || Date.now(),
      },
      ['id'],
    );
  }

  heartbeat(roomId: string, playerId: string, pingMs?: number): SessionMemberPresence[] {
    this.pruneExpiredMembers();
    const room = this.rooms.get(roomId);
    if (!room) throw new NotFoundException('Room no longer exists.');
    const member = room.members.get(playerId);
    if (!member) throw new ForbiddenException('Player is not an active member of this room.');

    const now = new Date().toISOString();
    member.connectionState = 'Connected';
    member.lastHeartbeatUtc = now;
    if (typeof pingMs === 'number' && Number.isFinite(pingMs)) {
      member.pingMs = Math.max(1, Math.min(2000, Math.round(pingMs)));
    }
    const prof = this.profiles.get(playerId);
    if (prof) {
      prof.presenceState = 'InSession';
      prof.lastHeartbeatUtc = now;
    }
    return this.getRoomPresence(roomId);
  }

  getRoomPresence(roomId: string): SessionMemberPresence[] {
    this.pruneExpiredMembers();
    const room = this.rooms.get(roomId);
    if (!room) throw new NotFoundException('Room not found.');
    return Array.from(room.members.values());
  }

  isPlayerInRoom(roomId: string, playerId: string): boolean {
    const room = this.rooms.get(roomId);
    return Boolean(room && room.members.has(playerId));
  }

  getMemberInRoom(roomId: string, playerId: string): SessionMemberPresence | null {
    const room = this.rooms.get(roomId);
    return room?.members.get(playerId) ?? null;
  }

  updateMemberTransform(
    roomId: string,
    authenticatedPlayerId: string,
    payload: {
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
  ): { accepted: boolean; reason?: string; anomaly?: boolean; state?: SessionMemberPresence } {
    const room = this.rooms.get(roomId);
    if (!room) return { accepted: false, reason: 'Room not found' };
    const member = room.members.get(authenticatedPlayerId);
    if (!member) return { accepted: false, reason: 'Not a room member' };

    const nowMs = Date.now();
    // Rate limit bursts (> ~28 Hz) cleanly
    if (nowMs - member.lastSyncAtMs < 35) {
      return { accepted: false, reason: 'Rate limit exceeded' };
    }

    const seq = Number(payload?.seqTick ?? member.seqTick + 1);
    if (Number.isFinite(seq) && seq < member.seqTick) {
      return { accepted: false, reason: 'Stale sequence tick' };
    }

    const x = this.clampFinite(payload?.x, -160, 160, member.x);
    const y = this.clampFinite(payload?.y, -5, 75, member.y);
    const z = this.clampFinite(payload?.z, -160, 160, member.z);
    const rotY = this.clampFinite(payload?.rotY, -360, 360, member.rotY);

    // Server-authoritative teleport & speed validation regardless of idle gap
    const dtSec = Math.max(0.05, (nowMs - member.lastSyncAtMs) / 1000);
    const effectiveDt = Math.min(dtSec, 2.5);
    const dx = x - member.x;
    const dy = Math.abs(y - member.y);
    const dz = z - member.z;
    const horizDist = Math.hypot(dx, dz);
    if (horizDist > Math.max(18, 22 * effectiveDt)) {
      return { accepted: false, reason: 'Teleport or speed anomaly rejected', anomaly: true };
    }
    if (dy > Math.max(14, 18 * effectiveDt)) {
      return { accepted: false, reason: 'Vertical teleport anomaly rejected', anomaly: true };
    }

    member.x = Number(x.toFixed(2));
    member.y = Number(y.toFixed(2));
    member.z = Number(z.toFixed(2));
    member.rotY = Number(rotY.toFixed(1));
    member.vx = Number(this.clampFinite(payload?.vx, -20, 20, 0).toFixed(2));
    member.vy = Number(this.clampFinite(payload?.vy, -40, 40, 0).toFixed(2));
    member.vz = Number(this.clampFinite(payload?.vz, -20, 20, 0).toFixed(2));
    member.speed = Number(this.clampFinite(payload?.speed, 0, 20, 0).toFixed(2));
    member.grounded = payload?.grounded !== false;
    member.animState = String(payload?.animState || 'Idle').slice(0, 16);
    // Keep server-derived room role; never let client escalate own role via transform sync
    member.role = member.role || 'OwnerEngineer';
    member.seqTick = Number.isFinite(seq) ? Math.floor(seq) : member.seqTick + 1;
    member.connectionState = 'Connected';
    member.lastSyncAtMs = nowMs;
    member.lastHeartbeatUtc = new Date(nowMs).toISOString();

    return { accepted: true, state: member };
  }

  private clampFinite(val: unknown, min: number, max: number, fallback: number): number {
    const n = Number(val);
    if (!Number.isFinite(n)) return fallback;
    return Math.min(max, Math.max(min, n));
  }

  private pruneExpiredMembers(): void {
    const cutoff = Date.now() - this.reconnectGraceMs;
    for (const room of this.rooms.values()) {
      for (const [pid, member] of room.members.entries()) {
        if (member.connectionState === 'Reconnecting' && Date.parse(member.lastHeartbeatUtc) < cutoff) {
          this.leaveRoom(room.roomId, pid);
        }
      }
    }
  }

  private toRoomSummary(r: MultiplayerRoomRecord): PublicRoomSummary {
    return {
      roomId: r.roomId,
      roomName: r.roomName,
      hostPlayerId: r.hostPlayerId,
      hostDisplayName: r.hostDisplayName,
      isPrivate: r.privacy === 'Private',
      memberCount: r.members.size,
      maxPlayers: r.maxPlayers,
      region: r.region,
      gameMode: r.gameMode,
      providerKind: r.providerKind,
      state: r.state,
      isFull: r.members.size >= r.maxPlayers,
    };
  }

  private hashJoinCode(code: string): string {
    return crypto.createHash('sha256').update(`ce-room:${code}`).digest('hex');
  }

  private sanitizeName(raw: string, fallback: string): string {
    const cleaned = (raw || '').replace(/[^\w\s-]/g, '').trim().slice(0, 32);
    return cleaned.length >= 2 ? cleaned : fallback;
  }

  private computeLevel(xp: number): number {
    return Math.max(1, Math.floor(Math.max(0, xp) / 100) + 1);
  }
}
