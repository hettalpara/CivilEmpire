import { MigrationInterface, QueryRunner } from 'typeorm';

export class Phase11FSocialCompaniesChatNotifications1768000000000 implements MigrationInterface {
  name = 'Phase11FSocialCompaniesChatNotifications1768000000000';

  public async up(queryRunner: QueryRunner): Promise<void> {
    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "friend_requests" (
        "requestId" varchar(64) PRIMARY KEY,
        "requesterId" varchar(64) NOT NULL,
        "requesterName" varchar(96) NOT NULL,
        "recipientId" varchar(64) NOT NULL,
        "recipientName" varchar(96) NOT NULL,
        "status" varchar(24) NOT NULL DEFAULT 'Pending',
        "createdAt" TIMESTAMP NOT NULL DEFAULT now(),
        "updatedAt" TIMESTAMP NOT NULL DEFAULT now()
      );
      CREATE INDEX IF NOT EXISTS "idx_friend_req_recipient" ON "friend_requests" ("recipientId", "status");
      CREATE INDEX IF NOT EXISTS "idx_friend_req_requester" ON "friend_requests" ("requesterId", "status");
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "friendships" (
        "id" varchar(130) PRIMARY KEY,
        "playerOneId" varchar(64) NOT NULL,
        "playerTwoId" varchar(64) NOT NULL,
        "createdAt" TIMESTAMP NOT NULL DEFAULT now()
      );
      CREATE UNIQUE INDEX IF NOT EXISTS "uq_friendship_pair" ON "friendships" ("playerOneId", "playerTwoId");
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "player_blocks" (
        "id" varchar(130) PRIMARY KEY,
        "blockerId" varchar(64) NOT NULL,
        "blockedId" varchar(64) NOT NULL,
        "reason" varchar(200) NOT NULL DEFAULT '',
        "createdAt" TIMESTAMP NOT NULL DEFAULT now()
      );
      CREATE UNIQUE INDEX IF NOT EXISTS "uq_player_block_pair" ON "player_blocks" ("blockerId", "blockedId");
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "construction_companies" (
        "companyId" varchar(64) PRIMARY KEY,
        "name" varchar(96) NOT NULL,
        "logoCode" varchar(32) NOT NULL DEFAULT 'CIV-CORP',
        "description" varchar(240) NOT NULL DEFAULT '',
        "specialization" varchar(64) NOT NULL DEFAULT 'General Contracting',
        "ownerId" varchar(64) NOT NULL,
        "ownerName" varchar(96) NOT NULL,
        "reputationScore" double precision NOT NULL DEFAULT 5.0,
        "completedProjectsCount" int NOT NULL DEFAULT 0,
        "completedContractsCount" int NOT NULL DEFAULT 0,
        "reviewCount" int NOT NULL DEFAULT 0,
        "createdAt" TIMESTAMP NOT NULL DEFAULT now(),
        "updatedAt" TIMESTAMP NOT NULL DEFAULT now()
      );
      CREATE UNIQUE INDEX IF NOT EXISTS "uq_company_name_lower" ON "construction_companies" (LOWER("name"));
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "company_memberships" (
        "id" varchar(130) PRIMARY KEY,
        "companyId" varchar(64) NOT NULL,
        "playerId" varchar(64) NOT NULL,
        "username" varchar(96) NOT NULL,
        "role" varchar(24) NOT NULL DEFAULT 'Worker',
        "joinedAt" TIMESTAMP NOT NULL DEFAULT now(),
        "updatedAt" TIMESTAMP NOT NULL DEFAULT now()
      );
      CREATE UNIQUE INDEX IF NOT EXISTS "uq_company_member_player" ON "company_memberships" ("playerId");
      CREATE INDEX IF NOT EXISTS "idx_company_members_company" ON "company_memberships" ("companyId");
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "company_invitations" (
        "invitationId" varchar(64) PRIMARY KEY,
        "companyId" varchar(64) NOT NULL,
        "companyName" varchar(96) NOT NULL,
        "inviterId" varchar(64) NOT NULL,
        "inviterName" varchar(96) NOT NULL,
        "inviteeId" varchar(64) NOT NULL,
        "inviteeName" varchar(96) NOT NULL,
        "proposedRole" varchar(24) NOT NULL DEFAULT 'Worker',
        "status" varchar(24) NOT NULL DEFAULT 'Pending',
        "createdAt" TIMESTAMP NOT NULL DEFAULT now(),
        "updatedAt" TIMESTAMP NOT NULL DEFAULT now()
      );
      CREATE UNIQUE INDEX IF NOT EXISTS "uq_company_invite_pending" ON "company_invitations" ("companyId", "inviteeId") WHERE "status" = 'Pending';
      CREATE INDEX IF NOT EXISTS "idx_company_invites_invitee" ON "company_invitations" ("inviteeId", "status");
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "chat_messages" (
        "messageId" varchar(64) PRIMARY KEY,
        "channelType" varchar(24) NOT NULL,
        "channelId" varchar(140) NOT NULL,
        "senderId" varchar(64) NOT NULL,
        "senderName" varchar(96) NOT NULL,
        "recipientId" varchar(64),
        "content" varchar(600) NOT NULL,
        "deliveryStatus" varchar(24) NOT NULL DEFAULT 'Delivered',
        "createdAt" TIMESTAMP NOT NULL DEFAULT now()
      );
      CREATE INDEX IF NOT EXISTS "idx_chat_channel_time" ON "chat_messages" ("channelType", "channelId", "createdAt" DESC);
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "chat_read_cursors" (
        "id" varchar(210) PRIMARY KEY,
        "playerId" varchar(64) NOT NULL,
        "channelId" varchar(140) NOT NULL,
        "lastReadAtMs" bigint NOT NULL DEFAULT 0,
        "updatedAt" TIMESTAMP NOT NULL DEFAULT now()
      );
      CREATE UNIQUE INDEX IF NOT EXISTS "uq_chat_read_pair" ON "chat_read_cursors" ("playerId", "channelId");
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "chat_reports" (
        "reportId" varchar(64) PRIMARY KEY,
        "reporterId" varchar(64) NOT NULL,
        "reportedPlayerId" varchar(64) NOT NULL,
        "messageId" varchar(64) NOT NULL,
        "reason" varchar(240) NOT NULL,
        "createdAt" TIMESTAMP NOT NULL DEFAULT now()
      );
    `);

    await queryRunner.query(`
      CREATE TABLE IF NOT EXISTS "player_notifications" (
        "notificationId" varchar(64) PRIMARY KEY,
        "playerId" varchar(64) NOT NULL,
        "category" varchar(24) NOT NULL,
        "title" varchar(120) NOT NULL,
        "message" varchar(280) NOT NULL,
        "targetRoute" varchar(64) NOT NULL DEFAULT 'Notifications',
        "referenceId" varchar(64),
        "isRead" boolean NOT NULL DEFAULT false,
        "createdAt" TIMESTAMP NOT NULL DEFAULT now()
      );
      CREATE INDEX IF NOT EXISTS "idx_notifications_player_read" ON "player_notifications" ("playerId", "isRead", "createdAt" DESC);
    `);

    await queryRunner.query(`
      DO $$
      BEGIN
        IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'fk_company_members_company') THEN
          ALTER TABLE "company_memberships" ADD CONSTRAINT "fk_company_members_company" FOREIGN KEY ("companyId") REFERENCES "construction_companies"("companyId") ON DELETE CASCADE;
        END IF;
        IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'fk_company_invites_company') THEN
          ALTER TABLE "company_invitations" ADD CONSTRAINT "fk_company_invites_company" FOREIGN KEY ("companyId") REFERENCES "construction_companies"("companyId") ON DELETE CASCADE;
        END IF;
      END $$;
    `);
  }

  public async down(queryRunner: QueryRunner): Promise<void> {
    await queryRunner.query(`
      ALTER TABLE IF EXISTS "company_invitations" DROP CONSTRAINT IF EXISTS "fk_company_invites_company";
      ALTER TABLE IF EXISTS "company_memberships" DROP CONSTRAINT IF EXISTS "fk_company_members_company";

      DROP TABLE IF EXISTS "player_notifications";
      DROP TABLE IF EXISTS "chat_reports";
      DROP TABLE IF EXISTS "chat_read_cursors";
      DROP TABLE IF EXISTS "chat_messages";
      DROP TABLE IF EXISTS "company_invitations";
      DROP TABLE IF EXISTS "company_memberships";
      DROP TABLE IF EXISTS "construction_companies";
      DROP TABLE IF EXISTS "player_blocks";
      DROP TABLE IF EXISTS "friendships";
      DROP TABLE IF EXISTS "friend_requests";
    `);
  }
}
