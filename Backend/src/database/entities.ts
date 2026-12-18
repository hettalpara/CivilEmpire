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

@Entity('coop_projects')
export class CoopConstructionProjectEntity {
  @PrimaryColumn({ type: 'varchar', length: 64 })
  projectId: string;

  @Column({ type: 'varchar', length: 48 })
  plotId: string;

  @Column({ type: 'varchar', length: 64 })
  ownerId: string;

  @Column({ type: 'varchar', length: 96 })
  ownerName: string;

  @Column({ type: 'varchar', length: 120 })
  projectName: string;

  @Column({ type: 'varchar', length: 32, default: 'Residential' })
  buildingType: string;

  @Column({ type: 'int', default: 2 })
  floors: number;

  @Column({ type: 'int', default: 0 })
  currentStageIndex: number;

  @Column({ type: 'varchar', length: 48, default: 'Site preparation' })
  currentStageName: string;

  @Column({ type: 'double precision', default: 0 })
  stageProgress01: number;

  @Column({ type: 'boolean', default: false })
  isPaused: boolean;

  @Column({ type: 'boolean', default: false })
  isCompleted: boolean;

  @Column({ type: 'int', default: 1 })
  seqTick: number;

  @Column({ type: 'text', default: '{}' })
  sharedMaterialsJson: string;

  @Column({ type: 'text', default: '[]' })
  equipmentReservationsJson: string;

  @CreateDateColumn()
  createdAt: Date;

  @UpdateDateColumn()
  updatedAt: Date;
}

@Entity('coop_project_members')
export class CoopProjectMemberEntity {
  @PrimaryColumn({ type: 'varchar', length: 96 })
  id: string;

  @Column({ type: 'varchar', length: 64 })
  projectId: string;

  @Column({ type: 'varchar', length: 64 })
  playerId: string;

  @Column({ type: 'varchar', length: 96 })
  username: string;

  @Column({ type: 'varchar', length: 48, default: 'CivilEngineer' })
  profession: string;

  @Column({ type: 'varchar', length: 32, default: 'Worker' })
  role: 'Owner' | 'ProjectManager' | 'Engineer' | 'SiteSupervisor' | 'Contractor' | 'Worker';

  @Column({ type: 'varchar', length: 160, default: 'General construction support' })
  responsibility: string;

  @Column({ type: 'varchar', length: 24, default: 'Active' })
  status: 'Invited' | 'Active' | 'Left' | 'Reconnecting';

  @CreateDateColumn()
  joinedAt: Date;

  @UpdateDateColumn()
  lastActiveAt: Date;
}

@Entity('coop_construction_tasks')
export class CoopConstructionTaskEntity {
  @PrimaryColumn({ type: 'varchar', length: 64 })
  taskId: string;

  @Column({ type: 'varchar', length: 64 })
  projectId: string;

  @Column({ type: 'int' })
  stageIndex: number;

  @Column({ type: 'varchar', length: 64 })
  stageName: string;

  @Column({ type: 'varchar', length: 120 })
  title: string;

  @Column({ type: 'varchar', length: 48 })
  requiredProfession: string;

  @Column({ type: 'varchar', length: 64, nullable: true })
  assignedPlayerId: string | null;

  @Column({ type: 'varchar', length: 96, nullable: true })
  assignedPlayerName: string | null;

  @Column({ type: 'varchar', length: 24, default: 'Pending' })
  status: 'Pending' | 'InProgress' | 'Completed' | 'Blocked';

  @Column({ type: 'double precision', default: 0 })
  progress01: number;

  @Column({ type: 'varchar', length: 48, nullable: true })
  startedAtUtc: string | null;

  @Column({ type: 'varchar', length: 48, nullable: true })
  completedAtUtc: string | null;

  @Column({ type: 'text', default: '[]' })
  workRecordsJson: string;

  @Column({ type: 'int', default: 1 })
  seqTick: number;
}

@Entity('player_material_listings')
export class PlayerMaterialListingEntity {
  @PrimaryColumn({ type: 'varchar', length: 64 })
  listingId: string;

  @Column({ type: 'varchar', length: 64 })
  sellerId: string;

  @Column({ type: 'varchar', length: 96 })
  sellerName: string;

  @Column({ type: 'varchar', length: 32 })
  materialType: string;

