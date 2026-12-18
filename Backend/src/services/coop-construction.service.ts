import {
  BadRequestException,
  ConflictException,
  ForbiddenException,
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
  CoopActivityEntity,
  CoopConstructionProjectEntity,
  CoopConstructionTaskEntity,
  CoopProjectMemberEntity,
} from '../database/entities';
import { EconomyService } from './economy.service';
import { MultiplayerSessionService } from './multiplayer-session.service';
import { RedisCacheService } from './redis-cache.service';

export type CoopRole = 'Owner' | 'ProjectManager' | 'Engineer' | 'SiteSupervisor' | 'Contractor' | 'Worker';

export interface CoopPermissions {
  canManageTeam: boolean;
  canPauseResume: boolean;
  canAssignTasks: boolean;
  canPurchaseMaterials: boolean;
  canOperateEquipment: boolean;
  canRecordWork: boolean;
  canApproveWork: boolean;
  canRunInspections: boolean;
}

export interface CoopEquipmentReservation {
  equipmentId: string;
  equipmentName: string;
  requiredProfession: string;
  assignedOperatorId: string | null;
  assignedOperatorName: string | null;
  reservedByPlayerId: string;
  reservedAtUtc: string;
}

export interface CoopWorkLogEntry {
  logId: string;
  playerId: string;
  playerName: string;
  delta01: number;
  summary: string;
  approved: boolean;
  timestampUtc: string;
}

export interface CoopActivityEntry {
  activityId: string;
  projectId: string;
  actorId: string;
  actorName: string;
  message: string;
  timestampUtc: string;
}

const ROLE_PERMISSIONS: Record<CoopRole, CoopPermissions> = {
  Owner: {
    canManageTeam: true,
    canPauseResume: true,
    canAssignTasks: true,
    canPurchaseMaterials: true,
    canOperateEquipment: true,
    canRecordWork: true,
    canApproveWork: true,
    canRunInspections: true,
  },
  ProjectManager: {
    canManageTeam: true,
    canPauseResume: true,
    canAssignTasks: true,
    canPurchaseMaterials: true,
    canOperateEquipment: true,
    canRecordWork: true,
    canApproveWork: true,
    canRunInspections: true,
  },
  Engineer: {
    canManageTeam: false,
    canPauseResume: false,
    canAssignTasks: true,
    canPurchaseMaterials: false,
    canOperateEquipment: true,
    canRecordWork: true,
    canApproveWork: true,
    canRunInspections: true,
  },
  SiteSupervisor: {
    canManageTeam: false,
    canPauseResume: true,
    canAssignTasks: true,
    canPurchaseMaterials: false,
    canOperateEquipment: true,
    canRecordWork: true,
    canApproveWork: true,
    canRunInspections: true,
  },
  Contractor: {
    canManageTeam: false,
    canPauseResume: false,
    canAssignTasks: false,
    canPurchaseMaterials: true,
    canOperateEquipment: true,
    canRecordWork: true,
    canApproveWork: false,
    canRunInspections: false,
  },
  Worker: {
    canManageTeam: false,
    canPauseResume: false,
    canAssignTasks: false,
    canPurchaseMaterials: false,
    canOperateEquipment: true,
    canRecordWork: true,
    canApproveWork: false,
    canRunInspections: false,
  },
};

const COOP_STAGE_SPECS: Array<{ stageIndex: number; stageName: string; title: string; profession: string }> = [
  { stageIndex: 0, stageName: 'Site preparation', title: 'Site clearing & safety perimeter setup', profession: 'SiteSupervisor' },
  { stageIndex: 1, stageName: 'Excavation', title: 'Foundation trench excavation', profession: 'ExcavatorOperator' },
  { stageIndex: 2, stageName: 'Foundation', title: 'PCC bed & footing concrete pour', profession: 'Mason' },
  { stageIndex: 3, stageName: 'Reinforcement', title: 'Steel rebar cage tying & placement', profession: 'SteelFixer' },
  { stageIndex: 4, stageName: 'Columns and beams', title: 'RCC structural columns & beams', profession: 'CivilEngineer' },
  { stageIndex: 5, stageName: 'Brickwork', title: 'External & partition masonry walls', profession: 'Mason' },
  { stageIndex: 6, stageName: 'Roofing', title: 'Roof slab formwork & waterproofing', profession: 'Carpenter' },
  { stageIndex: 7, stageName: 'Electrical work', title: 'Conduits, earthing & distribution panel', profession: 'Electrician' },
  { stageIndex: 8, stageName: 'Plumbing', title: 'Supply risers, drainage & wet fixtures', profession: 'Plumber' },
  { stageIndex: 9, stageName: 'Plastering', title: 'Interior & exterior wall plastering', profession: 'Mason' },
  { stageIndex: 10, stageName: 'Finishing', title: 'Floor tiling, paint & final fixtures', profession: 'Painter' },
];

