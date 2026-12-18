import {
  Column,
  CreateDateColumn,
  Entity,
  PrimaryColumn,
  PrimaryGeneratedColumn,
  UpdateDateColumn,
} from 'typeorm';

@Entity('players')
export class PlayerEntity {
  @PrimaryColumn({ type: 'varchar', length: 64 })
  id: string;

  @Column({ type: 'varchar', length: 64 })
  username: string;

  @Column({ type: 'varchar', length: 128, nullable: true })
  firebaseUid: string | null;

  @Column({ type: 'varchar', length: 128, nullable: true })
  deviceId: string | null;

  @Column({ type: 'varchar', length: 32, default: 'OwnerEngineer' })
  role: string;

  @Column({ type: 'varchar', length: 32, default: 'Career' })
  gameMode: string;

  @Column({ type: 'double precision', default: 150000 })
  cashBalance: number;

  @Column({ type: 'int', default: 640 })
  creditScore: number;

  @Column({ type: 'int', default: 0 })
  xp: number;

  @Column({ type: 'int', default: 4 })
  unlockedWorkerSlots: number;

  @Column({ type: 'varchar', length: 48, default: 'SoloContractor' })
  companyTier: string;

  @Column({ type: 'boolean', default: false })
  isFrozen: boolean;

  @CreateDateColumn()
  createdAt: Date;

  @UpdateDateColumn()
  updatedAt: Date;
}

@Entity('land_plots')
export class LandPlotEntity {
  @PrimaryColumn({ type: 'varchar', length: 48 })
  plotId: string;

  @Column({ type: 'varchar', length: 96 })
  displayName: string;

  @Column({ type: 'varchar', length: 64, default: 'Oakwood Residential District' })
  district: string;

  @Column({ type: 'varchar', length: 32 })
  zone: string;

  @Column({ type: 'double precision', default: 22 })
  lengthMeters: number;

  @Column({ type: 'double precision', default: 22 })
  widthMeters: number;

  @Column({ type: 'double precision', default: 484 })
  areaSqm: number;

  @Column({ type: 'double precision' })
  basePrice: number;

  @Column({ type: 'double precision' })
  price: number;

  @Column({ type: 'int' })
  maxFloors: number;

  @Column({ type: 'varchar', length: 24, default: 'Available' })
  status: 'Available' | 'Owned' | 'Reserved' | 'Unavailable';

  @Column({ type: 'varchar', length: 64, default: 'Paved Boulevard Frontage' })
  roadAccess: string;

  @Column({ type: 'varchar', length: 160, default: 'Standard civic setback & height code' })
  restrictions: string;

  @Column({ type: 'varchar', length: 64, nullable: true })
  ownerId: string | null;

  @Column({ type: 'varchar', length: 96, nullable: true })
  ownerName: string | null;

  @Column({ type: 'varchar', length: 64, nullable: true })
  deedId: string | null;

  @Column({ type: 'boolean', default: false })
  isMortgaged: boolean;

  @Column({ type: 'boolean', default: false })
  isRented: boolean;

  @Column({ type: 'int', default: 0 })
  currentStage: number;

  @Column({ type: 'double precision', default: 0 })
  stageProgress01: number;

  @Column({ type: 'varchar', length: 32, default: 'NotApplied' })
  permitStatus: string;

  @Column({ type: 'varchar', length: 32, default: 'None' })
  inspectionStatus: string;
}

@Entity('loans')
export class LoanEntity {
  @PrimaryColumn({ type: 'varchar', length: 64 })
  loanId: string;

  @Column({ type: 'varchar', length: 64 })
  playerId: string;

  @Column({ type: 'varchar', length: 48 })
  bankId: string;

  @Column({ type: 'varchar', length: 96 })
  bankName: string;

  @Column({ type: 'double precision' })
  principal: number;

  @Column({ type: 'double precision' })
  annualInterestRate: number;

  @Column({ type: 'int' })
  totalMonths: number;

