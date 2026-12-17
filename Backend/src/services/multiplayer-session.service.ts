import {
  BadRequestException,
  ConflictException,
  ForbiddenException,
  Injectable,
  NotFoundException,
  UnauthorizedException,
} from '@nestjs/common';
import * as crypto from 'crypto';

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
export class MultiplayerSessionService {
  private readonly accountsByEmail = new Map<string, RegisteredAccountRecord>();
  private readonly accountsByPlayerId = new Map<string, RegisteredAccountRecord>();
  private readonly profiles = new Map<string, PlayerOnlineProfileRecord>();
  private readonly rooms = new Map<string, MultiplayerRoomRecord>();
  private readonly sessions = new Map<string, SessionTokenRecord>();

  private readonly reconnectGraceMs = 45_000;

  constructor() {
    this.seedDefaultRooms();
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

  registerAccount(emailRaw: string, passwordRaw: string, usernameRaw: string, professionRaw?: string): {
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

    const profile = this.upsertProfile(playerId, cleanUsername, cleanUsername, professionRaw || 'CivilEngineer');
    return { account, profile };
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

  createSessionRecord(playerId: string): SessionTokenRecord {
    const session: SessionTokenRecord = {
      sessionId: `sess_${crypto.randomBytes(12).toString('hex')}`,
      playerId,
      issuedUtc: new Date().toISOString(),
      expiresAtMs: Date.now() + 7 * 24 * 60 * 60 * 1000,
      revoked: false,
    };
    this.sessions.set(session.sessionId, session);
    return session;
  }

  isSessionValid(sessionId?: string): boolean {
    if (!sessionId) return true; // Backwards compatible for legacy tokens without sessionId
    const s = this.sessions.get(sessionId);
    return Boolean(s && !s.revoked && s.expiresAtMs > Date.now());
  }

  revokeSession(sessionId: string, playerId: string): void {
    const s = this.sessions.get(sessionId);
    if (s && s.playerId === playerId) {
      s.revoked = true;
    }
    const prof = this.profiles.get(playerId);
    if (prof) {
      if (prof.activeRoomId) {
        this.leaveRoom(prof.activeRoomId, playerId);
      }
      prof.presenceState = 'Offline';
      prof.lastHeartbeatUtc = new Date().toISOString();
    }
  }

  upsertProfile(
    playerId: string,
    username: string,
    displayName?: string,
    profession?: string,
    xp?: number,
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
    return this.joinRoom(roomId, hostPlayerId, joinCode);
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
    return this.toRoomSummary(room);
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
    } else if (room.hostPlayerId === playerId && room.members.size > 0) {
      const nextHost = room.members.values().next().value as SessionMemberPresence;
      room.hostPlayerId = nextHost.playerId;
      room.hostDisplayName = nextHost.displayName;
      nextHost.isHost = true;
    }
    return { left: removed, roomClosed };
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
  ): { accepted: boolean; reason?: string; state?: SessionMemberPresence } {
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

    // Prevent impossible horizontal speed teleports over short windows
    const dtSec = Math.max(0.05, (nowMs - member.lastSyncAtMs) / 1000);
    const dx = x - member.x;
    const dz = z - member.z;
    const horizDist = Math.hypot(dx, dz);
    if (dtSec < 2.0 && horizDist > Math.max(18, 22 * dtSec)) {
      return { accepted: false, reason: 'Movement speed spike rejected' };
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
    member.role = String(payload?.role || member.role || 'OwnerEngineer').slice(0, 24);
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
