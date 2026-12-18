import {
  BadRequestException,
  ConflictException,
  ForbiddenException,
  HttpException,
  HttpStatus,
  Injectable,
  InternalServerErrorException,
  NotFoundException,
  Optional,
} from '@nestjs/common';
import { InjectRepository } from '@nestjs/typeorm';
import * as crypto from 'crypto';
import { DataSource, Repository } from 'typeorm';
import { isPostgresRequired } from '../config/env.config';
import {
  ChatMessageEntity,
  ChatReadCursorEntity,
  ChatReportEntity,
  CompanyInvitationEntity,
  CompanyMembershipEntity,
  ConstructionCompanyEntity,
  FriendRequestEntity,
  FriendshipEntity,
  PlayerBlockEntity,
  PlayerNotificationEntity,
} from '../database/entities';
import { CoopConstructionService, CoopRole } from './coop-construction.service';
import { EconomyService } from './economy.service';
import { MultiplayerSessionService } from './multiplayer-session.service';

export type CompanyRole = 'Owner' | 'Director' | 'Manager' | 'Engineer' | 'Supervisor' | 'Worker';
export type ChatChannelType = 'Private' | 'Company' | 'CoopProject' | 'Session';
export type NotificationCategory = 'Friend' | 'Company' | 'Project' | 'Chat' | 'Labour' | 'Trading' | 'Construction';

const ROLE_RANK: Record<CompanyRole, number> = {
  Owner: 6,
  Director: 5,
  Manager: 4,
  Engineer: 3,
  Supervisor: 2,
  Worker: 1,
};

const VALID_ROLES: CompanyRole[] = ['Owner', 'Director', 'Manager', 'Engineer', 'Supervisor', 'Worker'];

@Injectable()
export class SocialCompanyService {
  // In-memory fallback stores used ONLY when USE_POSTGRES !== 'true' (unit tests)
  private readonly memRequests = new Map<string, FriendRequestEntity>();
  private readonly memFriendships = new Map<string, FriendshipEntity>();
  private readonly memBlocks = new Map<string, PlayerBlockEntity>();
  private readonly memCompanies = new Map<string, ConstructionCompanyEntity>();
  private readonly memMemberships = new Map<string, CompanyMembershipEntity>();
  private readonly memCompanyInvites = new Map<string, CompanyInvitationEntity>();
  private readonly memMessages: ChatMessageEntity[] = [];
  private readonly memReadCursors = new Map<string, ChatReadCursorEntity>();
  private readonly memReports: ChatReportEntity[] = [];
  private readonly memNotifications: PlayerNotificationEntity[] = [];

  private readonly chatRateBuckets = new Map<string, number[]>();

  constructor(
    private readonly economy: EconomyService,
    private readonly mpSessions: MultiplayerSessionService,
    private readonly coop: CoopConstructionService,
    @Optional() private readonly dataSource?: DataSource,
    @Optional() @InjectRepository(FriendRequestEntity) private readonly friendReqRepo?: Repository<FriendRequestEntity>,
    @Optional() @InjectRepository(FriendshipEntity) private readonly friendRepo?: Repository<FriendshipEntity>,
    @Optional() @InjectRepository(PlayerBlockEntity) private readonly blockRepo?: Repository<PlayerBlockEntity>,
    @Optional() @InjectRepository(ConstructionCompanyEntity) private readonly companyRepo?: Repository<ConstructionCompanyEntity>,
    @Optional() @InjectRepository(CompanyMembershipEntity) private readonly memberRepo?: Repository<CompanyMembershipEntity>,
    @Optional() @InjectRepository(CompanyInvitationEntity) private readonly inviteRepo?: Repository<CompanyInvitationEntity>,
    @Optional() @InjectRepository(ChatMessageEntity) private readonly chatRepo?: Repository<ChatMessageEntity>,
    @Optional() @InjectRepository(ChatReadCursorEntity) private readonly cursorRepo?: Repository<ChatReadCursorEntity>,
    @Optional() @InjectRepository(ChatReportEntity) private readonly reportRepo?: Repository<ChatReportEntity>,
    @Optional() @InjectRepository(PlayerNotificationEntity) private readonly notifRepo?: Repository<PlayerNotificationEntity>,
  ) {}

  private get useDb(): boolean {
    const ready = Boolean(
      this.dataSource &&
      this.dataSource.isInitialized &&
      this.friendReqRepo &&
      this.companyRepo &&
      this.chatRepo &&
      this.notifRepo,
    );
    if (!ready && isPostgresRequired()) {
      throw new InternalServerErrorException('USE_POSTGRES=true but SocialCompanyService PostgreSQL repositories are uninitialized.');
    }
    return ready;
  }

  private sortPair(a: string, b: string): [string, string] {
    return a < b ? [a, b] : [b, a];
  }

  private dmChannelId(a: string, b: string): string {
    const [p1, p2] = this.sortPair(a, b);
    return `dm:${p1}:${p2}`;
  }

  // ===== 1. NOTIFICATIONS =====

