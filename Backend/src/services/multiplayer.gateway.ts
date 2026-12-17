import {
  ConnectedSocket,
  MessageBody,
  SubscribeMessage,
  WebSocketGateway,
  WebSocketServer,
} from '@nestjs/websockets';
import { Server, Socket } from 'socket.io';

@WebSocketGateway({ cors: { origin: '*' }, namespace: '/ws/city' })
export class MultiplayerGateway {
  @WebSocketServer()
  server: Server;

  @SubscribeMessage('join_room')
  handleJoin(@ConnectedSocket() client: Socket, @MessageBody() payload: { room: string; playerId: string }) {
    const room = payload?.room || 'CivilCity-Global-01';
    client.join(room);
    client.to(room).emit('player_joined', { playerId: payload?.playerId, socketId: client.id });
    return { joined: room };
  }

  @SubscribeMessage('sync_transform')
  handleTransform(
    @ConnectedSocket() client: Socket,
    @MessageBody() payload: { room: string; playerId: string; position: number[]; rotationY: number },
  ) {
    client.to(payload.room || 'CivilCity-Global-01').emit('remote_transform', payload);
  }

  @SubscribeMessage('sync_construction')
  handleConstructionProgress(
    @ConnectedSocket() client: Socket,
    @MessageBody() payload: { room: string; plotId: string; stage: number; progress: number; completed: boolean },
  ) {
    client.to(payload.room || 'CivilCity-Global-01').emit('remote_construction', payload);
  }

  broadcastContractUpdate(contract: unknown) {
    if (this.server) {
      this.server.emit('contract_updated', contract);
    }
  }
}