  @Column({ type: 'varchar', length: 24, default: 'Standard' })
  qualityGrade: 'Economy' | 'Standard' | 'Premium';

  @Column({ type: 'int' })
  initialQuantity: number;

  @Column({ type: 'int' })
  availableQuantity: number;

  @Column({ type: 'int', default: 0 })
  reservedQuantity: number;

  @Column({ type: 'double precision' })
  unitPrice: number;

  @Column({ type: 'varchar', length: 120, default: 'Central Civic Depot' })
  location: string;

  @Column({ type: 'varchar', length: 24, default: 'Active' })
  status: 'Active' | 'Paused' | 'SoldOut' | 'Cancelled';

  @CreateDateColumn()
  createdAt: Date;

  @UpdateDateColumn()
  updatedAt: Date;
}

@Entity('player_trade_transactions')
export class PlayerTradeTransactionEntity {
  @PrimaryColumn({ type: 'varchar', length: 64 })
  transactionId: string;

  @Column({ type: 'varchar', length: 64 })
  listingId: string;

  @Column({ type: 'varchar', length: 64 })
  sellerId: string;

  @Column({ type: 'varchar', length: 96 })
  sellerName: string;

  @Column({ type: 'varchar', length: 64 })
  buyerId: string;

  @Column({ type: 'varchar', length: 96 })
  buyerName: string;

  @Column({ type: 'varchar', length: 32 })
  materialType: string;

  @Column({ type: 'varchar', length: 24 })
  qualityGrade: string;

  @Column({ type: 'int' })
  quantity: number;

  @Column({ type: 'double precision' })
  unitPrice: number;

  @Column({ type: 'double precision' })
  subtotal: number;

  @Column({ type: 'double precision' })
  taxAmount: number;

  @Column({ type: 'double precision' })
  platformFee: number;

  @Column({ type: 'double precision' })
  totalBuyerCharged: number;

  @Column({ type: 'double precision' })
  netSellerPayout: number;

  @Column({ type: 'varchar', length: 48, default: 'WAREHOUSE' })
  targetPlotId: string;

  @Column({ type: 'varchar', length: 32, default: 'PendingDispatch' })
  deliveryStatus: 'PendingDispatch' | 'Dispatched' | 'InTransit' | 'Delivered' | 'CancelledRefunded';

  @Column({ type: 'varchar', length: 24, default: 'None' })
  disputeStatus: 'None' | 'Open' | 'Resolved';

  @Column({ type: 'varchar', length: 240, default: '' })
  disputeReason: string;

  @Column({ type: 'varchar', length: 96, nullable: true })
  idempotencyKey: string | null;

  @Column({ type: 'boolean', default: false })
  fraudFlag: boolean;

  @CreateDateColumn()
  createdAt: Date;

  @UpdateDateColumn()
  updatedAt: Date;
}

@Entity('player_owned_equipment')
export class PlayerOwnedEquipmentEntity {
  @PrimaryColumn({ type: 'varchar', length: 64 })
  equipmentId: string;

  @Column({ type: 'varchar', length: 64 })
  ownerId: string;

  @Column({ type: 'varchar', length: 96 })
  ownerName: string;

  @Column({ type: 'varchar', length: 48 })
  equipmentType: string;

  @Column({ type: 'varchar', length: 96 })
  displayName: string;

  @Column({ type: 'double precision' })
  purchasePrice: number;

  @Column({ type: 'double precision', default: 1.0 })
  condition01: number;

  @Column({ type: 'boolean', default: false })
  isListedForRent: boolean;

  @Column({ type: 'varchar', length: 64, nullable: true })
  activeRentalId: string | null;

  @CreateDateColumn()
  createdAt: Date;

  @UpdateDateColumn()
  updatedAt: Date;
}

@Entity('equipment_rental_listings')
export class EquipmentRentalListingEntity {
  @PrimaryColumn({ type: 'varchar', length: 64 })
  rentalListingId: string;

  @Column({ type: 'varchar', length: 64 })
  equipmentId: string;

  @Column({ type: 'varchar', length: 64 })
  ownerId: string;

  @Column({ type: 'varchar', length: 96 })
  ownerName: string;

  @Column({ type: 'varchar', length: 48 })
  equipmentType: string;

  @Column({ type: 'varchar', length: 96 })
  equipmentName: string;

