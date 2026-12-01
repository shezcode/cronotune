import { computed, DestroyRef, inject, Service, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Observable } from 'rxjs';
import {
  AudioMode,
  Card,
  CurrentRound,
  GameEndedEvent,
  GameErrorCode,
  GameErrorEvent,
  JoinRoomResponse,
  PlacementLockedEvent,
  PlayerDto,
  PlayerId,
  RoundResolvedEvent,
} from '../core/api/contract';
import { ServerClock } from '../core/realtime/server-clock';
import { SignalrService } from '../core/realtime/signalr.service';

export type GamePhase = 'lobby' | 'awaitingPlacement' | 'placementLocked' | 'revealed' | 'ended';

/**
 * The turn in progress. Exactly what `GameState.currentRound` carries (settled at Gate D); `TurnStarted`'s
 * `roundId` is dropped because the snapshot has none and nothing on the client needs it.
 */
export type RoundState = CurrentRound;

/** Seats a game needs (spec §7.1). */
const MIN_PLAYERS = 2;

/** The Room settings a fresh room starts with, shown until the server says otherwise. */
const DEFAULT_TURN_DURATION_SECONDS = 45;
const DEFAULT_TARGET_CARDS = 10;

/** What the server sends when too few seats stayed connected: no winner and no standings. */
const ABANDONED: GameEndedEvent = { winnerId: null, finalStandings: [] };

const roundOf = ({ activePlayerId, roundNumber, deadlineUtc }: CurrentRound): RoundState => ({
  activePlayerId,
  roundNumber,
  deadlineUtc,
});

const byYear = (cards: readonly Card[]): Card[] =>
  [...cards].sort((a, b) => a.releaseYear - b.releaseYear);

/** The Bot's fixed name, in the client's language (CONTEXT.md "Bot"); the server always sends "Cronobot". */
export const BOT_NAME = $localize`Cronobot`;

/** Seats in turn order, the Bot under its translated name, so every page that names a seat names it right. */
const seatsInTurnOrder = (players: readonly PlayerDto[]): PlayerDto[] =>
  players
    .map((p) => (p.isBot ? { ...p, displayName: BOT_NAME } : p))
    .sort((a, b) => a.turnOrder - b.turnOrder);

/**
 * The client's projection of the game (spec §7.4): the server wins every disagreement. It adapts the
 * hub's event streams into signals and never computes correctness or the winner. The only track
 * identity it can ever hold is `lastReveal`, set by `RoundResolved` (spec §7.2, §9).
 */
@Service()
export class GameStore {
  private readonly hub = inject(SignalrService);
  /** Kept in step with the server's by every event that stamps `serverNowUtc`, so countdowns use its time. */
  private readonly clock = inject(ServerClock);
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
  private readonly _audioMode = signal<AudioMode>('AllDevices');
  private readonly _deckId = signal<string | null>(null);
  private readonly _turnDurationSeconds = signal(DEFAULT_TURN_DURATION_SECONDS);
  private readonly _targetCards = signal(DEFAULT_TARGET_CARDS);
  private readonly _isSolo = signal(false);
  private readonly _skipped = signal(false);
  private readonly _guessSubmitted = signal(false);
  private readonly _placement = signal<PlacementLockedEvent | null>(null);
  private readonly _reveal = signal<RoundResolvedEvent | null>(null);
  private readonly _result = signal<GameEndedEvent | null>(null);
  private readonly _error = signal<GameErrorEvent | null>(null);
  private readonly _phase = signal<GamePhase>('lobby');
  private readonly _returnedToLobby = signal(false);
  private readonly _pausedAt = signal<string | null>(null);

