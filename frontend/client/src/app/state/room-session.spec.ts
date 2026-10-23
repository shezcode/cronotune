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
  const hub = {
    on: (name: HubEventName) => subjects.get(name)!.asObservable(),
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
  const rooms = { join: vi.fn(join) };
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
  return { hub, rooms, toasts, store, session, emit, noSuchSeat, router };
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