  @Column({ type: 'double precision', default: 1.0 })
  condition01: number;

  @Column({ type: 'double precision' })
  hourlyRate: number;

  @Column({ type: 'double precision' })
  dailyRate: number;

  @Column({ type: 'double precision' })
  projectRate: number;

  @Column({ type: 'varchar', length: 120, default: 'CivilCity Yard' })
  location: string;

  @Column({ type: 'varchar', length: 24, default: 'Available' })
  status: 'Available' | 'Rented' | 'Paused' | 'Cancelled';

  @CreateDateColumn()
  createdAt: Date;

  @UpdateDateColumn()
  updatedAt: Date;
}

@Entity('equipment_rental_bookings')
export class EquipmentRentalBookingEntity {
  @PrimaryColumn({ type: 'varchar', length: 64 })
  rentalId: string;

  @Column({ type: 'varchar', length: 64 })
  rentalListingId: string;

  @Column({ type: 'varchar', length: 64 })
  equipmentId: string;

  @Column({ type: 'varchar', length: 64 })
  ownerId: string;

  @Column({ type: 'varchar', length: 96 })
  ownerName: string;

  @Column({ type: 'varchar', length: 64 })
  renterId: string;

  @Column({ type: 'varchar', length: 96 })
  renterName: string;

  @Column({ type: 'varchar', length: 96 })
  equipmentName: string;

  @Column({ type: 'varchar', length: 24, default: 'Daily' })
  pricingMode: 'Hourly' | 'Daily' | 'ProjectBased';

  @Column({ type: 'int', default: 1 })
  durationUnits: number;

  @Column({ type: 'double precision' })
  rateApplied: number;

  @Column({ type: 'double precision' })
  totalFee: number;

  @Column({ type: 'double precision', default: 0 })
  latePenaltyFee: number;

  @Column({ type: 'varchar', length: 48, default: 'WAREHOUSE' })
  targetPlotId: string;

  @Column({ type: 'varchar', length: 24, default: 'Requested' })
  status: 'Requested' | 'Active' | 'Returned' | 'LateReturned' | 'Rejected' | 'Cancelled';

  @Column({ type: 'varchar', length: 48 })
  requestedAtUtc: string;

  @Column({ type: 'varchar', length: 48, nullable: true })
  startedAtUtc: string | null;

  @Column({ type: 'varchar', length: 48, nullable: true })
  expectedEndAtUtc: string | null;

  @Column({ type: 'varchar', length: 48, nullable: true })
  returnedAtUtc: string | null;

  @Column({ type: 'varchar', length: 96, nullable: true })
  idempotencyKey: string | null;
}

@Entity('marketplace_reviews')
export class MarketplaceReviewEntity {
  @PrimaryColumn({ type: 'varchar', length: 64 })
  reviewId: string;

  @Column({ type: 'varchar', length: 24 })
  referenceType: 'Trade' | 'Rental';

  @Column({ type: 'varchar', length: 64 })
  referenceId: string;

  @Column({ type: 'varchar', length: 64 })
  reviewerId: string;

  @Column({ type: 'varchar', length: 96 })
  reviewerName: string;

  @Column({ type: 'varchar', length: 64 })
  sellerId: string;

  @Column({ type: 'int' })
  rating: number;

  @Column({ type: 'varchar', length: 240, default: '' })
  comment: string;

  @CreateDateColumn()
  createdAt: Date;
}

@Entity('registered_accounts')
export class RegisteredAccountEntity {
  @PrimaryColumn({ type: 'varchar', length: 64 })
  playerId: string;

  @Column({ type: 'varchar', length: 160, unique: true })
  emailNormalized: string;

  @Column({ type: 'varchar', length: 64 })
  username: string;

  @Column({ type: 'varchar', length: 64 })
  passwordSalt: string;

  @Column({ type: 'varchar', length: 160 })
  passwordHash: string;

  @Column({ type: 'varchar', length: 48 })
  createdUtc: string;
}

@Entity('player_online_profiles')
export class PlayerOnlineProfileEntity {
  @PrimaryColumn({ type: 'varchar', length: 64 })
  playerId: string;

  @Column({ type: 'varchar', length: 64 })
  username: string;

  @Column({ type: 'varchar', length: 96 })
  displayName: string;