@Injectable()
export class CoopConstructionService {
  private readonly memProjects = new Map<string, CoopConstructionProjectEntity>();
  private readonly memMembers = new Map<string, CoopProjectMemberEntity[]>();
  private readonly memTasks = new Map<string, CoopConstructionTaskEntity[]>();
  private readonly memActivities = new Map<string, CoopActivityEntry[]>();

  // Server-authoritative operation locks & idempotency dedupe
  private readonly activeLocks = new Set<string>();
  private readonly idempotencyCache = new Map<string, unknown>();

  constructor(
    private readonly economy: EconomyService,
    private readonly mpSessions: MultiplayerSessionService,
    @Optional() private readonly dataSource?: DataSource,
    @Optional() @InjectRepository(CoopConstructionProjectEntity) private readonly projectRepo?: Repository<CoopConstructionProjectEntity>,
    @Optional() @InjectRepository(CoopProjectMemberEntity) private readonly memberRepo?: Repository<CoopProjectMemberEntity>,
    @Optional() @InjectRepository(CoopConstructionTaskEntity) private readonly taskRepo?: Repository<CoopConstructionTaskEntity>,
    @Optional() @InjectRepository(CoopActivityEntity) private readonly activityRepo?: Repository<CoopActivityEntity>,
    @Optional() private readonly redis?: RedisCacheService,
  ) {}

  private get useDb(): boolean {
    const ready = Boolean(this.dataSource && this.dataSource.isInitialized && this.projectRepo && this.memberRepo && this.taskRepo);
    if (!ready && isPostgresRequired()) {
      throw new InternalServerErrorException('USE_POSTGRES=true but CoopConstructionService PostgreSQL repository is uninitialized.');
    }
    return ready;
  }

  private async withLock<T>(lockKey: string, fn: () => Promise<T>): Promise<T> {
    if (this.activeLocks.has(lockKey)) {
      throw new ConflictException(`Concurrent operation locked (${lockKey}). Retry momentarily.`);
    }
    this.activeLocks.add(lockKey);
    const redisLock = await this.redis?.acquireLock(`coop:${lockKey}`, 10000);
    if (this.redis?.isRedisConnected() && !redisLock) {
      this.activeLocks.delete(lockKey);
      throw new ConflictException(`Distributed lock active (${lockKey}). Retry momentarily.`);
    }
    try {
      return await fn();
    } finally {
      await this.redis?.releaseLock(redisLock ?? null);
      this.activeLocks.delete(lockKey);
    }
  }

  getPermissionsForRole(role: CoopRole): CoopPermissions {
    return ROLE_PERMISSIONS[role] ?? ROLE_PERMISSIONS.Worker;
  }

  private parseMaterials(json: string): Record<string, number> {
    try {
      const parsed = JSON.parse(json || '{}');
      return parsed && typeof parsed === 'object' ? parsed : {};
    } catch {
      return {};
    }
  }

  private parseEquipment(json: string): CoopEquipmentReservation[] {
    try {
      const parsed = JSON.parse(json || '[]');
      return Array.isArray(parsed) ? parsed : [];
    } catch {
      return [];
    }
  }

  private pushActivity(projectId: string, actorId: string, actorName: string, message: string): CoopActivityEntry {
    const list = this.memActivities.get(projectId) || [];
    const entry: CoopActivityEntry = {
      activityId: `ACT-${crypto.randomBytes(3).toString('hex').toUpperCase()}`,
      projectId,
      actorId,
      actorName,
      message,
      timestampUtc: new Date().toISOString(),
    };
    list.unshift(entry);
    if (list.length > 40) list.length = 40;
    this.memActivities.set(projectId, list);
    if (this.useDb && this.activityRepo) {
      this.activityRepo.save(this.activityRepo.create({
        activityId: entry.activityId,
        projectId: entry.projectId,
        actorId: entry.actorId,
        actorName: entry.actorName,
        message: entry.message,
        timestampUtc: entry.timestampUtc,
      })).catch(() => undefined);
    }
    return entry;
  }

  private async getProjectEntity(projectId: string): Promise<CoopConstructionProjectEntity> {
    const proj = this.useDb && this.projectRepo
      ? await this.projectRepo.findOne({ where: { projectId } })
      : this.memProjects.get(projectId);
    if (!proj) throw new NotFoundException(`Cooperative project '${projectId}' not found.`);
    return proj;
  }

