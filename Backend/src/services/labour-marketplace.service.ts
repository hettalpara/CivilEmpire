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
import { Repository } from 'typeorm';
import { isPostgresRequired } from '../config/env.config';
import {
  EmployerJobPostingEntity,
  EmploymentContractEntity,
  EmploymentWorkRecordEntity,
  JobBidApplicationEntity,
  OnlineWorkerProfileEntity,
} from '../database/entities';
import { EconomyService } from './economy.service';
import { MultiplayerSessionService } from './multiplayer-session.service';

export interface PublicWorkHistoryEntry {
  contractId: string;
  jobTitle: string;
  employerName: string;
  plotId: string;
  profession: string;
  earnedAmount: number;
  rating: number;
  completedUtc: string;
}

export interface PublishWorkerProfileDto {
  profession?: string;
  skills?: string[];
  experienceYears?: number;
  availabilityStatus?: 'Available' | 'Busy' | 'Offline';
  expectedWage?: number;
  preferredPaymentType?: 'Hourly' | 'Daily' | 'ProjectBased';
  portfolioSummary?: string;
}

export interface CreateJobPostingDto {
  title: string;
  description: string;
  projectId?: string;
  plotId: string;
  requiredProfession: string;
  requiredSkillLevel?: number;
  requiredExperienceYears?: number;
  workersNeeded?: number;
  paymentType?: 'Hourly' | 'Daily' | 'ProjectBased';
  offeredWage: number;
  estimatedDurationDays?: number;
  location?: string;
  requiredStartDateUtc?: string;
}

@Injectable()
export class LabourMarketplaceService {
  private readonly memWorkers = new Map<string, OnlineWorkerProfileEntity>();
  private readonly memJobs = new Map<string, EmployerJobPostingEntity>();
  private readonly memBids = new Map<string, JobBidApplicationEntity>();
  private readonly memContracts = new Map<string, EmploymentContractEntity>();
  private readonly memWorkRecords = new Map<string, EmploymentWorkRecordEntity>();

  // In-process locks + idempotency + rate limits
  private readonly activeAcceptLocks = new Set<string>();
  private readonly processedIdempotency = new Map<string, unknown>();
  private readonly rateBuckets = new Map<string, number[]>();

  constructor(
    private readonly economy: EconomyService,
    private readonly mpSessions: MultiplayerSessionService,
    @Optional() @InjectRepository(OnlineWorkerProfileEntity) private readonly workerRepo?: Repository<OnlineWorkerProfileEntity>,
    @Optional() @InjectRepository(EmployerJobPostingEntity) private readonly jobRepo?: Repository<EmployerJobPostingEntity>,
    @Optional() @InjectRepository(JobBidApplicationEntity) private readonly bidRepo?: Repository<JobBidApplicationEntity>,
    @Optional() @InjectRepository(EmploymentContractEntity) private readonly contractRepo?: Repository<EmploymentContractEntity>,
    @Optional() @InjectRepository(EmploymentWorkRecordEntity) private readonly workRepo?: Repository<EmploymentWorkRecordEntity>,
  ) {}

  private enforceRateLimit(playerId: string, actionKey: string, maxPerMinute = 45): void {
    const bucketKey = `${playerId}:${actionKey}`;
    const now = Date.now();
    const recent = (this.rateBuckets.get(bucketKey) || []).filter((ts) => now - ts < 60_000);
    if (recent.length >= maxPerMinute) {
      throw new HttpException('Rate limit exceeded for marketplace operation. Please wait.', HttpStatus.TOO_MANY_REQUESTS);
    }
    recent.push(now);
    this.rateBuckets.set(bucketKey, recent);
  }

  private get dbWorkersAvailable(): boolean {
    const ready = Boolean(this.workerRepo && this.workerRepo.manager?.connection?.isInitialized);
    if (!ready && isPostgresRequired()) {
      throw new InternalServerErrorException('USE_POSTGRES=true but LabourMarketplaceService PostgreSQL repository is uninitialized.');
    }
    return ready;
  }

  private redactWorkerProfile(w: OnlineWorkerProfileEntity) {
    let history: PublicWorkHistoryEntry[] = [];
    try {
      history = JSON.parse(w.workHistoryJson || '[]');
    } catch {
      history = [];
    }
    return {
      playerId: w.playerId,
      username: w.username,
      profession: w.profession,
      skills: (w.skillsCsv || '').split(',').map((s) => s.trim()).filter(Boolean),
      experienceYears: w.experienceYears,
      level: w.level,
      xp: w.xp,
      rating: Number(w.rating.toFixed(2)),
      ratingCount: w.ratingCount,
      completedJobsCount: w.completedJobsCount,
      availabilityStatus: w.availabilityStatus,
      expectedWage: w.expectedWage,
      preferredPaymentType: w.preferredPaymentType,
      employmentStatus: w.employmentStatus,
      activeContractId: w.activeContractId,
      portfolioSummary: w.portfolioSummary,
      workHistory: history,
      isSimulated: false,
      isOnlinePlayer: true,
    };
  }

