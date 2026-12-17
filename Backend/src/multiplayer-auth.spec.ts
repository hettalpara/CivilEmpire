import { Test } from '@nestjs/testing';
import { AppModule } from './app.module';
import { GameController } from './controllers/game.controller';
import { MultiplayerSessionService } from './services/multiplayer-session.service';

describe('Phase 11A: Online Auth, Player Profiles & Session Rooms', () => {
  let gameController: GameController;
  let mpSessions: MultiplayerSessionService;

  beforeAll(async () => {
    const moduleRef = await Test.createTestingModule({
      imports: [AppModule],
    }).compile();
    gameController = moduleRef.get(GameController);
    mpSessions = moduleRef.get(MultiplayerSessionService);
  });

  it('registers player account, verifies credentials, rejects wrong password & unconfigured firebase, and enforces session revocation on logout', async () => {
    const reg = await gameController.register({
      email: 'elena@civilempire.test',
      password: 'StrongPassword123!',
      username: 'ElenaBuilder',
      profession: 'SteelFixer',
    });
    expect(reg.accessToken).toBeTruthy();
    expect(reg.profile.displayName).toBe('ElenaBuilder');
    expect(reg.profile.primaryProfession).toBe('SteelFixer');

    // Duplicate registration rejected
    await expect(
      gameController.register({
        email: 'elena@civilempire.test',
        password: 'AnotherPassword123',
        username: 'Elena2',
      }),
    ).rejects.toThrow();

    // Wrong password rejected
    await expect(
      gameController.login({
        provider: 'registered',
        email: 'elena@civilempire.test',
        password: 'WrongPassword!',
      }),
    ).rejects.toThrow();

    // Valid registered login succeeds
    const login = await gameController.login({
      provider: 'registered',
      email: 'elena@civilempire.test',
      password: 'StrongPassword123!',
    });
    expect(login.playerId).toBe(reg.playerId);

    // Unconfigured Firebase rejected cleanly (no fake credentials)
    await expect(
      gameController.login({
        provider: 'firebase',
        idToken: 'fake-firebase-token-123456',
      }),
    ).rejects.toThrow();

    const req = { headers: { authorization: `Bearer ${login.accessToken}` } };
    const updated = await gameController.updateMyProfile(req, {
      displayName: 'Elena Chief Engineer',
      bio: 'Commercial high-rise builder.',
      isPublicProfile: true,
    });
    expect(updated.displayName).toBe('Elena Chief Engineer');

    // Logout revokes token
    await gameController.logout(req);
    await expect(gameController.getMyProfile(req)).rejects.toThrow();
  });

  it('creates public/private sessions, enforces join code & capacity, tracks presence, and supports disconnect -> reconnect', async () => {
    const hostAuth = await gameController.login({ provider: 'guest', username: 'HostMason', deviceId: 'dev-host-11a' });
    const guestAuth = await gameController.login({ provider: 'guest', username: 'GuestSparky', deviceId: 'dev-guest-11a' });

    const hostReq = { headers: { authorization: `Bearer ${hostAuth.accessToken}` } };
    const guestReq = { headers: { authorization: `Bearer ${guestAuth.accessToken}` } };

    // Browse seeded public rooms
    const seededRooms = await gameController.listMultiplayerSessions(hostReq, undefined, 'false');
    expect(seededRooms.length).toBeGreaterThanOrEqual(2);

    // Create private room with maxPlayers = 2
    const privateRoom = await gameController.createMultiplayerSession(hostReq, {
      roomName: 'Private Site Alpha',
      isPrivate: true,
      joinCode: 'STEEL99',
      maxPlayers: 2,
      region: 'global',
    });
    expect(privateRoom.isPrivate).toBe(true);
    expect(privateRoom.memberCount).toBe(1);

    // Wrong join code rejected
    await expect(
      gameController.joinMultiplayerSession(guestReq, privateRoom.roomId, { joinCode: 'WRONG' }),
    ).rejects.toThrow();

    // Correct join code succeeds
    const joined = await gameController.joinMultiplayerSession(guestReq, privateRoom.roomId, { joinCode: 'STEEL99' });
    expect(joined.memberCount).toBe(2);
    expect(joined.isFull).toBe(true);

    // Simulate network drop + reconnect recovery
    mpSessions.markDisconnected(guestAuth.playerId, privateRoom.roomId);
    const presenceBefore = await gameController.getRoomPresence(hostReq, privateRoom.roomId);
    expect(presenceBefore.find((m) => m.playerId === guestAuth.playerId)?.connectionState).toBe('Reconnecting');

    const recon = await gameController.reconnectMultiplayer(guestReq, { roomId: privateRoom.roomId });
    expect(recon.rejoinedRoom?.roomId).toBe(privateRoom.roomId);

    // Leave cleans up cleanly
    await gameController.leaveMultiplayerSession(guestReq, privateRoom.roomId);
    const afterHostLeave = await gameController.leaveMultiplayerSession(hostReq, privateRoom.roomId);
    expect(afterHostLeave.roomClosed).toBe(true);
  });
});