  private async getProjectMembers(projectId: string): Promise<CoopProjectMemberEntity[]> {
    if (this.useDb && this.memberRepo) {
      return this.memberRepo.find({ where: { projectId } });
    }
    return this.memMembers.get(projectId) || [];
  }

  private async getProjectTasks(projectId: string): Promise<CoopConstructionTaskEntity[]> {
    const list = this.useDb && this.taskRepo
      ? await this.taskRepo.find({ where: { projectId } })
      : (this.memTasks.get(projectId) || []);
    return list.slice().sort((a, b) => a.stageIndex - b.stageIndex);
  }

  private async saveProjectEntity(p: CoopConstructionProjectEntity): Promise<void> {
    p.updatedAt = new Date();
    if (this.useDb && this.projectRepo) await this.projectRepo.save(p);
    else this.memProjects.set(p.projectId, p);
  }

  private async saveMemberEntity(m: CoopProjectMemberEntity): Promise<void> {
    m.lastActiveAt = new Date();
    if (this.useDb && this.memberRepo) {
      await this.memberRepo.save(m);
      return;
    }
    const list = this.memMembers.get(m.projectId) || [];
    const idx = list.findIndex((x) => x.id === m.id);
    if (idx >= 0) list[idx] = m;
    else list.push(m);
    this.memMembers.set(m.projectId, list);
  }

  private async saveTaskEntity(t: CoopConstructionTaskEntity): Promise<void> {
    if (this.useDb && this.taskRepo) {
      await this.taskRepo.save(t);
      return;
    }
    const list = this.memTasks.get(t.projectId) || [];
    const idx = list.findIndex((x) => x.taskId === t.taskId);
    if (idx >= 0) list[idx] = t;
    else list.push(t);
    this.memTasks.set(t.projectId, list);
  }

  private async requireAuthorizedMember(
    projectId: string,
    playerId: string,
    permission?: keyof CoopPermissions,
  ): Promise<{ project: CoopConstructionProjectEntity; member: CoopProjectMemberEntity; permissions: CoopPermissions }> {
    const project = await this.getProjectEntity(projectId);
    const members = await this.getProjectMembers(projectId);
    const member = members.find((m) => m.playerId === playerId && (m.status === 'Active' || m.status === 'Reconnecting'));
    if (!member) {
      throw new ForbiddenException('You are not an active member of this cooperative project.');
    }
    const perms = this.getPermissionsForRole(member.role);
    if (permission && !perms[permission]) {
      throw new ForbiddenException(`Role '${member.role}' lacks permission '${permission}'.`);
    }
    return { project, member, permissions: perms };
  }

  async buildProjectSnapshot(projectId: string, requesterId?: string) {
    const proj = await this.getProjectEntity(projectId);
    const members = await this.getProjectMembers(projectId);
    const tasks = await this.getProjectTasks(projectId);
    const requesterMember = requesterId ? members.find((m) => m.playerId === requesterId && m.status !== 'Left') : null;
    const materialsObj = this.parseMaterials(proj.sharedMaterialsJson);
    const materials = Object.keys(materialsObj).map((k) => ({ material: k, quantity: materialsObj[k] }));
    const equipment = this.parseEquipment(proj.equipmentReservationsJson);
    const activities = this.useDb && this.activityRepo
      ? await this.activityRepo.find({ where: { projectId }, order: { createdAt: 'DESC' }, take: 40 })
      : (this.memActivities.get(projectId) || []);

    return {
      projectId: proj.projectId,
      plotId: proj.plotId,
      ownerId: proj.ownerId,
      ownerName: proj.ownerName,
      projectName: proj.projectName,
      buildingType: proj.buildingType,
      floors: proj.floors,
      currentStageIndex: proj.currentStageIndex,
      currentStageName: proj.currentStageName,
      stageProgress01: proj.stageProgress01,
      isPaused: proj.isPaused,
      isCompleted: proj.isCompleted,
      seqTick: proj.seqTick,
      myRole: requesterMember?.role ?? 'None',
      myPermissions: requesterMember ? this.getPermissionsForRole(requesterMember.role) : null,
      members: members.filter((m) => m.status !== 'Left').map((m) => ({
        ...m,
        permissions: this.getPermissionsForRole(m.role),
      })),
      tasks: tasks.map((t) => ({
        ...t,
        workRecords: (() => {
          try { return JSON.parse(t.workRecordsJson || '[]'); } catch { return []; }
        })(),
      })),
      sharedMaterials: materials,
      equipmentReservations: equipment,
      activities,
      isSimulated: false,
    };
  }

