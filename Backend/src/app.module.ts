import { Inject, Logger, Module, OnModuleInit, Optional } from '@nestjs/common';
import { JwtModule } from '@nestjs/jwt';
import { TypeOrmModule } from '@nestjs/typeorm';
import { DataSource } from 'typeorm';
import {
  getJwtSecret,
  isPostgresRequired,
  JWT_AUDIENCE,
  JWT_ISSUER,
  loadEnvFile,
  redactDatabaseUrl,
  validateEnvOrThrow,
} from './config/env.config';
import { AdminController } from './controllers/admin.controller';
import { GameController } from './controllers/game.controller';
import {
  AdRewardClaimEntity,
  AntiCheatEventEntity,
  ChatMessageEntity,
  ChatReadCursorEntity,
  ChatReportEntity,
  CompanyInvitationEntity,
  CompanyMembershipEntity,
  ConstructionCompanyEntity,
  ContractEntity,
  CoopActivityEntity,
  CoopConstructionProjectEntity,
  CoopConstructionTaskEntity,
  CoopProjectMemberEntity,
  EmployerJobPostingEntity,
  EmploymentContractEntity,
  EmploymentWorkRecordEntity,
  EquipmentRentalBookingEntity,
  EquipmentRentalListingEntity,
  FriendRequestEntity,
  FriendshipEntity,
  IdempotencyRecordEntity,
  InventoryEntity,
  JobBidApplicationEntity,
  LandPlotEntity,
  LoanEntity,
  MarketplaceReviewEntity,
  MultiplayerRoomEntity,
  MultiplayerRoomMemberEntity,
  OnlineWorkerProfileEntity,
  OwnershipCertificateEntity,
  PlayerBlockEntity,
  PlayerEntity,
  PlayerMaterialListingEntity,
  PlayerNotificationEntity,
  PlayerOnlineProfileEntity,
  PlayerOwnedEquipmentEntity,
  PlayerTradeTransactionEntity,
  RegisteredAccountEntity,
  SecurityAuditLogEntity,
  SessionTokenEntity,
  TransactionRecordEntity,
} from './database/entities';
import { CoopConstructionService } from './services/coop-construction.service';
import { EconomyService } from './services/economy.service';
import { LabourMarketplaceService } from './services/labour-marketplace.service';
import { MultiplayerGateway } from './services/multiplayer.gateway';
import { MultiplayerSessionService } from './services/multiplayer-session.service';
import { PlayerTradingService } from './services/player-trading.service';
import { RedisCacheService } from './services/redis-cache.service';
import { SocialCompanyService } from './services/social-company.service';

loadEnvFile();
validateEnvOrThrow();

const dbImports = isPostgresRequired()
  ? [
      TypeOrmModule.forRoot({
        type: 'postgres',
        url: process.env.DATABASE_URL,
        entities: [
            PlayerEntity,
            LandPlotEntity,
            LoanEntity,
            InventoryEntity,
            ContractEntity,
            AntiCheatEventEntity,
            TransactionRecordEntity,
            OwnershipCertificateEntity,
            OnlineWorkerProfileEntity,
            EmployerJobPostingEntity,
            JobBidApplicationEntity,
            EmploymentContractEntity,
            EmploymentWorkRecordEntity,
            CoopConstructionProjectEntity,
            CoopProjectMemberEntity,
            CoopConstructionTaskEntity,
            PlayerMaterialListingEntity,
            PlayerTradeTransactionEntity,
            PlayerOwnedEquipmentEntity,
            EquipmentRentalListingEntity,
            EquipmentRentalBookingEntity,
            MarketplaceReviewEntity,
            RegisteredAccountEntity,
            PlayerOnlineProfileEntity,
            MultiplayerRoomEntity,
            SessionTokenEntity,
            CoopActivityEntity,
            FriendRequestEntity,
            FriendshipEntity,
            PlayerBlockEntity,
            ConstructionCompanyEntity,
            CompanyMembershipEntity,
            CompanyInvitationEntity,
            ChatMessageEntity,
            ChatReadCursorEntity,
            ChatReportEntity,
            PlayerNotificationEntity,
            AdRewardClaimEntity,
            IdempotencyRecordEntity,
            MultiplayerRoomMemberEntity,
            SecurityAuditLogEntity,
          ],
          synchronize: false,
          retryAttempts: 2,
          retryDelay: 1000,
          migrations: ['dist/database/migrations/*.js'],
        }),
        TypeOrmModule.forFeature([
          PlayerEntity,
          LandPlotEntity,
          LoanEntity,
          InventoryEntity,
          ContractEntity,
          AntiCheatEventEntity,
          TransactionRecordEntity,
          OwnershipCertificateEntity,
          OnlineWorkerProfileEntity,
          EmployerJobPostingEntity,
          JobBidApplicationEntity,
          EmploymentContractEntity,
          EmploymentWorkRecordEntity,
          CoopConstructionProjectEntity,
          CoopProjectMemberEntity,
          CoopConstructionTaskEntity,
          PlayerMaterialListingEntity,
          PlayerTradeTransactionEntity,
          PlayerOwnedEquipmentEntity,
          EquipmentRentalListingEntity,
          EquipmentRentalBookingEntity,
          MarketplaceReviewEntity,
          RegisteredAccountEntity,
          PlayerOnlineProfileEntity,
          MultiplayerRoomEntity,
          SessionTokenEntity,
          CoopActivityEntity,
          FriendRequestEntity,
          FriendshipEntity,
          PlayerBlockEntity,
          ConstructionCompanyEntity,
          CompanyMembershipEntity,
          CompanyInvitationEntity,
          ChatMessageEntity,
          ChatReadCursorEntity,
          ChatReportEntity,
          PlayerNotificationEntity,
          AdRewardClaimEntity,
          IdempotencyRecordEntity,
          MultiplayerRoomMemberEntity,
          SecurityAuditLogEntity,
        ]),
      ]
    : [];

@Module({
  imports: [
    ...dbImports,
    JwtModule.register({
      secret: getJwtSecret(),
      signOptions: {
        expiresIn: '7d',
        issuer: JWT_ISSUER,
        audience: JWT_AUDIENCE,
        algorithm: 'HS256',
      },
      verifyOptions: {
        issuer: JWT_ISSUER,
        audience: JWT_AUDIENCE,
        algorithms: ['HS256'],
      },
    }),
  ],
  controllers: [GameController, AdminController],
  providers: [
    RedisCacheService,
    EconomyService,
    MultiplayerSessionService,
    LabourMarketplaceService,
    CoopConstructionService,
    PlayerTradingService,
    SocialCompanyService,
    MultiplayerGateway,
  ],
})
export class AppModule implements OnModuleInit {
  private readonly logger = new Logger(AppModule.name);

  constructor(@Optional() @Inject(DataSource) private readonly dataSource?: DataSource) {}

  async onModuleInit(): Promise<void> {
    if (isPostgresRequired()) {
      if (!this.dataSource || !this.dataSource.isInitialized) {
        throw new Error(
          `USE_POSTGRES=true but TypeORM DataSource is not initialized (${redactDatabaseUrl(process.env.DATABASE_URL)}). Refusing to fall back to in-memory storage.`,
        );
      }
      await this.dataSource.query('SELECT 1');
      this.logger.log(`Verified PostgreSQL connection (${redactDatabaseUrl(process.env.DATABASE_URL)})`);
    }
  }
}
