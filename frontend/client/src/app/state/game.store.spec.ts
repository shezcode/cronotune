import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Subject } from 'rxjs';
import { GameStore } from './game.store';
import { SignalrService } from '../core/realtime/signalr.service';
import {
  AudioMode,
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
  TurnStartedEvent,
} from '../core/api/contract';
import { ServerClock } from '../core/realtime/server-clock';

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
  audioMode: AudioMode = 'AllDevices',
  deckId = 'deck-en',
  turnDurationSeconds = 45,
  targetCards = 10,
): void =>
  store.applyJoin({
    sessionId: 's',
    playerId,
    hostPlayerId,
    players,
    audioMode,
    deckId,
    turnDurationSeconds,
    targetCards,
  } satisfies JoinRoomResponse);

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

/** What the server's clock said as it sent an event. */
const SERVER_NOW = '2026-01-01T00:00:00Z';

const turn = (active = ME, roundNumber = 1): TurnStartedEvent => ({
  roundId: `r${roundNumber}`,
  activePlayerId: active,
  roundNumber,
  deadlineUtc: '2026-01-01T00:00:45Z',
  serverNowUtc: SERVER_NOW,
});

/** My open turn with a token in hand, as a reconnecting caller sees it. */
const snapshotOfMyTurn = (roundNumber = 3): GameStateEvent => ({
  players: [player(ME, 0), player(BOT, 1)],
  turnOrder: [ME, BOT],
  hostPlayerId: ME,
  tokens: { [ME]: 1, [BOT]: 0 },
  timelines: [
    { playerId: ME, cards: [card(1990)] },
    { playerId: BOT, cards: [card(2000)] },
  ],
  currentRound: { activePlayerId: ME, roundNumber, deadlineUtc: '2026-01-01T00:00:45Z' },
  audioToken: 'live',
  audioMode: 'AllDevices',
  deckId: 'deck-en',
  turnDurationSeconds: 45,
  targetCards: 10,
  serverNowUtc: SERVER_NOW,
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

    it('PlayerLeft in the lobby clears the host when the host left (HostChanged names the next one)', () => {
      const { store, emit } = setup();
      seat(store, [player(ME, 0), player(BOT, 1)], BOT);
      emit('PlayerLeft', { playerId: BOT });
      expect(store.host()).toBeNull();
      emit('HostChanged', { playerId: ME });
      expect(store.host()).toBe(ME);
      expect(store.amHost()).toBe(true);
    });

    it('HostChanged moves the host, and null leaves the room without one', () => {
      const { store, emit } = setup();
      seat(store, [player(ME, 0), player(BOT, 1)], BOT);

      emit('HostChanged', { playerId: ME });
      expect(store.host()).toBe(ME);
      expect(store.amHost()).toBe(true);

      emit('HostChanged', { playerId: null });
      expect(store.host()).toBeNull();
      expect(store.amHost()).toBe(false);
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

    describe('canStart mirrors the server rule: at least two seats, every one connected and ready (spec §7.1)', () => {
      it('is false with a single seat', () => {
        const { store } = setup();
        seat(store, [player(ME, 0, { isReady: true })], ME);
        expect(store.canStart()).toBe(false);
      });

      it('is false while any seat is not ready, however many are', () => {
        const { store, emit } = setup();
        seat(store, [
          player(ME, 0, { isReady: true }),
          player(BOT, 1, { isReady: true }),
          player('c', 2),
        ], ME);
        expect(store.canStart()).toBe(false);

        emit('PlayerReadyChanged', { playerId: 'c', ready: true });
        expect(store.canStart()).toBe(true);
      });

      it('is false while any seat is offline, even a ready one', () => {
        const { store, emit } = setup();
        seat(store, [player(ME, 0, { isReady: true }), player(BOT, 1, { isReady: true })], ME);
        emit('PlayerConnectionChanged', { playerId: BOT, isConnected: false });
        expect(store.canStart()).toBe(false);
      });
    });
  });

  describe('deck', () => {
    it('comes from the join response and follows DeckChanged', () => {
      const { store, emit } = setup();
      seat(store, [player(ME, 0)], ME, ME, 'AllDevices', 'deck-es');
      expect(store.deckId()).toBe('deck-es');

      emit('DeckChanged', { deckId: 'deck-en' });
      expect(store.deckId()).toBe('deck-en');
    });

    it('reset forgets it', () => {
      const { store } = setup();
      seat(store, [player(ME, 0)], ME, ME, 'AllDevices', 'deck-es');
      store.reset();
      expect(store.deckId()).toBeNull();
    });
  });

  describe('turn duration', () => {
    it('defaults to 45, comes from the join response and follows TurnDurationChanged', () => {
      const { store, emit } = setup();
      expect(store.turnDurationSeconds()).toBe(45);
      seat(store, [player(ME, 0)], ME, ME, 'AllDevices', 'deck-en', 60);
      expect(store.turnDurationSeconds()).toBe(60);

      emit('TurnDurationChanged', { seconds: 30 });
      expect(store.turnDurationSeconds()).toBe(30);
    });

    it('reset forgets it', () => {
      const { store } = setup();
      seat(store, [player(ME, 0)], ME, ME, 'AllDevices', 'deck-en', 90);
      store.reset();
      expect(store.turnDurationSeconds()).toBe(45);
    });
  });

  describe('target cards', () => {
    it('defaults to 10, comes from the join response and follows TargetCardsChanged', () => {
      const { store, emit } = setup();
      expect(store.targetCards()).toBe(10);
      seat(store, [player(ME, 0)], ME, ME, 'AllDevices', 'deck-en', 45, 3);
      expect(store.targetCards()).toBe(3);

      emit('TargetCardsChanged', { targetCards: 20 });
      expect(store.targetCards()).toBe(20);
    });

    it('reset forgets it', () => {
      const { store } = setup();
      seat(store, [player(ME, 0)], ME, ME, 'AllDevices', 'deck-en', 45, 20);
      store.reset();
      expect(store.targetCards()).toBe(10);
    });
  });

  describe('audio mode', () => {
    it('comes from the join response and follows AudioModeChanged', () => {
      const { store, emit } = setup();
      expect(store.audioMode()).toBe('AllDevices');
      seat(store, [player(ME, 0)], ME, ME, 'ActivePlayerOnly');
      expect(store.audioMode()).toBe('ActivePlayerOnly');

      emit('AudioModeChanged', { mode: 'AllDevices' });
      expect(store.audioMode()).toBe('AllDevices');
    });

    it('a reconnect snapshot restores it', () => {
      const { store, emit } = setup();
      emit('GameState', { ...snapshotOfMyTurn(), audioMode: 'ActivePlayerOnly' });
      expect(store.audioMode()).toBe('ActivePlayerOnly');
    });

    it('every device plays in AllDevices', () => {
      const { store, emit } = setup();
      emit('GameStarted', started());
      emit('TurnStarted', turn(BOT));
      expect(store.playsAudioHere()).toBe(true);
    });

    it("in ActivePlayerOnly only the active player's device plays, through to the placement", () => {
      const { store, emit } = setup();
      seat(store, [player(ME, 0), player(BOT, 1)], BOT, ME, 'ActivePlayerOnly');
      emit('GameStarted', started());

      emit('TurnStarted', turn(BOT));
      expect(store.playsAudioHere()).toBe(false);

      emit('TurnStarted', turn(ME, 2));
      expect(store.playsAudioHere()).toBe(true);
      emit('PlacementLocked', { playerId: ME, lowerBoundYear: 1990, upperBoundYear: null });
      expect(store.playsAudioHere()).toBe(true);
    });

    it('reset goes back to AllDevices', () => {
      const { store } = setup();
      seat(store, [player(ME, 0)], ME, ME, 'ActivePlayerOnly');
      store.reset();
      expect(store.audioMode()).toBe('AllDevices');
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

    it("GameStarted clears a refusal from the lobby, so the board does not show it", () => {
      const { store, emit } = setup();
      emit('GameError', { code: GameErrorCode.PlayersNotReady, message: 'Every player must be connected and ready.' });
      emit('GameStarted', started());
      expect(store.lastError()).toBeNull();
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
      expect(store.roundState()?.roundNumber).toBe(1);
      expect(store.phase()).toBe('awaitingPlacement');

      emit('AudioReady', { audioToken: 'tok-2' });
      expect(store.audioToken()).toBe('tok-2');
      expect(store.skippedThisTurn()).toBe(true);
    });

    it('DeadlineChanged after a skip restarts the deadline and leaves the rest of the turn alone', () => {
      const { store, emit } = setup();
      emit('TurnStarted', turn());
      emit('TokensChanged', { playerId: ME, tokens: 1 });
      emit('TokensChanged', { playerId: ME, tokens: 0 });
      emit('AudioReady', { audioToken: 'tok-2' });

      emit('DeadlineChanged', { deadlineUtc: '2026-01-01T00:01:05Z', serverNowUtc: SERVER_NOW });

      expect(store.roundState()).toEqual({
        activePlayerId: ME,
        roundNumber: 1,
        deadlineUtc: '2026-01-01T00:01:05Z',
      });
      expect(store.audioToken()).toBe('tok-2');
      expect(store.skippedThisTurn()).toBe(true);
      expect(store.phase()).toBe('awaitingPlacement');
    });

    it('DeadlineChanged reaches the room: it restarts the deadline on somebody else’s turn too', () => {
      const { store, emit } = setup();
      emit('TurnStarted', turn(BOT));
      emit('DeadlineChanged', { deadlineUtc: '2026-01-01T00:01:05Z', serverNowUtc: SERVER_NOW });
      expect(store.roundState()?.deadlineUtc).toBe('2026-01-01T00:01:05Z');
      expect(store.roundState()?.activePlayerId).toBe(BOT);
    });

    it('DeadlineChanged with no turn in progress is ignored', () => {
      const { store, emit } = setup();
      emit('DeadlineChanged', { deadlineUtc: '2026-01-01T00:01:05Z', serverNowUtc: SERVER_NOW });
      expect(store.roundState()).toBeNull();
      expect(store.phase()).toBe('lobby');

      emit('TurnStarted', turn());
      emit('PlacementLocked', { playerId: ME, lowerBoundYear: 1990, upperBoundYear: null });
      emit('DeadlineChanged', { deadlineUtc: '2026-01-01T00:01:05Z', serverNowUtc: SERVER_NOW });
      expect(store.roundState()?.deadlineUtc).toBe('2026-01-01T00:00:45Z');
      expect(store.phase()).toBe('placementLocked');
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

    // The server sends nothing for a guess, right or wrong; a right one's token comes in the resolution
    // batch, TokensChanged right after RoundResolved (spec §7.2).
    it('a correct guess raises my count once, at the reveal, not when the guess is sent', () => {
      const { store, emit } = setup();
      emit('GameStarted', started());
      emit('TurnStarted', turn());
      emit('TokensChanged', { playerId: ME, tokens: 1 });

      store.noteGuessSent();
      expect(store.myTokens()).toBe(1);

      emit('PlacementLocked', { playerId: ME, lowerBoundYear: 1990, upperBoundYear: null });
      emit('RoundResolved', {
        roundId: 'r1',
        track: card(1995, 'Song'),
        outcome: 'Incorrect',
        awardedToPlayerId: null,
        tokenAwarded: true,
      });
      expect(store.myTokens()).toBe(1); // tokenAwarded is not counted on its own
      emit('TokensChanged', { playerId: ME, tokens: 2 });

      expect(store.myTokens()).toBe(2);
      expect(store.skippedThisTurn()).toBe(false);
      expect(store.phase()).toBe('revealed');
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

    describe('ReturnedToLobby (the host took the room back to the lobby)', () => {
      it('forgets the finished game and my old seat, and says the room is back in the lobby', () => {
        const { store, emit } = setup();
        emit('GameStarted', started());
        emit('GameEnded', { winnerId: ME, finalStandings: [{ playerId: ME, cards: 10, finalRank: 1 }] });

        emit('ReturnedToLobby', {});

        expect(store.returnedToLobby()).toBe(true);
        expect(store.phase()).toBe('lobby');
        expect(store.gameStarted()).toBe(false);
        expect(store.result()).toBeNull();
        expect(store.players()).toEqual([]);
        // The lobby has fresh seats: the REST join tells me mine.
        expect(store.myPlayerId()).toBeNull();
        expect(store.host()).toBeNull();
        expect(store.timelineOf(ME)).toEqual([]);
      });

      it('keeps a Solo room Solo, so its lobby never flashes the group-only settings', () => {
        const { store, emit } = setup();
        store.applyJoin({
          sessionId: 's',
          playerId: ME,
          hostPlayerId: ME,
          players: [],
          audioMode: 'AllDevices',
          deckId: 'deck-en',
          turnDurationSeconds: 45,
          targetCards: 10,
          isSolo: true,
        });

        emit('ReturnedToLobby', {});

        expect(store.isSolo()).toBe(true);
      });

      it('is forgotten once the next game starts', () => {
        const { store, emit } = setup();
        emit('ReturnedToLobby', {});

        emit('GameStarted', started());

        expect(store.returnedToLobby()).toBe(false);
      });
    });

    describe('a seat removed after its reconnect grace (PlayerLeft in a game)', () => {
      it('drops the player, their timeline, tokens and place in the turn order', () => {
        const { store, emit } = setup();
        emit('GameStarted', started());
        emit('TokensChanged', { playerId: BOT, tokens: 2 });

        emit('PlayerLeft', { playerId: BOT });

        expect(store.players().map((p) => p.playerId)).toEqual([ME]);
        expect(store.turnOrder()).toEqual([ME]);
        expect(store.timelineOf(BOT)).toEqual([]);
        expect(store.tokensOf(BOT)).toBe(0);
        expect(store.myTimeline()).toEqual([card(1990)]);
      });

      it('ends the turn of the active player who left: no round, no audio, the board waits for TurnStarted', () => {
        const { store, emit } = setup();
        emit('GameStarted', started());
        emit('TurnStarted', turn(BOT));
        emit('AudioReady', { audioToken: 'tok' });

        emit('PlayerLeft', { playerId: BOT });

        expect(store.roundState()).toBeNull();
        expect(store.audioToken()).toBeNull();
        expect(store.phase()).toBe('revealed');
        expect(store.isMyTurn()).toBe(false);
      });

      it('leaves the turn alone when somebody else left', () => {
        const { store, emit } = setup();
        emit('GameStarted', { ...started(), players: [player(ME, 0), player(BOT, 1), player('cleo', 2)] });
        emit('TurnStarted', turn(ME));
        emit('AudioReady', { audioToken: 'tok' });

        emit('PlayerLeft', { playerId: 'cleo' });

        expect(store.roundState()?.activePlayerId).toBe(ME);
        expect(store.audioToken()).toBe('tok');
        expect(store.phase()).toBe('awaitingPlacement');
      });

      it('a host who left is gone until HostChanged names the next one', () => {
        const { store, emit } = setup();
        emit('GameStarted', started()); // host is BOT
        emit('PlayerLeft', { playerId: BOT });
        expect(store.host()).toBeNull();
        emit('HostChanged', { playerId: ME });
        expect(store.amHost()).toBe(true);
      });
    });

    describe('guess and skip state the server will not repeat', () => {
      it('noteGuessSent locks the guess for this turn; TurnStarted reopens it', () => {
        const { store, emit } = setup();
        emit('TurnStarted', turn());
        expect(store.guessSubmitted()).toBe(false);

        store.noteGuessSent();
        expect(store.guessSubmitted()).toBe(true);

        emit('TurnStarted', turn(ME, 2));
        expect(store.guessSubmitted()).toBe(false);
      });

      it('a skip draws a new track, which reopens the guess', () => {
        const { store, emit } = setup();
        emit('TurnStarted', turn());
        emit('TokensChanged', { playerId: ME, tokens: 1 });
        store.noteGuessSent();

        emit('TokensChanged', { playerId: ME, tokens: 0 });

        expect(store.skippedThisTurn()).toBe(true);
        expect(store.guessSubmitted()).toBe(false);
      });

      it('GuessAlreadySubmitted tells a refreshed tab that the guess is spent', () => {
        const { store, emit } = setup();
        emit('GameState', snapshotOfMyTurn());
        expect(store.guessSubmitted()).toBe(false);

        emit('GameError', { code: GameErrorCode.GuessAlreadySubmitted, message: 'You have already guessed this track.' });

        expect(store.guessSubmitted()).toBe(true);
      });

      it('SkipNotAllowed while I hold a token on my open turn means the skip is spent', () => {
        const { store, emit } = setup();
        emit('GameState', snapshotOfMyTurn());
        expect(store.skippedThisTurn()).toBe(false);

        emit('GameError', { code: GameErrorCode.SkipNotAllowed, message: 'Skipping needs a token.' });

        expect(store.skippedThisTurn()).toBe(true);
      });

      it('SkipNotAllowed without a token (or off-turn) changes nothing', () => {
        const { store, emit } = setup();
        emit('GameState', { ...snapshotOfMyTurn(), tokens: { [ME]: 0, [BOT]: 0 } });
        emit('GameError', { code: GameErrorCode.SkipNotAllowed, message: 'no token' });
        expect(store.skippedThisTurn()).toBe(false);
      });

      it('InvalidGuess reopens the guess: the server took nothing', () => {
        const { store, emit } = setup();
        emit('GameState', snapshotOfMyTurn());
        store.noteGuessSent();

        emit('GameError', { code: GameErrorCode.InvalidGuess, message: 'Title and artist must each contain 1–200 characters.' });

        expect(store.guessSubmitted()).toBe(false);
      });

      it('other errors leave both flags alone', () => {
        const { store, emit } = setup();
        emit('GameState', snapshotOfMyTurn());
        emit('GameError', { code: GameErrorCode.InvalidPlacement, message: 'bad gap' });
        expect(store.guessSubmitted()).toBe(false);
        expect(store.skippedThisTurn()).toBe(false);
      });
    });

    it('an abandoned game is GameEnded with no winner and no standings', () => {
      const { store, emit } = setup();
      emit('GameStarted', started());
      emit('TurnStarted', turn(BOT));
      emit('PlayerLeft', { playerId: BOT });
      expect(store.abandoned()).toBe(false);

      emit('GameEnded', { winnerId: null, finalStandings: [] });

      expect(store.phase()).toBe('ended');
      expect(store.abandoned()).toBe(true);
    });

    it('a snapshot after GameEnded (a reconnect once the game is over) keeps the result and the ended phase', () => {
      const { store, emit } = setup();
      const standings = [{ playerId: ME, cards: 10, finalRank: 1 }];
      emit('GameState', snapshotOfMyTurn());
      emit('GameEnded', { winnerId: ME, finalStandings: standings });

      emit('GameState', { ...snapshotOfMyTurn(), currentRound: null, audioToken: null });

      expect(store.phase()).toBe('ended');
      expect(store.result()?.finalStandings).toEqual(standings);
    });

    it('markEnded never overwrites a result the hub already delivered', () => {
      const { store, emit } = setup();
      emit('GameEnded', { winnerId: ME, finalStandings: [{ playerId: ME, cards: 10, finalRank: 1 }] });

      store.markEnded('Abandoned');

      expect(store.result()?.winnerId).toBe(ME);
      expect(store.abandoned()).toBe(false);
    });

    it('a finished game, even a tie with no winner, is not abandoned', () => {
      const { store, emit } = setup();
      emit('GameEnded', {
        winnerId: null,
        finalStandings: [
          { playerId: ME, cards: 4, finalRank: 1 },
          { playerId: BOT, cards: 4, finalRank: 1 },
        ],
      });
      expect(store.abandoned()).toBe(false);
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
      audioMode: 'AllDevices',
      deckId: 'deck-en',
      turnDurationSeconds: 45,
      targetCards: 10,
      serverNowUtc: SERVER_NOW,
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

    it('keeps the round as the three fields the server sends: there is no roundId', () => {
      const { store, emit } = setup();
      emit('GameState', snapshot());
      expect(store.roundState()).toEqual({
        activePlayerId: BOT,
        roundNumber: 4,
        deadlineUtc: '2026-01-01T00:01:00Z',
      });
      emit('TurnStarted', turn(ME, 5));
      expect(store.roundState()).toEqual({
        activePlayerId: ME,
        roundNumber: 5,
        deadlineUtc: '2026-01-01T00:00:45Z',
      });
    });

    it('an in-tab reconnect on the same turn keeps what I already did: skip and spent guess', () => {
      const { store, emit } = setup();
      emit('GameState', snapshotOfMyTurn());
      store.noteGuessSent();
      emit('TokensChanged', { playerId: ME, tokens: 0 }); // skip: reopens the guess
      store.noteGuessSent(); // and the guess on the new track is spent
      expect(store.skippedThisTurn()).toBe(true);

      emit('GameState', { ...snapshotOfMyTurn(), tokens: { [ME]: 0, [BOT]: 0 }, audioToken: 'live-2' });

      expect(store.skippedThisTurn()).toBe(true);
      expect(store.guessSubmitted()).toBe(true);
      expect(store.audioToken()).toBe('live-2');
    });

    it('a snapshot of a different turn clears them', () => {
      const { store, emit } = setup();
      emit('GameState', snapshotOfMyTurn(3));
      store.noteGuessSent();
      emit('GameError', { code: GameErrorCode.SkipNotAllowed, message: 'spent' });

      emit('GameState', snapshotOfMyTurn(4));

      expect(store.skippedThisTurn()).toBe(false);
      expect(store.guessSubmitted()).toBe(false);
    });

    it('a snapshot between turns clears them too', () => {
      const { store, emit } = setup();
      emit('GameState', snapshotOfMyTurn());
      store.noteGuessSent();
      emit('GameState', { ...snapshotOfMyTurn(), currentRound: null, audioToken: null });
      expect(store.guessSubmitted()).toBe(false);
      expect(store.audioToken()).toBeNull();
    });

    it('does not mistake the snapshot token for a skip', () => {
      const { store, emit } = setup();
      emit('GameState', snapshot());
      emit('AudioReady', { audioToken: 'live' });
      expect(store.skippedThisTurn()).toBe(false);
    });
  });

  describe('lobby GameState snapshot', () => {
    const lobbySnapshot = (): GameStateEvent => ({
      players: [player(BOT, 1, { isReady: true, isConnected: false }), player(ME, 0, { isReady: true })],
      turnOrder: [ME, BOT],
      hostPlayerId: BOT,
      tokens: { [ME]: 0, [BOT]: 0 },
      timelines: [],
      currentRound: null,
      audioToken: null,
      audioMode: 'ActivePlayerOnly',
      deckId: 'deck-es',
      turnDurationSeconds: 90,
      targetCards: 5,
      serverNowUtc: SERVER_NOW,
    });

    it('applies the roster, ready flags, host, deck and audio mode without starting a game', () => {
      const { store, emit } = setup();
      seat(store, [player(ME, 0)], ME);

      emit('GameState', lobbySnapshot());

      expect(store.players().map((p) => [p.playerId, p.isReady, p.isConnected])).toEqual([
        [ME, true, true],
        [BOT, true, false],
      ]);
      expect(store.host()).toBe(BOT);
      expect(store.deckId()).toBe('deck-es');
      expect(store.audioMode()).toBe('ActivePlayerOnly');
      expect(store.turnDurationSeconds()).toBe(90);
      expect(store.targetCards()).toBe(5);
      expect(store.gameStarted()).toBe(false);
      expect(store.phase()).toBe('lobby');
    });

    it('does not undo a game the store already follows', () => {
      const { store, emit } = setup();
      emit('GameState', snapshotOfMyTurn());

      emit('GameState', lobbySnapshot());

      expect(store.gameStarted()).toBe(true);
      expect(store.deckId()).toBe('deck-en');
      expect(store.host()).not.toBe(BOT);
    });
  });

  describe('pause', () => {
    const PAUSED_AT = '2026-01-01T00:00:20Z';

    it('GamePaused stops the turn here: no preview, no actions; GameResumed and its batch carry it on', () => {
      const { store, emit } = setup();
      emit('GameStarted', started());
      emit('TurnStarted', turn());
      emit('AudioReady', { audioToken: 'tok-1' });
      expect(store.isMyTurn()).toBe(true);

      emit('GamePaused', { pausedAtUtc: PAUSED_AT, serverNowUtc: PAUSED_AT });
      expect(store.pausedAt()).toBe(PAUSED_AT);
      expect(store.audioToken()).toBeNull();
      expect(store.isMyTurn()).toBe(false);
      expect(store.phase()).toBe('awaitingPlacement');

      emit('GameResumed', {});
      emit('AudioReady', { audioToken: 'tok-2' });
      emit('DeadlineChanged', { deadlineUtc: '2026-01-01T00:05:10Z', serverNowUtc: SERVER_NOW });
      expect(store.pausedAt()).toBeNull();
      expect(store.isMyTurn()).toBe(true);
      expect(store.audioToken()).toBe('tok-2');
      expect(store.roundState()?.deadlineUtc).toBe('2026-01-01T00:05:10Z');
    });

    it('keeps what I did this turn through a pause', () => {
      const { store, emit } = setup();
      emit('GameStarted', started());
      emit('TurnStarted', turn());
      store.noteGuessSent();

      emit('GamePaused', { pausedAtUtc: PAUSED_AT, serverNowUtc: PAUSED_AT });
      emit('GameResumed', {});

      expect(store.guessSubmitted()).toBe(true);
    });

    it('a snapshot while paused lands paused, with the round but no deadline or preview', () => {
      const { store, emit } = setup();
      emit('GameState', {
        ...snapshotOfMyTurn(),
        currentRound: { activePlayerId: ME, roundNumber: 3, deadlineUtc: null },
        audioToken: null,
        pausedAtUtc: PAUSED_AT,
      });

      expect(store.pausedAt()).toBe(PAUSED_AT);
      expect(store.phase()).toBe('awaitingPlacement');
      expect(store.roundState()?.activePlayerId).toBe(ME);
      expect(store.audioToken()).toBeNull();
      expect(store.isMyTurn()).toBe(false);

      emit('GameState', snapshotOfMyTurn());
      expect(store.pausedAt()).toBeNull();
    });

    it('a game that ends, or a reset, is no longer paused', () => {
      const { store, emit } = setup();
      emit('GameStarted', started());
      emit('GamePaused', { pausedAtUtc: PAUSED_AT, serverNowUtc: PAUSED_AT });
      emit('GameEnded', { winnerId: null, finalStandings: [] });
      expect(store.pausedAt()).toBeNull();

      emit('GamePaused', { pausedAtUtc: PAUSED_AT, serverNowUtc: PAUSED_AT });
      store.reset();
      expect(store.pausedAt()).toBeNull();
    });
  });

  describe("the server's clock, which every event with an absolute instant stamps", () => {
    // This device's clock is two minutes behind the server's.
    const AHEAD = '2026-01-01T00:02:00Z';
    beforeEach(() => vi.useFakeTimers({ now: new Date('2026-01-01T00:00:00Z') }));
    afterEach(() => vi.useRealTimers());

    function setupStarted() {
      const { store, emit } = setup();
      emit('GameStarted', started());
      return { store, emit, clock: TestBed.inject(ServerClock) };
    }

    it('TurnStarted sets it', () => {
      const { emit, clock } = setupStarted();
      emit('TurnStarted', { ...turn(), serverNowUtc: AHEAD });
      expect(clock.now()).toBe(Date.parse(AHEAD));
    });

    it('DeadlineChanged (a skip, or a resume mid-Turn) refreshes it', () => {
      const { emit, clock } = setupStarted();
      emit('TurnStarted', turn());
      emit('DeadlineChanged', { deadlineUtc: '2026-01-01T00:02:45Z', serverNowUtc: AHEAD });
      expect(clock.now()).toBe(Date.parse(AHEAD));
    });

    it('GamePaused refreshes it', () => {
      const { emit, clock } = setupStarted();
      emit('GamePaused', { pausedAtUtc: AHEAD, serverNowUtc: AHEAD });
      expect(clock.now()).toBe(Date.parse(AHEAD));
    });

    it('GameState (a reconnect) refreshes it', () => {
      const { emit, clock } = setupStarted();
      emit('GameState', { ...snapshotOfMyTurn(), serverNowUtc: AHEAD });
      expect(clock.now()).toBe(Date.parse(AHEAD));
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