  async listProjectsForPlayer(playerId: string) {
    const all = this.useDb && this.projectRepo
      ? await this.projectRepo.find()
      : Array.from(this.memProjects.values());
    const out = [];
    for (const p of all) {
      const members = await this.getProjectMembers(p.projectId);
      const isMemberOrInvited = p.ownerId === playerId || members.some((m) => m.playerId === playerId && m.status !== 'Left');
      if (isMemberOrInvited) {
        out.push(await this.buildProjectSnapshot(p.projectId, playerId));
      }
    }
    return out;
  }

  async createCoopProject(
    ownerId: string,
    dto: { plotId: string; projectName?: string; buildingType?: string; floors?: number },
  ) {
    const plotId = (dto.plotId || '').trim();
    if (!plotId) throw new BadRequestException('Valid plotId required.');

    const plot = await this.economy.findPlotById(plotId);
    if (!plot) throw new NotFoundException(`Plot '${plotId}' does not exist.`);
    if (plot.ownerId !== ownerId) {
      throw new ForbiddenException(`Only the authorized owner of plot '${plotId}' can start a cooperative project session.`);
    }

    const existingList = this.useDb && this.projectRepo ? await this.projectRepo.find() : Array.from(this.memProjects.values());
    const existingActive = existingList.find((x) => x.plotId === plotId && !x.isCompleted);
    if (existingActive) {
      return this.buildProjectSnapshot(existingActive.projectId, ownerId);
    }

    const ownerProf = this.mpSessions.getOwnProfile(ownerId);
    const projectId = `COOP-${crypto.randomBytes(4).toString('hex').toUpperCase()}`;
    const project: CoopConstructionProjectEntity = {
      projectId,
      plotId,
      ownerId,
      ownerName: ownerProf.displayName || ownerProf.username,
      projectName: (dto.projectName || `${plot.displayName} Co-op Build`).trim().slice(0, 120),
      buildingType: (dto.buildingType || plot.zone || 'Residential').slice(0, 32),
      floors: Math.min(12, Math.max(1, Math.floor(Number(dto.floors || 2)))),
      currentStageIndex: 0,
      currentStageName: COOP_STAGE_SPECS[0].stageName,
      stageProgress01: 0,
      isPaused: false,
      isCompleted: false,
      seqTick: 1,
      sharedMaterialsJson: JSON.stringify({ Concrete: 30, Cement: 30, Sand: 30, Aggregate: 30, Steel: 25, Bricks: 40, Wood: 25, Tiles: 20, Pipes: 20, Wires: 20, Paint: 20, Glass: 15 }),
      equipmentReservationsJson: '[]',
      createdAt: new Date(),
      updatedAt: new Date(),
    };

    const ownerMember: CoopProjectMemberEntity = {
      id: `${projectId}:${ownerId}`,
      projectId,
      playerId: ownerId,
      username: ownerProf.displayName || ownerProf.username,
      profession: ownerProf.primaryProfession || 'CivilEngineer',
      role: 'Owner',
      responsibility: 'Project Owner & Final Authority',
      status: 'Active',
      joinedAt: new Date(),
      lastActiveAt: new Date(),
    };

    await this.saveProjectEntity(project);
    await this.saveMemberEntity(ownerMember);

    for (const spec of COOP_STAGE_SPECS) {
      const t: CoopConstructionTaskEntity = {
        taskId: `TASK-${projectId.slice(-4)}-${spec.stageIndex + 1}`,
        projectId,
        stageIndex: spec.stageIndex,
        stageName: spec.stageName,
        title: spec.title,
        requiredProfession: spec.profession,
        assignedPlayerId: null,
        assignedPlayerName: null,
        status: 'Pending',
        progress01: 0,
        startedAtUtc: null,
        completedAtUtc: null,
        workRecordsJson: '[]',
        seqTick: 1,
      };
      await this.saveTaskEntity(t);
    }

    this.pushActivity(projectId, ownerId, ownerMember.username, `Created cooperative project '${project.projectName}' on ${plotId}.`);
    return this.buildProjectSnapshot(projectId, ownerId);
  }

