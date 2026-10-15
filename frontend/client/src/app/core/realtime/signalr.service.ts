import { inject, Service, signal } from '@angular/core';
import { Observable, Subject } from 'rxjs';
import { API_BASE } from '../api/api-base';
import {
  GameErrorCode,
  GameErrorEvent,
  HUB_PATH,
  HubEvent,
  HubEventMap,
  HubEventName,
  HubMethod,
  RoomCode,
  SubmitGuessArgs,
  SubmitPlacementArgs,
} from '../api/contract';
import { AuthService } from '../auth/auth.service';
import { HUB_CONNECTION_FACTORY, HubConnectionLike, HubConnectionStatus } from './hub-connection';

/**
 * Connection lifecycle and typed event streams for the game hub. Only the store subscribes to the
 * streams (spec §10.1); nothing outside this service names a hub method.
 */
@Service()
export class SignalrService {
  private readonly apiBase = inject(API_BASE);
  private readonly auth = inject(AuthService);
  private readonly createConnection = inject(HUB_CONNECTION_FACTORY);

  private connection: HubConnectionLike | null = null;
  private connecting: Promise<void> | null = null;
  private currentRoom: RoomCode | null = null;

  private readonly streams = new Map<HubEventName, Subject<unknown>>(
    Object.values(HubEvent).map((name) => [name, new Subject<unknown>()]),
  );

  private readonly state = signal<HubConnectionStatus>('disconnected');
  readonly connectionState = this.state.asReadonly();

  on<K extends HubEventName>(name: K): Observable<HubEventMap[K]> {
    return (this.streams.get(name) as Subject<HubEventMap[K]>).asObservable();
  }

  connect(): Promise<void> {
    if (this.connection) return Promise.resolve();
    this.connecting ??= this.open().finally(() => (this.connecting = null));
    return this.connecting;
  }

  async disconnect(): Promise<void> {
    this.currentRoom = null;
    const connection = this.connection;
    this.connection = null;
    await connection?.stop();
    this.state.set('disconnected');
  }

  joinRoom(roomCode: RoomCode): Promise<void> {
    this.currentRoom = roomCode;
    return this.send(HubMethod.JoinRoom, { roomCode });
  }

  leaveRoom(): Promise<void> {
    this.currentRoom = null;
    return this.send(HubMethod.LeaveRoom);
  }

  setReady(ready: boolean): Promise<void> {
    return this.send(HubMethod.SetReady, { ready });
  }

  startGame(): Promise<void> {
    return this.send(HubMethod.StartGame);
  }

  submitGuess(args: SubmitGuessArgs): Promise<void> {
    return this.send(HubMethod.SubmitGuess, args);
  }

  submitPlacement(args: SubmitPlacementArgs): Promise<void> {
    return this.send(HubMethod.SubmitPlacement, args);
  }

  useSkipToken(): Promise<void> {
    return this.send(HubMethod.UseSkipToken);
  }

  private async open(): Promise<void> {
    const connection = this.createConnection({
      url: `${this.apiBase}${HUB_PATH}`,
      accessTokenFactory: () => this.auth.currentToken() ?? '',
    });

    for (const [name, stream] of this.streams) {
      connection.on(name, (payload) => {
        stream.next(payload);
        // A newer connection took this seat. The server leaves this socket open, so stop it here and forget
        // the room; otherwise a transport blip would reconnect, re-join and steal the seat back.
        if (
          name === HubEvent.GameError &&
          (payload as GameErrorEvent).code === GameErrorCode.SeatTakenOver
        ) {
          void this.disconnect();
        }
      });
    }
    connection.onreconnecting(() => this.state.set('reconnecting'));
    connection.onreconnected(() => {
      this.state.set('connected');
      // Reclaims the seat and triggers the GameState snapshot (spec §7.6).
      if (this.currentRoom) {
        this.send(HubMethod.JoinRoom, { roomCode: this.currentRoom }).catch(() => undefined);
      }
    });
    connection.onclose(() => {
      // Retries exhausted: forget the dead connection so the next connect() opens a fresh one.
      if (this.connection === connection) this.connection = null;
      this.state.set('disconnected');
    });

    this.state.set('connecting');
    try {
      await connection.start();
    } catch (error) {
      this.state.set('disconnected');
      throw error;
    }
    this.connection = connection;
    this.state.set('connected');
  }

  private async send(method: string, ...args: unknown[]): Promise<void> {
    if (!this.connection) throw new Error('Not connected to the game hub');
    await this.connection.invoke(method, ...args);
  }
}