  readonly players = this._players.asReadonly();
  readonly turnOrder = this._turnOrder.asReadonly();
  readonly gameStarted = this._gameStarted.asReadonly();
  readonly roundState = this._round.asReadonly();
  readonly audioToken = this._audioToken.asReadonly();
  readonly audioMode = this._audioMode.asReadonly();
  /** The deck the room's next game draws from: a lobby setting of the host's, like the audio mode. */
  readonly deckId = this._deckId.asReadonly();
  /** Seconds a Turn lasts: a lobby setting of the host's. */
  readonly turnDurationSeconds = this._turnDurationSeconds.asReadonly();
  /** Cards that win the game: a lobby setting of the host's. */
  readonly targetCards = this._targetCards.asReadonly();
  /** One person against a Bot (ADR-0012): the Lobby hides what only matters to a group. */
  readonly isSolo = this._isSolo.asReadonly();
  readonly skippedThisTurn = this._skipped.asReadonly();
  /** I already guessed this track. The server takes one per track and a snapshot does not say (Gate D). */
  readonly guessSubmitted = this._guessSubmitted.asReadonly();
  readonly placement = this._placement.asReadonly();
  readonly lastReveal = this._reveal.asReadonly();
  readonly result = this._result.asReadonly();
  /**
   * The session was abandoned (too few seats stayed connected): `GameEnded` with no winner and no standings.
   * A finished game always lists its seats, even a tie with no winner.
   */
  readonly abandoned = computed(() => {
    const result = this._result();
    return result !== null && result.winnerId === null && result.finalStandings.length === 0;
  });
  readonly lastError = this._error.asReadonly();
  readonly phase = this._phase.asReadonly();
  /** When the Host paused the game (CONTEXT.md "Pause"), as the server says; null when it isn't paused. */
  readonly pausedAt = this._pausedAt.asReadonly();
  /**
   * The host took the finished game back to the lobby. Everything the store knew is gone, my seat id
   * included: the lobby's REST join gives me my new seat. Cleared when the next game starts.
   */
  readonly returnedToLobby = this._returnedToLobby.asReadonly();

  /**
   * My seat id in this room, from the join response. Not the auth identity id: every `playerId` in the
   * room and hub payloads is a seat id (CONTEXT.md, Player id).
   */
  readonly myPlayerId = this._mySeatId.asReadonly();
  readonly myTimeline = computed(() => this.timelineOf(this.myPlayerId()));
  readonly myTokens = computed(() => this.tokensOf(this.myPlayerId()));

  /** It is my turn to act: I am the active player, have not yet locked a placement and the game isn't paused. */
  readonly isMyTurn = computed(
    () =>
      this._phase() === 'awaitingPlacement' &&
      this._round()?.activePlayerId === this.myPlayerId() &&
      this._pausedAt() === null,
  );

  /**
   * This device plays the round's preview. In `ActivePlayerOnly` that is the active player's alone, for the
   * whole turn (placement locked included); the server sends `AudioReady` to everyone either way.
   */
  readonly playsAudioHere = computed(
    () =>
      this._audioMode() === 'AllDevices' || this._round()?.activePlayerId === this.myPlayerId(),
  );

  // The server names the host (join response, lobby state, GameStarted, GameState, HostChanged); the client
  // never derives it.
  readonly host = this._hostPlayerId.asReadonly();
  readonly amHost = computed(() => this.host() !== null && this.host() === this.myPlayerId());
  readonly readyCount = computed(() => this._players().filter((p) => p.isConnected && p.isReady).length);
  /**
   * The room is ready to start: at least two seats, every one connected and ready. The server's own rule
   * (spec §7.1), mirrored so the host is not offered a start it would refuse. Says nothing about who is host.
   */
  readonly canStart = computed(
    () => this._players().length >= MIN_PLAYERS && this.readyCount() === this._players().length,
  );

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
    on(this.hub.on('PlayerLeft'), (e) => this.removeSeat(e.playerId));
    on(this.hub.on('HostChanged'), (e) => this._hostPlayerId.set(e.playerId));
    on(this.hub.on('AudioModeChanged'), (e) => this._audioMode.set(e.mode));
    on(this.hub.on('DeckChanged'), (e) => this._deckId.set(e.deckId));
    on(this.hub.on('TurnDurationChanged'), (e) => this._turnDurationSeconds.set(e.seconds));
    on(this.hub.on('TargetCardsChanged'), (e) => this._targetCards.set(e.targetCards));
    on(this.hub.on('PlayerConnectionChanged'), (e) =>
      this.patchPlayer(e.playerId, { isConnected: e.isConnected }),
    );
    on(this.hub.on('PlayerNameChanged'), (e) =>
      this.patchPlayer(e.playerId, { displayName: e.displayName }),
    );
    on(this.hub.on('PlayerReadyChanged'), (e) => this.patchPlayer(e.playerId, { isReady: e.ready }));