  async invitePlayer(
    actorId: string,
    projectId: string,
    dto: { targetPlayerId: string; role?: CoopRole; responsibility?: string },
  ) {
    const { project, member: inviter } = await this.requireAuthorizedMember(projectId, actorId, 'canManageTeam');
    const targetId = (dto.targetPlayerId || '').trim();
    if (!targetId) throw new BadRequestException('targetPlayerId required.');
    await this.economy.getPlayer(targetId);

    const reqRole: CoopRole = dto.role && ROLE_PERMISSIONS[dto.role] && dto.role !== 'Owner' ? dto.role : 'Worker';
    const targetProf = this.mpSessions.getOwnProfile(targetId);
    const members = await this.getProjectMembers(projectId);
    let existing = members.find((m) => m.playerId === targetId);

    if (existing && existing.status === 'Active') {
      throw new ConflictException(`Player '${targetProf.displayName}' is already active in this project.`);
    }

    existing = {
      id: `${projectId}:${targetId}`,
      projectId,
      playerId: targetId,
      username: targetProf.displayName || targetProf.username,
      profession: targetProf.primaryProfession || 'Mason',
      role: reqRole,
      responsibility: (dto.responsibility || `${reqRole} execution on ${project.plotId}`).slice(0, 160),
      status: 'Invited',
      joinedAt: new Date(),
      lastActiveAt: new Date(),
    };
    await this.saveMemberEntity(existing);
    project.seqTick += 1;
    await this.saveProjectEntity(project);
    this.pushActivity(projectId, actorId, inviter.username, `Invited ${existing.username} as ${reqRole}.`);
    return { member: existing, snapshot: await this.buildProjectSnapshot(projectId, actorId) };
  }

  async joinProject(playerId: string, projectId: string) {
    const project = await this.getProjectEntity(projectId);
    const members = await this.getProjectMembers(projectId);
    const existing = members.find((m) => m.playerId === playerId);
    if (!existing || existing.status === 'Left') {
      throw new ForbiddenException('Joining requires an invitation from an authorized project Owner or ProjectManager.');
    }
    const prof = this.mpSessions.getOwnProfile(playerId);
    existing.status = 'Active';
    existing.username = prof.displayName || prof.username;
    existing.profession = prof.primaryProfession || existing.profession;
    await this.saveMemberEntity(existing);
    project.seqTick += 1;
    await this.saveProjectEntity(project);
    this.pushActivity(projectId, playerId, existing.username, `${existing.username} (${existing.role}) joined/reconnected to project.`);
    return this.buildProjectSnapshot(projectId, playerId);
  }

  async leaveProject(playerId: string, projectId: string) {
    const { project, member } = await this.requireAuthorizedMember(projectId, playerId);
    if (member.role === 'Owner' || project.ownerId === playerId) {
      throw new BadRequestException('Project Owner cannot abandon ownership while cooperative project is active.');
    }
    member.status = 'Left';
    await this.saveMemberEntity(member);
    this.pushActivity(projectId, playerId, member.username, `${member.username} left the cooperative project.`);
    return this.buildProjectSnapshot(projectId, playerId);
  }

  async updateMemberRole(
    actorId: string,
    projectId: string,
    targetPlayerId: string,
    dto: { role: CoopRole; responsibility?: string },
  ) {
    const { member: actor } = await this.requireAuthorizedMember(projectId, actorId, 'canManageTeam');
    if (!dto.role || !ROLE_PERMISSIONS[dto.role] || dto.role === 'Owner') {
      throw new BadRequestException('Invalid assignable cooperative role.');
    }
    const members = await this.getProjectMembers(projectId);
    const target = members.find((m) => m.playerId === targetPlayerId && m.status !== 'Left');
    if (!target) throw new NotFoundException('Target project member not found.');
    if (target.role === 'Owner') throw new ForbiddenException('Cannot demote the Project Owner.');

    target.role = dto.role;
    if (dto.responsibility) target.responsibility = dto.responsibility.trim().slice(0, 160);
    await this.saveMemberEntity(target);
    this.pushActivity(projectId, actorId, actor.username, `Updated ${target.username} role to ${dto.role}.`);
    return this.buildProjectSnapshot(projectId, actorId);
  }

  async assignTask(actorId: string, projectId: string, taskId: string, assigneePlayerId: string) {
    return this.withLock(`assign:${projectId}:${taskId}`, async () => {
      const { member: actor } = await this.requireAuthorizedMember(projectId, actorId, 'canAssignTasks');
      const members = await this.getProjectMembers(projectId);
      const assignee = members.find((m) => m.playerId === assigneePlayerId && (m.status === 'Active' || m.status === 'Reconnecting'));
      if (!assignee) throw new BadRequestException('Assignee must be an active member of this project.');

      const tasks = await this.getProjectTasks(projectId);
      const task = tasks.find((t) => t.taskId === taskId);
      if (!task) throw new NotFoundException(`Task '${taskId}' not found.`);
      if (task.status === 'Completed') throw new ConflictException('Task is already completed.');

      task.assignedPlayerId = assignee.playerId;
      task.assignedPlayerName = assignee.username;
      task.seqTick += 1;
      await this.saveTaskEntity(task);
      this.pushActivity(projectId, actorId, actor.username, `Assigned '${task.stageName}' task to ${assignee.username}.`);
      return this.buildProjectSnapshot(projectId, actorId);
    });
  }

