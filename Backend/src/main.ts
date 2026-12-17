import 'reflect-metadata';
import { NestFactory } from '@nestjs/core';
import helmet from 'helmet';
import { AppModule } from './app.module';

async function bootstrap() {
  const app = await NestFactory.create(AppModule);
  app.use(helmet());
  app.enableCors({ origin: '*' });
  const port = Number(process.env.PORT || 4000);
  await app.listen(port);
  console.log(`Civil Empire NestJS Backend running on http://127.0.0.1:${port}`);
}

bootstrap();
