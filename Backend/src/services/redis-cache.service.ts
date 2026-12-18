import * as crypto from 'crypto';
import { Injectable, Logger, OnModuleDestroy } from '@nestjs/common';
import Redis from 'ioredis';
import { redactDatabaseUrl } from '../config/env.config';

export interface DistributedLockHandle {
  key: string;
  token: string;
  distributed: boolean;
}

export interface RedisCoordinationStatus {
  mode: 'distributed-redis' | 'single-instance-fallback';
  redisConfigured: boolean;
  redisConnected: boolean;
  redisUrlRedacted: string;
  pubSubActive: boolean;
  lastError: string | null;
}

/**
 * Optional Redis distributed coordination & caching adapter.
 * Supports distributed idempotency, token-safe mutex locks, sliding-window rate limits,
 * presence hashes, session revocation lists, and cross-instance Socket.IO pub/sub relay.
 * Falls back cleanly to single-instance in-memory coordination when Redis is absent,
 * without ever claiming distributed consistency while disconnected.
 */
@Injectable()
export class RedisCacheService implements OnModuleDestroy {
  private readonly logger = new Logger(RedisCacheService.name);
  private client: Redis | null = null;
  private pubClient: Redis | null = null;
  private subClient: Redis | null = null;

  private readonly memoryFallback = new Map<string, { value: string; expiresAt?: number }>();
  private readonly memLocks = new Map<string, { token: string; expiresAt: number }>();
  private readonly memRateWindows = new Map<string, number[]>();
  private readonly pubSubHandlers = new Set<(channel: string, payload: unknown) => void>();

  private connected = false;
  private pubSubActive = false;
  private lastError: string | null = null;
  private readonly configuredUrl: string;

  constructor() {
    this.configuredUrl = (process.env.REDIS_URL || 'redis://127.0.0.1:6379').trim();

    if (process.env.NODE_ENV !== 'test') {
      try {
        const useTls = this.configuredUrl.startsWith('rediss://') || process.env.REDIS_TLS === 'true';
        const client = new Redis(this.configuredUrl, {
          maxRetriesPerRequest: 1,
          lazyConnect: true,
          connectTimeout: 2500,
          tls: useTls ? {} : undefined,
          retryStrategy: (times) => {
            if (process.env.REDIS_REQUIRED !== 'true' && times > 2) return null;
            return Math.min(times * 1000, 15000);
          },
        });
        this.attachClient(client);
      } catch (err) {
        this.connected = false;
        this.lastError = err instanceof Error ? err.message : String(err);
      }
    }
  }

  /**
   * Binds an ioredis-compatible client (also used by automated tests with a live or simulated Redis client).
   */
  attachClient(client: Redis): void {
    this.client = client;
    client.on('ready', () => {
      this.connected = true;
      this.lastError = null;
      this.logger.log(`Connected to Redis (${redactDatabaseUrl(this.configuredUrl)}) — distributed coordination ACTIVE.`);
    });
    client.on('error', (err) => {
      this.connected = false;
      this.lastError = err?.message || 'Redis error';
    });
    client.on('end', () => {
      this.connected = false;
      this.pubSubActive = false;
    });

    if (typeof client.connect === 'function' && (client as unknown as { status?: string }).status === 'wait') {
      client
        .connect()
        .then(() => {
          this.connected = true;
          this.lastError = null;
          this.logger.log(`Connected to Redis (${redactDatabaseUrl(this.configuredUrl)}).`);
        })
        .catch((err) => {
          this.connected = false;
          this.lastError = err instanceof Error ? err.message : 'Redis unavailable';
          this.logger.warn(`Redis unavailable (${this.lastError}); using single-instance fallback.`);
        });
    } else if ((client as unknown as { status?: string }).status === 'ready') {
      this.connected = true;
    }
  }

  getStatus(): RedisCoordinationStatus {
    return {
      mode: this.connected && this.client ? 'distributed-redis' : 'single-instance-fallback',
      redisConfigured: Boolean(process.env.REDIS_URL),
      redisConnected: this.connected && Boolean(this.client),
      redisUrlRedacted: redactDatabaseUrl(this.configuredUrl),
      pubSubActive: this.pubSubActive,
      lastError: this.lastError,
    };
  }

  isRedisConnected(): boolean {
    return this.connected && Boolean(this.client);
  }

  async get(key: string): Promise<string | null> {
    if (this.client && this.connected) {
      try {
        return await this.client.get(key);
      } catch (err) {
        this.handleRedisError(err);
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
      } catch (err) {
        this.handleRedisError(err);
      }
    }
    this.memoryFallback.set(key, {
      value,
      expiresAt: ttlSeconds ? Date.now() + ttlSeconds * 1000 : undefined,
    });
  }

  async checkIdempotency(key: string, ttlSeconds = 300): Promise<boolean> {
    return this.checkIdempotencyScoped('global', key, ttlSeconds);
  }

  async checkIdempotencyScoped(scope: string, key: string, ttlSeconds = 300): Promise<boolean> {
    const namespaced = `idem:${scope}:${key}`;
    if (this.client && this.connected) {
      try {
        const res = await this.client.set(namespaced, '1', 'EX', ttlSeconds, 'NX');
        return res === 'OK';
      } catch (err) {
        this.handleRedisError(err);
      }
    }
    const existing = await this.get(namespaced);
    if (existing) return false;
    await this.set(namespaced, '1', ttlSeconds);
    return true;
  }

