import { HttpErrorResponse } from '@angular/common/http';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { Subject } from 'rxjs';
import { RoomSession } from './room-session';
import { GameStore } from './game.store';
import { SignalrService } from '../core/realtime/signalr.service';
import { RoomsApi } from '../core/api/rooms.api';
import { ToastService } from '../shared/ui/toast/toast.service';
import {
  GameErrorCode,
  HubEvent,
  HubEventMap,
  HubEventName,
  JoinRoomResponse,
  LobbyStateResponse,
  PlayerDto,
} from '../core/api/contract';

const CODE = 'ABC123';

const player = (
  playerId: string,
  turnOrder: number,
  extra: Partial<PlayerDto> = {},
): PlayerDto => ({
  playerId,
  displayName: playerId.toUpperCase(),
  turnOrder,
  isConnected: true,
  isReady: false,
  ...extra,
});

const joined = (playerId: string, extra: Partial<JoinRoomResponse> = {}): JoinRoomResponse => ({
  sessionId: 's',
  playerId,
  hostPlayerId: playerId,
  players: [player(playerId, 0, { isReady: true })],
  audioMode: 'AllDevices',
  deckId: 'deck-en',
  turnDurationSeconds: 45,
  targetCards: 10,
  ...extra,
});

const flush = () => new Promise((resolve) => setTimeout(resolve));

const gameStarted: HubEventMap['GameStarted'] = {
  players: [player('me', 0), player('bot', 1)],
  turnOrder: ['me', 'bot'],
  hostPlayerId: 'me',
  startingCards: [{ playerId: 'me', card: { title: 'T', artist: 'A', releaseYear: 1990 } }],
};

/** The Lobby's GameState: nobody holds a card yet. */
const lobbySnapshot = (playerId: string): HubEventMap['GameState'] => ({
  players: [player(playerId, 0), player('bot', 1)],
  turnOrder: [],
  hostPlayerId: playerId,
  tokens: {},
  timelines: [],
  currentRound: null,
  audioMode: 'ActivePlayerOnly',
  deckId: 'deck-es',
  turnDurationSeconds: 60,
  targetCards: 12,
  serverNowUtc: '2026-10-29T12:00:00Z',
});

@Component({ template: '' })
class Page {}

const ROUTES = ['', 'rules', 'lobby/:roomCode', 'game/:roomCode', 'results/:roomCode'].map((path) => ({
  path,
  component: Page,
}));

function setup(join: () => Promise<JoinRoomResponse> = () => Promise.resolve(joined('me'))) {
  const subjects = new Map<HubEventName, Subject<unknown>>(
    Object.values(HubEvent).map((n) => [n, new Subject<unknown>()]),
  );
  let room: string | null = null;
  const reconnected = new Subject<void>();
  const hub = {
    on: (name: HubEventName) => subjects.get(name)!.asObservable(),
    reconnected: reconnected.asObservable(),
    connect: vi.fn().mockResolvedValue(undefined),
    joinRoom: vi.fn(async (code: string) => {
      room = code;
    }),
    isInRoom: vi.fn((code: string) => room === code),
    room: () => room,
    disconnect: vi.fn(async () => {
      room = null;
    }),
  };
  const rooms = {
    join: vi.fn(join),
    lobby: vi.fn(async (): Promise<Pick<LobbyStateResponse, 'status'>> => ({ status: 'Lobby' })),
  };
  const toasts = { show: vi.fn() };
  TestBed.configureTestingModule({
    providers: [
      provideRouter(ROUTES),
      { provide: SignalrService, useValue: hub },
      { provide: RoomsApi, useValue: rooms },
      { provide: ToastService, useValue: toasts },
    ],
  });
  const store = TestBed.inject(GameStore);
  const session = TestBed.inject(RoomSession);
  const emit = <K extends HubEventName>(name: K, payload: HubEventMap[K]) =>
    subjects.get(name)!.next(payload);
  const noSuchSeat = () =>
    emit('GameError', { code: GameErrorCode.NoSuchSeat, message: 'Join the room first.' });
  const router = TestBed.inject(Router);
  const reconnect = () => reconnected.next();
  return { hub, rooms, toasts, store, session, emit, noSuchSeat, reconnect, router };
}