  @Column({ type: 'int' })
  remainingMonths: number;

  @Column({ type: 'double precision' })
  monthlyEmi: number;

  @Column({ type: 'double precision' })
  remainingPrincipal: number;

  @Column({ type: 'int', default: 0 })
  missedPayments: number;

  @Column({ type: 'boolean', default: false })
  isClosed: boolean;
}

@Entity('player_inventory')
export class InventoryEntity {
  @PrimaryGeneratedColumn('uuid')
  id: string;

  @Column({ type: 'varchar', length: 64 })
  playerId: string;

  @Column({ type: 'varchar', length: 32 })
  materialType: string;

  @Column({ type: 'int', default: 0 })
  quantity: number;
}

@Entity('contracts')
export class ContractEntity {
  @PrimaryColumn({ type: 'varchar', length: 64 })
  contractId: string;

  @Column({ type: 'varchar', length: 64 })
  issuerId: string;

  @Column({ type: 'varchar', length: 96 })
  issuerName: string;

  @Column({ type: 'varchar', length: 48 })
  plotId: string;

  @Column({ type: 'varchar', length: 160 })
  title: string;

  @Column({ type: 'varchar', length: 32 })
  zone: string;

  @Column({ type: 'double precision' })
  rewardBudget: number;

  @Column({ type: 'int', default: 2 })
  requiredFloors: number;

  @Column({ type: 'varchar', length: 64, nullable: true })
  winningBidderId: string | null;

  @Column({ type: 'varchar', length: 96, nullable: true })
  winningBidderName: string | null;

  @Column({ type: 'double precision', default: 0 })
  winningBidAmount: number;

  @Column({ type: 'boolean', default: true })
  isCooperative: boolean;

  @Column({ type: 'boolean', default: false })
  isCompleted: boolean;
}

@Entity('anti_cheat_events')
export class AntiCheatEventEntity {
  @PrimaryGeneratedColumn('uuid')
  id: string;

  @Column({ type: 'varchar', length: 64 })
  playerId: string;

  @Column({ type: 'varchar', length: 64 })
  eventType: string;

  @Column({ type: 'varchar', length: 24 })
  severity: 'LOW' | 'MEDIUM' | 'HIGH' | 'CRITICAL';

  @Column({ type: 'text' })
  details: string;

  @CreateDateColumn()
  createdAt: Date;
}

@Entity('transactions')
export class TransactionRecordEntity {
  @PrimaryColumn({ type: 'varchar', length: 64 })
  transactionId: string;

  @Column({ type: 'varchar', length: 64 })
  playerId: string;

  @Column({ type: 'varchar', length: 16 })
  type: 'DEBIT' | 'CREDIT';

  @Column({ type: 'double precision' })
  amount: number;

  @Column({ type: 'double precision' })
  balanceAfter: number;

  @Column({ type: 'varchar', length: 160 })
  reason: string;

  @Column({ type: 'varchar', length: 48, nullable: true })
  plotId: string | null;

  @Column({ type: 'varchar', length: 96, nullable: true })
  idempotencyKey: string | null;

  @CreateDateColumn()
  createdAt: Date;
}

@Entity('ownership_certificates')
export class OwnershipCertificateEntity {
  @PrimaryColumn({ type: 'varchar', length: 64 })
  certificateNumber: string;

  @Column({ type: 'varchar', length: 64 })
  deedId: string;

  @Column({ type: 'varchar', length: 64 })
  ownerId: string;

  @Column({ type: 'varchar', length: 96 })
  ownerName: string;

  @Column({ type: 'varchar', length: 48 })
  plotId: string;

  @Column({ type: 'varchar', length: 64 })
  district: string;

  @Column({ type: 'double precision' })
  landAreaSqm: number;

  @Column({ type: 'varchar', length: 32 })
  zone: string;

  @Column({ type: 'double precision' })
  purchasePrice: number;

