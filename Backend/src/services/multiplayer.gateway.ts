import * as crypto from 'crypto';
import { Optional } from '@nestjs/common';
import {
  ConnectedSocket,
  MessageBody,
  OnGatewayConnection,
  OnGatewayDisconnect,
  OnGatewayInit,
  SubscribeMessage,
  WebSocketGateway,
  WebSocketServer,
} from '@nestjs/websockets';
import { JwtService } from '@nestjs/jwt';
import { Server, Socket } from 'socket.io';
import { getCorsOrigins, JWT_AUDIENCE, JWT_ISSUER } from '../config/env.config';
import { CoopConstructionService } from './coop-construction.service';
import { EconomyService } from './economy.service';
import { MultiplayerSessionService } from './multiplayer-session.service';
import { RedisCacheService } from './redis-cache.service';
import { SocialCompanyService } from './social-company.service';

@WebSocketGateway({ cors: { origin: getCorsOrigins() }, namespace: '/ws/city' })
export class MultiplayerGateway implements OnGatewayInit, OnGatewayConnection, OnGatewayDisconnect {
  @WebSocketServer()
  server: Server;

  private readonly instanceId = crypto.randomBytes(6).toString('hex');

  constructor(
    private readonly jwt: JwtService,
    private readonly mpSessions: MultiplayerSessionService,
    @Optional() private readonly economy?: EconomyService,
    @Optional() private readonly coop?: CoopConstructionService,
    @Optional() private readonly social?: SocialCompanyService,
    @Optional() private readonly redis?: RedisCacheService,
  ) {}

  afterInit(server: Server) {
    this.server = server;
    if (this.redis) {
      this.redis
        .startPubSubRelay('civil:ws:broadcast', (_chan, raw: unknown) => {
          const pkt = raw as { originId?: string; room?: string; event?: string; payload?: unknown };
          if (!pkt || pkt.originId === this.instanceId || !pkt.event || !this.server) return;
          if (pkt.room) this.server.to(pkt.room).emit(pkt.event, pkt.payload);
          else this.server.emit(pkt.event, pkt.payload);
        })
        .catch(() => undefined);
    }
  }

  async handleConnection(client: Socket) {
    try {
      const authHeader = (client.handshake?.headers?.authorization as string | undefined) || '';
      const token =
        (client.handshake?.auth?.token as string | undefined) ||
        (authHeader.startsWith('Bearer ') ? authHeader.slice(7) : '');
      if (!token) {
        client.disconnect(true);
        return;
      }
      const payload = await this.jwt.verifyAsync<{ sub: string; sessionId?: string }>(token, {
        issuer: JWT_ISSUER,
        audience: JWT_AUDIENCE,
        algorithms: ['HS256'],
      });
      if (!payload?.sub || !(await this.mpSessions.isSessionValidAsync(payload.sessionId))) {
        client.disconnect(true);
        return;
      }
      if (this.economy) {
        const player = await this.economy.getPlayer(payload.sub).catch(() => null);
        if (!player || player.isFrozen) {
          client.disconnect(true);
          return;
        }
      }
      client.data.playerId = payload.sub;
      client.data.sessionId = payload.sessionId;
      client.join(`player:${payload.sub}`);
    } catch {
      client.disconnect(true);
    }
  }

  disconnectPlayer(playerId: string, reason = 'Session terminated'): void {
    if (!this.server || !playerId) return;
    this.server.to(`player:${playerId}`).emit('session_terminated', { reason });
    this.server.in(`player:${playerId}`).disconnectSockets(true);
  }

  handleDisconnect(client: Socket) {
    const playerId = client.data?.playerId as string | undefined;
    if (!playerId) return;
    this.mpSessions.markDisconnected(playerId);
    const prof = this.mpSessions.getOwnProfile(playerId);
    if (prof.activeRoomId) {
      this.server?.to(prof.activeRoomId).emit('player_reconnecting', { playerId, roomId: prof.activeRoomId });
    }
    const coopIds = (client.data?.coopProjects as string[] | undefined) || [];
    for (const pid of coopIds) {
      this.server?.to(`coop:${pid}`).emit('coop_member_presence', {
        projectId: pid,
        playerId,
        status: 'Reconnecting',
      });
    }
  }

