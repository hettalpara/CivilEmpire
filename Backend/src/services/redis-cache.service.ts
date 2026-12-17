import { Injectable, Logger, OnModuleDestroy } from '@nestjs/common';
import Redis from 'ioredis';

@Injectable()
export class RedisCacheService implements OnModuleDestroy {
  private readonly logger = new Logger(RedisCacheService.name);
  private client: Redis | null = null;
  private readonly memoryFallback = new Map<string, { value: string; expiresAt?: number }>();
  private connected = false;

  constructor() {
    const url = process.env.REDIS_URL || 'redis://127.0.0.1:6379';
    if (process.env.NODE_ENV !== 'test') {
      try {
        this.client = new Redis(url, {
          maxRetriesPerRequest: 1,
          lazyConnect: true,
          retryStrategy: () => null,
        });
        this.client
          .connect()
          .then(() => {
            this.connected = true;
            this.logger.log(`Connected to Redis at ${url}`);
          })
          .catch(() => {
            this.connected = false;
            this.logger.warn('Redis unavailable; using in-memory cache fallback.');
          });
      } catch {
        this.connected = false;
      }
    }
  }

  async get(key: string): Promise<string | null> {
    if (this.client && this.connected) {
      try {
        return await this.client.get(key);
      } catch {
        this.connected = false;
      }
    }
    const entry = this.memoryFallback.get(key);
    if (!entry) return null;
    if (entry.expiresAt && Date.now() > entry.expiresAt) {
      this.memoryFallback.delete(key);
      return null;
    }
    return entry.value;
  }

  async set(key: string, value: string, ttlSeconds?: number): Promise<void> {
    if (this.client && this.connected) {
      try {
        if (ttlSeconds) await this.client.set(key, value, 'EX', ttlSeconds);
        else await this.client.set(key, value);
        return;
      } catch {
        this.connected = false;
      }
    }
    this.memoryFallback.set(key, {
      value,
      expiresAt: ttlSeconds ? Date.now() + ttlSeconds * 1000 : undefined,
    });
  }

  async checkIdempotency(key: string): Promise<boolean> {
    const existing = await this.get(`idem:${key}`);
    if (existing) return false;
    await this.set(`idem:${key}`, '1', 300);
    return true;
  }

  isRedisConnected(): boolean {
    return this.connected;
  }

  async onModuleDestroy(): Promise<void> {
    if (this.client) {
      await this.client.quit().catch(() => undefined);
    }
  }
}