  @Column({ type: 'varchar', length: 120, default: '' })
  companyName: string;

  @Column({ type: 'varchar', length: 48, default: 'CivilEngineer' })
  primaryProfession: string;

  @Column({ type: 'text', default: '' })
  bio: string;

  @Column({ type: 'int', default: 1 })
  level: number;

  @Column({ type: 'int', default: 0 })
  xp: number;

  @Column({ type: 'varchar', length: 24, default: 'Online' })
  presenceState: string;

  @Column({ type: 'varchar', length: 64, nullable: true })
  activeRoomId: string | null;

  @Column({ type: 'varchar', length: 48 })
  lastHeartbeatUtc: string;

  @Column({ type: 'boolean', default: true })
  isPublicProfile: boolean;

  @UpdateDateColumn()
  updatedAt: Date;
}

@Entity('multiplayer_rooms')
export class MultiplayerRoomEntity {
  @PrimaryColumn({ type: 'varchar', length: 64 })
  roomId: string;

  @Column({ type: 'varchar', length: 120 })
  roomName: string;

  @Column({ type: 'varchar', length: 64 })
  hostPlayerId: string;

  @Column({ type: 'varchar', length: 96 })
  hostDisplayName: string;

  @Column({ type: 'varchar', length: 16, default: 'Public' })
  privacy: 'Public' | 'Private';

  @Column({ type: 'varchar', length: 128, nullable: true })
  joinCodeHash: string | null;

  @Column({ type: 'int', default: 8 })
  maxPlayers: number;

  @Column({ type: 'varchar', length: 32, default: 'global' })
  region: string;

  @Column({ type: 'varchar', length: 32, default: 'Multiplayer' })
  gameMode: string;

  @Column({ type: 'varchar', length: 32, default: 'NestBackend' })
  providerKind: string;

  @Column({ type: 'varchar', length: 24, default: 'Lobby' })
  state: 'Lobby' | 'Active' | 'Closing';

  @Column({ type: 'boolean', default: false })
  isSystemPersistent: boolean;

  @Column({ type: 'varchar', length: 48 })
  createdUtc: string;
}

@Entity('auth_sessions')
export class SessionTokenEntity {
  @PrimaryColumn({ type: 'varchar', length: 64 })
  sessionId: string;

  @Column({ type: 'varchar', length: 64 })
  playerId: string;

  @Column({ type: 'varchar', length: 48 })
  issuedUtc: string;

  @Column({ type: 'bigint' })
  expiresAtMs: number;

  @Column({ type: 'boolean', default: false })
  revoked: boolean;
}

@Entity('coop_activities')
export class CoopActivityEntity {
  @PrimaryColumn({ type: 'varchar', length: 64 })
  activityId: string;

  @Column({ type: 'varchar', length: 64 })
  projectId: string;

  @Column({ type: 'varchar', length: 64 })
  actorId: string;

  @Column({ type: 'varchar', length: 96 })
  actorName: string;

  @Column({ type: 'text' })
  message: string;

  @Column({ type: 'varchar', length: 48 })
  timestampUtc: string;

  @CreateDateColumn()
  createdAt: Date;
}

@Entity('friend_requests')
export class FriendRequestEntity {
  @PrimaryColumn({ type: 'varchar', length: 64 })
  requestId: string;

  @Column({ type: 'varchar', length: 64 })
  requesterId: string;

  @Column({ type: 'varchar', length: 96 })
  requesterName: string;

  @Column({ type: 'varchar', length: 64 })
  recipientId: string;

  @Column({ type: 'varchar', length: 96 })
  recipientName: string;

  @Column({ type: 'varchar', length: 24, default: 'Pending' })
  status: 'Pending' | 'Accepted' | 'Rejected' | 'Cancelled';

  @CreateDateColumn()
  createdAt: Date;

  @UpdateDateColumn()
  updatedAt: Date;
}

@Entity('friendships')
export class FriendshipEntity {
  @PrimaryColumn({ type: 'varchar', length: 130 })
  id: string;

  @Column({ type: 'varchar', length: 64 })
  playerOneId: string;

  @Column({ type: 'varchar', length: 64 })
  playerTwoId: string;

  @CreateDateColumn()
  createdAt: Date;
}

