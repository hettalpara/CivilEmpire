import { Queue, Worker } from 'bullmq';
import { Logger } from '@nestjs/common';

export class EconomySchedulerWorker {
  private readonly logger = new Logger(EconomySchedulerWorker.name);
  private queue: Queue | null = null;
  private worker: Worker | null = null;

  start(redisUrl: string, onTick: (jobName: string) => Promise<void>) {
    if (process.env.ENABLE_BULLMQ !== 'true') return;
    try {
      const connection = { url: redisUrl };
      this.queue = new Queue('civil-empire-ticks', { connection });
      this.worker = new Worker(
        'civil-empire-ticks',
        async (job) => {
          await onTick(job.name);
        },
        { connection },
      );
      this.queue.add('emi-and-rent-cycle', {}, { repeat: { every: 60000 } }).catch(() => undefined);
      this.logger.log('BullMQ background jobs started.');
    } catch {
      this.logger.warn('BullMQ skipped (Redis unavailable).');
    }
  }

  async stop() {
    await this.worker?.close();
    await this.queue?.close();
  }
}