  async pushNotification(
    playerId: string,
    category: NotificationCategory,
    title: string,
    message: string,
    targetRoute = 'Notifications',
    referenceId?: string | null,
  ): Promise<PlayerNotificationEntity> {
    const entity: PlayerNotificationEntity = {
      notificationId: `NTF-${crypto.randomBytes(4).toString('hex').toUpperCase()}`,
      playerId,
      category,
      title: String(title || '').slice(0, 120),
      message: String(message || '').slice(0, 280),
      targetRoute: String(targetRoute || 'Notifications').slice(0, 64),
      referenceId: referenceId || null,
      isRead: false,
      createdAt: new Date(),
    };

    if (this.useDb && this.notifRepo) {
      return this.notifRepo.save(this.notifRepo.create(entity));
    }
    this.memNotifications.unshift(entity);
    if (this.memNotifications.length > 500) this.memNotifications.length = 500;
    return entity;
  }

  async listNotifications(playerId: string, limit = 50) {
    const take = Math.min(100, Math.max(1, Math.floor(Number(limit) || 50)));
    const all = this.useDb && this.notifRepo
      ? await this.notifRepo.find({ where: { playerId }, order: { createdAt: 'DESC' }, take })
      : this.memNotifications.filter((n) => n.playerId === playerId).slice(0, take);

    const unreadCount = this.useDb && this.notifRepo
      ? await this.notifRepo.count({ where: { playerId, isRead: false } })
      : this.memNotifications.filter((n) => n.playerId === playerId && !n.isRead).length;

    return { notifications: all, unreadCount };
  }

  async markNotificationRead(playerId: string, notificationId: string) {
    if (this.useDb && this.notifRepo) {
      const n = await this.notifRepo.findOne({ where: { notificationId, playerId } });
      if (!n) throw new NotFoundException('Notification not found.');
      n.isRead = true;
      await this.notifRepo.save(n);
      const unreadCount = await this.notifRepo.count({ where: { playerId, isRead: false } });
      return { notification: n, unreadCount };
    }
    const n = this.memNotifications.find((x) => x.notificationId === notificationId && x.playerId === playerId);
    if (!n) throw new NotFoundException('Notification not found.');
    n.isRead = true;
    const unreadCount = this.memNotifications.filter((x) => x.playerId === playerId && !x.isRead).length;
    return { notification: n, unreadCount };
  }

  async markAllNotificationsRead(playerId: string) {
    if (this.useDb && this.notifRepo) {
      await this.notifRepo.update({ playerId, isRead: false }, { isRead: true });
      return { unreadCount: 0 };
    }
    for (const n of this.memNotifications) {
      if (n.playerId === playerId) n.isRead = true;
    }
    return { unreadCount: 0 };
  }

  // ===== 2. FRIENDS & BLOCKING =====

  async isBlockedBetween(a: string, b: string): Promise<boolean> {
    if (a === b) return false;
    if (this.useDb && this.blockRepo) {
      const list = await this.blockRepo.find({
        where: [
          { blockerId: a, blockedId: b },
          { blockerId: b, blockedId: a },
        ],
      });
      return list.length > 0;
    }
    return this.memBlocks.has(`${a}:${b}`) || this.memBlocks.has(`${b}:${a}`);
  }

  async areFriends(a: string, b: string): Promise<boolean> {
    const [p1, p2] = this.sortPair(a, b);
    const id = `${p1}:${p2}`;
    if (this.useDb && this.friendRepo) {
      return Boolean(await this.friendRepo.findOne({ where: { id } }));
    }
    return this.memFriendships.has(id);
  }

  async searchPlayers(actorId: string, query: string) {
    const q = (query || '').trim().toLowerCase();
    const allProfiles = this.mpSessions.listAllProfiles();
    const out = [];

    for (const p of allProfiles) {
      if (p.playerId === actorId) continue;
      if (!p.isPublicProfile) continue; // protect private profiles
      if (q &&
        !p.username.toLowerCase().includes(q) &&
        !p.displayName.toLowerCase().includes(q) &&
        !p.playerId.toLowerCase().includes(q)) {
        continue;
      }

      const blocked = await this.isBlockedBetween(actorId, p.playerId);
      const isFriend = blocked ? false : await this.areFriends(actorId, p.playerId);
      out.push({
        playerId: p.playerId,
        username: p.username,
        displayName: p.displayName,
        companyName: p.companyName,
        primaryProfession: p.primaryProfession,
        level: p.level,
        presenceState: blocked ? 'Offline' : p.presenceState,
        activeRoomId: blocked ? null : p.activeRoomId,
        isFriend,
        isBlocked: blocked,
      });
    }
    return out.slice(0, 40);
  }