@Entity('player_blocks')
export class PlayerBlockEntity {
  @PrimaryColumn({ type: 'varchar', length: 130 })
  id: string;

  @Column({ type: 'varchar', length: 64 })
  blockerId: string;

  @Column({ type: 'varchar', length: 64 })
  blockedId: string;

  @Column({ type: 'varchar', length: 200, default: '' })
  reason: string;

  @CreateDateColumn()
  createdAt: Date;
}

@Entity('construction_companies')
export class ConstructionCompanyEntity {
  @PrimaryColumn({ type: 'varchar', length: 64 })
  companyId: string;

  @Column({ type: 'varchar', length: 96, unique: true })
  name: string;

  @Column({ type: 'varchar', length: 32, default: 'CIV-CORP' })
  logoCode: string;

  @Column({ type: 'varchar', length: 240, default: '' })
  description: string;

  @Column({ type: 'varchar', length: 64, default: 'General Contracting' })
  specialization: string;

  @Column({ type: 'varchar', length: 64 })
  ownerId: string;

  @Column({ type: 'varchar', length: 96 })
  ownerName: string;

  @Column({ type: 'double precision', default: 5.0 })
  reputationScore: number;

  @Column({ type: 'int', default: 0 })
  completedProjectsCount: number;

  @Column({ type: 'int', default: 0 })
  completedContractsCount: number;

  @Column({ type: 'int', default: 0 })
  reviewCount: number;

  @CreateDateColumn()
  createdAt: Date;

  @UpdateDateColumn()
  updatedAt: Date;
}

@Entity('company_memberships')
export class CompanyMembershipEntity {
  @PrimaryColumn({ type: 'varchar', length: 130 })
  id: string;

  @Column({ type: 'varchar', length: 64 })
  companyId: string;

  @Column({ type: 'varchar', length: 64 })
  playerId: string;

  @Column({ type: 'varchar', length: 96 })
  username: string;

  @Column({ type: 'varchar', length: 24, default: 'Worker' })
  role: 'Owner' | 'Director' | 'Manager' | 'Engineer' | 'Supervisor' | 'Worker';

  @CreateDateColumn()
  joinedAt: Date;

  @UpdateDateColumn()
  updatedAt: Date;
}

@Entity('company_invitations')
export class CompanyInvitationEntity {
  @PrimaryColumn({ type: 'varchar', length: 64 })
  invitationId: string;

  @Column({ type: 'varchar', length: 64 })
  companyId: string;

  @Column({ type: 'varchar', length: 96 })
  companyName: string;

  @Column({ type: 'varchar', length: 64 })
  inviterId: string;

  @Column({ type: 'varchar', length: 96 })
  inviterName: string;

  @Column({ type: 'varchar', length: 64 })
  inviteeId: string;

  @Column({ type: 'varchar', length: 96 })
  inviteeName: string;

  @Column({ type: 'varchar', length: 24, default: 'Worker' })
  proposedRole: 'Director' | 'Manager' | 'Engineer' | 'Supervisor' | 'Worker';

  @Column({ type: 'varchar', length: 24, default: 'Pending' })
  status: 'Pending' | 'Accepted' | 'Rejected' | 'Cancelled';

  @CreateDateColumn()
  createdAt: Date;

  @UpdateDateColumn()
  updatedAt: Date;
}

@Entity('chat_messages')
export class ChatMessageEntity {
  @PrimaryColumn({ type: 'varchar', length: 64 })
  messageId: string;

  @Column({ type: 'varchar', length: 24 })
  channelType: 'Private' | 'Company' | 'CoopProject' | 'Session';

  @Column({ type: 'varchar', length: 140 })
  channelId: string;

  @Column({ type: 'varchar', length: 64 })
  senderId: string;

  @Column({ type: 'varchar', length: 96 })
  senderName: string;

  @Column({ type: 'varchar', length: 64, nullable: true })
  recipientId: string | null;

  @Column({ type: 'varchar', length: 600 })
  content: string;

  @Column({ type: 'varchar', length: 24, default: 'Delivered' })
  deliveryStatus: 'Sent' | 'Delivered';

  @CreateDateColumn()
  createdAt: Date;
}

@Entity('chat_read_cursors')
export class ChatReadCursorEntity {
  @PrimaryColumn({ type: 'varchar', length: 210 })
  id: string;