  async setPauseState(actorId: string, projectId: string, paused: boolean) {
    return this.withLock(`stage:${projectId}`, async () => {
      const { project, member } = await this.requireAuthorizedMember(projectId, actorId, 'canPauseResume');
      if (project.isCompleted) throw new ConflictException('Completed projects cannot be paused or resumed.');
      project.isPaused = paused;
      project.seqTick += 1;
      await this.saveProjectEntity(project);
      this.pushActivity(projectId, actorId, member.username, paused ? 'Paused cooperative construction.' : 'Resumed cooperative construction.');
      return this.buildProjectSnapshot(projectId, actorId);
    });
  }

  async allocateSharedMaterial(
    actorId: string,
    projectId: string,
    dto: { material: string; quantity: number },
    idempotencyKey?: string,
  ) {
    const idem = idempotencyKey ? `mat_alloc:${projectId}:${idempotencyKey}` : null;
    if (idem && this.idempotencyCache.has(idem)) {
      return this.buildProjectSnapshot(projectId, actorId);
    }

    return this.withLock(`mat:${projectId}`, async () => {
      const { project, member } = await this.requireAuthorizedMember(projectId, actorId, 'canPurchaseMaterials');
      const mat = (dto.material || '').trim();
      const qty = Math.floor(Number(dto.quantity || 0));
      if (!mat || qty <= 0 || qty > 500) {
        throw new BadRequestException('Invalid material or quantity (1..500).');
      }

      // Deduct directly from actor's authoritative warehouse inventory (prevents free material injection)
      await this.economy.consumeInventoryForCoop(actorId, mat, qty);

      const mats = this.parseMaterials(project.sharedMaterialsJson);
      mats[mat] = (mats[mat] || 0) + qty;
      project.sharedMaterialsJson = JSON.stringify(mats);
      project.seqTick += 1;
      await this.saveProjectEntity(project);
      this.pushActivity(projectId, actorId, member.username, `Allocated +${qty}x ${mat} from warehouse to shared stockpile.`);
      const snap = await this.buildProjectSnapshot(projectId, actorId);
      if (idem) this.idempotencyCache.set(idem, snap);
      return snap;
    });
  }

  async consumeSharedMaterial(
    actorId: string,
    projectId: string,
    dto: { material: string; quantity: number; reason?: string },
    idempotencyKey?: string,
  ) {
    const idem = idempotencyKey ? `mat_use:${projectId}:${idempotencyKey}` : null;
    if (idem && this.idempotencyCache.has(idem)) {
      throw new ConflictException('Duplicate material consumption blocked by idempotency lock.');
    }

    return this.withLock(`mat:${projectId}`, async () => {
      const { project, member } = await this.requireAuthorizedMember(projectId, actorId, 'canRecordWork');
      const mat = (dto.material || '').trim();
      const qty = Math.floor(Number(dto.quantity || 0));
      if (!mat || qty <= 0) throw new BadRequestException('Valid positive material quantity required.');

      const mats = this.parseMaterials(project.sharedMaterialsJson);
      const avail = mats[mat] || 0;
      if (avail < qty) {
        throw new ConflictException(`Insufficient shared ${mat} (${avail}/${qty} available).`);
      }

      mats[mat] = avail - qty;
      project.sharedMaterialsJson = JSON.stringify(mats);
      project.seqTick += 1;
      await this.saveProjectEntity(project);
      if (idem) this.idempotencyCache.set(idem, true);
      this.pushActivity(projectId, actorId, member.username, `Consumed ${qty}x ${mat} (${dto.reason || project.currentStageName}).`);
      return this.buildProjectSnapshot(projectId, actorId);
    });
  }

  async reserveEquipment(
    actorId: string,
    projectId: string,
    dto: { equipmentId: string; equipmentName: string; requiredProfession?: string; operatorPlayerId?: string },
  ) {
    const eqId = (dto.equipmentId || '').trim();
    if (!eqId) throw new BadRequestException('equipmentId required.');

    return this.withLock(`equip:${eqId}`, async () => {
      const { project, member } = await this.requireAuthorizedMember(projectId, actorId, 'canOperateEquipment');

      // Ensure exclusive equipment is NOT already reserved on ANY active cooperative project!
      const allProjects = this.useDb && this.projectRepo ? await this.projectRepo.find() : Array.from(this.memProjects.values());
      for (const other of allProjects) {
        if (other.isCompleted) continue;
        const list = this.parseEquipment(other.equipmentReservationsJson);
        if (list.some((e) => e.equipmentId === eqId)) {
          throw new ConflictException(`Equipment '${dto.equipmentName || eqId}' is exclusively locked on project '${other.projectName}'.`);
        }
      }

      const members = await this.getProjectMembers(projectId);
      const op = dto.operatorPlayerId
        ? members.find((m) => m.playerId === dto.operatorPlayerId && m.status !== 'Left')
        : member;
      if (!op) throw new BadRequestException('Assigned operator must belong to the project.');

      const eqList = this.parseEquipment(project.equipmentReservationsJson);
      eqList.push({
        equipmentId: eqId,
        equipmentName: (dto.equipmentName || eqId).trim().slice(0, 80),
        requiredProfession: dto.requiredProfession || 'ExcavatorOperator',
        assignedOperatorId: op.playerId,
        assignedOperatorName: op.username,
        reservedByPlayerId: actorId,
        reservedAtUtc: new Date().toISOString(),
      });
      project.equipmentReservationsJson = JSON.stringify(eqList);
      project.seqTick += 1;
      await this.saveProjectEntity(project);
      this.pushActivity(projectId, actorId, member.username, `Reserved exclusive equipment '${dto.equipmentName || eqId}' for ${op.username}.`);
      return this.buildProjectSnapshot(projectId, actorId);
    });
  }