  private async getOrInitWorkerEntity(playerId: string): Promise<OnlineWorkerProfileEntity> {
    const profile = this.mpSessions.getOwnProfile(playerId);
    let existing = this.dbWorkersAvailable && this.workerRepo
      ? await this.workerRepo.findOne({ where: { playerId } })
      : this.memWorkers.get(playerId);

    if (!existing) {
      existing = {
        playerId,
        username: profile.displayName || profile.username,
        profession: profile.primaryProfession || 'CivilEngineer',
        skillsCsv: `${profile.primaryProfession || 'CivilEngineer'}, SafetyCompliance`,
        experienceYears: Math.max(1, profile.level),
        level: Math.max(1, profile.level),
        xp: Math.max(0, profile.xp),
        rating: 4.5,
        ratingCount: 0,
        completedJobsCount: 0,
        availabilityStatus: 'Available',
        expectedWage: 360,
        preferredPaymentType: 'Daily',
        employmentStatus: 'Available',
        activeContractId: null,
        portfolioSummary: profile.bio || 'Verified online CivilEmpire builder.',
        workHistoryJson: '[]',
        updatedAt: new Date(),
      };
      if (this.dbWorkersAvailable && this.workerRepo) {
        await this.workerRepo.save(existing);
      } else {
        this.memWorkers.set(playerId, existing);
      }
    }
    return existing;
  }

  private async saveWorkerEntity(entity: OnlineWorkerProfileEntity): Promise<OnlineWorkerProfileEntity> {
    entity.updatedAt = new Date();
    if (this.dbWorkersAvailable && this.workerRepo) {
      return this.workerRepo.save(entity);
    }
    this.memWorkers.set(entity.playerId, entity);
    return entity;
  }

  async publishOrUpdateWorkerProfile(playerId: string, dto: PublishWorkerProfileDto) {
    this.enforceRateLimit(playerId, 'worker_profile');
    const entity = await this.getOrInitWorkerEntity(playerId);
    const sessionProf = this.mpSessions.getOwnProfile(playerId);
    entity.username = sessionProf.displayName || sessionProf.username;

    if (dto.profession && dto.profession.trim()) {
      entity.profession = dto.profession.trim().slice(0, 48);
    }
    if (Array.isArray(dto.skills)) {
      entity.skillsCsv = dto.skills.map((s) => String(s).trim()).filter(Boolean).slice(0, 8).join(', ').slice(0, 240);
    }
    if (typeof dto.experienceYears === 'number' && Number.isFinite(dto.experienceYears)) {
      entity.experienceYears = Math.min(40, Math.max(0, Math.floor(dto.experienceYears)));
    }
    if (dto.availabilityStatus && ['Available', 'Busy', 'Offline'].includes(dto.availabilityStatus)) {
      if (entity.activeContractId && dto.availabilityStatus === 'Available') {
        throw new ConflictException('Cannot set availability to Available while employed on an active contract.');
      }
      entity.availabilityStatus = dto.availabilityStatus;
    }
    if (typeof dto.expectedWage === 'number' && Number.isFinite(dto.expectedWage)) {
      if (dto.expectedWage < 20 || dto.expectedWage > 100_000) {
        throw new BadRequestException('Expected wage must be between 20 and 100,000.');
      }
      entity.expectedWage = Math.round(dto.expectedWage * 100) / 100;
    }
    if (dto.preferredPaymentType && ['Hourly', 'Daily', 'ProjectBased'].includes(dto.preferredPaymentType)) {
      entity.preferredPaymentType = dto.preferredPaymentType;
    }
    if (typeof dto.portfolioSummary === 'string') {
      entity.portfolioSummary = dto.portfolioSummary.trim().slice(0, 400);
    }

    // Never allow client DTOs to override server-computed rating, xp, level, or completedJobsCount!
    await this.saveWorkerEntity(entity);
    return this.redactWorkerProfile(entity);
  }

  async searchWorkers(query: {
    username?: string;
    profession?: string;
    skill?: string;
    minRating?: number;
    maxWage?: number;
    availability?: string;
  }) {
    const all = this.dbWorkersAvailable && this.workerRepo
      ? await this.workerRepo.find()
      : Array.from(this.memWorkers.values());

    const uname = (query.username || '').trim().toLowerCase();
    const prof = (query.profession || '').trim().toLowerCase();
    const skill = (query.skill || '').trim().toLowerCase();
    const minRating = Number.isFinite(query.minRating) ? Number(query.minRating) : 0;
    const maxWage = Number.isFinite(query.maxWage) && Number(query.maxWage) > 0 ? Number(query.maxWage) : Number.MAX_SAFE_INTEGER;
    const avail = (query.availability || '').trim().toLowerCase();

    return all
      .filter((w) => {
        if (uname && !w.username.toLowerCase().includes(uname)) return false;
        if (prof && w.profession.toLowerCase() !== prof) return false;
        if (skill && !w.skillsCsv.toLowerCase().includes(skill)) return false;
        if (w.rating < minRating) return false;
        if (w.expectedWage > maxWage) return false;
        if (avail && w.availabilityStatus.toLowerCase() !== avail) return false;
        return true;
      })
      .sort((a, b) => b.rating - a.rating || b.level - a.level)
      .map((w) => this.redactWorkerProfile(w));
  }

