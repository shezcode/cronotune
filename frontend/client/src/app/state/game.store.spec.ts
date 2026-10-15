import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Subject } from 'rxjs';
import { GameStore } from './game.store';
import { SignalrService } from '../core/realtime/signalr.service';
import {
  Card,
  GameErrorCode,
  GameStartedEvent,
  GameStateEvent,
  HubEvent,
  HubEventMap,
  HubEventName,
  JoinRoomResponse,
  PlayerDto,
  RoundResolvedEvent,
} from '../core/api/contract';

const ME = 'me';
const BOT = 'bot';

const card = (releaseYear: number, title = `T${releaseYear}`): Card => ({
  title,
  artist: 'A',
  releaseYear,
});
const player = (playerId: string, turnOrder: number, extra: Partial<PlayerDto> = {}): PlayerDto => ({
  playerId,
  displayName: playerId.toUpperCase(),
  turnOrder,
  isConnected: true,
  isReady: false,
  ...extra,
});

/** The REST join response, which is how the store learns its own seat id (not the identity id). */
const seat = (
  store: GameStore,
  players: PlayerDto[],
  hostPlayerId: string | null,
  playerId = ME,
): void => store.applyJoin({ sessionId: 's', playerId, hostPlayerId, players } satisfies JoinRoomResponse);

function setup() {
  const subjects = new Map<HubEventName, Subject<unknown>>(
    Object.values(HubEvent).map((n) => [n, new Subject<unknown>()]),
  );
  const hub = {
    on: (name: HubEventName) => subjects.get(name)!.asObservable(),
  };
  TestBed.configureTestingModule({ providers: [{ provide: SignalrService, useValue: hub }] });
  const store = TestBed.inject(GameStore);
  // Seated as ME by default, as after REST join; individual tests re-seat with `seat`.
  seat(store, [], null);
  const emit = <K extends HubEventName>(name: K, payload: HubEventMap[K]) =>
    subjects.get(name)!.next(payload);
  return { store, emit };
}

const started = (): GameStartedEvent => ({
  players: [player(ME, 0), player(BOT, 1)],
  turnOrder: [ME, BOT],
  hostPlayerId: BOT,
  startingCards: [
    { playerId: ME, card: card(1990) },
    { playerId: BOT, card: card(2000) },
  ],
});

const turn = (active = ME, roundNumber = 1) => ({
  roundId: `r${roundNumber}`,
  activePlayerId: active,
  roundNumber,
  deadlineUtc: '2026-01-01T00:00:45Z',
});

