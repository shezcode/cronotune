import { DOCUMENT, effect, inject, Service, signal } from '@angular/core';
import { Observable, Subject } from 'rxjs';
import { API_BASE } from '../api/api-base';
import {
  AudioMode,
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
  private readonly document = inject(DOCUMENT);

  private connection: HubConnectionLike | null = null;
  /** The Identity id `connection` was opened as: the server seats whoever opened it, token renewals aside. */
  private connectedAs: string | null = null;
  private connecting: Promise<void> | null = null;
  private currentRoom: RoomCode | null = null;
  private stopWaitingForTab: (() => void) | null = null;

  private readonly streams = new Map<HubEventName, Subject<unknown>>(
    Object.values(HubEvent).map((name) => [name, new Subject<unknown>()]),
  );

  private readonly state = signal<HubConnectionStatus>('disconnected');
  readonly connectionState = this.state.asReadonly();

  private readonly _reconnected = new Subject<void>();
  /** A dropped connection is back and has sent `JoinRoom` again: whatever this tab missed meanwhile is lost. */
  readonly reconnected = this._reconnected.asObservable();

  constructor() {
    // A logout, or a log-in over a guest, leaves the socket (or the room it would resume) as the previous identity.
    effect(() => {
      if (this.heldBySomeoneElse()) void this.disconnect();
    });
  }

  on<K extends HubEventName>(name: K): Observable<HubEventMap[K]> {
    return (this.streams.get(name) as Subject<HubEventMap[K]>).asObservable();
  }

  async connect(): Promise<void> {
    if (this.heldBySomeoneElse()) await this.disconnect();
    if (this.connection) return;
    this.connecting ??= this.open().finally(() => (this.connecting = null));
    return this.connecting;
  }

  async disconnect(): Promise<void> {
    this.currentRoom = null;
    this.stopWaitingForTab?.();
    const connection = this.connection;
    this.connection = null;
    await connection?.stop();
    this.state.set('disconnected');
  }

  /** The room this tab means to be in: set by `joinRoom`, cleared by leaving, disconnecting or a takeover. */
  room(): RoomCode | null {
    return this.currentRoom;
  }

  /** Connected, and `JoinRoom` was sent for this room. */
  isInRoom(roomCode: RoomCode): boolean {
    return this.connection !== null && this.currentRoom === roomCode;
  }

  joinRoom(roomCode: RoomCode): Promise<void> {
    this.currentRoom = roomCode;
    return this.send(HubMethod.JoinRoom, { roomCode });
  }

  leaveRoom(): Promise<void> {
    this.currentRoom = null;
    this.stopWaitingForTab?.();
    return this.send(HubMethod.LeaveRoom);
  }

  setDisplayName(displayName: string): Promise<void> {
    return this.send(HubMethod.SetDisplayName, { displayName });
  }

  setReady(ready: boolean): Promise<void> {
    return this.send(HubMethod.SetReady, { ready });
  }

  setAudioMode(mode: AudioMode): Promise<void> {
    return this.send(HubMethod.SetAudioMode, { mode });
  }

  setDeck(deckId: string): Promise<void> {
    return this.send(HubMethod.SetDeck, { deckId });
  }

  setTurnDuration(seconds: number): Promise<void> {
    return this.send(HubMethod.SetTurnDuration, { seconds });
  }

  setTargetCards(targetCards: number): Promise<void> {
    return this.send(HubMethod.SetTargetCards, { targetCards });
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

  selectPlacement(args: SubmitPlacementArgs): Promise<void> {
    return this.send(HubMethod.SelectPlacement, args);
  }

  useSkipToken(): Promise<void> {
    return this.send(HubMethod.UseSkipToken);
  }

  returnToLobby(): Promise<void> {
    return this.send(HubMethod.ReturnToLobby);
  }

  pauseGame(): Promise<void> {
    return this.send(HubMethod.PauseGame);
  }

  resumeGame(): Promise<void> {
    return this.send(HubMethod.ResumeGame);
  }

  private async open(): Promise<void> {
    const connection = this.createConnection({
      url: `${this.apiBase}${HUB_PATH}`,
      // SignalR asks again on every (re)connect, so an expired user token is renewed right there.
      accessTokenFactory: async () => (await this.auth.freshToken()) ?? '',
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
      // Reclaims the seat and triggers the GameState snapshot (spec §7.6). If the seat is gone the answer is
      // NoSuchSeat, which RoomSession recovers from.
      if (this.currentRoom) {
        this.send(HubMethod.JoinRoom, { roomCode: this.currentRoom }).catch(() => undefined);
        this._reconnected.next();
      }
    });
    connection.onclose(() => {
      // Retries exhausted: forget the dead connection so the next connect() opens a fresh one.
      const wasCurrent = this.connection === connection;
      if (wasCurrent) this.connection = null;
      this.state.set('disconnected');
      // A phone locked through the whole retry window wakes up here. The seat outlives it by the server's
      // grace window (spec §7.6), so come back when the tab does. A deliberate disconnect() and a seat
      // takeover have already cleared the room.
      if (wasCurrent && this.currentRoom) this.resumeWhenVisible();
    });

    // start() asks for the token, so this is who the server will see
    const identityId = this.auth.currentPlayerId();
    this.state.set('connecting');
    try {
      await connection.start();
    } catch (error) {
      this.state.set('disconnected');
      throw error;
    }
    this.connection = connection;
    this.connectedAs = identityId;
    this.state.set('connected');
  }

  /**
   * An open connection, or a room waiting to be resumed, that belongs to another identity than the session's.
   * Reads the session's Identity id, so the effect re-runs when it changes.
   */
  private heldBySomeoneElse(): boolean {
    const identityId = this.auth.currentPlayerId();
    return (
      (this.connection !== null || this.currentRoom !== null) && this.connectedAs !== identityId
    );
  }

  private resumeWhenVisible(): void {
    if (this.stopWaitingForTab) return;
    const onVisibility = () => {
      if (this.document.visibilityState !== 'visible') return;
      this.stopWaitingForTab?.();
      void this.resume();
    };
    this.document.addEventListener('visibilitychange', onVisibility);
    this.stopWaitingForTab = () => {
      this.document.removeEventListener('visibilitychange', onVisibility);
      this.stopWaitingForTab = null;
    };
  }

  /** A fresh connection and `JoinRoom`: reclaims the seat and brings the `GameState` snapshot. */
  private async resume(): Promise<void> {
    const room = this.currentRoom;
    if (!room || this.connection) return;
    try {
      await this.connect();
      await this.joinRoom(room);
      this._reconnected.next();
    } catch {
      // still unreachable: try again at the next visibility change, unless the room was left meanwhile
      if (this.currentRoom === room) this.resumeWhenVisible();
    }
  }

  private async send(method: string, ...args: unknown[]): Promise<void> {
    if (!this.connection) throw new Error($localize`Not connected to the game hub`);
    await this.connection.invoke(method, ...args);
  }
}