    on(this.hub.on('GameStarted'), (e) => {
      this._players.set(seatsInTurnOrder(e.players));
      this._turnOrder.set(e.turnOrder);
      this._hostPlayerId.set(e.hostPlayerId);
      this._timelines.set(Object.fromEntries(e.startingCards.map((s) => [s.playerId, [s.card]])));
      this._tokens.set(Object.fromEntries(e.players.map((p) => [p.playerId, 0])));
      this._gameStarted.set(true);
      this._result.set(null);
      this._error.set(null); // a lobby refusal (PlayersNotReady) is moot now
      this._returnedToLobby.set(false);
    });
    on(this.hub.on('TurnStarted'), (e) => {
      this.clock.sync(e.serverNowUtc);
      this._round.set(roundOf(e));
      this._audioToken.set(null);
      this.clearTurnMemory();
      this._placement.set(null);
      this._reveal.set(null);
      this._phase.set('awaitingPlacement');
    });
    on(this.hub.on('AudioReady'), (e) => this._audioToken.set(e.audioToken));
    on(this.hub.on('DeadlineChanged'), (e) => {
      this.clock.sync(e.serverNowUtc);
      // A skip restarts the clock on the same turn; with no open turn there is no clock to restart.
      const round = this._round();
      if (round && this._phase() === 'awaitingPlacement') {
        this._round.set({ ...round, deadlineUtc: e.deadlineUtc });
      }
    });
    on(this.hub.on('GamePaused'), (e) => {
      this.clock.sync(e.serverNowUtc);
      this._pausedAt.set(e.pausedAtUtc);
      // The preview stops; Resume sends a fresh token that plays it again from the start.
      this._audioToken.set(null);
    });
    on(this.hub.on('GameResumed'), () => this._pausedAt.set(null));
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
        this._guessSubmitted.set(false); // the new track takes a fresh guess
        this._audioToken.set(null);
      }
      this._tokens.update((t) => ({ ...t, [e.playerId]: e.tokens }));
    });
    on(this.hub.on('TimelineChanged'), (e) =>
      this._timelines.update((t) => ({ ...t, [e.playerId]: byYear(e.cards) })),
    );
    on(this.hub.on('GameEnded'), (e) => {
      this._result.set(e);
      this._pausedAt.set(null);
      this._phase.set('ended');
    });
    on(this.hub.on('GameState'), (e) => {
      this.clock.sync(e.serverNowUtc);
      // The snapshot has no phase: once GameEnded arrived it cannot say anything the result does not.
      if (this._phase() === 'ended') return;
      // A lobby snapshot (spec §7.6): nobody holds a card before the game deals them. A game this store
      // already follows is not undone by one; that would be a missed ReturnedToLobby, whose seats are new.
      const lobby = e.timelines.length === 0;
      if (lobby && this._gameStarted()) return;
      this._players.set(seatsInTurnOrder(e.players));
      this._turnOrder.set(e.turnOrder);
      this._hostPlayerId.set(e.hostPlayerId);
      this._audioMode.set(e.audioMode);
      this._deckId.set(e.deckId);
      this._turnDurationSeconds.set(e.turnDurationSeconds);
      this._targetCards.set(e.targetCards);
      this._isSolo.set(e.isSolo ?? false);
      if (lobby) return;
      this._tokens.set({ ...e.tokens });
      this._timelines.set(Object.fromEntries(e.timelines.map((t) => [t.playerId, byYear(t.cards)])));
      // The snapshot cannot say whether I already guessed or skipped (the server answers a repeat with an
      // error, handled below). A reconnect inside this tab on the same turn keeps what it knew; a fresh
      // tab, or another turn, starts clean. A placement cannot be pending: it resolves in the same batch.
      if (!this.isSameTurn(e.currentRound)) this.clearTurnMemory();
      // null between turns: nobody is up until the next TurnStarted.
      this._round.set(e.currentRound && roundOf(e.currentRound));
      this._audioToken.set(e.audioToken ?? null);
      this._pausedAt.set(e.pausedAtUtc ?? null);
      this._placement.set(null);
      this._reveal.set(null);
      this._result.set(null);
      this._gameStarted.set(true);
      this._returnedToLobby.set(false);
      this._phase.set(e.currentRound ? 'awaitingPlacement' : 'revealed');
    });
    on(this.hub.on('ReturnedToLobby'), () => this.noteReturnedToLobby());
    on(this.hub.on('GameError'), (e) => {
      // A refreshed tab forgot what it did this turn; the server's refusal is how it finds out.
      if (e.code === GameErrorCode.GuessAlreadySubmitted) this._guessSubmitted.set(true);
      if (e.code === GameErrorCode.InvalidGuess) this._guessSubmitted.set(false); // nothing was taken
      if (e.code === GameErrorCode.SkipNotAllowed && this.isMyTurn() && this.myTokens() >= 1) {
        this._skipped.set(true);
      }
      this._error.set(e);
    });
  }

  timelineOf(playerId: PlayerId | null): Card[] {
    return (playerId && this._timelines()[playerId]) || [];
  }

  tokensOf(playerId: PlayerId | null): number {
    return (playerId && this._tokens()[playerId]) || 0;
  }

  /**
   * Seeds my seat, the roster, the host and the Room settings from the REST join response before hub
   * events take over.
   */
  applyJoin(joined: JoinRoomResponse): void {
    this._mySeatId.set(joined.playerId);
    this._players.set(seatsInTurnOrder(joined.players));
    this._hostPlayerId.set(joined.hostPlayerId);
    this._audioMode.set(joined.audioMode);
    this._deckId.set(joined.deckId);
    this._turnDurationSeconds.set(joined.turnDurationSeconds);
    this._targetCards.set(joined.targetCards);
    this._isSolo.set(joined.isSolo ?? false);
  }

  /**
   * I just sent a guess; the server takes one per track and sends nothing back for it. Whether it was right
   * shows only at the reveal: `RoundResolved.tokenAwarded`, then the `TokensChanged` that raises my count.
   */
  noteGuessSent(): void {
    this._guessSubmitted.set(true);
  }

  /** The guess never reached the server (the hub call failed), so the track still takes one. */
  noteGuessUnsent(): void {
    this._guessSubmitted.set(false);
  }

  /**
   * The game was over before this tab got back (its `GameEnded` was missed). The room's REST status says
   * only that it finished or was abandoned: an abandoned game has a known result, a finished one's
   * standings are not recoverable (the server keeps no result to send, spec §7.4).
   */
  markEnded(status: 'Finished' | 'Abandoned'): void {
    if (this._phase() === 'ended') return; // the hub's GameEnded, with the real standings, got here first
    this._result.set(status === 'Abandoned' ? ABANDONED : null);
    this._gameStarted.set(true);
    this._round.set(null);
    this._audioToken.set(null);
    this._phase.set('ended');
  }

  /** The room went back to the lobby: forget the game and my seat, which the lobby's REST join replaces. */
  noteReturnedToLobby(): void {
    const isSolo = this._isSolo(); // the room stays Solo across Return to Lobby (CONTEXT.md "Solo game")
    this.reset();
    this._isSolo.set(isSolo);
    this._returnedToLobby.set(true);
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
    this._audioMode.set('AllDevices');
    this._deckId.set(null);
    this._turnDurationSeconds.set(DEFAULT_TURN_DURATION_SECONDS);
    this._targetCards.set(DEFAULT_TARGET_CARDS);
    this._isSolo.set(false);
    this.clearTurnMemory();
    this._placement.set(null);
    this._reveal.set(null);
    this._result.set(null);
    this._error.set(null);
    this._phase.set('lobby');
    this._returnedToLobby.set(false);
    this._pausedAt.set(null);
  }

  /** What I did this turn that a snapshot cannot tell me. */
  private clearTurnMemory(): void {
    this._skipped.set(false);
    this._guessSubmitted.set(false);
  }

  private isSameTurn(incoming: CurrentRound | null): boolean {
    const held = this._round();
    return (
      incoming !== null &&
      held !== null &&
      held.activePlayerId === incoming.activePlayerId &&
      held.roundNumber === incoming.roundNumber
    );
  }

  /**
   * A seat is gone for good: a lobby leave, or a game seat whose reconnect grace ran out (its timeline goes
   * with it). If it was the active player's seat the server drops the track without a `RoundResolved`, so
   * the board waits for the next `TurnStarted`. A host who left stays unnamed until `HostChanged`.
   */
  private removeSeat(playerId: PlayerId): void {
    const without = <T>(map: Record<PlayerId, T>) => {
      const { [playerId]: _gone, ...rest } = map;
      return rest;
    };
    this._players.update((ps) => ps.filter((p) => p.playerId !== playerId));
    this._turnOrder.update((order) => order.filter((id) => id !== playerId));
    this._timelines.update(without);
    this._tokens.update(without);
    if (this._hostPlayerId() === playerId) this._hostPlayerId.set(null);
    if (this._round()?.activePlayerId === playerId) {
      this._round.set(null);
      this._audioToken.set(null);
      this.clearTurnMemory();
      if (this._phase() === 'awaitingPlacement') this._phase.set('revealed');
    }
  }

  private isSkip(playerId: PlayerId, tokens: number): boolean {
    return (
      this._phase() === 'awaitingPlacement' &&
      this._round()?.activePlayerId === playerId &&
      tokens < this.tokensOf(playerId)
    );
  }

  private upsertPlayer(player: PlayerDto): void {
    this._players.update((ps) => seatsInTurnOrder([...ps.filter((p) => p.playerId !== player.playerId), player]));
  }

  private patchPlayer(playerId: PlayerId, patch: Partial<PlayerDto>): void {
    this._players.update((ps) => ps.map((p) => (p.playerId === playerId ? { ...p, ...patch } : p)));
  }
}
