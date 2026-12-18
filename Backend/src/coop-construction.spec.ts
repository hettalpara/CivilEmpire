import { Test } from '@nestjs/testing';
import { ConflictException, ForbiddenException } from '@nestjs/common';
import { JwtModule } from '@nestjs/jwt';
import { CoopConstructionService } from './services/coop-construction.service';
import { EconomyService } from './services/economy.service';
import { MultiplayerSessionService } from './services/multiplayer-session.service';
import { RedisCacheService } from './services/redis-cache.service';

describe('Phase 11D: Cooperative Multiplayer Construction, Locks & Permissions', () => {
  let economy: EconomyService;
  let mpSessions: MultiplayerSessionService;
  let coop: CoopConstructionService;

  beforeEach(async () => {
    const mod = await Test.createTestingModule({
      imports: [JwtModule.register({ secret: 'test-secret' })],
      providers: [RedisCacheService, EconomyService, MultiplayerSessionService, CoopConstructionService],
    }).compile();

    economy = mod.get(EconomyService);
    mpSessions = mod.get(MultiplayerSessionService);
    coop = mod.get(CoopConstructionService);

    await economy.getOrCreatePlayer('owner_A', 'AliceOwner', null, 'dev_a');
    mpSessions.upsertProfile('owner_A', 'AliceOwner', 'AliceOwner', 'CivilEngineer');

    await economy.getOrCreatePlayer('worker_B', 'BobMason', null, 'dev_b');
    mpSessions.upsertProfile('worker_B', 'BobMason', 'BobMason', 'Mason');

    await economy.getOrCreatePlayer('stranger_C', 'EveStranger', null, 'dev_c');
    mpSessions.upsertProfile('stranger_C', 'EveStranger', 'EveStranger', 'Painter');
  });

  it('enforces plot ownership, role-based access, stage gating, concurrent task lock, material consumption lock, and exclusive equipment lock', async () => {
    // 1. Unowned plot rejected
    await expect(
      coop.createCoopProject('owner_A', { plotId: 'PLOT-RES-01', projectName: 'Unauthorized Co-op' }),
    ).rejects.toThrow(ForbiddenException);

    // Purchase two plots for testing exclusive equipment lock across projects
    await economy.purchasePlot('owner_A', 'PLOT-RES-01', 'buy-1');
    await economy.purchasePlot('owner_A', 'PLOT-RES-02', 'buy-2');

    const proj1 = await coop.createCoopProject('owner_A', { plotId: 'PLOT-RES-01', projectName: 'Villa Cooperative Build', floors: 2 });
    const proj2 = await coop.createCoopProject('owner_A', { plotId: 'PLOT-RES-02', projectName: 'Second Cooperative Build', floors: 2 });
    expect(proj1.tasks.length).toBe(11);
    expect(proj1.myRole).toBe('Owner');

    // Uninvited stranger cannot join or operate
    await expect(coop.joinProject('stranger_C', proj1.projectId)).rejects.toThrow(ForbiddenException);

    // Owner invites Worker B as Worker; Worker B joins
    await coop.invitePlayer('owner_A', proj1.projectId, { targetPlayerId: 'worker_B', role: 'Worker' });
    const afterJoin = await coop.joinProject('worker_B', proj1.projectId);
    expect(afterJoin.members.some((m) => m.playerId === 'worker_B' && m.status === 'Active')).toBe(true);

    // Role-based access: Worker cannot pause, assign tasks, allocate materials, or run inspection
    await expect(coop.setPauseState('worker_B', proj1.projectId, true)).rejects.toThrow(ForbiddenException);
    await expect(coop.assignTask('worker_B', proj1.projectId, proj1.tasks[0].taskId, 'worker_B')).rejects.toThrow(ForbiddenException);
    await expect(coop.allocateSharedMaterial('worker_B', proj1.projectId, { material: 'Concrete', quantity: 10 })).rejects.toThrow(ForbiddenException);
    await expect(coop.runAuthorizedInspectionAndCompleteIfReady('worker_B', proj1.projectId)).rejects.toThrow(ForbiddenException);

    // Owner assigns stage 0 task to Worker B
    await coop.assignTask('owner_A', proj1.projectId, proj1.tasks[0].taskId, 'worker_B');

    // Worker B performs work; concurrent duplicate 100% completion attempts -> only 1 succeeds
    const resList = await Promise.allSettled([
      coop.recordTaskProgress('worker_B', proj1.projectId, proj1.tasks[0].taskId, { deltaProgress01: 1.0, summary: 'Prep completed' }, 'idem-t0-a'),
      coop.recordTaskProgress('worker_B', proj1.projectId, proj1.tasks[0].taskId, { deltaProgress01: 1.0, summary: 'Prep duplicate' }, 'idem-t0-b'),
    ]);
    const fulfilled = resList.filter((r) => r.status === 'fulfilled');
    const rejected = resList.filter((r) => r.status === 'rejected');
    expect(fulfilled.length).toBe(1);
    expect(rejected.length).toBe(1);

    // Project advanced from stage 0 -> stage 1 cleanly!
    const snapAfterT0 = await coop.buildProjectSnapshot(proj1.projectId, 'owner_A');
    expect(snapAfterT0.currentStageIndex).toBe(1);
    expect(snapAfterT0.currentStageName).toBe('Excavation');

    // Premature completion inspection fails
    await expect(coop.runAuthorizedInspectionAndCompleteIfReady('owner_A', proj1.projectId)).rejects.toThrow(ConflictException);

    // Shared material consumption + idempotency double-spend guard
    const beforeSteel = snapAfterT0.sharedMaterials.find((m) => m.material === 'Steel')?.quantity ?? 0;
    const afterMat = await coop.consumeSharedMaterial('worker_B', proj1.projectId, { material: 'Steel', quantity: 5, reason: 'Rebar' }, 'mat-key-1');
    const afterSteel = afterMat.sharedMaterials.find((m) => m.material === 'Steel')?.quantity ?? 0;
    expect(afterSteel).toBe(beforeSteel - 5);

    await expect(
      coop.consumeSharedMaterial('worker_B', proj1.projectId, { material: 'Steel', quantity: 5 }, 'mat-key-1'),
    ).rejects.toThrow(ConflictException);

    // Exclusive equipment reservation conflict across projects
    await coop.reserveEquipment('worker_B', proj1.projectId, { equipmentId: 'EQ-CRANE-1', equipmentName: 'Liebherr SkyCrane 180' });
    await expect(
      coop.reserveEquipment('owner_A', proj2.projectId, { equipmentId: 'EQ-CRANE-1', equipmentName: 'Liebherr SkyCrane 180' }),
    ).rejects.toThrow(ConflictException);

    // Release equipment -> now proj2 can reserve cleanly
    await coop.releaseEquipment('worker_B', proj1.projectId, 'EQ-CRANE-1');
    const snap2 = await coop.reserveEquipment('owner_A', proj2.projectId, { equipmentId: 'EQ-CRANE-1', equipmentName: 'Liebherr SkyCrane 180' });
    expect(snap2.equipmentReservations.length).toBe(1);

    // Disconnect & reconnect presence tracking
    const affected = await coop.markPlayerReconnectingAcrossProjects('worker_B', true);
    expect(affected).toContain(proj1.projectId);
    const reconnectedSnap = await coop.joinProject('worker_B', proj1.projectId);
    expect(reconnectedSnap.members.find((m) => m.playerId === 'worker_B')?.status).toBe('Active');
  });
});
