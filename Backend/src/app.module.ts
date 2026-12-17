import { Module } from '@nestjs/common';
import { JwtModule } from '@nestjs/jwt';
import { TypeOrmModule } from '@nestjs/typeorm';
import { AdminController } from './controllers/admin.controller';
import { GameController } from './controllers/game.controller';
import {
  AntiCheatEventEntity,
  ContractEntity,
  InventoryEntity,
  LandPlotEntity,
  LoanEntity,
  OwnershipCertificateEntity,
  PlayerEntity,
  TransactionRecordEntity,
} from './database/entities';
import { EconomyService } from './services/economy.service';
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
  providers: [RedisCacheService, EconomyService, MultiplayerSessionService, MultiplayerGateway],
})
export class AppModule {}