describe('RoomSession', () => {
  describe('join', () => {
    it('joins over REST, seats the store, then connects and sends JoinRoom', async () => {
      const { hub, rooms, store, session } = setup();

      await session.join(CODE);

      expect(rooms.join).toHaveBeenCalledWith(CODE);
      expect(store.myPlayerId()).toBe('me');
      expect(hub.connect).toHaveBeenCalled();
      expect(hub.joinRoom).toHaveBeenCalledWith(CODE);
    });

    it('skips the REST join when the store already knows its seat', async () => {
      const { hub, rooms, store, session } = setup();
      store.applyJoin(joined('me'));

      await session.join(CODE);

      expect(rooms.join).not.toHaveBeenCalled();
      expect(hub.joinRoom).toHaveBeenCalledWith(CODE);
    });

    it('does nothing more for a room this tab is already seated and attached in', async () => {
      const { hub, rooms, session } = setup();
      await session.join(CODE);

      await session.join(CODE);

      expect(rooms.join).toHaveBeenCalledTimes(1);
      expect(hub.joinRoom).toHaveBeenCalledTimes(1);
    });

    it('a fresh join forgets the previous room before seating the store', async () => {
      const { hub, rooms, store, session } = setup(() => Promise.resolve(joined('new-seat')));
      store.applyJoin(joined('old-seat'));

      await session.join(CODE, { fresh: true });

      expect(rooms.join).toHaveBeenCalledWith(CODE);
      expect(store.myPlayerId()).toBe('new-seat');
      expect(hub.joinRoom).toHaveBeenCalledWith(CODE);
    });

    it('lets a REST failure through without touching the hub', async () => {
      const { hub, session } = setup(() => Promise.reject(new HttpErrorResponse({ status: 404 })));

      await expect(session.join(CODE)).rejects.toBeInstanceOf(HttpErrorResponse);
      expect(hub.connect).not.toHaveBeenCalled();
    });
  });

  describe('a room closed by idle timeout', () => {
    it.each([`/lobby/${CODE}`, '/'])('notifies the player and clears the room from %s', async (page) => {
      const { hub, store, session, emit, router, toasts } = setup();
      await router.navigateByUrl(page);
      await session.join(CODE);

      emit('RoomClosed', {});
      await flush();

      expect(toasts.show).toHaveBeenCalledWith('This room closed.');
      expect(router.url).toBe('/');
      expect(hub.disconnect).toHaveBeenCalledOnce();
      expect(store.myPlayerId()).toBeNull();
    });
  });

  describe('a lobby seat the server no longer has (NoSuchSeat)', () => {
    it('joins again over REST, applies the roster and host, sends JoinRoom and says so', async () => {
      const { hub, rooms, toasts, store, session, noSuchSeat } = setup();
      await session.join(CODE);
      rooms.join.mockResolvedValue(
        joined('me-again', {
          hostPlayerId: 'other',
          players: [player('other', 0, { isReady: true }), player('me-again', 2)],
        }),
      );

      noSuchSeat();
      await flush();

      expect(rooms.join).toHaveBeenCalledTimes(2);
      expect(store.myPlayerId()).toBe('me-again');
      expect(store.host()).toBe('other');
      expect(store.players().map((p) => p.playerId)).toEqual(['other', 'me-again']);
      expect(hub.joinRoom).toHaveBeenCalledTimes(2);
      expect(toasts.show).toHaveBeenCalledWith(
        'You were disconnected and rejoined the room.',
        expect.anything(),
      );
      expect(session.seatLost()).toBe(false);
    });

    it.each([404, 409])('marks the seat lost when the REST join answers %i', async (status) => {
      const { hub, rooms, session, noSuchSeat } = setup();
      await session.join(CODE);
      rooms.join.mockRejectedValue(new HttpErrorResponse({ status }));

      noSuchSeat();
      await flush();

      expect(session.seatLost()).toBe(true);
      expect(hub.joinRoom).toHaveBeenCalledTimes(1);
      // nothing left to reconnect to
      expect(hub.disconnect).toHaveBeenCalled();
    });

    it('marks the seat lost when the JoinRoom after the REST join is refused too', async () => {
      const { hub, session, noSuchSeat } = setup();
      await session.join(CODE);
      hub.joinRoom.mockImplementationOnce(async () => noSuchSeat());

      noSuchSeat();
      await flush();

      expect(session.seatLost()).toBe(true);
      expect(hub.joinRoom).toHaveBeenCalledTimes(2);
    });

    it('reports any other failure without leaving the lobby', async () => {
      const { rooms, toasts, session, noSuchSeat } = setup();
      await session.join(CODE);
      rooms.join.mockRejectedValue(new HttpErrorResponse({ status: 0 }));

      noSuchSeat();
      await flush();

      expect(session.seatLost()).toBe(false);
      expect(toasts.show).toHaveBeenCalledWith(expect.any(String), { kind: 'error' });
    });

    it('is left to the game screens once the game has started', async () => {
      const { rooms, store, session, emit, noSuchSeat } = setup();
      await session.join(CODE);
      emit('GameStarted', {
        players: [player('me', 0), player('bot', 1)],
        turnOrder: ['me', 'bot'],
        hostPlayerId: 'me',
        startingCards: [],
      });
      expect(store.gameStarted()).toBe(true);

      noSuchSeat();
      await flush();

      expect(rooms.join).toHaveBeenCalledTimes(1);
    });

    it('is ignored when this tab is not in a room', async () => {
      const { rooms, noSuchSeat } = setup();

      noSuchSeat();
      await flush();

      expect(rooms.join).not.toHaveBeenCalled();
    });

    it('a later fresh join clears the lost seat', async () => {
      const { rooms, session, noSuchSeat } = setup();
      await session.join(CODE);
      rooms.join.mockRejectedValueOnce(new HttpErrorResponse({ status: 404 }));
      noSuchSeat();
      await flush();
      expect(session.seatLost()).toBe(true);

      await session.join('XYZ789', { fresh: true });

      expect(session.seatLost()).toBe(false);
    });
  });

  describe('a reconnect after the room went back to the lobby (ReturnedToLobby missed)', () => {
    async function endedGame(join?: () => Promise<JoinRoomResponse>) {
      const s = setup(join);
      await s.session.join(CODE);
      s.emit('GameStarted', gameStarted);
      s.emit('GameEnded', { winnerId: 'me', finalStandings: [] });
      return s;
    }

    it('drops the old seat and game, and sends the game screens to the lobby', async () => {
      const { rooms, store, reconnect } = await endedGame();

      reconnect();
      await flush();

      expect(rooms.lobby).toHaveBeenCalledWith(CODE);
      expect(store.returnedToLobby()).toBe(true);
      expect(store.myPlayerId()).toBeNull();
      expect(store.gameStarted()).toBe(false);
      expect(store.phase()).toBe('lobby');
      expect(store.myTimeline()).toEqual([]);
    });

    it("a fresh seat's lobby snapshot first: the lobby's join takes the new seat and its settings", async () => {
      const { rooms, store, session, emit, reconnect } = await endedGame();
      reconnect();
      // The reconnect's JoinRoom attached the fresh seat; its answer beats the room status.
      emit('GameState', lobbySnapshot('me-again'));
      await flush();
      rooms.join.mockResolvedValue(
        joined('me-again', {
          players: [player('me-again', 0), player('bot', 1)],
          audioMode: 'ActivePlayerOnly',
          deckId: 'deck-es',
          turnDurationSeconds: 60,
          targetCards: 12,
        }),
      );

      await session.join(CODE); // the lobby page's
      emit('GameState', lobbySnapshot('me-again'));

      expect(store.myPlayerId()).toBe('me-again');
      expect(store.players().map((p) => p.playerId)).toEqual(['me-again', 'bot']);
      expect(store.host()).toBe('me-again');
      expect(store.audioMode()).toBe('ActivePlayerOnly');
      expect(store.deckId()).toBe('deck-es');
      expect(store.turnDurationSeconds()).toBe(60);
      expect(store.targetCards()).toBe(12);
      expect(store.gameStarted()).toBe(false);
    });

    it.each([
      ['before', true],
      ['after', false],
    ])(
      'a seat left behind answers NoSuchSeat %s the room status: only the lobby page joins again',
      async (_, refusalFirst) => {
        let status!: (r: Pick<LobbyStateResponse, 'status'>) => void;
        const { rooms, store, session, noSuchSeat, reconnect } = await endedGame();
        rooms.lobby.mockReturnValue(new Promise((resolve) => (status = resolve)));

        reconnect();
        if (refusalFirst) noSuchSeat();
        status({ status: 'Lobby' });
        await flush();
        if (!refusalFirst) noSuchSeat();
        await flush();

        expect(store.returnedToLobby()).toBe(true);
        expect(rooms.join).toHaveBeenCalledTimes(1);
        expect(session.seatLost()).toBe(false);

        rooms.join.mockResolvedValue(joined('seated-again'));
        await session.join(CODE); // the lobby page's
        expect(store.myPlayerId()).toBe('seated-again');
      },
    );

    it('leaves a game still in progress alone', async () => {
      const { rooms, store, session, emit, reconnect } = setup();
      await session.join(CODE);
      emit('GameStarted', gameStarted);
      rooms.lobby.mockResolvedValue({ status: 'InProgress' });

      reconnect();
      await flush();

      expect(store.gameStarted()).toBe(true);
      expect(store.myPlayerId()).toBe('me');
      expect(store.myTimeline()).toHaveLength(1);
      expect(store.returnedToLobby()).toBe(false);
    });

    it('does not ask about a lobby this tab already shows', async () => {
      const { rooms, store, session, reconnect } = setup();
      await session.join(CODE);

      reconnect();
      await flush();

      expect(rooms.lobby).not.toHaveBeenCalled();
      expect(store.myPlayerId()).toBe('me');
    });

    it('sends a room that is gone to the lobby page, which says so', async () => {
      const { rooms, store, reconnect } = await endedGame();
      rooms.lobby.mockRejectedValue(new HttpErrorResponse({ status: 404 }));

      reconnect();
      await flush();

      expect(store.returnedToLobby()).toBe(true);
      expect(store.myPlayerId()).toBeNull();
    });

    it('keeps the results when the room status cannot be read', async () => {
      const { rooms, store, reconnect } = await endedGame();
      rooms.lobby.mockRejectedValue(new HttpErrorResponse({ status: 0 }));

      reconnect();
      await flush();

      expect(store.phase()).toBe('ended');
      expect(store.returnedToLobby()).toBe(false);
    });
  });

  describe("leaving the room's pages", () => {
    it('drops the hub and forgets the seat, so the room stops reaching this tab', async () => {
      const { hub, store, session, router } = setup();
      await router.navigateByUrl(`/game/${CODE}`);
      await session.join(CODE);

      // The header's wordmark, the browser's Back button or a typed URL: anything but the Leave button.
      await router.navigateByUrl('/');

      expect(hub.disconnect).toHaveBeenCalledOnce();
      expect(store.myPlayerId()).toBeNull();
    });

    it("keeps the hub moving between the room's lobby, board and results", async () => {
      const { hub, session, router } = setup();
      await router.navigateByUrl(`/lobby/${CODE}`);
      await session.join(CODE);

      await router.navigateByUrl(`/game/${CODE}`);
      await router.navigateByUrl(`/results/${CODE}`);
      await router.navigateByUrl(`/lobby/${CODE}`);

      expect(hub.disconnect).not.toHaveBeenCalled();
    });

    it("drops the hub on another room's pages", async () => {
      const { hub, session, router } = setup();
      await router.navigateByUrl(`/lobby/${CODE}`);
      await session.join(CODE);

      await router.navigateByUrl('/lobby/XYZ789');

      expect(hub.disconnect).toHaveBeenCalledOnce();
    });

    it('does nothing when this tab is not in a room', async () => {
      const { hub, router } = setup();
      TestBed.inject(RoomSession);

      await router.navigateByUrl('/rules');

      expect(hub.disconnect).not.toHaveBeenCalled();
    });
  });
});
