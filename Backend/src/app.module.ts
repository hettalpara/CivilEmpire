import { Module } from '@nestjs/common';
import { JwtModule } from '@nestjs/jwt';
import { TypeOrmModule } from '@nestjs/typeorm';
import { AdminController } from './controllers/admin.controller';
import { GameController } from './controllers/game.controller';
import {
  AntiCheatEventEntity,
  ContractEntity,
  EmployerJobPostingEntity,
  EmploymentContractEntity,
  EmploymentWorkRecordEntity,
  InventoryEntity,
  JobBidApplicationEntity,
  LandPlotEntity,
  LoanEntity,
  OnlineWorkerProfileEntity,
  OwnershipCertificateEntity,
  PlayerEntity,
  TransactionRecordEntity,
} from './database/entities';
import { EconomyService } from './services/economy.service';
import { LabourMarketplaceService } from './services/labour-marketplace.service';
import { MultiplayerGateway } from './services/multiplayer.gateway';
import { MultiplayerSessionService } from './services/multiplayer-session.service';
import { RedisCacheService } from './services/redis-cache.service';

const dbImports =
  process.env.USE_POSTGRES === 'true' && process.env.DATABASE_URL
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
          ],
          synchronize: true,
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
        ]),
      ]
    : [];

@Module({
  imports: [
    ...dbImports,
    JwtModule.register({
      secret: process.env.JWT_SECRET || 'civil-empire-dev-secret-change-in-prod',
      signOptions: { expiresIn: '7d' },
    }),
  ],
  controllers: [GameController, AdminController],
  providers: [RedisCacheService, EconomyService, MultiplayerSessionService, LabourMarketplaceService, MultiplayerGateway],
})
export class AppModule {}