  async getPublicWorkerProfile(targetPlayerId: string) {
    const w = this.dbWorkersAvailable && this.workerRepo
      ? await this.workerRepo.findOne({ where: { playerId: targetPlayerId } })
      : this.memWorkers.get(targetPlayerId);
    if (!w) {
      throw new NotFoundException(`Worker profile '${targetPlayerId}' not found.`);
    }
    return this.redactWorkerProfile(w);
  }

  private async verifyEmployerProjectAuthority(employerId: string, plotId: string): Promise<void> {
    const cleanPlot = (plotId || '').trim();
    if (!cleanPlot) throw new BadRequestException('Job posting requires a valid plotId.');

    const plot = await this.economy.findPlotById(cleanPlot);
    if (!plot) {
      throw new NotFoundException(`Plot '${cleanPlot}' does not exist.`);
    }
    if (plot.ownerId !== employerId) {
      throw new ForbiddenException(`Only the authorized owner of plot '${cleanPlot}' can publish construction jobs for it.`);
    }
  }

  async createJobPosting(employerId: string, dto: CreateJobPostingDto) {
    this.enforceRateLimit(employerId, 'create_job');
    await this.economy.getPlayer(employerId);
    await this.verifyEmployerProjectAuthority(employerId, dto.plotId);

    const title = (dto.title || '').trim().slice(0, 120);
    const description = (dto.description || '').trim().slice(0, 800);
    if (title.length < 3) throw new BadRequestException('Job title must be at least 3 characters.');
    if (description.length < 5) throw new BadRequestException('Job description must be at least 5 characters.');

    const offeredWage = Math.round(Number(dto.offeredWage || 0) * 100) / 100;
    if (!Number.isFinite(offeredWage) || offeredWage < 20 || offeredWage > 250_000) {
      throw new BadRequestException('Offered wage must be between 20 and 250,000.');
    }

    const workersNeeded = Math.min(12, Math.max(1, Math.floor(Number(dto.workersNeeded || 1))));
    const durationDays = Math.min(90, Math.max(1, Math.floor(Number(dto.estimatedDurationDays || 3))));
    const paymentType = dto.paymentType && ['Hourly', 'Daily', 'ProjectBased'].includes(dto.paymentType)
      ? dto.paymentType
      : 'Daily';

    const employerProfile = this.mpSessions.getOwnProfile(employerId);
    const job: EmployerJobPostingEntity = {
      jobId: `JOB-${crypto.randomBytes(4).toString('hex').toUpperCase()}`,
      employerId,
      employerName: employerProfile.displayName || employerProfile.username,
      title,
      description,
      projectId: (dto.projectId || `PROJ-${dto.plotId}`).trim().slice(0, 64),
      plotId: dto.plotId.trim().slice(0, 48),
      requiredProfession: (dto.requiredProfession || 'CivilEngineer').trim().slice(0, 48),
      requiredSkillLevel: Math.min(10, Math.max(1, Math.floor(Number(dto.requiredSkillLevel || 1)))),
      requiredExperienceYears: Math.min(30, Math.max(0, Math.floor(Number(dto.requiredExperienceYears || 0)))),
      workersNeeded,
      workersHiredCount: 0,
      paymentType,
      offeredWage,
      estimatedDurationDays: durationDays,
      location: (dto.location || `${dto.plotId} Construction Site`).trim().slice(0, 120),
      requiredStartDateUtc: dto.requiredStartDateUtc || new Date().toISOString(),
      status: 'Open',
      createdAt: new Date(),
    };

    if (this.dbWorkersAvailable && this.jobRepo) {
      return this.jobRepo.save(job);
    }
    this.memJobs.set(job.jobId, job);
    return job;
  }