  @SubscribeMessage('join_room')
  handleJoin(@ConnectedSocket() client: Socket, @MessageBody() payload: { room: string; joinCode?: string }) {
    const playerId = client.data?.playerId as string | undefined;
    if (!playerId) return { error: 'Unauthorized' };
    try {
      const roomId = payload?.room || 'CivilCity-Global-01';
      const summary = this.mpSessions.joinRoom(roomId, playerId, payload?.joinCode);
      client.join(roomId);

      const members = this.mpSessions.getRoomPresence(roomId);
      const selfMember = this.mpSessions.getMemberInRoom(roomId, playerId);

      client.emit('room_snapshot', { roomId, room: summary, members });
      client.to(roomId).emit('player_joined', selfMember ?? { playerId, roomId });
      this.broadcastToRoom(roomId, 'room_presence', { roomId, members });
      return { joined: roomId, room: summary, members };
    } catch (err) {
      const message = err instanceof Error ? err.message : 'Unable to join room';
      client.emit('session_error', { message });
      return { error: message };
    }
  }

  @SubscribeMessage('leave_room')
  handleLeave(@ConnectedSocket() client: Socket, @MessageBody() payload: { room: string }) {
    const playerId = client.data?.playerId as string | undefined;
    if (!playerId) return { error: 'Unauthorized' };
    const roomId = payload?.room || 'CivilCity-Global-01';
    const res = this.mpSessions.leaveRoom(roomId, playerId);
    client.leave(roomId);
    client.to(roomId).emit('player_left', { playerId, roomId });
    if (!res.roomClosed) {
      try {
        this.broadcastToRoom(roomId, 'room_presence', { roomId, members: this.mpSessions.getRoomPresence(roomId) });
      } catch {
        // Ignore if room deleted
      }
    }
    return res;
  }

  @SubscribeMessage('sync_transform')
  handleTransform(
    @ConnectedSocket() client: Socket,
    @MessageBody()
    payload: {
      room: string;
      x: number;
      y: number;
      z: number;
      rotY: number;
      vx?: number;
      vy?: number;
      vz?: number;
      speed?: number;
      grounded?: boolean;
      animState?: string;
      role?: string;
      seqTick?: number;
    },
  ) {
    const playerId = client.data?.playerId as string | undefined;
    if (!playerId) return;
    const roomId = payload?.room || 'CivilCity-Global-01';
    const result = this.mpSessions.updateMemberTransform(roomId, playerId, payload);
    if (!result.accepted || !result.state) {
      if (result.anomaly) {
        this.economy
          ?.recordAntiCheat(playerId, 'MOVEMENT_TELEPORT_SPIKE', 'HIGH', result.reason || 'Teleport anomaly')
          .catch(() => undefined);
      }
      return;
    }

    client.to(roomId).emit('remote_transform', {
      roomId,
      playerId,
      displayName: result.state.displayName,
      profession: result.state.profession,
      role: result.state.role,
      level: result.state.level,
      x: result.state.x,
      y: result.state.y,
      z: result.state.z,
      rotY: result.state.rotY,
      vx: result.state.vx,
      vy: result.state.vy,
      vz: result.state.vz,
      speed: result.state.speed,
      grounded: result.state.grounded,
      animState: result.state.animState,
      seqTick: result.state.seqTick,
      serverTs: Date.now(),
    });
  }

  @SubscribeMessage('heartbeat_ping')
  handleHeartbeat(@ConnectedSocket() client: Socket, @MessageBody() payload: { room?: string; pingMs?: number; clientTs?: number }) {
    const playerId = client.data?.playerId as string | undefined;
    if (!playerId) return;
    if (payload?.room && this.mpSessions.isPlayerInRoom(payload.room, playerId)) {
      this.mpSessions.heartbeat(payload.room, playerId, payload.pingMs);
    }
    client.emit('heartbeat_pong', { clientTs: payload?.clientTs ?? Date.now(), serverTs: Date.now() });
  }

  @SubscribeMessage('sync_construction')
  async handleConstructionProgress(
    @ConnectedSocket() client: Socket,
    @MessageBody() payload: { room: string; plotId: string; stage: number; progress: number; completed: boolean },
  ) {
    const playerId = client.data?.playerId as string | undefined;
    if (!playerId || !payload?.plotId) return { accepted: false };
    const roomId = payload?.room || 'CivilCity-Global-01';
    if (!this.mpSessions.isPlayerInRoom(roomId, playerId)) return { accepted: false };

    if (this.economy) {
      const plot = await this.economy.findPlotById(payload.plotId);
      if (plot && plot.ownerId !== playerId) {
        const isCoopMember = this.coop ? await this.coop.isActiveProjectMemberByPlot(payload.plotId, playerId) : false;
        if (!isCoopMember) return { accepted: false, reason: 'Unauthorized plot construction broadcast' };
      }
    }

    client.to(roomId).emit('remote_construction', { ...payload, playerId });
    return { accepted: true };
  }

