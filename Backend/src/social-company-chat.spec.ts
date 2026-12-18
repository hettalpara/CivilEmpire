import { ConflictException, ForbiddenException, HttpException } from '@nestjs/common';
import { JwtModule } from '@nestjs/jwt';
import { Test } from '@nestjs/testing';
import { CoopConstructionService } from './services/coop-construction.service';
import { EconomyService } from './services/economy.service';
import { MultiplayerSessionService } from './services/multiplayer-session.service';
import { RedisCacheService } from './services/redis-cache.service';
import { SocialCompanyService } from './services/social-company.service';

describe('Phase 11F: Friends, Blocking, Companies, Real-Time Chat & Notifications', () => {
  let economy: EconomyService;
  let mpSessions: MultiplayerSessionService;
  let coop: CoopConstructionService;
  let social: SocialCompanyService;

  beforeEach(async () => {
    const mod = await Test.createTestingModule({
      imports: [JwtModule.register({ secret: 'test-secret' })],
      providers: [RedisCacheService, EconomyService, MultiplayerSessionService, CoopConstructionService, SocialCompanyService],
    }).compile();

    economy = mod.get(EconomyService);
    mpSessions = mod.get(MultiplayerSessionService);
    coop = mod.get(CoopConstructionService);
    social = mod.get(SocialCompanyService);

    await economy.getOrCreatePlayer('p_alice', 'AliceOwner', null, 'dev_a');
    mpSessions.upsertProfile('p_alice', 'AliceOwner', 'AliceOwner', 'CivilEngineer');

    await economy.getOrCreatePlayer('p_bob', 'BobManager', null, 'dev_b');
    mpSessions.upsertProfile('p_bob', 'BobManager', 'BobManager', 'Mason');

    await economy.getOrCreatePlayer('p_eve', 'EveOutsider', null, 'dev_e');
    mpSessions.upsertProfile('p_eve', 'EveOutsider', 'EveOutsider', 'Painter');
  });

  it('handles friend requests, duplicate & self blocks, blocking restrictions, and notification read state', async () => {
    // Self-request blocked
    await expect(social.sendFriendRequest('p_alice', 'p_alice')).rejects.toThrow();

    const fr = await social.sendFriendRequest('p_alice', 'p_bob');
    expect(fr.request.status).toBe('Pending');
    expect(fr.notification.playerId).toBe('p_bob');

    // Duplicate request blocked
    await expect(social.sendFriendRequest('p_alice', 'p_bob')).rejects.toThrow(ConflictException);
    await expect(social.sendFriendRequest('p_bob', 'p_alice')).rejects.toThrow(ConflictException);

    // Unauthorized reject by sender blocked
    await expect(social.respondFriendRequest('p_alice', fr.request.requestId, true)).rejects.toThrow(ForbiddenException);

    // Recipient accepts
    const acc = await social.respondFriendRequest('p_bob', fr.request.requestId, true);
    expect(acc.request.status).toBe('Accepted');
    const ov = await social.getFriendsOverview('p_alice');
    expect(ov.friends.some((f) => f.playerId === 'p_bob')).toBe(true);

    // Notification persisted + unreadCount + mark read
    const nBefore = await social.listNotifications('p_bob');
    expect(nBefore.unreadCount).toBe(1);
    const nAfter = await social.markNotificationRead('p_bob', nBefore.notifications[0].notificationId);
    expect(nAfter.unreadCount).toBe(0);

    // Block removes friendship and prevents subsequent requests + DMs
    await social.blockPlayer('p_alice', 'p_bob', 'Spam');
    expect(await social.areFriends('p_alice', 'p_bob')).toBe(false);
    await expect(social.sendFriendRequest('p_bob', 'p_alice')).rejects.toThrow(ForbiddenException);
    await expect(social.sendChatMessage('p_bob', { channelType: 'Private', targetId: 'p_alice', content: 'Hi?' })).rejects.toThrow(ForbiddenException);

    await social.unblockPlayer('p_alice', 'p_bob');
    const fr2 = await social.sendFriendRequest('p_bob', 'p_alice');
    expect(fr2.request.status).toBe('Pending');
  });

  it('enforces company creation, duplicate membership prevention, role permissions, ownership transfer, and chat authorization/rate limits', async () => {
    const cmp = await social.createCompany('p_alice', {
      name: 'Apex Metro Constructors',
      logoCode: 'AMC-01',
      specialization: 'Commercial Towers',
    });
    expect(cmp.company?.name).toBe('Apex Metro Constructors');
    expect(cmp.myRole).toBe('Owner');

    // Invite Bob as Worker; Eve cannot invite
    const inv = await social.inviteToCompany('p_alice', cmp.company!.companyId, 'p_bob', 'Worker');
    await expect(social.inviteToCompany('p_eve', cmp.company!.companyId, 'p_eve', 'Manager')).rejects.toThrow(ForbiddenException);

    await social.respondToCompanyInvitation('p_bob', inv.invitation.invitationId, true);

    // Bob (Worker) cannot promote/remove or transfer ownership
    await expect(social.changeMemberRole('p_bob', cmp.company!.companyId, 'p_bob', 'Director')).rejects.toThrow(ForbiddenException);
    await expect(social.transferOwnership('p_bob', cmp.company!.companyId, 'p_alice')).rejects.toThrow(ForbiddenException);

    // Owner cannot leave with active members before transferring ownership
    await expect(social.leaveCompany('p_alice', cmp.company!.companyId)).rejects.toThrow(ConflictException);

    // Transfer ownership Alice -> Bob
    const transferred = await social.transferOwnership('p_alice', cmp.company!.companyId, 'p_bob');
    expect(transferred.company?.ownerId).toBe('p_bob');
    expect(transferred.myRole).toBe('Owner');

    // Company chat: Alice & Bob allowed; EveOutsider blocked!
    const cm = await social.sendChatMessage('p_alice', {
      channelType: 'Company',
      targetId: cmp.company!.companyId,
      content: 'Team briefing at 08:00 UTC.',
    });
    expect(cm.message.content).toContain('Team briefing');
    await expect(
      social.sendChatMessage('p_eve', { channelType: 'Company', targetId: cmp.company!.companyId, content: 'Intruder' }),
    ).rejects.toThrow(ForbiddenException);

    // Co-op project chat validation
    await economy.purchasePlot('p_alice', 'PLOT-RES-01', 'coop-plot-11f');
    const proj = await coop.createCoopProject('p_alice', { plotId: 'PLOT-RES-01', projectName: '11F Towers' });
    await expect(
      social.sendChatMessage('p_eve', { channelType: 'CoopProject', targetId: proj.projectId, content: 'Not in project' }),
    ).rejects.toThrow(ForbiddenException);

    // Unauthorized co-op project assignment by company owner who lacks co-op manager role must NOT bypass Coop permissions!
    await expect(
      social.assignMemberToCoopProject('p_bob', cmp.company!.companyId, proj.projectId, 'p_alice', 'Engineer'),
    ).rejects.toThrow(ForbiddenException);

    // Promote/invite via Alice (who owns the co-op project and is Director in the company): Manager role gives invite perm!
    await social.changeMemberRole('p_bob', cmp.company!.companyId, 'p_alice', 'Manager');
    await expect(
      social.assignMemberToCoopProject('p_alice', cmp.company!.companyId, proj.projectId, 'p_bob', 'Engineer'),
    ).resolves.toBeDefined();
    await coop.joinProject('p_bob', proj.projectId);
    const projChat = await social.sendChatMessage('p_bob', { channelType: 'CoopProject', targetId: proj.projectId, content: 'On site for structural inspection!' });
    expect(projChat.message.channelType).toBe('CoopProject');

    // Private chat DM & rate limit (>12 messages in 10s triggers 429 TooManyRequests)
    await social.sendChatMessage('p_alice', { channelType: 'Private', targetId: 'p_bob', content: 'DM 1' });
    const dmHist = await social.getChatHistory('p_bob', 'Private', 'p_alice');
    expect(dmHist.messages).toHaveLength(1);
    expect(dmHist.unreadCount).toBe(1);
    await social.markChannelRead('p_bob', 'Private', 'p_alice');
    const dmRead = await social.getChatHistory('p_bob', 'Private', 'p_alice');
    expect(dmRead.unreadCount).toBe(0);

    // p_bob already sent 1 CoopProject message within 10s, so 11 more reach the 12-msg cap
    for (let i = 0; i < 11; i++) {
      await social.sendChatMessage('p_bob', { channelType: 'Private', targetId: 'p_alice', content: `Msg ${i}` });
    }
    await expect(
      social.sendChatMessage('p_bob', { channelType: 'Private', targetId: 'p_alice', content: 'Msg 13 rate limited' }),
    ).rejects.toThrow(HttpException);
  });
});