  async releaseEquipment(actorId: string, projectId: string, equipmentId: string) {
    return this.withLock(`equip:${equipmentId}`, async () => {
      const { project, member } = await this.requireAuthorizedMember(projectId, actorId, 'canOperateEquipment');
      const eqList = this.parseEquipment(project.equipmentReservationsJson);
      const idx = eqList.findIndex((e) => e.equipmentId === equipmentId);
      if (idx < 0) throw new NotFoundException(`Equipment reservation '${equipmentId}' not found.`);

      const removed = eqList.splice(idx, 1)[0];
      project.equipmentReservationsJson = JSON.stringify(eqList);
      project.seqTick += 1;
      await this.saveProjectEntity(project);
      this.pushActivity(projectId, actorId, member.username, `Released equipment '${removed.equipmentName}'.`);
      return this.buildProjectSnapshot(projectId, actorId);
    });
  }

  async recordTaskProgress(
    actorId: string,
    projectId: string,
    taskId: string,
    dto: { deltaProgress01: number; summary?: string },
    idempotencyKey?: string,
  ) {
    const idem = idempotencyKey ? `task_prog:${projectId}:${taskId}:${idempotencyKey}` : null;
    if (idem && this.idempotencyCache.has(idem)) {
      return this.buildProjectSnapshot(projectId, actorId);
    }

    return this.withLock(`task:${projectId}:${taskId}`, async () => {
      const { project, member } = await this.requireAuthorizedMember(projectId, actorId, 'canRecordWork');
      if (project.isPaused) throw new ConflictException('Project is paused. Resume before performing construction work.');
      if (project.isCompleted) throw new ConflictException('Project is already completed.');

      const tasks = await this.getProjectTasks(projectId);
      const task = tasks.find((t) => t.taskId === taskId);
      if (!task) throw new NotFoundException(`Task '${taskId}' not found.`);
      if (task.status === 'Completed') {
        throw new ConflictException(`Task '${task.stageName}' is already completed (duplicate completion blocked).`);
      }
      if (task.stageIndex > project.currentStageIndex) {
        throw new ConflictException(`Stage gating: complete '${project.currentStageName}' before advancing '${task.stageName}'.`);
      }
      if (task.assignedPlayerId && task.assignedPlayerId !== actorId && !this.getPermissionsForRole(member.role).canAssignTasks) {
        throw new ForbiddenException(`Task is assigned to ${task.assignedPlayerName}.`);
      }

      const delta = Math.min(1.0, Math.max(0.05, Number(dto.deltaProgress01 || 0.25)));
      if (!Number.isFinite(delta)) throw new BadRequestException('Invalid work progress delta.');

      const now = new Date().toISOString();
      if (!task.startedAtUtc) task.startedAtUtc = now;

      let logs: CoopWorkLogEntry[] = [];
      try { logs = JSON.parse(task.workRecordsJson || '[]'); } catch { logs = []; }
      logs.unshift({
        logId: `WORK-${crypto.randomBytes(3).toString('hex').toUpperCase()}`,
        playerId: actorId,
        playerName: member.username,
        delta01: Number(delta.toFixed(2)),
        summary: (dto.summary || `Executed ${task.stageName} work`).trim().slice(0, 140),
        approved: this.getPermissionsForRole(member.role).canApproveWork,
        timestampUtc: now,
      });

      task.progress01 = Math.min(1.0, Math.round((task.progress01 + delta) * 1000) / 1000);
      task.workRecordsJson = JSON.stringify(logs.slice(0, 20));
      task.seqTick += 1;

      let stageAdvanced = false;
      if (task.progress01 >= 1.0) {
        task.progress01 = 1.0;
        task.status = 'Completed';
        task.completedAtUtc = now;

        if (task.stageIndex === project.currentStageIndex) {
          if (project.currentStageIndex < COOP_STAGE_SPECS.length - 1) {
            project.currentStageIndex += 1;
            project.currentStageName = COOP_STAGE_SPECS[project.currentStageIndex].stageName;
            project.stageProgress01 = 0;
            stageAdvanced = true;
          } else {
            project.stageProgress01 = 1.0;
          }
        }
      } else {
        task.status = 'InProgress';
        if (task.stageIndex === project.currentStageIndex) {
          project.stageProgress01 = task.progress01;
        }
      }

      project.seqTick += 1;
      await this.saveTaskEntity(task);
      await this.saveProjectEntity(project);

      this.pushActivity(
        projectId,
        actorId,
        member.username,
        task.status === 'Completed'
          ? `Completed '${task.stageName}'${stageAdvanced ? ` -> Stage advanced to ${project.currentStageName}` : ''}.`
          : `Recorded work on '${task.stageName}' (${Math.round(task.progress01 * 100)}%).`,
      );

      const snapshot = await this.buildProjectSnapshot(projectId, actorId);
      if (idem) this.idempotencyCache.set(idem, snapshot);
      return snapshot;
    });
  }

