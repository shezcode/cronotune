import { computed, DestroyRef, inject, Service, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Observable } from 'rxjs';
import {
  Card,
  GameEndedEvent,
  GameErrorEvent,
  JoinRoomResponse,
  PlacementLockedEvent,
  PlayerDto,
  PlayerId,
  RoundResolvedEvent,
} from '../core/api/contract';
import { SignalrService } from '../core/realtime/signalr.service';

export type GamePhase = 'lobby' | 'awaitingPlacement' | 'placementLocked' | 'revealed' | 'ended';

export interface RoundState {
  // PROVISIONAL (Gate D): GameState's currentRound carries no roundId.
  roundId: string | null;
  activePlayerId: PlayerId;
  roundNumber: number;
  deadlineUtc: string;
}

const byYear = (cards: readonly Card[]): Card[] =>
  [...cards].sort((a, b) => a.releaseYear - b.releaseYear);

const byTurnOrder = (players: readonly PlayerDto[]): PlayerDto[] =>
  [...players].sort((a, b) => a.turnOrder - b.turnOrder);

/**
 * The client's projection of the game (spec §7.4): the server wins every disagreement. It adapts the
 * hub's event streams into signals and never computes correctness or the winner. The only track
 * identity it can ever hold is `lastReveal`, set by `RoundResolved` (spec §7.2, §9).
 */
@Service()
export class GameStore {
  private readonly hub = inject(SignalrService);
  private readonly destroyRef = inject(DestroyRef);

  private readonly _players = signal<PlayerDto[]>([]);
  private readonly _turnOrder = signal<PlayerId[]>([]);
  private readonly _mySeatId = signal<PlayerId | null>(null);
  private readonly _hostPlayerId = signal<PlayerId | null>(null);
  private readonly _gameStarted = signal(false);
  private readonly _tokens = signal<Record<PlayerId, number>>({});
  private readonly _timelines = signal<Record<PlayerId, Card[]>>({});
  private readonly _round = signal<RoundState | null>(null);
  private readonly _audioToken = signal<string | null>(null);
  private readonly _skipped = signal(false);
  private readonly _placement = signal<PlacementLockedEvent | null>(null);
  private readonly _reveal = signal<RoundResolvedEvent | null>(null);
  private readonly _result = signal<GameEndedEvent | null>(null);
  private readonly _error = signal<GameErrorEvent | null>(null);
  private readonly _phase = signal<GamePhase>('lobby');

  readonly players = this._players.asReadonly();
  readonly turnOrder = this._turnOrder.asReadonly();
  readonly gameStarted = this._gameStarted.asReadonly();
  readonly roundState = this._round.asReadonly();
  readonly audioToken = this._audioToken.asReadonly();
  readonly skippedThisTurn = this._skipped.asReadonly();
  readonly placement = this._placement.asReadonly();
  readonly lastReveal = this._reveal.asReadonly();
  readonly result = this._result.asReadonly();
  readonly lastError = this._error.asReadonly();
  readonly phase = this._phase.asReadonly();

  /**
   * My seat id in this room, from the join response. Not the auth identity id: every `playerId` in the
   * room and hub payloads is a seat id (CONTEXT.md, Player id).
   */
  readonly myPlayerId = this._mySeatId.asReadonly();
  readonly myTimeline = computed(() => this.timelineOf(this.myPlayerId()));
  readonly myTokens = computed(() => this.tokensOf(this.myPlayerId()));

  /** It is my turn to act: I am the active player and have not yet locked a placement. */
  readonly isMyTurn = computed(
    () =>
      this._phase() === 'awaitingPlacement' && this._round()?.activePlayerId === this.myPlayerId(),
  );

  // The server names the host (join response, lobby state, GameStarted, GameState); the client never
  // derives it. HostChanged keeps it current from Gate D.
  readonly host = this._hostPlayerId.asReadonly();
  readonly amHost = computed(() => this.host() !== null && this.host() === this.myPlayerId());
  readonly readyCount = computed(() => this._players().filter((p) => p.isConnected && p.isReady).length);

