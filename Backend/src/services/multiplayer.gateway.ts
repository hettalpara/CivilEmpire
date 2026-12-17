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
      this.server?.to(prof.activeRoomId).emit('player_reconnecting', { playerId });
    }
  }

  @SubscribeMessage('join_room')
  handleJoin(@ConnectedSocket() client: Socket, @MessageBody() payload: { room: string; joinCode?: string }) {
    const playerId = client.data?.playerId as string | undefined;
    if (!playerId) return { error: 'Unauthorized' };
    const roomId = payload?.room || 'CivilCity-Global-01';
    const summary = this.mpSessions.joinRoom(roomId, playerId, payload?.joinCode);
    client.join(roomId);
    client.to(roomId).emit('player_joined', { playerId, roomId, socketId: client.id });
    return { joined: roomId, room: summary };
  }

  @SubscribeMessage('sync_transform')
  handleTransform(
    @ConnectedSocket() client: Socket,
    @MessageBody() payload: { room: string; position: number[]; rotationY: number },
  ) {
    const playerId = client.data?.playerId as string | undefined;
    if (!playerId) return;
    const roomId = payload?.room || 'CivilCity-Global-01';
    if (!this.mpSessions.isPlayerInRoom(roomId, playerId)) return;
    client.to(roomId).emit('remote_transform', { ...payload, playerId });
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

  broadcastContractUpdate(contract: unknown) {
    if (this.server) {
      this.server.emit('contract_updated', contract);
    }
  }
}