  async editJobPosting(employerId: string, jobId: string, dto: Partial<CreateJobPostingDto> & { status?: string }) {
    const job = await this.getJobById(jobId);
    if (job.employerId !== employerId) {
      throw new ForbiddenException('Only the job owner can edit or cancel this job.');
    }
    if (dto.title && dto.title.trim().length >= 3) job.title = dto.title.trim().slice(0, 120);
    if (dto.description && dto.description.trim().length >= 5) job.description = dto.description.trim().slice(0, 800);
    if (typeof dto.offeredWage === 'number' && Number.isFinite(dto.offeredWage) && dto.offeredWage >= 20) {
      job.offeredWage = Math.round(dto.offeredWage * 100) / 100;
    }
    if (dto.status && ['Open', 'Cancelled', 'Closed'].includes(dto.status)) {
      job.status = dto.status as EmployerJobPostingEntity['status'];
    }
    if (this.dbWorkersAvailable && this.jobRepo) return this.jobRepo.save(job);
    this.memJobs.set(job.jobId, job);
    return job;
  }

  async listJobs(filters: { profession?: string; status?: string; employerId?: string; paymentType?: string; search?: string }) {
    const all = this.dbWorkersAvailable && this.jobRepo
      ? await this.jobRepo.find()
      : Array.from(this.memJobs.values());
    const prof = (filters.profession || '').trim().toLowerCase();
    const st = (filters.status || '').trim().toLowerCase();
    const pt = (filters.paymentType || '').trim().toLowerCase();
    const q = (filters.search || '').trim().toLowerCase();
    return all
      .filter((j) => {
        if (filters.employerId && j.employerId !== filters.employerId) return false;
        if (prof && j.requiredProfession.toLowerCase() !== prof) return false;
        if (st && j.status.toLowerCase() !== st) return false;
        if (pt && j.paymentType.toLowerCase() !== pt) return false;
        if (q && !j.title.toLowerCase().includes(q) && !j.description.toLowerCase().includes(q) && !j.plotId.toLowerCase().includes(q)) return false;
        return true;
      })
      .sort((a, b) => new Date(b.createdAt).getTime() - new Date(a.createdAt).getTime());
  }

  async getJobById(jobId: string): Promise<EmployerJobPostingEntity> {
    const job = this.dbWorkersAvailable && this.jobRepo
      ? await this.jobRepo.findOne({ where: { jobId } })
      : this.memJobs.get(jobId);
    if (!job) throw new NotFoundException(`Job '${jobId}' not found.`);
    return job;
  }

  private async getBidById(bidId: string): Promise<JobBidApplicationEntity> {
    const bid = this.dbWorkersAvailable && this.bidRepo
      ? await this.bidRepo.findOne({ where: { bidId } })
      : this.memBids.get(bidId);
    if (!bid) throw new NotFoundException(`Bid '${bidId}' not found.`);
    return bid;
  }

  private async listAllBids(): Promise<JobBidApplicationEntity[]> {
    return this.dbWorkersAvailable && this.bidRepo
      ? this.bidRepo.find()
      : Array.from(this.memBids.values());
  }

  private async listAllContracts(): Promise<EmploymentContractEntity[]> {
    return this.dbWorkersAvailable && this.contractRepo
      ? this.contractRepo.find()
      : Array.from(this.memContracts.values());
  }

  async getJobDetailsWithBids(requesterId: string, jobId: string) {
    const job = await this.getJobById(jobId);
    const allBids = await this.listAllBids();
    const jobBids = allBids.filter(
      (b) => b.jobId === jobId && (job.employerId === requesterId || b.workerId === requesterId),
    );
    return { job, bids: jobBids };
  }

  async listPlayerBids(playerId: string) {
    const all = await this.listAllBids();
    return all
      .filter((b) => b.workerId === playerId || b.employerId === playerId)
      .sort((a, b) => new Date(b.createdAt).getTime() - new Date(a.createdAt).getTime());
  }

  async submitBidApplication(
    workerId: string,
    jobId: string,
    dto: { proposedWage?: number; coverMessage?: string },
    idempotencyKey?: string,
  ): Promise<JobBidApplicationEntity> {
    this.enforceRateLimit(workerId, 'submit_bid');
    if (idempotencyKey && this.processedIdempotency.has(`bid:${idempotencyKey}`)) {
      return this.processedIdempotency.get(`bid:${idempotencyKey}`) as JobBidApplicationEntity;
    }

    const job = await this.getJobById(jobId);
    if (job.status !== 'Open') {
      throw new ConflictException(`Job '${job.title}' is not Open (status: ${job.status}).`);
    }
    if (job.employerId === workerId) {
      throw new BadRequestException('Employer cannot apply to their own job posting.');
    }

    const workerProfile = await this.getOrInitWorkerEntity(workerId);
    const contracts = await this.listAllContracts();
    if (contracts.some((c) => c.workerId === workerId && c.status === 'Active')) {
      throw new ConflictException('Worker already has an active employment contract and cannot accept conflicting work.');
    }

    const bids = await this.listAllBids();
    const duplicate = bids.find(
      (b) => b.jobId === jobId && b.workerId === workerId && (b.status === 'Submitted' || b.status === 'CounterOffered' || b.status === 'Accepted'),
    );
    if (duplicate) {
      throw new ConflictException('Duplicate application prevented: you already have an active bid on this job.');
    }

    const wage = Math.round(Number(dto.proposedWage ?? job.offeredWage) * 100) / 100;
    if (!Number.isFinite(wage) || wage < 20 || wage > 250_000) {
      throw new BadRequestException('Proposed wage bid must be between 20 and 250,000.');
    }

    const bid: JobBidApplicationEntity = {
      bidId: `BID-${crypto.randomBytes(4).toString('hex').toUpperCase()}`,
      jobId: job.jobId,
      employerId: job.employerId,
      workerId,
      workerName: workerProfile.username,
      workerProfession: workerProfile.profession,
      proposedWage: wage,
      counterWage: 0,
      coverMessage: (dto.coverMessage || '').trim().slice(0, 240),
      employerNote: '',
      status: 'Submitted',
      expiresAtUtc: new Date(Date.now() + 48 * 3600 * 1000).toISOString(),
      createdAt: new Date(),
    };

    const saved = this.dbWorkersAvailable && this.bidRepo
      ? await this.bidRepo.save(bid)
      : (() => { this.memBids.set(bid.bidId, bid); return bid; })();

    if (idempotencyKey) this.processedIdempotency.set(`bid:${idempotencyKey}`, saved);
    return saved;
  }