  constructor() {
    const on = <T>(stream: Observable<T>, handler: (payload: T) => void) =>
      stream.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(handler);

    on(this.hub.on('PlayerJoined'), (e) =>
      this.upsertPlayer({
        playerId: e.playerId,
        displayName: e.displayName,
        turnOrder: e.turnOrder,
        isConnected: true,
        // a rejoin must not clear the ready flag we already know
        isReady: this._players().find((p) => p.playerId === e.playerId)?.isReady ?? false,
      }),
    );
    on(this.hub.on('PlayerLeft'), (e) =>
      this._players.update((ps) => ps.filter((p) => p.playerId !== e.playerId)),
    );
    on(this.hub.on('PlayerConnectionChanged'), (e) =>
      this.patchPlayer(e.playerId, { isConnected: e.isConnected }),
    );
    on(this.hub.on('PlayerReadyChanged'), (e) => this.patchPlayer(e.playerId, { isReady: e.ready }));

    on(this.hub.on('GameStarted'), (e) => {
      this._players.set(byTurnOrder(e.players));
      this._turnOrder.set(e.turnOrder);
      this._hostPlayerId.set(e.hostPlayerId);
      this._timelines.set(Object.fromEntries(e.startingCards.map((s) => [s.playerId, [s.card]])));
      this._tokens.set(Object.fromEntries(e.players.map((p) => [p.playerId, 0])));
      this._gameStarted.set(true);
      this._result.set(null);
    });
    on(this.hub.on('TurnStarted'), (e) => {
      this._round.set(e);
      this._audioToken.set(null);
      this._skipped.set(false);
      this._placement.set(null);
      this._reveal.set(null);
      this._phase.set('awaitingPlacement');
    });
    on(this.hub.on('AudioReady'), (e) => this._audioToken.set(e.audioToken));
    on(this.hub.on('PlacementLocked'), (e) => {
      this._placement.set(e);
      this._phase.set('placementLocked');
    });
    on(this.hub.on('RoundResolved'), (e) => {
      this._reveal.set(e);
      this._phase.set('revealed');
    });
    on(this.hub.on('TokensChanged'), (e) => {
      // A skip (settled at Gate C) is the active player's token count going down mid-turn; the server
      // sends no TurnStarted and keeps the roundId. The old preview is of the discarded track, so drop its
      // token now; an AudioReady follows if the new track's preview resolves.
      if (this.isSkip(e.playerId, e.tokens)) {
        this._skipped.set(true);
        this._audioToken.set(null);
      }
      this._tokens.update((t) => ({ ...t, [e.playerId]: e.tokens }));
    });
    on(this.hub.on('TimelineChanged'), (e) =>
      this._timelines.update((t) => ({ ...t, [e.playerId]: byYear(e.cards) })),
    );
    on(this.hub.on('GameEnded'), (e) => {
      this._result.set(e);
      this._phase.set('ended');
    });
    on(this.hub.on('GameState'), (e) => {
      this._players.set(byTurnOrder(e.players));
      this._turnOrder.set(e.turnOrder);
      this._hostPlayerId.set(e.hostPlayerId);
      this._tokens.set({ ...e.tokens });
      this._timelines.set(Object.fromEntries(e.timelines.map((t) => [t.playerId, byYear(t.cards)])));
      // null between turns: nobody is up until the next TurnStarted.
      this._round.set(e.currentRound && { roundId: null, ...e.currentRound });
      this._audioToken.set(e.audioToken ?? null);
      // PROVISIONAL (Gate D): the snapshot cannot say whether a placement or skip already happened.
      this._skipped.set(false);
      this._placement.set(null);
      this._reveal.set(null);
      this._result.set(null);
      this._gameStarted.set(true);
      this._phase.set(e.currentRound ? 'awaitingPlacement' : 'revealed');
    });
    on(this.hub.on('GameError'), (e) => this._error.set(e));
  }

  timelineOf(playerId: PlayerId | null): Card[] {
    return (playerId && this._timelines()[playerId]) || [];
  }

  tokensOf(playerId: PlayerId | null): number {
    return (playerId && this._tokens()[playerId]) || 0;
  }

  /** Seeds my seat, the roster and the host from the REST join response before hub events take over. */
  applyJoin(joined: JoinRoomResponse): void {
    this._mySeatId.set(joined.playerId);
    this._players.set(byTurnOrder(joined.players));
    this._hostPlayerId.set(joined.hostPlayerId);
  }

  clearError(): void {
    this._error.set(null);
  }

  reset(): void {
    this._mySeatId.set(null);
    this._players.set([]);
    this._turnOrder.set([]);
    this._hostPlayerId.set(null);
    this._gameStarted.set(false);
    this._tokens.set({});
    this._timelines.set({});
    this._round.set(null);
    this._audioToken.set(null);
    this._skipped.set(false);
    this._placement.set(null);
    this._reveal.set(null);
    this._result.set(null);
    this._error.set(null);
    this._phase.set('lobby');
  }

  private isSkip(playerId: PlayerId, tokens: number): boolean {
    return (
      this._phase() === 'awaitingPlacement' &&
      this._round()?.activePlayerId === playerId &&
      tokens < this.tokensOf(playerId)
    );
  }

  private upsertPlayer(player: PlayerDto): void {
    this._players.update((ps) => byTurnOrder([...ps.filter((p) => p.playerId !== player.playerId), player]));
  }

  private patchPlayer(playerId: PlayerId, patch: Partial<PlayerDto>): void {
    this._players.update((ps) => ps.map((p) => (p.playerId === playerId ? { ...p, ...patch } : p)));
  }
}