  async sendFriendRequest(requesterId: string, targetId: string) {
    const recipientId = (targetId || '').trim();
    if (!recipientId) throw new BadRequestException('Target playerId required.');
    if (requesterId === recipientId) throw new BadRequestException('Cannot send a friend request to yourself.');

    // Verify target player exists via DB or session profiles
    await this.economy.getPlayer(recipientId);
    if (await this.isBlockedBetween(requesterId, recipientId)) {
      throw new ForbiddenException('Friend request blocked between these players.');
    }
    if (await this.areFriends(requesterId, recipientId)) {
      throw new ConflictException('Players are already friends.');
    }

    const reqAll = this.useDb && this.friendReqRepo
      ? await this.friendReqRepo.find({ where: { status: 'Pending' } })
      : Array.from(this.memRequests.values()).filter((r) => r.status === 'Pending');

    const dup = reqAll.find((r) =>
      (r.requesterId === requesterId && r.recipientId === recipientId) ||
      (r.requesterId === recipientId && r.recipientId === requesterId),
    );
    if (dup) {
      throw new ConflictException('A pending friend request already exists between you and this player.');
    }

    const reqProf = this.mpSessions.getOwnProfile(requesterId);
    const recProf = this.mpSessions.getOwnProfile(recipientId);
    const reqEntity: FriendRequestEntity = {
      requestId: `FRQ-${crypto.randomBytes(4).toString('hex').toUpperCase()}`,
      requesterId,
      requesterName: reqProf.displayName || reqProf.username,
      recipientId,
      recipientName: recProf.displayName || recProf.username,
      status: 'Pending',
      createdAt: new Date(),
      updatedAt: new Date(),
    };

    const saved = this.useDb && this.friendReqRepo
      ? await this.friendReqRepo.save(this.friendReqRepo.create(reqEntity))
      : (this.memRequests.set(reqEntity.requestId, reqEntity), reqEntity);

    const notif = await this.pushNotification(
      recipientId,
      'Friend',
      'New Friend Request',
      `${reqEntity.requesterName} sent you a friend request.`,
      'Friends',
      saved.requestId,
    );

    return { request: saved, notification: notif };
  }

  async respondFriendRequest(actorId: string, requestId: string, accept: boolean) {
    const req = this.useDb && this.friendReqRepo
      ? await this.friendReqRepo.findOne({ where: { requestId } })
      : this.memRequests.get(requestId);
    if (!req) throw new NotFoundException('Friend request not found.');
    if (req.recipientId !== actorId) throw new ForbiddenException('Only the recipient can accept or reject this request.');
    if (req.status !== 'Pending') throw new ConflictException(`Friend request is already '${req.status}'.`);

    if (!accept) {
      req.status = 'Rejected';
      req.updatedAt = new Date();
      if (this.useDb && this.friendReqRepo) await this.friendReqRepo.save(req);
      return { request: req, notification: null };
    }

    if (await this.isBlockedBetween(req.requesterId, req.recipientId)) {
      throw new ForbiddenException('Cannot accept friend request while blocked.');
    }

    const [p1, p2] = this.sortPair(req.requesterId, req.recipientId);
    const friendship: FriendshipEntity = { id: `${p1}:${p2}`, playerOneId: p1, playerTwoId: p2, createdAt: new Date() };
    req.status = 'Accepted';
    req.updatedAt = new Date();

    if (this.useDb && this.dataSource?.isInitialized) {
      await this.dataSource.transaction(async (mgr) => {
        await mgr.save(FriendRequestEntity, req);
        await mgr.upsert(FriendshipEntity, friendship, ['id']);
      });
    } else {
      this.memFriendships.set(friendship.id, friendship);
    }

    const notif = await this.pushNotification(
      req.requesterId,
      'Friend',
      'Friend Request Accepted',
      `${req.recipientName} accepted your friend request.`,
      'Friends',
      req.requestId,
    );
    return { request: req, notification: notif };
  }

  async cancelFriendRequest(actorId: string, requestId: string) {
    const req = this.useDb && this.friendReqRepo
      ? await this.friendReqRepo.findOne({ where: { requestId } })
      : this.memRequests.get(requestId);
    if (!req) throw new NotFoundException('Friend request not found.');
    if (req.requesterId !== actorId) throw new ForbiddenException('Only the sender can cancel this friend request.');
    if (req.status !== 'Pending') throw new ConflictException('Only pending requests can be cancelled.');
    req.status = 'Cancelled';
    req.updatedAt = new Date();
    if (this.useDb && this.friendReqRepo) await this.friendReqRepo.save(req);
    return req;
  }

  async removeFriend(actorId: string, targetId: string) {
    const [p1, p2] = this.sortPair(actorId, targetId);
    const id = `${p1}:${p2}`;
    if (this.useDb && this.friendRepo) {
      await this.friendRepo.delete({ id });
    } else {
      this.memFriendships.delete(id);
    }
    return { removed: true, friendId: targetId };
  }

  async blockPlayer(actorId: string, targetId: string, reason = '') {
    if (actorId === targetId) throw new BadRequestException('Cannot block yourself.');
    const blockId = `${actorId}:${targetId}`;
    const block: PlayerBlockEntity = {
      id: blockId,
      blockerId: actorId,
      blockedId: targetId,
      reason: String(reason || '').trim().slice(0, 200),
      createdAt: new Date(),
    };

    if (this.useDb && this.blockRepo) {
      await this.blockRepo.upsert(block, ['id']);
    } else {
      this.memBlocks.set(blockId, block);
    }

    // Remove existing friendship & cancel pending requests automatically
    await this.removeFriend(actorId, targetId);
    const pending = this.useDb && this.friendReqRepo
      ? await this.friendReqRepo.find({ where: { status: 'Pending' } })
      : Array.from(this.memRequests.values()).filter((r) => r.status === 'Pending');
    for (const r of pending) {
      if ((r.requesterId === actorId && r.recipientId === targetId) || (r.requesterId === targetId && r.recipientId === actorId)) {
        r.status = 'Cancelled';
        r.updatedAt = new Date();
        if (this.useDb && this.friendReqRepo) await this.friendReqRepo.save(r);
      }
    }
    return block;
  }

  async unblockPlayer(actorId: string, targetId: string) {
    const blockId = `${actorId}:${targetId}`;
    if (this.useDb && this.blockRepo) {
      await this.blockRepo.delete({ id: blockId });
    } else {
      this.memBlocks.delete(blockId);
    }
    return { unblocked: true, playerId: targetId };
  }

