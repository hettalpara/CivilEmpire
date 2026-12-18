import { Test } from '@nestjs/testing';
import { ForbiddenException, ConflictException, BadRequestException } from '@nestjs/common';
import { JwtModule } from '@nestjs/jwt';
import { EconomyService } from './services/economy.service';
import { LabourMarketplaceService } from './services/labour-marketplace.service';
import { MultiplayerSessionService } from './services/multiplayer-session.service';
import { RedisCacheService } from './services/redis-cache.service';

describe('Phase 11C: Real Player Hiring, Job Bidding & Authoritative Payroll Ledger', () => {
  let economy: EconomyService;
  let mpSessions: MultiplayerSessionService;
  let labour: LabourMarketplaceService;

  beforeEach(async () => {
    const mod = await Test.createTestingModule({
      imports: [JwtModule.register({ secret: 'test-secret' })],
      providers: [RedisCacheService, EconomyService, MultiplayerSessionService, LabourMarketplaceService],
    }).compile();

    economy = mod.get(EconomyService);
    mpSessions = mod.get(MultiplayerSessionService);
    labour = mod.get(LabourMarketplaceService);

    await economy.getOrCreatePlayer('emp_A', 'AliceOwner', null, 'dev_emp');
    mpSessions.upsertProfile('emp_A', 'AliceOwner', 'AliceOwner', 'CivilEngineer');

    await economy.getOrCreatePlayer('wrk_B', 'BobMason', null, 'dev_wrk');
    mpSessions.upsertProfile('wrk_B', 'BobMason', 'BobMason', 'Mason');

    await economy.getOrCreatePlayer('stranger_C', 'EveStranger', null, 'dev_str');
    mpSessions.upsertProfile('stranger_C', 'EveStranger', 'EveStranger', 'Electrician');
  });

  it('publishes redacted online profiles, blocks unauthorized plot job postings, and prevents duplicate/conflicting bids', async () => {
    const prof = await labour.publishOrUpdateWorkerProfile('wrk_B', {
      profession: 'Mason',
      skills: ['Brickwork', 'Concrete'],
      experienceYears: 5,
      availabilityStatus: 'Available',
      expectedWage: 380,
      preferredPaymentType: 'Daily',
      portfolioSummary: 'Residential framing & concrete specialist.',
    });
    expect(prof.username).toBe('BobMason');
    expect((prof as Record<string, unknown>).emailNormalized).toBeUndefined();
    expect((prof as Record<string, unknown>).passwordHash).toBeUndefined();

    // Unowned plot cannot have jobs published by stranger
    await expect(
      labour.createJobPosting('emp_A', {
        title: 'Unauthorized Site Job',
        description: 'Attempting to post on unowned plot',
        plotId: 'PLOT-RES-01',
        requiredProfession: 'Mason',
        offeredWage: 400,
      }),
    ).rejects.toThrow(ForbiddenException);

    // Owner purchases plot and publishes job
    await economy.purchasePlot('emp_A', 'PLOT-RES-01', 'buy-res-01');
    const job = await labour.createJobPosting('emp_A', {
      title: 'Brickwork Lead Mason',
      description: 'Execute ground floor structural masonry.',
      plotId: 'PLOT-RES-01',
      requiredProfession: 'Mason',
      workersNeeded: 1,
      paymentType: 'Daily',
      offeredWage: 400,
      estimatedDurationDays: 4,
    });
    expect(job.status).toBe('Open');

    // Stranger cannot edit employer's job
    await expect(labour.editJobPosting('stranger_C', job.jobId, { offeredWage: 999 })).rejects.toThrow(ForbiddenException);

    // Self-bid rejected
    await expect(
      labour.submitBidApplication('emp_A', job.jobId, { proposedWage: 400 }),
    ).rejects.toThrow(BadRequestException);

    // Worker B bids and duplicate active bid is rejected
    const bid = await labour.submitBidApplication('wrk_B', job.jobId, {
      proposedWage: 450,
      coverMessage: 'Available immediately with 5 yrs masonry experience.',
    });
    expect(bid.status).toBe('Submitted');

    await expect(
      labour.submitBidApplication('wrk_B', job.jobId, { proposedWage: 430 }),
    ).rejects.toThrow(ConflictException);
  });

  it('supports counteroffers, atomic contract acceptance, conflicting contract guards, and authoritative payroll settlement', async () => {
    await economy.purchasePlot('emp_A', 'PLOT-RES-01', 'buy-p1');
    await economy.purchasePlot('emp_A', 'PLOT-RES-02', 'buy-p2');

    const job1 = await labour.createJobPosting('emp_A', {
      title: 'Villa Concrete & Masonry',
      description: 'Foundation pouring and brick walls.',
      plotId: 'PLOT-RES-01',
      requiredProfession: 'Mason',
      workersNeeded: 1,
      paymentType: 'Daily',
      offeredWage: 400,
      estimatedDurationDays: 5,
    });

    const job2 = await labour.createJobPosting('emp_A', {
      title: 'Second Lot Masonry',
      description: 'Parallel masonry work.',
      plotId: 'PLOT-RES-02',
      requiredProfession: 'Mason',
      workersNeeded: 1,
      paymentType: 'Daily',
      offeredWage: 420,
      estimatedDurationDays: 5,
    });

    const bid1 = await labour.submitBidApplication('wrk_B', job1.jobId, { proposedWage: 480 });
    const bid2 = await labour.submitBidApplication('wrk_B', job2.jobId, { proposedWage: 440 });

    // Stranger cannot counteroffer or accept
    await expect(labour.sendCounterOffer('stranger_C', bid1.bidId, { counterWage: 430 })).rejects.toThrow(ForbiddenException);
    await expect(labour.acceptBidAsEmployer('stranger_C', bid1.bidId)).rejects.toThrow(ForbiddenException);

    // Employer A sends counteroffer $440, Worker B accepts
    const countered = await labour.sendCounterOffer('emp_A', bid1.bidId, {
      counterWage: 440,
      employerNote: 'Agreed at $440/day for 5 days.',
    });
    expect(countered.status).toBe('CounterOffered');

    const accepted = await labour.respondToCounterOffer('wrk_B', bid1.bidId, true, 'idem-accept-1');
    expect(accepted.contract).toBeTruthy();
    expect(accepted.contract!.agreedWage).toBe(440);
    expect(accepted.job.status).toBe('Filled');

    const workerAfterAccept = await labour.getPublicWorkerProfile('wrk_B');
    expect(workerAfterAccept.availabilityStatus).toBe('Busy');
    expect(workerAfterAccept.activeContractId).toBe(accepted.contract!.contractId);

    // Conflicting contract prevention on job2!
    await expect(labour.acceptBidAsEmployer('emp_A', bid2.bidId)).rejects.toThrow(ConflictException);

    // Worker B logs 8h work -> PendingApproval; worker cannot self-approve payroll!
    const workRec = await labour.logWorkRecord('wrk_B', accepted.contract!.contractId, {
      hoursWorked: 8,
      taskSummary: 'Completed South boundary masonry lift',
    });
    expect(workRec.approvalStatus).toBe('PendingApproval');
    expect(workRec.calculatedWage).toBe(440);

    await expect(labour.approveWorkRecord('wrk_B', workRec.recordId, true)).rejects.toThrow(ForbiddenException);

    const empBefore = (await economy.getPlayer('emp_A')).cashBalance;
    const wrkBefore = (await economy.getPlayer('wrk_B')).cashBalance;

    const approved = await labour.approveWorkRecord('emp_A', workRec.recordId, true, 'pay-idem-1');
    expect(approved.record.approvalStatus).toBe('Approved');
    expect(approved.contract.totalPaidAmount).toBe(440);

    // Duplicate payroll approval blocked
    await expect(labour.approveWorkRecord('emp_A', workRec.recordId, true, 'pay-idem-2')).rejects.toThrow(ConflictException);

    expect((await economy.getPlayer('emp_A')).cashBalance).toBe(empBefore - 440);
    expect((await economy.getPlayer('wrk_B')).cashBalance).toBe(wrkBefore + 440);

    // Employer completes contract & releases worker availability + increments completedJobs & rating
    const done = await labour.completeContract('emp_A', accepted.contract!.contractId, 5);
    expect(done.contract.status).toBe('Completed');
    expect(done.workerProfile.completedJobsCount).toBe(1);
    expect(done.workerProfile.availabilityStatus).toBe('Available');
    expect(done.workerProfile.workHistory.length).toBe(1);
  });
});
