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

  @Column({ type: 'varchar', length: 32 })
  zone: string;

  @Column({ type: 'double precision' })
  price: number;

  @Column({ type: 'int' })
  maxFloors: number;

  @Column({ type: 'varchar', length: 64, nullable: true })
  ownerId: string | null;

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