  async getFriendsOverview(playerId: string) {
    const allFriends = this.useDb && this.friendRepo
      ? await this.friendRepo.find({ where: [{ playerOneId: playerId }, { playerTwoId: playerId }] })
      : Array.from(this.memFriendships.values()).filter((f) => f.playerOneId === playerId || f.playerTwoId === playerId);

    const friends = allFriends.map((f) => {
      const otherId = f.playerOneId === playerId ? f.playerTwoId : f.playerOneId;
      const prof = this.mpSessions.getOwnProfile(otherId);
      return {
        playerId: otherId,
        username: prof.username,
        displayName: prof.displayName,
        profession: prof.primaryProfession,
        level: prof.level,
        presenceState: prof.presenceState,
        activeRoomId: prof.activeRoomId,
      };
    });

    const reqs = this.useDb && this.friendReqRepo
      ? await this.friendReqRepo.find({ where: { status: 'Pending' } })
      : Array.from(this.memRequests.values()).filter((r) => r.status === 'Pending');

    const incomingRequests = reqs.filter((r) => r.recipientId === playerId);
    const outgoingRequests = reqs.filter((r) => r.requesterId === playerId);

    const blockedRows = this.useDb && this.blockRepo
      ? await this.blockRepo.find({ where: { blockerId: playerId } })
      : Array.from(this.memBlocks.values()).filter((b) => b.blockerId === playerId);
    const blocked = blockedRows.map((b) => {
      const prof = this.mpSessions.getOwnProfile(b.blockedId);
      return { playerId: b.blockedId, displayName: prof.displayName, reason: b.reason };
    });

    return { friends, incomingRequests, outgoingRequests, blocked };
  }

  // ===== 3. COMPANIES & ROLES =====

  private async getMembershipForPlayer(playerId: string): Promise<CompanyMembershipEntity | null> {
    if (this.useDb && this.memberRepo) {
      return this.memberRepo.findOne({ where: { playerId } });
    }
    for (const m of this.memMemberships.values()) {
      if (m.playerId === playerId) return m;
    }
    return null;
  }

  async isCompanyMember(companyId: string, playerId: string): Promise<boolean> {
    const m = await this.getMembershipForPlayer(playerId);
    return Boolean(m && m.companyId === companyId);
  }

  private async getCompanyById(companyId: string): Promise<ConstructionCompanyEntity> {
    const c = this.useDb && this.companyRepo
      ? await this.companyRepo.findOne({ where: { companyId } })
      : this.memCompanies.get(companyId);
    if (!c) throw new NotFoundException(`Company '${companyId}' not found.`);
    return c;
  }

  private async getCompanyMembers(companyId: string): Promise<CompanyMembershipEntity[]> {
    const list = this.useDb && this.memberRepo
      ? await this.memberRepo.find({ where: { companyId } })
      : Array.from(this.memMemberships.values()).filter((m) => m.companyId === companyId);
    return list.sort((a, b) => (ROLE_RANK[b.role] || 0) - (ROLE_RANK[a.role] || 0));
  }

  async createCompany(
    ownerId: string,
    dto: { name: string; logoCode?: string; description?: string; specialization?: string },
  ) {
    const existingMember = await this.getMembershipForPlayer(ownerId);
    if (existingMember) {
      throw new ConflictException('You already belong to a construction company. Leave or transfer ownership first.');
    }

    const name = String(dto.name || '').trim().slice(0, 96);
    if (name.length < 3) throw new BadRequestException('Company name must be at least 3 characters.');

    if (!this.useDb) {
      for (const c of this.memCompanies.values()) {
        if (c.name.toLowerCase() === name.toLowerCase()) {
          throw new ConflictException(`Company name '${name}' is already taken.`);
        }
      }
    }

    const prof = this.mpSessions.getOwnProfile(ownerId);
    const companyId = `CMP-${crypto.randomBytes(4).toString('hex').toUpperCase()}`;
    const company: ConstructionCompanyEntity = {
      companyId,
      name,
      logoCode: String(dto.logoCode || 'CIV-GOLD').trim().slice(0, 32),
      description: String(dto.description || 'Licensed Civil Empire construction firm.').trim().slice(0, 240),
      specialization: String(dto.specialization || 'Commercial & Residential').trim().slice(0, 64),
      ownerId,
      ownerName: prof.displayName || prof.username,
      reputationScore: 5.0,
      completedProjectsCount: 0,
      completedContractsCount: 0,
      reviewCount: 0,
      createdAt: new Date(),
      updatedAt: new Date(),
    };
    const membership: CompanyMembershipEntity = {
      id: `${companyId}:${ownerId}`,
      companyId,
      playerId: ownerId,
      username: prof.displayName || prof.username,
      role: 'Owner',
      joinedAt: new Date(),
      updatedAt: new Date(),
    };

    if (this.useDb && this.dataSource?.isInitialized) {
      try {
        await this.dataSource.transaction(async (mgr) => {
          await mgr.save(ConstructionCompanyEntity, mgr.create(ConstructionCompanyEntity, company));
          await mgr.save(CompanyMembershipEntity, mgr.create(CompanyMembershipEntity, membership));
        });
      } catch (err: unknown) {
        if ((err as { code?: string })?.code === '23505') {
          throw new ConflictException('Company name already exists or player is already in a company.');
        }
        throw err;
      }
    } else {
      this.memCompanies.set(companyId, company);
      this.memMemberships.set(membership.id, membership);
    }

    return this.getCompanyDashboard(ownerId, companyId);
  }