  @Column({ type: 'varchar', length: 64 })
  playerId: string;

  @Column({ type: 'varchar', length: 140 })
  channelId: string;

  @Column({ type: 'bigint', default: 0 })
  lastReadAtMs: number;

  @UpdateDateColumn()
  updatedAt: Date;
}

@Entity('chat_reports')
export class ChatReportEntity {
  @PrimaryColumn({ type: 'varchar', length: 64 })
  reportId: string;

  @Column({ type: 'varchar', length: 64 })
  reporterId: string;

  @Column({ type: 'varchar', length: 64 })
  reportedPlayerId: string;

  @Column({ type: 'varchar', length: 64 })
  messageId: string;

  @Column({ type: 'varchar', length: 240 })
  reason: string;

  @CreateDateColumn()
  createdAt: Date;
}

@Entity('player_notifications')
export class PlayerNotificationEntity {
  @PrimaryColumn({ type: 'varchar', length: 64 })
  notificationId: string;

  @Column({ type: 'varchar', length: 64 })
  playerId: string;

  @Column({ type: 'varchar', length: 24 })
  category: 'Friend' | 'Company' | 'Project' | 'Chat' | 'Labour' | 'Trading' | 'Construction';

  @Column({ type: 'varchar', length: 120 })
  title: string;

  @Column({ type: 'varchar', length: 280 })
  message: string;

  @Column({ type: 'varchar', length: 64, default: 'Notifications' })
  targetRoute: string;

  @Column({ type: 'varchar', length: 64, nullable: true })
  referenceId: string | null;

  @Column({ type: 'boolean', default: false })
  isRead: boolean;

  @CreateDateColumn()
  createdAt: Date;
}

@Entity('ad_reward_claims')
export class AdRewardClaimEntity {
  @PrimaryColumn({ type: 'varchar', length: 96 })
  nonce: string;

  @Column({ type: 'varchar', length: 64 })
  playerId: string;

  @Column({ type: 'varchar', length: 96 })
  adUnitId: string;

  @Column({ type: 'int', default: 1 })
  slotsGranted: number;

  @Column({ type: 'varchar', length: 48 })
  claimedUtc: string;
}

@Entity('idempotency_records')
export class IdempotencyRecordEntity {
  @PrimaryColumn({ type: 'varchar', length: 160 })
  compositeKey: string;

  @Column({ type: 'varchar', length: 48 })
  scope: string;

  @Column({ type: 'varchar', length: 64 })
  playerId: string;

  @Column({ type: 'varchar', length: 96 })
  idempotencyKey: string;

  @Column({ type: 'text', nullable: true })
  responseJson: string | null;

  @CreateDateColumn()
  createdAt: Date;
}

@Entity('multiplayer_room_members')
export class MultiplayerRoomMemberEntity {
  @PrimaryColumn({ type: 'varchar', length: 140 })
  id: string;

  @Column({ type: 'varchar', length: 64 })
  roomId: string;

  @Column({ type: 'varchar', length: 64 })
  playerId: string;

  @Column({ type: 'varchar', length: 64 })
  displayName: string;

  @Column({ type: 'varchar', length: 32, default: 'Builder' })
  role: string;

  @Column({ type: 'varchar', length: 24, default: 'Connected' })
  connectionState: string;

  @Column({ type: 'double precision', default: 0 })
  x: number;

  @Column({ type: 'double precision', default: 0 })
  y: number;

  @Column({ type: 'double precision', default: 0 })
  z: number;

  @Column({ type: 'bigint', default: 0 })
  lastHeartbeatMs: number;

  @UpdateDateColumn()
  updatedAt: Date;
}

@Entity('security_audit_logs')
export class SecurityAuditLogEntity {
  @PrimaryColumn({ type: 'varchar', length: 64 })
  auditId: string;

  @Column({ type: 'varchar', length: 64 })
  actorId: string;

  @Column({ type: 'varchar', length: 48 })
  category: string;

  @Column({ type: 'varchar', length: 16, default: 'WARN' })
  severity: 'INFO' | 'WARN' | 'HIGH';

  @Column({ type: 'varchar', length: 240 })
  summary: string;

  @Column({ type: 'text', nullable: true })
  metadataJson: string | null;

  @CreateDateColumn()
  createdAt: Date;
}