  async withdrawBid(workerId: string, bidId: string): Promise<JobBidApplicationEntity> {
    const bid = await this.getBidById(bidId);
    if (bid.workerId !== workerId) throw new ForbiddenException('Only the applicant can withdraw this bid.');
    if (bid.status !== 'Submitted' && bid.status !== 'CounterOffered') {
      throw new ConflictException(`Cannot withdraw bid in status '${bid.status}'.`);
    }
    bid.status = 'Withdrawn';
    if (this.dbWorkersAvailable && this.bidRepo) return this.bidRepo.save(bid);
    this.memBids.set(bid.bidId, bid);
    return bid;
  }

  async sendCounterOffer(
    employerId: string,
    bidId: string,
    dto: { counterWage: number; employerNote?: string },
  ): Promise<JobBidApplicationEntity> {
    const bid = await this.getBidById(bidId);
    if (bid.employerId !== employerId) {
      throw new ForbiddenException('Only the job employer can send a counteroffer.');
    }
    if (bid.status !== 'Submitted' && bid.status !== 'CounterOffered') {
      throw new ConflictException(`Cannot counteroffer bid in status '${bid.status}'.`);
    }
    if (new Date(bid.expiresAtUtc).getTime() < Date.now()) {
      bid.status = 'Expired';
      if (this.dbWorkersAvailable && this.bidRepo) await this.bidRepo.save(bid);
      throw new ConflictException('Offer has expired.');
    }
    const cw = Math.round(Number(dto.counterWage) * 100) / 100;
    if (!Number.isFinite(cw) || cw < 20 || cw > 250_000) {
      throw new BadRequestException('Counteroffer wage must be between 20 and 250,000.');
    }

    bid.counterWage = cw;
    bid.employerNote = (dto.employerNote || '').trim().slice(0, 240);
    bid.status = 'CounterOffered';
    bid.expiresAtUtc = new Date(Date.now() + 24 * 3600 * 1000).toISOString();

    if (this.dbWorkersAvailable && this.bidRepo) return this.bidRepo.save(bid);
    this.memBids.set(bid.bidId, bid);
    return bid;
  }

  async rejectBid(employerId: string, bidId: string, note?: string): Promise<JobBidApplicationEntity> {
    const bid = await this.getBidById(bidId);
    if (bid.employerId !== employerId) {
      throw new ForbiddenException('Only the job employer can reject this bid.');
    }
    if (bid.status === 'Accepted' || bid.status === 'Withdrawn') {
      throw new ConflictException(`Cannot reject bid in status '${bid.status}'.`);
    }
    bid.status = 'Rejected';
    if (note) bid.employerNote = note.trim().slice(0, 240);
    if (this.dbWorkersAvailable && this.bidRepo) return this.bidRepo.save(bid);
    this.memBids.set(bid.bidId, bid);
    return bid;
  }

  async acceptBidAsEmployer(
    employerId: string,
    bidId: string,
    idempotencyKey?: string,
  ): Promise<{ bid: JobBidApplicationEntity; contract: EmploymentContractEntity; job: EmployerJobPostingEntity }> {
    return this.promoteBidToContract(employerId, 'Employer', bidId, idempotencyKey);
  }