  async acquireLock(resourceKey: string, ttlMs = 10000): Promise<DistributedLockHandle | null> {
    const lockKey = `lock:${resourceKey}`;
    const token = crypto.randomBytes(12).toString('hex');

    if (this.client && this.connected) {
      try {
        const res = await this.client.set(lockKey, token, 'PX', ttlMs, 'NX');
        if (res === 'OK') return { key: lockKey, token, distributed: true };
        return null;
      } catch (err) {
        this.handleRedisError(err);
      }
    }

    const existing = this.memLocks.get(lockKey);
    const now = Date.now();
    if (existing && existing.expiresAt > now) {
      return null;
    }
    this.memLocks.set(lockKey, { token, expiresAt: now + ttlMs });
    return { key: lockKey, token, distributed: false };
  }

  async releaseLock(handle: DistributedLockHandle | null): Promise<void> {
    if (!handle) return;
    if (handle.distributed && this.client && this.connected) {
      try {
        const lua =
          "if redis.call('get', KEYS[1]) == ARGV[1] then return redis.call('del', KEYS[1]) else return 0 end";
        await this.client.eval(lua, 1, handle.key, handle.token);
        return;
      } catch (err) {
        this.handleRedisError(err);
      }
    }
    const cur = this.memLocks.get(handle.key);
    if (cur && cur.token === handle.token) {
      this.memLocks.delete(handle.key);
    }
  }

  async consumeRateLimit(
    bucketKey: string,
    maxCount: number,
    windowSeconds: number,
  ): Promise<{ allowed: boolean; remaining: number }> {
    const fullKey = `rl:${bucketKey}`;
    if (this.client && this.connected) {
      try {
        const count = await this.client.incr(fullKey);
        if (count === 1) {
          await this.client.expire(fullKey, windowSeconds);
        }
        return {
          allowed: count <= maxCount,
          remaining: Math.max(0, maxCount - count),
        };
      } catch (err) {
        this.handleRedisError(err);
      }
    }

    const now = Date.now();
    const cutoff = now - windowSeconds * 1000;
    const recent = (this.memRateWindows.get(fullKey) || []).filter((t) => t > cutoff);
    if (recent.length >= maxCount) {
      this.memRateWindows.set(fullKey, recent);
      return { allowed: false, remaining: 0 };
    }
    recent.push(now);
    this.memRateWindows.set(fullKey, recent);
    return { allowed: true, remaining: Math.max(0, maxCount - recent.length) };
  }

  async markSessionRevoked(sessionId: string, ttlSeconds = 7 * 86400): Promise<void> {
    if (!sessionId) return;
    await this.set(`revoked:sess:${sessionId}`, '1', ttlSeconds);
  }

  async isSessionRevoked(sessionId: string): Promise<boolean> {
    if (!sessionId) return true;
    const v = await this.get(`revoked:sess:${sessionId}`);
    return v === '1';
  }

  async setPresence(playerId: string, payload: Record<string, unknown>, ttlSeconds = 60): Promise<void> {
    if (!playerId) return;
    await this.set(`presence:${playerId}`, JSON.stringify(payload), ttlSeconds);
  }

  async getPresence<T = Record<string, unknown>>(playerId: string): Promise<T | null> {
    if (!playerId) return null;
    const raw = await this.get(`presence:${playerId}`);
    if (!raw) return null;
    try {
      return JSON.parse(raw) as T;
    } catch {
      return null;
    }
  }

  async startPubSubRelay(
    channelName: string,
    onMessage: (channel: string, payload: unknown) => void,
  ): Promise<boolean> {
    this.pubSubHandlers.add(onMessage);
    if (!this.client || !this.connected) {
      return false;
    }
    if (this.pubSubActive && this.pubClient && this.subClient) {
      return true;
    }
    try {
      if (typeof this.client.duplicate !== 'function') return false;
      this.pubClient = this.client.duplicate();
      this.subClient = this.client.duplicate();
      await Promise.all([
        this.pubClient.connect?.().catch(() => undefined),
        this.subClient.connect?.().catch(() => undefined),
      ]);
      await this.subClient.subscribe(channelName);
      this.subClient.on('message', (chan, raw) => {
        try {
          const parsed = JSON.parse(raw);
          for (const handler of this.pubSubHandlers) handler(chan, parsed);
        } catch {
          // Ignore malformed pubsub packet
        }
      });
      this.pubSubActive = true;
      return true;
    } catch (err) {
      this.handleRedisError(err);
      this.pubSubActive = false;
      return false;
    }
  }

  async publishCrossInstanceEvent(channelName: string, payload: unknown): Promise<boolean> {
    if (!this.pubClient || !this.pubSubActive) return false;
    try {
      await this.pubClient.publish(channelName, JSON.stringify(payload));
      return true;
    } catch (err) {
      this.handleRedisError(err);
      return false;
    }
  }

  private handleRedisError(err: unknown) {
    this.connected = false;
    this.pubSubActive = false;
    this.lastError = err instanceof Error ? err.message : String(err);
  }

  async onModuleDestroy(): Promise<void> {
    const tasks: Array<Promise<unknown>> = [];
    if (this.subClient && typeof this.subClient.quit === 'function') tasks.push(this.subClient.quit().catch(() => undefined));
    if (this.pubClient && typeof this.pubClient.quit === 'function') tasks.push(this.pubClient.quit().catch(() => undefined));
    if (this.client && typeof this.client.quit === 'function') tasks.push(this.client.quit().catch(() => undefined));
    await Promise.all(tasks);
  }
}
