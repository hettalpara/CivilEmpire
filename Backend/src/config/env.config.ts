import * as fs from 'fs';
import * as path from 'path';
import * as dotenv from 'dotenv';

let envLoaded = false;

export const JWT_ISSUER = process.env.JWT_ISSUER || 'civil-empire-api';
export const JWT_AUDIENCE = process.env.JWT_AUDIENCE || 'civil-empire-clients';
export const DEV_FALLBACK_JWT_SECRET = 'civil-empire-dev-secret-change-in-prod';

export function loadEnvFile(force = false): void {
  if (envLoaded && !force) return;
  if (!force && process.env.NODE_ENV === 'test' && process.env.PG_INTEGRATION_TEST !== 'true') {
    return;
  }
  envLoaded = true;

  const candidates = [
    path.resolve(process.cwd(), '.env'),
    path.resolve(__dirname, '../../.env'),
    path.resolve(__dirname, '../../../.env'),
  ];
  for (const candidate of candidates) {
    if (fs.existsSync(candidate)) {
      dotenv.config({ path: candidate, override: false, quiet: true } as dotenv.DotenvConfigOptions);
      break;
    }
  }
}

export function isPostgresRequired(): boolean {
  return process.env.USE_POSTGRES === 'true';
}

export function isProductionMode(): boolean {
  return process.env.NODE_ENV === 'production';
}

export function getJwtSecret(): string {
  const secret = (process.env.JWT_SECRET || '').trim();
  if (isProductionMode() && (secret.length < 24 || secret === DEV_FALLBACK_JWT_SECRET)) {
    throw new Error('NODE_ENV=production requires a strong JWT_SECRET (>= 24 chars, non-default).');
  }
  return secret || DEV_FALLBACK_JWT_SECRET;
}

export function getCorsOrigins(): string | string[] {
  const raw = (process.env.CORS_ORIGINS || '').trim();
  if (!raw || raw === '*') {
    return '*';
  }
  return raw.split(',').map((s) => s.trim()).filter(Boolean);
}

export function redactDatabaseUrl(rawUrl?: string): string {
  if (!rawUrl) return '<unset>';
  try {
    const u = new URL(rawUrl);
    if (u.password) u.password = '***';
    return u.toString();
  } catch {
    return rawUrl.replace(/\/\/([^:]+):([^@]+)@/, '//$1:***@');
  }
}

export function validateEnvOrThrow(): void {
  loadEnvFile();

  const port = Number(process.env.PORT || 4000);
  if (!Number.isFinite(port) || port <= 0 || port > 65535) {
    throw new Error(`Invalid PORT environment variable: '${process.env.PORT}'.`);
  }

  const redisUrl = (process.env.REDIS_URL || '').trim();
  if (redisUrl && !redisUrl.startsWith('redis://') && !redisUrl.startsWith('rediss://')) {
    throw new Error('REDIS_URL must begin with redis:// or rediss://');
  }

  if (isProductionMode()) {
    getJwtSecret();
    const adminKey = (process.env.ADMIN_API_KEY || '').trim();
    if (adminKey.length < 16) {
      throw new Error('NODE_ENV=production requires ADMIN_API_KEY to be at least 16 characters.');
    }
    if (process.env.ALLOW_DEV_FIREBASE_STUB === 'true') {
      throw new Error('ALLOW_DEV_FIREBASE_STUB=true is forbidden in production.');
    }
    if (process.env.ALLOW_GUEST_LOGIN === 'true') {
      throw new Error('ALLOW_GUEST_LOGIN=true without device proof is forbidden in production unless explicitly disabled.');
    }
  }

  if (isPostgresRequired()) {
    const dbUrl = (process.env.DATABASE_URL || '').trim();
    if (!dbUrl) {
      throw new Error('USE_POSTGRES=true requires DATABASE_URL to be set in .env or environment.');
    }
    if (!dbUrl.startsWith('postgres://') && !dbUrl.startsWith('postgresql://')) {
      throw new Error('DATABASE_URL must begin with postgresql:// or postgres://');
    }
    if (process.env.TYPEORM_SYNCHRONIZE === 'true' && isProductionMode()) {
      throw new Error('TYPEORM_SYNCHRONIZE=true is forbidden in production when USE_POSTGRES=true.');
    }
  }
}