  async respondToCounterOffer(
    workerId: string,
    bidId: string,
    accept: boolean,
    idempotencyKey?: string,
  ): Promise<{ bid: JobBidApplicationEntity; contract: EmploymentContractEntity | null; job: EmployerJobPostingEntity }> {
    const bid = await this.getBidById(bidId);
    if (bid.workerId !== workerId) {
      throw new ForbiddenException('Only the applicant worker can respond to this counteroffer.');
    }
    const job = await this.getJobById(bid.jobId);
    if (!accept) {
      if (bid.status !== 'CounterOffered') {
        throw new ConflictException('No active counteroffer to decline.');
      }
      bid.status = 'Rejected';
      if (this.dbWorkersAvailable && this.bidRepo) await this.bidRepo.save(bid);
      return { bid, contract: null, job };
    }
    return this.promoteBidToContract(workerId, 'Worker', bidId, idempotencyKey);
  }

  private async promoteBidToContract(
    actorId: string,
    actorRole: 'Employer' | 'Worker',
    bidId: string,
    idempotencyKey?: string,
  ): Promise<{ bid: JobBidApplicationEntity; contract: EmploymentContractEntity; job: EmployerJobPostingEntity }> {
    if (idempotencyKey && this.processedIdempotency.has(`accept:${idempotencyKey}`)) {
      return this.processedIdempotency.get(`accept:${idempotencyKey}`) as {
        bid: JobBidApplicationEntity;
        contract: EmploymentContractEntity;
        job: EmployerJobPostingEntity;
      };
    }

    const bid = await this.getBidById(bidId);
    if (actorRole === 'Employer') {
      if (bid.employerId !== actorId) throw new ForbiddenException('Only the job owner may accept this bid.');
      if (bid.status !== 'Submitted' && bid.status !== 'CounterOffered') {
        throw new ConflictException(`Bid cannot be accepted in status '${bid.status}'.`);
      }
    } else {
      if (bid.workerId !== actorId) throw new ForbiddenException('Only the bidder may respond.');
      if (bid.status !== 'CounterOffered') {
        throw new ConflictException(`Bid is not awaiting worker counteroffer acceptance (status: '${bid.status}').`);
      }
    }

    const lockKey = `${bid.jobId}:${bid.workerId}`;
    if (this.activeAcceptLocks.has(bid.jobId) || this.activeAcceptLocks.has(lockKey)) {
      throw new ConflictException('Concurrent contract acceptance in progress.');
    }
    this.activeAcceptLocks.add(bid.jobId);
    this.activeAcceptLocks.add(lockKey);

    try {
      if (new Date(bid.expiresAtUtc).getTime() < Date.now()) {
        bid.status = 'Expired';
        if (this.dbWorkersAvailable && this.bidRepo) await this.bidRepo.save(bid);
        throw new ConflictException('Bid offer has expired.');
      }

      const job = await this.getJobById(bid.jobId);
      if (job.status !== 'Open' || job.workersHiredCount >= job.workersNeeded) {
        throw new ConflictException('Job has already filled all open positions or is closed.');
      }

      // Check conflicting active contracts for the worker
      const allContracts = await this.listAllContracts();
      if (allContracts.some((c) => c.workerId === bid.workerId && c.status === 'Active')) {
        throw new ConflictException('Worker already holds an active employment contract.');
      }

      const agreedWage = bid.status === 'CounterOffered' && bid.counterWage > 0 ? bid.counterWage : bid.proposedWage;
      const contract: EmploymentContractEntity = {
        contractId: `ECTR-${crypto.randomBytes(4).toString('hex').toUpperCase()}`,
        jobId: job.jobId,
        bidId: bid.bidId,
        employerId: job.employerId,
        employerName: job.employerName,
        workerId: bid.workerId,
        workerName: bid.workerName,
        projectId: job.projectId,
        plotId: job.plotId,
        jobTitle: job.title,
        profession: job.requiredProfession,
        paymentType: job.paymentType,
        agreedWage,
        durationDays: job.estimatedDurationDays,
        responsibilities: job.description,
        status: 'Active',
        totalHoursWorked: 0,
        totalPaidAmount: 0,
        employerRating: 0,
        createdAt: new Date(),
        updatedAt: new Date(),
      };

      bid.status = 'Accepted';
      job.workersHiredCount += 1;
      if (job.workersHiredCount >= job.workersNeeded) {
        job.status = 'Filled';
      }

      const workerProfile = await this.getOrInitWorkerEntity(bid.workerId);
      workerProfile.availabilityStatus = 'Busy';
      workerProfile.employmentStatus = 'Contracted';
      workerProfile.activeContractId = contract.contractId;

      if (this.dbWorkersAvailable && this.contractRepo && this.bidRepo && this.jobRepo) {
        await this.contractRepo.save(contract);
        await this.bidRepo.save(bid);
        await this.jobRepo.save(job);
      } else {
        this.memContracts.set(contract.contractId, contract);
        this.memBids.set(bid.bidId, bid);
        this.memJobs.set(job.jobId, job);
      }
      await this.saveWorkerEntity(workerProfile);

      const res = { bid, contract, job };
      if (idempotencyKey) this.processedIdempotency.set(`accept:${idempotencyKey}`, res);
      return res;
    } finally {
      this.activeAcceptLocks.delete(bid.jobId);
      this.activeAcceptLocks.delete(lockKey);
    }
  }

