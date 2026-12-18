import {
  ConnectedSocket,
  MessageBody,
  OnGatewayConnection,
  OnGatewayDisconnect,
  SubscribeMessage,
  WebSocketGateway,
  WebSocketServer,
} from '@nestjs/websockets';
import { JwtService } from '@nestjs/jwt';
import { Server, Socket } from 'socket.io';
import { MultiplayerSessionService } from './multiplayer-session.service';

@WebSocketGateway({ cors: { origin: '*' }, namespace: '/ws/city' })
export class MultiplayerGateway implements OnGatewayConnection, OnGatewayDisconnect {
  @WebSocketServer()
  server: Server;

  constructor(
    private readonly jwt: JwtService,
    private readonly mpSessions: MultiplayerSessionService,
  ) {}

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
      const payload = await this.jwt.verifyAsync<{ sub: string; sessionId?: string }>(token);
      if (!payload?.sub || !this.mpSessions.isSessionValid(payload.sessionId)) {
        client.disconnect(true);
        return;
      }
      client.data.playerId = payload.sub;
      client.join(`player:${payload.sub}`);
    } catch {
      client.disconnect(true);
    }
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
    const roomId = payload?.room || 'CivilCity-Global-01';
    const summary = this.mpSessions.joinRoom(roomId, playerId, payload?.joinCode);
    client.join(roomId);

    const members = this.mpSessions.getRoomPresence(roomId);
    const selfMember = this.mpSessions.getMemberInRoom(roomId, playerId);

    // Send full existing room roster + spawn coordinates back to joining socket
    client.emit('room_snapshot', { roomId, room: summary, members });
    // Notify other room members to spawn this peer avatar
    client.to(roomId).emit('player_joined', selfMember ?? { playerId, roomId });
    this.server?.to(roomId).emit('room_presence', { roomId, members });
    return { joined: roomId, room: summary, members };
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
        this.server?.to(roomId).emit('room_presence', { roomId, members: this.mpSessions.getRoomPresence(roomId) });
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
    if (!result.accepted || !result.state) return;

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
  handleConstructionProgress(
    @ConnectedSocket() client: Socket,
    @MessageBody() payload: { room: string; plotId: string; stage: number; progress: number; completed: boolean },
  ) {
    const playerId = client.data?.playerId as string | undefined;
    if (!playerId) return;
    const roomId = payload?.room || 'CivilCity-Global-01';
    if (!this.mpSessions.isPlayerInRoom(roomId, playerId)) return;
    client.to(roomId).emit('remote_construction', { ...payload, playerId });
  }

  broadcastRoomPresence(roomId: string, members: unknown) {
    if (this.server) {
      this.server.to(roomId).emit('room_presence', { roomId, members });
    }
  }

  broadcastPlayerJoined(roomId: string, member: unknown) {
    if (this.server) {
      this.server.to(roomId).emit('player_joined', member);
    }
  }

  broadcastPlayerLeft(roomId: string, playerId: string) {
    if (this.server) {
      this.server.to(roomId).emit('player_left', { playerId, roomId });
    }
  }

  broadcastContractUpdate(contract: unknown) {
    if (this.server) {
      this.server.emit('contract_updated', contract);
    }
  }

  notifyPlayer(playerId: string, eventName: string, payload: unknown) {
    if (this.server && playerId) {
      this.server.to(`player:${playerId}`).emit(eventName, payload);
    }
  }

  broadcastWorkerAvailability(workerProfile: unknown) {
    if (this.server) {
      this.server.emit('worker_availability_changed', workerProfile);
    }
  }

  @SubscribeMessage('subscribe_coop_project')
  handleSubscribeCoop(@ConnectedSocket() client: Socket, @MessageBody() payload: { projectId: string }) {
    const playerId = client.data?.playerId as string | undefined;
    const projectId = payload?.projectId;
    if (!playerId || !projectId) return { subscribed: false };
    client.join(`coop:${projectId}`);
    const list = (client.data.coopProjects as string[] | undefined) || [];
    if (!list.includes(projectId)) list.push(projectId);
    client.data.coopProjects = list;
    return { subscribed: true, projectId };
  }

  broadcastCoopProjectEvent(
    projectId: string,
    eventName: string,
    payload: unknown,
    memberPlayerIds?: string[],
  ) {
    if (!this.server || !projectId) return;
    this.server.to(`coop:${projectId}`).emit(eventName, payload);
    if (Array.isArray(memberPlayerIds)) {
      for (const pid of memberPlayerIds) {
        this.server.to(`player:${pid}`).emit(eventName, payload);
      }
    }
  }

  broadcastTradingEvent(eventName: string, payload: unknown, targetPlayerIds?: string[]) {
    if (!this.server) return;
    if (Array.isArray(targetPlayerIds) && targetPlayerIds.length > 0) {
      for (const pid of targetPlayerIds) {
        if (pid) this.server.to(`player:${pid}`).emit(eventName, payload);
      }
    } else {
      this.server.emit(eventName, payload);
    }
  }
}