  @SubscribeMessage('subscribe_coop_project')
  async handleSubscribeCoop(@ConnectedSocket() client: Socket, @MessageBody() payload: { projectId: string }) {
    const playerId = client.data?.playerId as string | undefined;
    const projectId = payload?.projectId;
    if (!playerId || !projectId) return { subscribed: false };
    if (this.coop) {
      const isMember = await this.coop.isActiveProjectMember(projectId, playerId);
      if (!isMember) return { subscribed: false, reason: 'Forbidden: not an active member of this co-op project' };
    }
    client.join(`coop:${projectId}`);
    const list = (client.data.coopProjects as string[] | undefined) || [];
    if (!list.includes(projectId)) list.push(projectId);
    client.data.coopProjects = list;
    return { subscribed: true, projectId };
  }

  @SubscribeMessage('subscribe_company')
  async handleSubscribeCompany(@ConnectedSocket() client: Socket, @MessageBody() payload: { companyId: string }) {
    const playerId = client.data?.playerId as string | undefined;
    const companyId = payload?.companyId;
    if (!playerId || !companyId) return { subscribed: false };
    if (this.social) {
      const isMember = await this.social.isCompanyMember(companyId, playerId);
      if (!isMember) return { subscribed: false, reason: 'Forbidden: not a member of this company' };
    }
    client.join(`company:${companyId}`);
    return { subscribed: true, companyId };
  }

  private broadcastToRoom(room: string | null, eventName: string, payload: unknown) {
    if (this.server) {
      if (room) this.server.to(room).emit(eventName, payload);
      else this.server.emit(eventName, payload);
    }
    this.redis
      ?.publishCrossInstanceEvent('civil:ws:broadcast', {
        originId: this.instanceId,
        room,
        event: eventName,
        payload,
      })
      .catch(() => undefined);
  }

  broadcastRoomPresence(roomId: string, members: unknown) {
    this.broadcastToRoom(roomId, 'room_presence', { roomId, members });
  }

  broadcastPlayerJoined(roomId: string, member: unknown) {
    this.broadcastToRoom(roomId, 'player_joined', member);
  }

  broadcastPlayerLeft(roomId: string, playerId: string) {
    this.broadcastToRoom(roomId, 'player_left', { playerId, roomId });
  }

  broadcastContractUpdate(contract: unknown) {
    this.broadcastToRoom(null, 'contract_updated', contract);
  }

  notifyPlayer(playerId: string, eventName: string, payload: unknown) {
    if (playerId) {
      this.broadcastToRoom(`player:${playerId}`, eventName, payload);
    }
  }

  broadcastWorkerAvailability(workerProfile: unknown) {
    this.broadcastToRoom(null, 'worker_availability_changed', workerProfile);
  }

  broadcastCoopProjectEvent(
    projectId: string,
    eventName: string,
    payload: unknown,
    memberPlayerIds?: string[],
  ) {
    if (!projectId) return;
    this.broadcastToRoom(`coop:${projectId}`, eventName, payload);
    if (Array.isArray(memberPlayerIds)) {
      for (const pid of memberPlayerIds) {
        if (pid) this.broadcastToRoom(`player:${pid}`, eventName, payload);
      }
    }
  }

  broadcastTradingEvent(eventName: string, payload: unknown, targetPlayerIds?: string[]) {
    if (Array.isArray(targetPlayerIds) && targetPlayerIds.length > 0) {
      for (const pid of targetPlayerIds) {
        if (pid) this.broadcastToRoom(`player:${pid}`, eventName, payload);
      }
    } else {
      this.broadcastToRoom(null, eventName, payload);
    }
  }

  broadcastSocialEvent(eventName: string, payload: unknown, targetPlayerIds?: string[]) {
    if (!Array.isArray(targetPlayerIds)) return;
    for (const pid of targetPlayerIds) {
      if (pid) this.broadcastToRoom(`player:${pid}`, eventName, payload);
    }
  }

  broadcastChatMessage(
    channelType: 'Private' | 'Company' | 'CoopProject' | 'Session',
    channelId: string,
    payload: unknown,
    targetPlayerIds: string[] = [],
  ) {
    if (channelType === 'Company') this.broadcastToRoom(`company:${channelId}`, 'chat_message_received', payload);
    else if (channelType === 'CoopProject') this.broadcastToRoom(`coop:${channelId}`, 'chat_message_received', payload);
    else if (channelType === 'Session') this.broadcastToRoom(channelId, 'chat_message_received', payload);

    for (const pid of targetPlayerIds) {
      if (pid) this.broadcastToRoom(`player:${pid}`, 'chat_message_received', payload);
    }
  }
}