  async runAuthorizedInspectionAndCompleteIfReady(actorId: string, projectId: string) {
    return this.withLock(`stage:${projectId}`, async () => {
      const { project, member } = await this.requireAuthorizedMember(projectId, actorId, 'canRunInspections');
      const tasks = await this.getProjectTasks(projectId);
      const incomplete = tasks.filter((t) => t.status !== 'Completed');
      if (incomplete.length > 0) {
        throw new ConflictException(`Inspection cannot certify completion: ${incomplete.length} task(s) remain incomplete (${incomplete[0].stageName}).`);
      }

      project.isCompleted = true;
      project.isPaused = false;
      project.stageProgress01 = 1.0;
      project.seqTick += 1;
      await this.saveProjectEntity(project);
      this.pushActivity(projectId, actorId, member.username, `Authorized final inspection passed — Cooperative build completed!`);
      return this.buildProjectSnapshot(projectId, actorId);
    });
  }

  async markPlayerReconnectingAcrossProjects(playerId: string, reconnecting: boolean): Promise<string[]> {
    const affected: string[] = [];
    const allProjects = this.useDb && this.projectRepo ? await this.projectRepo.find() : Array.from(this.memProjects.values());
    for (const p of allProjects) {
      const members = await this.getProjectMembers(p.projectId);
      const m = members.find((x) => x.playerId === playerId && x.status !== 'Left' && x.status !== 'Invited');
      if (m) {
        m.status = reconnecting ? 'Reconnecting' : 'Active';
        await this.saveMemberEntity(m);
        affected.push(p.projectId);
      }
    }
    return affected;
  }

  async isActiveProjectMember(projectId: string, playerId: string): Promise<boolean> {
    try {
      const members = await this.getProjectMembers(projectId);
      return members.some((m) => m.playerId === playerId && (m.status === 'Active' || m.status === 'Reconnecting'));
    } catch {
      return false;
    }
  }

  async isActiveProjectMemberByPlot(plotId: string, playerId: string): Promise<boolean> {
    try {
      const all = this.useDb && this.projectRepo
        ? await this.projectRepo.find({ where: { plotId, isCompleted: false } })
        : Array.from(this.memProjects.values()).filter((p) => p.plotId === plotId && !p.isCompleted);
      for (const proj of all) {
        if (await this.isActiveProjectMember(proj.projectId, playerId)) return true;
      }
      return false;
    } catch {
      return false;
    }
  }

  async buildProjectSnapshotAuthorized(projectId: string, viewerPlayerId: string) {
    const members = await this.getProjectMembers(projectId);
    const isMember = members.some((m) => m.playerId === viewerPlayerId && (m.status === 'Active' || m.status === 'Reconnecting' || m.status === 'Invited'));
    const project = await this.getProjectEntity(projectId);
    if (!isMember && project.ownerId !== viewerPlayerId) {
      throw new ForbiddenException('Access denied: only project members can inspect this cooperative project.');
    }
    return this.buildProjectSnapshot(projectId, viewerPlayerId);
  }

  async countCompletedProjectsForMembers(playerIds: string[]): Promise<number> {
    if (!playerIds || playerIds.length === 0) return 0;
    const all = this.useDb && this.projectRepo ? await this.projectRepo.find() : Array.from(this.memProjects.values());
    const idSet = new Set(playerIds);
    return all.filter((p) => p.isCompleted && idSet.has(p.ownerId)).length;
  }
}