  async inviteToCompany(
    actorId: string,
    companyId: string,
    targetPlayerId: string,
    proposedRole: CompanyRole = 'Worker',
  ) {
    const company = await this.getCompanyById(companyId);
    const actorMem = await this.getMembershipForPlayer(actorId);
    if (!actorMem || actorMem.companyId !== companyId) {
      throw new ForbiddenException('You are not a member of this company.');
    }
    if (ROLE_RANK[actorMem.role] < ROLE_RANK.Manager) {
      throw new ForbiddenException(`Role '${actorMem.role}' lacks permission to invite members.`);
    }
    if (targetPlayerId === actorId) throw new BadRequestException('Cannot invite yourself.');

    await this.economy.getPlayer(targetPlayerId);
    if (await this.isBlockedBetween(actorId, targetPlayerId)) {
      throw new ForbiddenException('Cannot invite a blocked player.');
    }
    const existingMem = await this.getMembershipForPlayer(targetPlayerId);
    if (existingMem) {
      throw new ConflictException('Target player is already a member of a company.');
    }

    const cleanRole: CompanyInvitationEntity['proposedRole'] =
      proposedRole !== 'Owner' && VALID_ROLES.includes(proposedRole) ? proposedRole : 'Worker';
    if (ROLE_RANK[cleanRole] >= ROLE_RANK[actorMem.role]) {
      throw new ForbiddenException('Cannot invite a member at or above your own company role.');
    }

    const invites = this.useDb && this.inviteRepo
      ? await this.inviteRepo.find({ where: { companyId, inviteeId: targetPlayerId, status: 'Pending' } })
      : Array.from(this.memCompanyInvites.values()).filter(
          (i) => i.companyId === companyId && i.inviteeId === targetPlayerId && i.status === 'Pending',
        );
    if (invites.length > 0) throw new ConflictException('Pending invitation already exists.');

    const inviterProf = this.mpSessions.getOwnProfile(actorId);
    const inviteeProf = this.mpSessions.getOwnProfile(targetPlayerId);
    const inv: CompanyInvitationEntity = {
      invitationId: `CINV-${crypto.randomBytes(4).toString('hex').toUpperCase()}`,
      companyId,
      companyName: company.name,
      inviterId: actorId,
      inviterName: inviterProf.displayName || inviterProf.username,
      inviteeId: targetPlayerId,
      inviteeName: inviteeProf.displayName || inviteeProf.username,
      proposedRole: cleanRole,
      status: 'Pending',
      createdAt: new Date(),
      updatedAt: new Date(),
    };

    const saved = this.useDb && this.inviteRepo
      ? await this.inviteRepo.save(this.inviteRepo.create(inv))
      : (this.memCompanyInvites.set(inv.invitationId, inv), inv);

    const notif = await this.pushNotification(
      targetPlayerId,
      'Company',
      'Company Invitation',
      `${inv.inviterName} invited you to join ${company.name} as ${cleanRole}.`,
      'Invitations',
      saved.invitationId,
    );
    return { invitation: saved, notification: notif };
  }

  async respondToCompanyInvitation(actorId: string, invitationId: string, accept: boolean) {
    const inv = this.useDb && this.inviteRepo
      ? await this.inviteRepo.findOne({ where: { invitationId } })
      : this.memCompanyInvites.get(invitationId);
    if (!inv) throw new NotFoundException('Company invitation not found.');
    if (inv.inviteeId !== actorId) throw new ForbiddenException('Only the invited player can respond.');
    if (inv.status !== 'Pending') throw new ConflictException(`Invitation already '${inv.status}'.`);

    if (!accept) {
      inv.status = 'Rejected';
      inv.updatedAt = new Date();
      if (this.useDb && this.inviteRepo) await this.inviteRepo.save(inv);
      return { invitation: inv, notification: null };
    }

    if (await this.getMembershipForPlayer(actorId)) {
      throw new ConflictException('You already belong to a company.');
    }

    const company = await this.getCompanyById(inv.companyId);
    const prof = this.mpSessions.getOwnProfile(actorId);
    const membership: CompanyMembershipEntity = {
      id: `${company.companyId}:${actorId}`,
      companyId: company.companyId,
      playerId: actorId,
      username: prof.displayName || prof.username,
      role: inv.proposedRole,
      joinedAt: new Date(),
      updatedAt: new Date(),
    };
    inv.status = 'Accepted';
    inv.updatedAt = new Date();

    if (this.useDb && this.dataSource?.isInitialized) {
      await this.dataSource.transaction(async (mgr) => {
        await mgr.save(CompanyInvitationEntity, inv);
        await mgr.save(CompanyMembershipEntity, mgr.create(CompanyMembershipEntity, membership));
      });
    } else {
      this.memMemberships.set(membership.id, membership);
    }

    const notif = await this.pushNotification(
      company.ownerId,
      'Company',
      'New Company Member',
      `${membership.username} joined ${company.name} as ${membership.role}.`,
      'CompanyMembers',
      company.companyId,
    );
    return { invitation: inv, membership, notification: notif };
  }