  async listContractsForPlayer(playerId: string) {
    const all = await this.listAllContracts();
    return all
      .filter((c) => c.employerId === playerId || c.workerId === playerId)
      .sort((a, b) => new Date(b.createdAt).getTime() - new Date(a.createdAt).getTime());
  }

  async getContractForParty(playerId: string, contractId: string): Promise<EmploymentContractEntity> {
    const c = this.dbWorkersAvailable && this.contractRepo
      ? await this.contractRepo.findOne({ where: { contractId } })
      : this.memContracts.get(contractId);
    if (!c) throw new NotFoundException(`Contract '${contractId}' not found.`);
    if (c.employerId !== playerId && c.workerId !== playerId) {
      throw new ForbiddenException('Access denied: not a party to this contract.');
    }
    return c;
  }

  async cancelContract(playerId: string, contractId: string, reason?: string): Promise<EmploymentContractEntity> {
    const c = await this.getContractForParty(playerId, contractId);
    if (c.status !== 'Active') {
      throw new ConflictException(`Contract is already '${c.status}'.`);
    }
    c.status = 'Cancelled';
    c.updatedAt = new Date();
    if (reason) c.responsibilities = `${c.responsibilities} [Cancelled: ${reason.trim().slice(0, 80)}]`.slice(0, 240);

    const worker = await this.getOrInitWorkerEntity(c.workerId);
    worker.activeContractId = null;
    worker.employmentStatus = 'Available';
    worker.availabilityStatus = 'Available';
    await this.saveWorkerEntity(worker);

    const job = await this.getJobById(c.jobId);
    if (job.status === 'Filled' && job.workersHiredCount > 0) {
      job.workersHiredCount -= 1;
      job.status = 'Open';
      if (this.dbWorkersAvailable && this.jobRepo) await this.jobRepo.save(job);
      else this.memJobs.set(job.jobId, job);
    }

    if (this.dbWorkersAvailable && this.contractRepo) return this.contractRepo.save(c);
    this.memContracts.set(c.contractId, c);
    return c;
  }

  async logWorkRecord(
    workerId: string,
    contractId: string,
    dto: { hoursWorked: number; taskSummary: string },
  ): Promise<EmploymentWorkRecordEntity> {
    this.enforceRateLimit(workerId, 'log_work');
    const c = await this.getContractForParty(workerId, contractId);
    if (c.workerId !== workerId) {
      throw new ForbiddenException('Only the contracted worker can submit work & attendance logs.');
    }
    if (c.status !== 'Active') {
      throw new ConflictException('Cannot log work on an inactive contract.');
    }
    const hours = Math.round(Number(dto.hoursWorked) * 100) / 100;
    if (!Number.isFinite(hours) || hours <= 0 || hours > 16) {
      throw new BadRequestException('Hours worked per entry must be between 0.1 and 16.');
    }
    const summary = (dto.taskSummary || '').trim().slice(0, 200);
    if (summary.length < 3) {
      throw new BadRequestException('Task summary must describe the work performed.');
    }

    // Backend-authoritative wage calculation from contract terms (never trusts client amounts!)
    const calculatedWage = c.paymentType === 'Hourly'
      ? Math.round(c.agreedWage * hours * 100) / 100
      : c.paymentType === 'Daily'
        ? Math.round(c.agreedWage * (hours / 8) * 100) / 100
        : Math.round((c.agreedWage / Math.max(1, c.durationDays)) * (hours / 8) * 100) / 100;

    const rec: EmploymentWorkRecordEntity = {
      recordId: `WREC-${crypto.randomBytes(4).toString('hex').toUpperCase()}`,
      contractId: c.contractId,
      employerId: c.employerId,
      workerId: c.workerId,
      workerName: c.workerName,
      plotId: c.plotId,
      hoursWorked: hours,
      taskSummary: summary,
      calculatedWage: Math.max(1, calculatedWage),
      approvalStatus: 'PendingApproval',
      payrollTransactionId: null,
      loggedAt: new Date(),
    };

    if (this.dbWorkersAvailable && this.workRepo) return this.workRepo.save(rec);
    this.memWorkRecords.set(rec.recordId, rec);
    return rec;
  }

