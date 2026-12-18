import { getCorsOrigins, isPostgresRequired, loadEnvFile, redactDatabaseUrl, validateEnvOrThrow } from './config/env.config';
loadEnvFile();

import 'reflect-metadata';
import { Logger, ValidationPipe } from '@nestjs/common';
import { NestFactory } from '@nestjs/core';
import helmet from 'helmet';
import { AppModule } from './app.module';

async function bootstrap() {
  const logger = new Logger('Bootstrap');
  try {
    validateEnvOrThrow();
    if (isPostgresRequired()) {
      logger.log(
        `PostgreSQL mandatory mode enabled (${redactDatabaseUrl(process.env.DATABASE_URL)}, synchronize=${process.env.TYPEORM_SYNCHRONIZE === 'true'})`,
      );
    } else {
      logger.warn('USE_POSTGRES is not true — running in volatile in-memory development mode.');
    }

    const app = await NestFactory.create(AppModule);
    app.use(helmet());
    app.enableCors({ origin: getCorsOrigins() });
    app.useGlobalPipes(
      new ValidationPipe({
        whitelist: false,
        transform: true,
        forbidUnknownValues: false,
      }),
    );

    const port = Number(process.env.PORT || 4000);
    await app.listen(port);
    logger.log(`Civil Empire NestJS Backend running on http://127.0.0.1:${port}`);
  } catch (err) {
    const msg = err instanceof Error ? err.message : String(err);
    logger.error(`Fatal startup failure: ${msg}`);
    process.exit(1);
  }
}

bootstrap();