  async changeMemberRole(actorId: string, companyId: string, targetPlayerId: string, newRole: CompanyRole) {
    if (!VALID_ROLES.includes(newRole) || newRole === 'Owner') {
      throw new BadRequestException('Use dedicated ownership transfer to assign Owner role.');
    }
    const actorMem = await this.getMembershipForPlayer(actorId);
    if (!actorMem || actorMem.companyId !== companyId) throw new ForbiddenException('Not a company member.');
    if (ROLE_RANK[actorMem.role] < ROLE_RANK.Director) {
      throw new ForbiddenException('Only Owner or Director can promote or demote members.');
    }

    const targetMem = await this.getMembershipForPlayer(targetPlayerId);
    if (!targetMem || targetMem.companyId !== companyId) throw new NotFoundException('Target member not found in company.');
    if (targetMem.role === 'Owner') throw new ForbiddenException('Cannot demote company Owner.');
    if (ROLE_RANK[targetMem.role] >= ROLE_RANK[actorMem.role] || ROLE_RANK[newRole] >= ROLE_RANK[actorMem.role]) {
      throw new ForbiddenException('Insufficient rank to modify this role.');
    }

    targetMem.role = newRole;
    targetMem.updatedAt = new Date();
    if (this.useDb && this.memberRepo) await this.memberRepo.save(targetMem);
    else this.memMemberships.set(targetMem.id, targetMem);

    await this.pushNotification(
      targetPlayerId,
      'Company',
      'Role Updated',
      `Your company role is now ${newRole}.`,
      'CompanyDashboard',
      companyId,
    );
    return this.getCompanyDashboard(actorId, companyId);
  }

  async removeCompanyMember(actorId: string, companyId: string, targetPlayerId: string) {
    const actorMem = await this.getMembershipForPlayer(actorId);
    if (!actorMem || actorMem.companyId !== companyId) throw new ForbiddenException('Not a company member.');
    if (ROLE_RANK[actorMem.role] < ROLE_RANK.Director) {
      throw new ForbiddenException('Only Owner or Director can remove members.');
    }
    const targetMem = await this.getMembershipForPlayer(targetPlayerId);
    if (!targetMem || targetMem.companyId !== companyId) throw new NotFoundException('Member not found.');
    if (targetMem.role === 'Owner') throw new ForbiddenException('Cannot remove the Owner.');
    if (ROLE_RANK[targetMem.role] >= ROLE_RANK[actorMem.role]) {
      throw new ForbiddenException('Cannot remove a member of equal or higher rank.');
    }

    if (this.useDb && this.memberRepo) await this.memberRepo.delete({ id: targetMem.id });
    else this.memMemberships.delete(targetMem.id);

    await this.pushNotification(
      targetPlayerId,
      'Company',
      'Removed From Company',
      `You were removed from the construction company.`,
      'CompanyDashboard',
      companyId,
    );
    return this.getCompanyDashboard(actorId, companyId);
  }

  async leaveCompany(actorId: string, companyId: string) {
    const mem = await this.getMembershipForPlayer(actorId);
    if (!mem || mem.companyId !== companyId) throw new NotFoundException('Not a member of this company.');
    if (mem.role === 'Owner') {
      const members = await this.getCompanyMembers(companyId);
      if (members.length > 1) {
        throw new ConflictException('Owner must transfer company ownership before leaving.');
      }
      // Sole member leaving dissolves the empty company cleanly
      if (this.useDb && this.companyRepo) await this.companyRepo.delete({ companyId });
      else this.memCompanies.delete(companyId);
    }
    if (this.useDb && this.memberRepo) await this.memberRepo.delete({ id: mem.id });
    else this.memMemberships.delete(mem.id);
    return { left: true, companyId };
  }

  async transferOwnership(ownerId: string, companyId: string, targetPlayerId: string) {
    const company = await this.getCompanyById(companyId);
    if (company.ownerId !== ownerId) throw new ForbiddenException('Only the current Owner can transfer company ownership.');
    if (ownerId === targetPlayerId) throw new BadRequestException('Already the Owner.');

    const targetMem = await this.getMembershipForPlayer(targetPlayerId);
    if (!targetMem || targetMem.companyId !== companyId) {
      throw new BadRequestException('Target player must already be an active member of this company.');
    }
    const ownerMem = await this.getMembershipForPlayer(ownerId);
    if (!ownerMem) throw new NotFoundException('Owner membership missing.');

    company.ownerId = targetPlayerId;
    company.ownerName = targetMem.username;
    company.updatedAt = new Date();
    ownerMem.role = 'Director';
    ownerMem.updatedAt = new Date();
    targetMem.role = 'Owner';
    targetMem.updatedAt = new Date();

    if (this.useDb && this.dataSource?.isInitialized) {
      await this.dataSource.transaction(async (mgr) => {
        await mgr.save(ConstructionCompanyEntity, company);
        await mgr.save(CompanyMembershipEntity, [ownerMem, targetMem]);
      });
    } else {
      this.memCompanies.set(companyId, company);
      this.memMemberships.set(ownerMem.id, ownerMem);
      this.memMemberships.set(targetMem.id, targetMem);
    }

    const notif = await this.pushNotification(
      targetPlayerId,
      'Company',
      'Company Ownership Transferred',
      `You are now the Owner of ${company.name}.`,
      'CompanyDashboard',
      companyId,
    );
    return { ...(await this.getCompanyDashboard(targetPlayerId, companyId)), notification: notif };
  }