describe('GameStore', () => {
  it('starts in the lobby with nothing known', () => {
    const { store } = setup();
    expect(store.phase()).toBe('lobby');
    expect(store.players()).toEqual([]);
    expect(store.myTimeline()).toEqual([]);
    expect(store.lastReveal()).toBeNull();
  });

  describe('lobby', () => {
    it('PlayerJoined adds a connected, not-ready player; players stay ordered by turnOrder', () => {
      const { store, emit } = setup();
      emit('PlayerJoined', { playerId: BOT, displayName: 'Bot', turnOrder: 1 });
      emit('PlayerJoined', { playerId: ME, displayName: 'Me', turnOrder: 0 });

      expect(store.players().map((p) => p.playerId)).toEqual([ME, BOT]);
      expect(store.players()[1]).toEqual(player(BOT, 1, { displayName: 'Bot' }));
    });

    it('a repeated PlayerJoined does not duplicate the player', () => {
      const { store, emit } = setup();
      emit('PlayerJoined', { playerId: ME, displayName: 'Me', turnOrder: 0 });
      emit('PlayerJoined', { playerId: ME, displayName: 'Me', turnOrder: 0 });
      expect(store.players()).toHaveLength(1);
    });

    it('PlayerLeft removes the player', () => {
      const { store, emit } = setup();
      seat(store, [player(ME, 0), player(BOT, 1)], ME);
      emit('PlayerLeft', { playerId: BOT });
      expect(store.players().map((p) => p.playerId)).toEqual([ME]);
    });

    it('PlayerConnectionChanged and PlayerReadyChanged update that player', () => {
      const { store, emit } = setup();
      seat(store, [player(ME, 0), player(BOT, 1)], ME);

      emit('PlayerConnectionChanged', { playerId: BOT, isConnected: false });
      emit('PlayerReadyChanged', { playerId: ME, ready: true });

      expect(store.players().find((p) => p.playerId === BOT)?.isConnected).toBe(false);
      expect(store.players().find((p) => p.playerId === ME)?.isReady).toBe(true);
    });

    it("amHost is true when the server's hostPlayerId is me", () => {
      const { store } = setup();
      seat(store, [player(BOT, 0), player(ME, 1)], ME);
      expect(store.host()).toBe(ME);
      expect(store.amHost()).toBe(true);
    });

    it('amHost is false for everyone else, and when the room has no host', () => {
      const { store } = setup();
      seat(store, [player(ME, 0), player(BOT, 1)], BOT);
      expect(store.amHost()).toBe(false);

      seat(store, [player(ME, 0), player(BOT, 1)], null);
      expect(store.host()).toBeNull();
      expect(store.amHost()).toBe(false);
    });

    it('the host is not derived: an offline host with the lowest turnOrder stays host', () => {
      const { store, emit } = setup();
      seat(store, [player(ME, 0), player(BOT, 1)], ME);
      emit('PlayerConnectionChanged', { playerId: ME, isConnected: false });
      expect(store.amHost()).toBe(true);
    });

    it('readyCount counts connected ready players', () => {
      const { store } = setup();
      seat(store, [
        player(ME, 0, { isReady: true }),
        player(BOT, 1, { isReady: true, isConnected: false }),
        player('c', 2),
      ], ME);
      expect(store.readyCount()).toBe(1);
    });
  });

  describe('game', () => {
    it('GameStarted sets players, turn order, starting timelines and zero tokens', () => {
      const { store, emit } = setup();
      emit('GameStarted', started());

      expect(store.gameStarted()).toBe(true);
      expect(store.turnOrder()).toEqual([ME, BOT]);
      expect(store.myTimeline()).toEqual([card(1990)]);
      expect(store.timelineOf(BOT)).toEqual([card(2000)]);
      expect(store.myTokens()).toBe(0);
    });

    it("GameStarted takes the host from the server's hostPlayerId", () => {
      const { store, emit } = setup();
      emit('GameStarted', started());
      expect(store.host()).toBe(BOT);
      expect(store.amHost()).toBe(false);
    });

    it('TurnStarted updates roundState and phase', () => {
      const { store, emit } = setup();
      emit('GameStarted', started());
      emit('TurnStarted', turn());

      expect(store.roundState()).toEqual({
        roundId: 'r1',
        activePlayerId: ME,
        roundNumber: 1,
        deadlineUtc: '2026-01-01T00:00:45Z',
      });
      expect(store.phase()).toBe('awaitingPlacement');
      expect(store.isMyTurn()).toBe(true);
    });

    it("isMyTurn is false on someone else's turn", () => {
      const { store, emit } = setup();
      emit('GameStarted', started());
      emit('TurnStarted', turn(BOT));
      expect(store.isMyTurn()).toBe(false);
    });

    it('AudioReady stores the token', () => {
      const { store, emit } = setup();
      emit('TurnStarted', turn());
      emit('AudioReady', { audioToken: 'tok-1' });
      expect(store.audioToken()).toBe('tok-1');
    });

    // The server reports a skip as TokensChanged (one token fewer for the active player) and then, when
    // the new track's preview resolves, an AudioReady for the same roundId. No TurnStarted.
    it('a skip is the active player spending a token: it flags the turn and drops the old audio token', () => {
      const { store, emit } = setup();
      emit('TurnStarted', turn());
      emit('TokensChanged', { playerId: ME, tokens: 1 });
      emit('AudioReady', { audioToken: 'tok-1' });
      expect(store.skippedThisTurn()).toBe(false);

      emit('TokensChanged', { playerId: ME, tokens: 0 });

      expect(store.skippedThisTurn()).toBe(true);
      expect(store.audioToken()).toBeNull();
      expect(store.roundState()?.roundId).toBe('r1');
      expect(store.phase()).toBe('awaitingPlacement');

      emit('AudioReady', { audioToken: 'tok-2' });
      expect(store.audioToken()).toBe('tok-2');
      expect(store.skippedThisTurn()).toBe(true);
    });

    it('a skip whose new preview cannot be resolved leaves no audio token (no AudioReady follows)', () => {
      const { store, emit } = setup();
      emit('TurnStarted', turn());
      emit('TokensChanged', { playerId: ME, tokens: 1 });
      emit('AudioReady', { audioToken: 'tok-1' });

      emit('TokensChanged', { playerId: ME, tokens: 0 });

      expect(store.audioToken()).toBeNull();
    });

    it('a token earned by a correct guess is not a skip, and keeps the audio', () => {
      const { store, emit } = setup();
      emit('TurnStarted', turn());
      emit('AudioReady', { audioToken: 'tok-1' });

      emit('TokensChanged', { playerId: ME, tokens: 1 });

      expect(store.skippedThisTurn()).toBe(false);
      expect(store.audioToken()).toBe('tok-1');
    });

    it('a token change for somebody who is not the active player is not a skip', () => {
      const { store, emit } = setup();
      emit('TokensChanged', { playerId: BOT, tokens: 2 });
      emit('TurnStarted', turn(ME));
      emit('AudioReady', { audioToken: 'tok-1' });

      emit('TokensChanged', { playerId: BOT, tokens: 1 });

      expect(store.skippedThisTurn()).toBe(false);
      expect(store.audioToken()).toBe('tok-1');
    });

    it('a second AudioReady alone does not flag a skip', () => {
      const { store, emit } = setup();
      emit('TurnStarted', turn());
      emit('AudioReady', { audioToken: 'tok-1' });
      emit('AudioReady', { audioToken: 'tok-2' });
      expect(store.skippedThisTurn()).toBe(false);
      expect(store.audioToken()).toBe('tok-2');
    });

    it('TurnStarted clears the audio token, skip flag, placement and reveal of the previous turn', () => {
      const { store, emit } = setup();
      emit('TurnStarted', turn());
      emit('TokensChanged', { playerId: ME, tokens: 1 });
      emit('AudioReady', { audioToken: 'a' });
      emit('TokensChanged', { playerId: ME, tokens: 0 });
      emit('AudioReady', { audioToken: 'b' });
      expect(store.skippedThisTurn()).toBe(true);
      emit('PlacementLocked', { playerId: ME, lowerBoundYear: 1, upperBoundYear: 2 });

      emit('TurnStarted', turn(BOT, 2));

      expect(store.audioToken()).toBeNull();
      expect(store.skippedThisTurn()).toBe(false);
      expect(store.placement()).toBeNull();
      expect(store.lastReveal()).toBeNull();
    });

    it('TokensChanged updates that player and exposes mine', () => {
      const { store, emit } = setup();
      emit('TokensChanged', { playerId: ME, tokens: 2 });
      emit('TokensChanged', { playerId: BOT, tokens: 1 });
      expect(store.myTokens()).toBe(2);
      expect(store.tokensOf(BOT)).toBe(1);
    });

    it('PlacementLocked moves to placementLocked and records the claimed interval', () => {
      const { store, emit } = setup();
      emit('TurnStarted', turn());
      emit('PlacementLocked', { playerId: ME, lowerBoundYear: 1990, upperBoundYear: 2000 });

      expect(store.phase()).toBe('placementLocked');
      expect(store.isMyTurn()).toBe(false);
      expect(store.placement()).toEqual({ playerId: ME, lowerBoundYear: 1990, upperBoundYear: 2000 });
    });

    it('RoundResolved moves to revealed, keeps the payload, and does not touch any timeline', () => {
      const { store, emit } = setup();
      emit('GameStarted', started());
      emit('TurnStarted', turn());
      const resolved: RoundResolvedEvent = {
        roundId: 'r1',
        track: card(1995, 'Song'),
        outcome: 'Correct',
        awardedToPlayerId: ME,
        tokenAwarded: true,
      };

      emit('RoundResolved', resolved);

      expect(store.phase()).toBe('revealed');
      expect(store.lastReveal()).toEqual(resolved);
      expect(store.myTimeline()).toEqual([card(1990)]);
    });

    it('TimelineChanged replaces that player\'s timeline, sorted by year', () => {
      const { store, emit } = setup();
      emit('GameStarted', started());
      emit('TimelineChanged', { playerId: ME, cards: [card(2001), card(1985), card(1990)] });

      expect(store.myTimeline().map((c) => c.releaseYear)).toEqual([1985, 1990, 2001]);
      expect(store.timelineOf(BOT)).toEqual([card(2000)]);
    });

    it('GameEnded moves to ended and keeps the standings', () => {
      const { store, emit } = setup();
      emit('TurnStarted', turn());
      emit('GameEnded', { winnerId: ME, finalStandings: [{ playerId: ME, cards: 10, finalRank: 1 }] });

      expect(store.phase()).toBe('ended');
      expect(store.result()?.winnerId).toBe(ME);
    });

    it('GameError is kept for the UI to show', () => {
      const { store, emit } = setup();
      emit('GameError', { code: GameErrorCode.NotYourTurn, message: 'Not your turn' });
      expect(store.lastError()?.message).toBe('Not your turn');
      store.clearError();
      expect(store.lastError()).toBeNull();
    });
  });

  describe('GameState snapshot', () => {
    const snapshot = (): GameStateEvent => ({
      players: [player(ME, 0), player(BOT, 1, { isConnected: false })],
      turnOrder: [ME, BOT],
      hostPlayerId: ME,
      tokens: { [ME]: 3, [BOT]: 0 },
      timelines: [
        { playerId: ME, cards: [card(1980), card(1990)] },
        { playerId: BOT, cards: [card(2000)] },
      ],
      currentRound: { activePlayerId: BOT, roundNumber: 4, deadlineUtc: '2026-01-01T00:01:00Z' },
      audioToken: 'live',
    });

    it('replaces the whole projection', () => {
      const { store, emit } = setup();
      emit('GameStarted', started());
      emit('TokensChanged', { playerId: ME, tokens: 1 });
      emit('RoundResolved', {
        roundId: 'old',
        track: card(1),
        outcome: 'Incorrect',
        awardedToPlayerId: null,
        tokenAwarded: false,
      });

      emit('GameState', snapshot());

      expect(store.gameStarted()).toBe(true);
      expect(store.players()[1].isConnected).toBe(false);
      expect(store.myTokens()).toBe(3);
      expect(store.myTimeline()).toEqual([card(1980), card(1990)]);
      expect(store.roundState()?.activePlayerId).toBe(BOT);
      expect(store.roundState()?.roundNumber).toBe(4);
      expect(store.audioToken()).toBe('live');
      expect(store.phase()).toBe('awaitingPlacement');
      expect(store.lastReveal()).toBeNull();
      expect(store.host()).toBe(ME);
      expect(store.amHost()).toBe(true);
    });

    it('reads the tokens map the server sends: an object keyed by seat id', () => {
      const { store, emit } = setup();
      emit('GameState', snapshot());
      expect(store.tokensOf(ME)).toBe(3);
      expect(store.tokensOf(BOT)).toBe(0);
    });

    it('has no round between turns (currentRound is null): nobody is up and the board waits for TurnStarted', () => {
      const { store, emit } = setup();
      emit('GameStarted', started());
      emit('GameState', { ...snapshot(), currentRound: null, audioToken: undefined });

      expect(store.roundState()).toBeNull();
      expect(store.isMyTurn()).toBe(false);
      expect(store.phase()).toBe('revealed');
      expect(store.gameStarted()).toBe(true);
      expect(store.audioToken()).toBeNull();
    });

    it('does not mistake the snapshot token for a skip', () => {
      const { store, emit } = setup();
      emit('GameState', snapshot());
      emit('AudioReady', { audioToken: 'live' });
      expect(store.skippedThisTurn()).toBe(false);
    });
  });

  describe('identity', () => {
    it('recognises "me" by the seat id from the join response, not the identity id', () => {
      const { store, emit } = setup();
      emit('GameStarted', started());
      expect(store.myPlayerId()).toBe(ME);
      seat(store, [], null, BOT);
      expect(store.myPlayerId()).toBe(BOT);
      expect(store.myTimeline()).toEqual([card(2000)]);
    });
  });

  describe('reset', () => {
    it('forgets everything', () => {
      const { store, emit } = setup();
      emit('GameStarted', started());
      emit('TurnStarted', turn());

      store.reset();

      expect(store.phase()).toBe('lobby');
      expect(store.players()).toEqual([]);
      expect(store.gameStarted()).toBe(false);
      expect(store.roundState()).toBeNull();
    });

    it('forgets the host and my seat', () => {
      const { store } = setup();
      seat(store, [player(ME, 0)], ME);
      store.reset();
      expect(store.host()).toBeNull();
      expect(store.amHost()).toBe(false);
      expect(store.myPlayerId()).toBeNull();
    });
  });
});