  async approveWorkRecord(
    employerId: string,
    recordId: string,
    approve: boolean,
    _clientIdempotencyKey?: string,
  ): Promise<{ record: EmploymentWorkRecordEntity; contract: EmploymentContractEntity }> {
    const lockKey = `work:${recordId}`;
    if (this.activeAcceptLocks.has(lockKey)) {
      throw new ConflictException('Concurrent payroll approval already in progress.');
    }
    this.activeAcceptLocks.add(lockKey);
    try {
      const rec = this.dbWorkersAvailable && this.workRepo
        ? await this.workRepo.findOne({ where: { recordId } })
        : this.memWorkRecords.get(recordId);
      if (!rec) throw new NotFoundException(`Work record '${recordId}' not found.`);
      if (rec.employerId !== employerId) {
        throw new ForbiddenException('Only the employer can approve work and release payroll.');
      }
      if (rec.approvalStatus !== 'PendingApproval') {
        throw new ConflictException(`Work record already processed (status: ${rec.approvalStatus}).`);
      }

      const contract = await this.getContractForParty(employerId, rec.contractId);
      if (!approve) {
        rec.approvalStatus = 'Rejected';
        if (this.dbWorkersAvailable && this.workRepo) await this.workRepo.save(rec);
        return { record: rec, contract };
      }

      // Always key payroll idempotency strictly on authoritative server rec.recordId so client retries/keys cannot double-pay
      const pay = await this.economy.settleEmploymentPayroll(
        employerId,
        rec.workerId,
        rec.calculatedWage,
        rec.plotId,
        `Payroll [${contract.contractId}]: ${rec.taskSummary}`,
        Math.max(10, Math.round(rec.hoursWorked * 8)),
        `workpay:${rec.recordId}`,
      );

      rec.approvalStatus = 'Approved';
      rec.payrollTransactionId = pay.transactionId;
      contract.totalHoursWorked = Math.round((contract.totalHoursWorked + rec.hoursWorked) * 100) / 100;
      contract.totalPaidAmount = Math.round((contract.totalPaidAmount + rec.calculatedWage) * 100) / 100;
      contract.updatedAt = new Date();

      const worker = await this.getOrInitWorkerEntity(rec.workerId);
      worker.xp += Math.max(10, Math.round(rec.hoursWorked * 8));
      worker.level = Math.max(1, 1 + Math.floor(worker.xp / 250));
      await this.saveWorkerEntity(worker);

      if (this.dbWorkersAvailable && this.workRepo && this.contractRepo) {
        await this.workRepo.save(rec);
        await this.contractRepo.save(contract);
      }
      return { record: rec, contract };
    } finally {
      this.activeAcceptLocks.delete(lockKey);
    }
  }

  async completeContract(
    employerId: string,
    contractId: string,
    ratingInput: number,
  ): Promise<{ contract: EmploymentContractEntity; workerProfile: ReturnType<LabourMarketplaceService['redactWorkerProfile']> }> {
    const contract = await this.getContractForParty(employerId, contractId);
    if (contract.employerId !== employerId) {
      throw new ForbiddenException('Only the employer can mark the contract completed and issue rating.');
    }
    if (contract.status !== 'Active') {
      throw new ConflictException(`Contract is already '${contract.status}'.`);
    }

    const rating = Math.min(5, Math.max(1, Math.round(Number(ratingInput || 5))));
    contract.status = 'Completed';
    contract.employerRating = rating;
    contract.updatedAt = new Date();

    const worker = await this.getOrInitWorkerEntity(contract.workerId);
    const prevCount = Math.max(0, worker.ratingCount);
    const totalStars = prevCount > 0 ? worker.rating * prevCount + rating : rating;
    worker.ratingCount = prevCount + 1;
    worker.rating = Math.round((totalStars / worker.ratingCount) * 100) / 100;
    worker.completedJobsCount += 1;
    worker.xp += 60 + rating * 10;
    worker.level = Math.max(1, 1 + Math.floor(worker.xp / 250));
    worker.activeContractId = null;
    worker.employmentStatus = 'Available';
    worker.availabilityStatus = 'Available';

    let hist: PublicWorkHistoryEntry[] = [];
    try {
      hist = JSON.parse(worker.workHistoryJson || '[]');
    } catch {
      hist = [];
    }
    hist.unshift({
      contractId: contract.contractId,
      jobTitle: contract.jobTitle,
      employerName: contract.employerName,
      plotId: contract.plotId,
      profession: contract.profession,
      earnedAmount: contract.totalPaidAmount,
      rating,
      completedUtc: new Date().toISOString(),
    });
    worker.workHistoryJson = JSON.stringify(hist.slice(0, 20));
    await this.saveWorkerEntity(worker);

    if (this.dbWorkersAvailable && this.contractRepo) {
      await this.contractRepo.save(contract);
    }
    return { contract, workerProfile: this.redactWorkerProfile(worker) };
  }

  async listWorkRecordsForContract(playerId: string, contractId: string) {
    await this.getContractForParty(playerId, contractId);
    const all = this.dbWorkersAvailable && this.workRepo
      ? await this.workRepo.find({ where: { contractId } })
      : Array.from(this.memWorkRecords.values()).filter((r) => r.contractId === contractId);
    return all.sort((a, b) => new Date(b.loggedAt).getTime() - new Date(a.loggedAt).getTime());
  }
}