  async assignMemberToCoopProject(
    actorId: string,
    companyId: string,
    projectId: string,
    targetPlayerId: string,
    coopRole: CoopRole = 'Engineer',
    responsibility = 'Assigned by company management',
  ) {
    const actorMem = await this.getMembershipForPlayer(actorId);
    if (!actorMem || actorMem.companyId !== companyId || ROLE_RANK[actorMem.role] < ROLE_RANK.Manager) {
      throw new ForbiddenException('Only Company Owner, Director, or Manager can assign members to projects.');
    }
    const targetMem = await this.getMembershipForPlayer(targetPlayerId);
    if (!targetMem || targetMem.companyId !== companyId) {
      throw new BadRequestException('Target player is not a member of this company.');
    }

    // Delegates strictly through CoopConstructionService so existing project permissions cannot be bypassed!
    const invRes = await this.coop.invitePlayer(actorId, projectId, {
      targetPlayerId,
      role: coopRole,
      responsibility,
    });
    const notif = await this.pushNotification(
      targetPlayerId,
      'Project',
      'Company Project Assignment',
      `${actorMem.username} assigned you to co-op project '${invRes.snapshot.projectName}' as ${coopRole}.`,
      'CoopProjects',
      projectId,
    );
    return { project: invRes.snapshot, notification: notif };
  }

  async getCompanyDashboard(playerId: string, requestedCompanyId?: string) {
    const myMem = await this.getMembershipForPlayer(playerId);
    const targetId = requestedCompanyId || myMem?.companyId;

    const myInvites = this.useDb && this.inviteRepo
      ? await this.inviteRepo.find({ where: { inviteeId: playerId, status: 'Pending' } })
      : Array.from(this.memCompanyInvites.values()).filter((i) => i.inviteeId === playerId && i.status === 'Pending');

    if (!targetId) {
      return { company: null, myRole: null, members: [], pendingInvitationsForMe: myInvites, pendingOutgoingInvitations: [] };
    }

    const company = await this.getCompanyById(targetId);
    const members = await this.getCompanyMembers(targetId);
    const memberIds = members.map((m) => m.playerId);
    const completedCoop = await this.coop.countCompletedProjectsForMembers(memberIds);
    company.completedProjectsCount = completedCoop;

    const isMember = myMem?.companyId === targetId;
    const outgoingInvites = isMember && ROLE_RANK[myMem!.role] >= ROLE_RANK.Manager
      ? (this.useDb && this.inviteRepo
        ? await this.inviteRepo.find({ where: { companyId: targetId, status: 'Pending' } })
        : Array.from(this.memCompanyInvites.values()).filter((i) => i.companyId === targetId && i.status === 'Pending'))
      : [];

    return {
      company,
      myRole: isMember ? myMem!.role : null,
      memberCount: members.length,
      members: isMember
        ? members.map((m) => {
            const prof = this.mpSessions.getOwnProfile(m.playerId);
            return {
              ...m,
              presenceState: prof.presenceState,
              profession: prof.primaryProfession,
              level: prof.level,
            };
          })
        : [],
      pendingInvitationsForMe: myInvites,
      pendingOutgoingInvitations: outgoingInvites,
    };
  }

  // ===== 4. REAL-TIME CHAT =====

  private enforceChatRateLimit(playerId: string): void {
    const now = Date.now();
    const recent = (this.chatRateBuckets.get(playerId) || []).filter((t) => now - t < 10_000);
    if (recent.length >= 12) {
      throw new HttpException('Chat rate limit exceeded (max 12 messages / 10s).', HttpStatus.TOO_MANY_REQUESTS);
    }
    recent.push(now);
    this.chatRateBuckets.set(playerId, recent);
  }

  private async authorizeChannelAndResolveId(
    actorId: string,
    channelType: ChatChannelType,
    rawTargetId: string,
  ): Promise<{ channelId: string; targetPlayerId: string | null; recipientPlayerIds: string[] }> {
    const target = (rawTargetId || '').trim();
    if (!target) throw new BadRequestException('Target chat channel/recipient ID required.');

    if (channelType === 'Private') {
      if (target === actorId) throw new BadRequestException('Cannot open private chat with yourself.');
      await this.economy.getPlayer(target);
      if (await this.isBlockedBetween(actorId, target)) {
        throw new ForbiddenException('Private chat disabled: player is blocked.');
      }
      return { channelId: this.dmChannelId(actorId, target), targetPlayerId: target, recipientPlayerIds: [target] };
    }

    if (channelType === 'Company') {
      const mem = await this.getMembershipForPlayer(actorId);
      if (!mem || mem.companyId !== target) {
        throw new ForbiddenException('Unauthorized: you are not a member of this company.');
      }
      const members = await this.getCompanyMembers(target);
      return {
        channelId: target,
        targetPlayerId: null,
        recipientPlayerIds: members.map((m) => m.playerId).filter((id) => id !== actorId),
      };
    }

    if (channelType === 'CoopProject') {
      const ok = await this.coop.isActiveProjectMember(target, actorId);
      if (!ok) {
        throw new ForbiddenException('Unauthorized: you are not an active member of this cooperative project.');
      }
      return { channelId: target, targetPlayerId: null, recipientPlayerIds: [] };
    }

    if (channelType === 'Session') {
      if (!this.mpSessions.isPlayerInRoom(target, actorId)) {
        throw new ForbiddenException('Unauthorized: join the multiplayer session room before chatting.');
      }
      return { channelId: target, targetPlayerId: null, recipientPlayerIds: [] };
    }

    throw new BadRequestException(`Unsupported chat channelType '${channelType}'.`);
  }