  @Column({ type: 'varchar', length: 64 })
  transactionId: string;

  @Column({ type: 'varchar', length: 48 })
  verificationCode: string;

  @Column({ type: 'varchar', length: 32, default: 'VERIFIED (IN-GAME)' })
  verificationStatus: string;

  @CreateDateColumn()
  issuedAt: Date;
}

@Entity('online_worker_profiles')
export class OnlineWorkerProfileEntity {
  @PrimaryColumn({ type: 'varchar', length: 64 })
  playerId: string;

  @Column({ type: 'varchar', length: 64 })
  username: string;

  @Column({ type: 'varchar', length: 48, default: 'CivilEngineer' })
  profession: string;

  @Column({ type: 'varchar', length: 240, default: 'Site Management, Blueprint Reading' })
  skillsCsv: string;

  @Column({ type: 'int', default: 1 })
  experienceYears: number;

  @Column({ type: 'int', default: 1 })
  level: number;

  @Column({ type: 'int', default: 0 })
  xp: number;

  @Column({ type: 'double precision', default: 4.5 })
  rating: number;

  @Column({ type: 'int', default: 0 })
  ratingCount: number;

  @Column({ type: 'int', default: 0 })
  completedJobsCount: number;

  @Column({ type: 'varchar', length: 24, default: 'Available' })
  availabilityStatus: 'Available' | 'Busy' | 'Offline';

  @Column({ type: 'double precision', default: 350 })
  expectedWage: number;

  @Column({ type: 'varchar', length: 24, default: 'Daily' })
  preferredPaymentType: 'Hourly' | 'Daily' | 'ProjectBased';

  @Column({ type: 'varchar', length: 32, default: 'Available' })
  employmentStatus: 'Available' | 'Contracted' | 'OnProject';

  @Column({ type: 'varchar', length: 64, nullable: true })
  activeContractId: string | null;

  @Column({ type: 'text', default: '' })
  portfolioSummary: string;

  @Column({ type: 'text', default: '[]' })
  workHistoryJson: string;

  @UpdateDateColumn()
  updatedAt: Date;
}

@Entity('employer_job_postings')
export class EmployerJobPostingEntity {
  @PrimaryColumn({ type: 'varchar', length: 64 })
  jobId: string;

  @Column({ type: 'varchar', length: 64 })
  employerId: string;

  @Column({ type: 'varchar', length: 96 })
  employerName: string;

  @Column({ type: 'varchar', length: 120 })
  title: string;

  @Column({ type: 'text' })
  description: string;

  @Column({ type: 'varchar', length: 64 })
  projectId: string;

  @Column({ type: 'varchar', length: 48 })
  plotId: string;

  @Column({ type: 'varchar', length: 48 })
  requiredProfession: string;

  @Column({ type: 'int', default: 1 })
  requiredSkillLevel: number;

  @Column({ type: 'int', default: 0 })
  requiredExperienceYears: number;

  @Column({ type: 'int', default: 1 })
  workersNeeded: number;

  @Column({ type: 'int', default: 0 })
  workersHiredCount: number;

  @Column({ type: 'varchar', length: 24, default: 'Daily' })
  paymentType: 'Hourly' | 'Daily' | 'ProjectBased';

  @Column({ type: 'double precision' })
  offeredWage: number;

  @Column({ type: 'int', default: 3 })
  estimatedDurationDays: number;

  @Column({ type: 'varchar', length: 120, default: 'CivilCity District' })
  location: string;

  @Column({ type: 'varchar', length: 48 })
  requiredStartDateUtc: string;

  @Column({ type: 'varchar', length: 24, default: 'Open' })
  status: 'Open' | 'InProgress' | 'Filled' | 'Cancelled' | 'Closed';

  @CreateDateColumn()
  createdAt: Date;
}

@Entity('job_bid_applications')
export class JobBidApplicationEntity {
  @PrimaryColumn({ type: 'varchar', length: 64 })
  bidId: string;