  async sendChatMessage(
    senderId: string,
    dto: { channelType: ChatChannelType; targetId: string; content: string },
  ) {
    this.enforceChatRateLimit(senderId);

    const cleanContent = String(dto.content || '').trim();
    if (cleanContent.length < 1 || cleanContent.length > 500) {
      throw new BadRequestException('Message length must be 1..500 characters.');
    }

    const auth = await this.authorizeChannelAndResolveId(senderId, dto.channelType, dto.targetId);
    const prof = this.mpSessions.getOwnProfile(senderId);

    const msg: ChatMessageEntity = {
      messageId: `MSG-${crypto.randomBytes(5).toString('hex').toUpperCase()}`,
      channelType: dto.channelType,
      channelId: auth.channelId,
      senderId,
      senderName: prof.displayName || prof.username,
      recipientId: auth.targetPlayerId,
      content: cleanContent,
      deliveryStatus: 'Delivered',
      createdAt: new Date(),
    };

    const saved = this.useDb && this.chatRepo
      ? await this.chatRepo.save(this.chatRepo.create(msg))
      : (this.memMessages.push(msg), msg);

    if (dto.channelType === 'Private' && auth.targetPlayerId) {
      await this.pushNotification(
        auth.targetPlayerId,
        'Chat',
        `Message from ${msg.senderName}`,
        cleanContent.slice(0, 120),
        'PrivateChat',
        senderId,
      );
    }

    return { message: saved, recipientPlayerIds: auth.recipientPlayerIds };
  }

  async getChatHistory(
    actorId: string,
    channelType: ChatChannelType,
    targetId: string,
    limit = 40,
    offset = 0,
  ) {
    const auth = await this.authorizeChannelAndResolveId(actorId, channelType, targetId);
    const take = Math.min(100, Math.max(1, Math.floor(Number(limit) || 40)));
    const skip = Math.max(0, Math.floor(Number(offset) || 0));

    const msgs = this.useDb && this.chatRepo
      ? (await this.chatRepo.find({
          where: { channelType, channelId: auth.channelId },
          order: { createdAt: 'DESC' },
          take,
          skip,
        })).reverse()
      : this.memMessages
          .filter((m) => m.channelType === channelType && m.channelId === auth.channelId)
          .slice()
          .reverse()
          .slice(skip, skip + take)
          .reverse();

    const unreadCount = await this.computeChannelUnread(actorId, channelType, auth.channelId);
    return { channelType, channelId: auth.channelId, messages: msgs, unreadCount };
  }

  private async computeChannelUnread(playerId: string, channelType: ChatChannelType, channelId: string): Promise<number> {
    const cursorId = `${playerId}:${channelId}`;
    const cursor = this.useDb && this.cursorRepo
      ? await this.cursorRepo.findOne({ where: { id: cursorId } })
      : this.memReadCursors.get(cursorId);
    const lastMs = cursor ? Number(cursor.lastReadAtMs) : 0;

    const all = this.useDb && this.chatRepo
      ? await this.chatRepo.find({ where: { channelType, channelId } })
      : this.memMessages.filter((m) => m.channelType === channelType && m.channelId === channelId);

    return all.filter((m) => m.senderId !== playerId && new Date(m.createdAt).getTime() > lastMs).length;
  }

  async markChannelRead(actorId: string, channelType: ChatChannelType, targetId: string) {
    const auth = await this.authorizeChannelAndResolveId(actorId, channelType, targetId);
    const cursorId = `${actorId}:${auth.channelId}`;
    const nowMs = Date.now();
    const rec: ChatReadCursorEntity = {
      id: cursorId,
      playerId: actorId,
      channelId: auth.channelId,
      lastReadAtMs: nowMs,
      updatedAt: new Date(),
    };
    if (this.useDb && this.cursorRepo) await this.cursorRepo.upsert(rec, ['id']);
    else this.memReadCursors.set(cursorId, rec);
    return { channelId: auth.channelId, unreadCount: 0, lastReadAtMs: nowMs };
  }

  async reportChatMessage(reporterId: string, messageId: string, reason: string) {
    const msg = this.useDb && this.chatRepo
      ? await this.chatRepo.findOne({ where: { messageId } })
      : this.memMessages.find((m) => m.messageId === messageId);
    if (!msg) throw new NotFoundException('Message not found.');
    const cleanReason = String(reason || '').trim().slice(0, 240);
    if (cleanReason.length < 4) throw new BadRequestException('Report reason must be at least 4 characters.');

    const rep: ChatReportEntity = {
      reportId: `CRPT-${crypto.randomBytes(4).toString('hex').toUpperCase()}`,
      reporterId,
      reportedPlayerId: msg.senderId,
      messageId: msg.messageId,
      reason: cleanReason,
      createdAt: new Date(),
    };
    if (this.useDb && this.reportRepo) await this.reportRepo.save(this.reportRepo.create(rep));
    else this.memReports.push(rep);

    await this.economy.recordAntiCheat(msg.senderId, 'CHAT_ABUSE_REPORTED', 'LOW', `Reported by ${reporterId}: ${cleanReason}`);
    return rep;
  }
}