  @Column({ type: 'varchar', length: 64 })
  jobId: string;

  @Column({ type: 'varchar', length: 64 })
  employerId: string;

  @Column({ type: 'varchar', length: 64 })
  workerId: string;

  @Column({ type: 'varchar', length: 96 })
  workerName: string;

  @Column({ type: 'varchar', length: 48 })
  workerProfession: string;

  @Column({ type: 'double precision' })
  proposedWage: number;

  @Column({ type: 'double precision', default: 0 })
  counterWage: number;

  @Column({ type: 'varchar', length: 240, default: '' })
  coverMessage: string;

  @Column({ type: 'varchar', length: 240, default: '' })
  employerNote: string;

  @Column({ type: 'varchar', length: 24, default: 'Submitted' })
  status: 'Submitted' | 'CounterOffered' | 'Accepted' | 'Rejected' | 'Withdrawn' | 'Expired';

  @Column({ type: 'varchar', length: 48 })
  expiresAtUtc: string;

  @CreateDateColumn()
  createdAt: Date;
}

@Entity('employment_contracts')
export class EmploymentContractEntity {
  @PrimaryColumn({ type: 'varchar', length: 64 })
  contractId: string;

  @Column({ type: 'varchar', length: 64 })
  jobId: string;

  @Column({ type: 'varchar', length: 64 })
  bidId: string;

  @Column({ type: 'varchar', length: 64 })
  employerId: string;

  @Column({ type: 'varchar', length: 96 })
  employerName: string;

  @Column({ type: 'varchar', length: 64 })
  workerId: string;

  @Column({ type: 'varchar', length: 96 })
  workerName: string;

  @Column({ type: 'varchar', length: 64 })
  projectId: string;

  @Column({ type: 'varchar', length: 48 })
  plotId: string;

  @Column({ type: 'varchar', length: 120 })
  jobTitle: string;

  @Column({ type: 'varchar', length: 48 })
  profession: string;

  @Column({ type: 'varchar', length: 24 })
  paymentType: 'Hourly' | 'Daily' | 'ProjectBased';

  @Column({ type: 'double precision' })
  agreedWage: number;

  @Column({ type: 'int', default: 1 })
  durationDays: number;

  @Column({ type: 'varchar', length: 240, default: '' })
  responsibilities: string;

  @Column({ type: 'varchar', length: 24, default: 'Active' })
  status: 'Active' | 'Completed' | 'Cancelled';

  @Column({ type: 'double precision', default: 0 })
  totalHoursWorked: number;

  @Column({ type: 'double precision', default: 0 })
  totalPaidAmount: number;

  @Column({ type: 'int', default: 0 })
  employerRating: number;

  @CreateDateColumn()
  createdAt: Date;

  @UpdateDateColumn()
  updatedAt: Date;
}

@Entity('employment_work_records')
export class EmploymentWorkRecordEntity {
  @PrimaryColumn({ type: 'varchar', length: 64 })
  recordId: string;

  @Column({ type: 'varchar', length: 64 })
  contractId: string;

  @Column({ type: 'varchar', length: 64 })
  employerId: string;

  @Column({ type: 'varchar', length: 64 })
  workerId: string;

  @Column({ type: 'varchar', length: 96 })
  workerName: string;

  @Column({ type: 'varchar', length: 48 })
  plotId: string;

  @Column({ type: 'double precision' })
  hoursWorked: number;

  @Column({ type: 'varchar', length: 200 })
  taskSummary: string;

  @Column({ type: 'double precision', default: 0 })
  calculatedWage: number;

  @Column({ type: 'varchar', length: 24, default: 'PendingApproval' })
  approvalStatus: 'PendingApproval' | 'Approved' | 'Rejected';

  @Column({ type: 'varchar', length: 64, nullable: true })
  payrollTransactionId: string | null;

  @CreateDateColumn()
  loggedAt: Date;
}
