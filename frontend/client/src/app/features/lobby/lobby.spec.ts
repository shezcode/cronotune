import { HttpErrorResponse } from '@angular/common/http';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { Subject } from 'rxjs';
import { Lobby } from './lobby';
import { JOIN_CODE_PARAM } from '../play/room-code-input';
import { GameStore } from '../../state/game.store';
import { SignalrService } from '../../core/realtime/signalr.service';
import { RoomsApi } from '../../core/api/rooms.api';
import { AuthService } from '../../core/auth/auth.service';
import {
  DeckDto,
  HubEvent,
  HubEventMap,
  HubEventName,
  JoinRoomResponse,
  PlayerDto,
} from '../../core/api/contract';

const DECKS: DeckDto[] = [
  { id: 'deck-es', name: 'Hitster España', region: 'ES', trackCount: 300 },
  { id: 'deck-en', name: 'Hitster English', region: 'EN', trackCount: 300 },
];

const player = (playerId: string, turnOrder: number, extra: Partial<PlayerDto> = {}): PlayerDto => ({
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
  hostPlayerId: 'me',
  players: [],
  audioMode: 'AllDevices',
  deckId: 'deck-en',
  ...extra,
});

/** Seats the store as after the REST join on the home screen. */
const seat = (store: GameStore, players: PlayerDto[], hostPlayerId: string | null, me = 'me') =>
  store.applyJoin(joined(me, { players, hostPlayerId }));

async function setup(
  me = 'me',
  join: () => Promise<JoinRoomResponse> = () => Promise.resolve(joined(me)),
  preSeated: JoinRoomResponse | null = null,
) {
  const subjects = new Map<HubEventName, Subject<unknown>>(
    Object.values(HubEvent).map((n) => [n, new Subject<unknown>()]),
  );
  const hub = {
    on: (name: HubEventName) => subjects.get(name)!.asObservable(),
    connect: vi.fn().mockResolvedValue(undefined),
    joinRoom: vi.fn().mockResolvedValue(undefined),
    isInRoom: vi.fn(() => false),
    room: vi.fn((): string | null => null),
    disconnect: vi.fn().mockResolvedValue(undefined),
    leaveRoom: vi.fn().mockResolvedValue(undefined),
    setReady: vi.fn().mockResolvedValue(undefined),
    startGame: vi.fn().mockResolvedValue(undefined),
    setAudioMode: vi.fn().mockResolvedValue(undefined),
    setDeck: vi.fn().mockResolvedValue(undefined),
  };
  const rooms = { join: vi.fn(join), decks: vi.fn().mockResolvedValue(DECKS) };
  TestBed.configureTestingModule({
    imports: [Lobby],
    providers: [
      provideRouter([]),
      { provide: RoomsApi, useValue: rooms },
      { provide: SignalrService, useValue: hub },
    ],
  });
  const store = TestBed.inject(GameStore);
  if (preSeated) store.applyJoin(preSeated);
  const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
  const emit = <K extends HubEventName>(name: K, payload: HubEventMap[K]) =>
    subjects.get(name)!.next(payload);

  const fixture = TestBed.createComponent(Lobby);
  fixture.componentRef.setInput('roomCode', 'ABC123');
  await fixture.whenStable();
  const el = fixture.nativeElement as HTMLElement;
  const settle = () => fixture.whenStable();
  const names = () => [...el.querySelectorAll('[data-testid="player"]')].map((li) => li.textContent);
  return { fixture, el, hub, rooms, store, navigate, emit, settle, names };
}

describe('Lobby', () => {
  describe('copy invite', () => {
    afterEach(() => vi.unstubAllGlobals());

    const invite = (code: string) =>
      `Join my Hitster game! Code: ${code} — ${location.origin}/play?${JOIN_CODE_PARAM}=${code}`;

    it('copies an invite with the room code and a join link on this site, and announces success', async () => {
      const writeText = vi.fn().mockResolvedValue(undefined);
      vi.stubGlobal('navigator', { clipboard: { writeText } });
      const { fixture, el, settle } = await setup();
      fixture.componentRef.setInput('roomCode', 'NEW456');
      await settle();

      el.querySelector<HTMLButtonElement>('[data-testid="copy-invite"]')!.click();
      await settle();

      expect(writeText).toHaveBeenCalledWith(invite('NEW456'));
      expect(el.querySelector('.room [role="status"]')?.textContent).toContain('Invite copied to clipboard.');
    });

    it('shows a manual-copy fallback on rejection and allows retrying', async () => {
      const writeText = vi.fn().mockRejectedValueOnce(new Error('denied')).mockResolvedValue(undefined);
      vi.stubGlobal('navigator', { clipboard: { writeText } });
      const { el, settle } = await setup();
      const button = el.querySelector<HTMLButtonElement>('[data-testid="copy-invite"]')!;

      button.click();
      await settle();
      expect(el.querySelector('.room [role="status"]')?.textContent).toContain('copy it manually');
      expect(button.disabled).toBe(false);

      button.click();
      await settle();
      expect(el.querySelector('.room [role="status"]')?.textContent).toContain('Invite copied to clipboard.');
    });

    it('shows the manual-copy fallback when the clipboard API is unavailable', async () => {
      vi.stubGlobal('navigator', {});
      const { el, settle } = await setup();

      el.querySelector<HTMLButtonElement>('[data-testid="copy-invite"]')!.click();
      await settle();

      expect(el.querySelector('.room [role="status"]')?.textContent).toContain('copy it manually');
    });
  });

  it('offers the name editor only for my own seat', async () => {
    const { store, el, settle } = await setup();
    seat(store, [player('me', 0), player('ann', 1)], 'me');
    await settle();
    const rows = el.querySelectorAll('[data-testid="player"]');
    expect(rows[0].querySelector('input[data-testid="player-name"]')).not.toBeNull();
    expect(rows[1].querySelector('input[data-testid="player-name"]')).toBeNull();
  });

  it('offers no name editor to a logged-in user, whose name is their username', async () => {
    TestBed.overrideProvider(AuthService, { useValue: { isRegistered: signal(true) } });
    const { store, el, settle } = await setup();
    seat(store, [player('me', 0), player('ann', 1)], 'me');
    await settle();

    expect(el.querySelector('[data-testid="player-name"]')).toBeNull();
    expect(el.querySelectorAll('[data-testid="player"]')[0].textContent).toContain('(you)');
  });

  it('connects the hub and joins the room on init', async () => {
    const { hub } = await setup();
    expect(hub.connect).toHaveBeenCalled();
    expect(hub.joinRoom).toHaveBeenCalledWith('ABC123');
    expect(hub.connect.mock.invocationCallOrder[0]).toBeLessThan(hub.joinRoom.mock.invocationCallOrder[0]);
  });

  it('joins over REST for its seat id, roster and host before the hub when the store has none (a refresh)', async () => {
    const { rooms, hub, store, names } = await setup('ann', () =>
      Promise.resolve(
        joined('ann', {
          hostPlayerId: 'me',
          players: [player('me', 0, { isConnected: false }), player('ann', 1)],
        }),
      ),
    );

    expect(rooms.join).toHaveBeenCalledWith('ABC123');
    expect(rooms.join.mock.invocationCallOrder[0]).toBeLessThan(hub.connect.mock.invocationCallOrder[0]);
    expect(store.myPlayerId()).toBe('ann');
    expect(names()).toHaveLength(2);
    expect(store.host()).toBe('me');
    expect(store.amHost()).toBe(false);
  });

  it('does not join over REST again when the home screen already seated us', async () => {
    const { rooms, hub } = await setup('me', undefined, joined('me', { players: [player('me', 0)] }));
    expect(rooms.join).not.toHaveBeenCalled();
    expect(hub.joinRoom).toHaveBeenCalledWith('ABC123');
  });

  it('shows an error and does not join the hub when the room is gone', async () => {
    const { el, hub } = await setup('me', () => Promise.reject(new HttpErrorResponse({ status: 404 })));
    expect(el.querySelector('[role="alert"]')?.textContent).toContain('Room not found');
    expect(hub.joinRoom).not.toHaveBeenCalled();
  });

  it('shows the room code', async () => {
    const { el } = await setup();
    expect(el.textContent).toContain('ABC123');
  });

  it('renders the players and updates live when PlayerJoined arrives', async () => {
    const { store, emit, settle, names } = await setup();
    seat(store, [player('me', 0)], 'me');
    await settle();
    expect(names()).toHaveLength(1);

    emit('PlayerJoined', { playerId: 'ann', displayName: 'Ann', turnOrder: 1 });
    await settle();

    expect(names()).toHaveLength(2);
    expect(names()[1]).toContain('Ann');
  });

  it('the ready toggle calls SetReady over the hub and flips with the server state', async () => {
    const { store, hub, emit, el, settle } = await setup('ann');
    seat(store, [player('me', 0, { isReady: true }), player('ann', 1)], 'me', 'ann');
    await settle();
    const toggle = () => el.querySelector<HTMLButtonElement>('[data-testid="ready"]')!;

    toggle().click();
    expect(hub.setReady).toHaveBeenLastCalledWith(true);

    emit('PlayerReadyChanged', { playerId: 'ann', ready: true });
    await settle();
    toggle().click();
    expect(hub.setReady).toHaveBeenLastCalledWith(false);
  });

  it('gives the host no ready toggle: the server keeps the host ready from seating and ignores their SetReady (spec §7.1)', async () => {
    const { store, el, settle } = await setup();
    seat(store, [player('me', 0, { isReady: true }), player('ann', 1)], 'me');
    await settle();

    expect(el.querySelector('[data-testid="ready"]')).toBeNull();
  });

  describe('start game', () => {
    const start = (el: HTMLElement) => el.querySelector<HTMLButtonElement>('[data-testid="start"]');

    it('is hidden for a non-host', async () => {
      const { store, el, settle } = await setup('ann');
      seat(store, [player('me', 0, { isReady: true }), player('ann', 1, { isReady: true })], 'me', 'ann');
      await settle();
      expect(start(el)).toBeNull();
    });

    it('is visible for the host but disabled until a second player is ready (the host is ready from seating)', async () => {
      const { store, el, settle, emit } = await setup();
      seat(store, [player('me', 0, { isReady: true }), player('ann', 1)], 'me');
      await settle();
      expect(start(el)!.disabled).toBe(true);

      emit('PlayerReadyChanged', { playerId: 'ann', ready: true });
      await settle();
      expect(start(el)!.disabled).toBe(false);
    });

    it('stays disabled while any seat is not ready, as the server refuses the start (spec §7.1)', async () => {
      const { store, el, settle, emit } = await setup();
      seat(
        store,
        [player('me', 0, { isReady: true }), player('ann', 1, { isReady: true }), player('bob', 2)],
        'me',
      );
      await settle();
      expect(start(el)!.disabled).toBe(true);

      emit('PlayerReadyChanged', { playerId: 'bob', ready: true });
      await settle();
      expect(start(el)!.disabled).toBe(false);
    });

    it('stays disabled while any seat is offline', async () => {
      const { store, el, settle } = await setup();
      seat(
        store,
        [
          player('me', 0, { isReady: true }),
          player('ann', 1, { isReady: true }),
          player('bob', 2, { isReady: true, isConnected: false }),
        ],
        'me',
      );
      await settle();
      expect(start(el)!.disabled).toBe(true);
    });

    it("shows the server's refusal", async () => {
      const { store, el, hub, emit, settle } = await setup();
      seat(store, [player('me', 0, { isReady: true }), player('ann', 1, { isReady: true })], 'me');
      await settle();
      // The server's GameError reaches the caller before its invocation completes.
      hub.startGame.mockImplementation(async () =>
        emit('GameError', { code: 'PlayersNotReady', message: 'Every player must be connected and ready.' }),
      );

      start(el)!.click();
      await settle();

      expect(el.querySelector('[role="alert"]')?.textContent).toContain('Every player must be connected and ready.');
      expect(store.lastError()).toBeNull();
    });

    it('calls StartGame on the hub', async () => {
      const { store, el, hub, settle } = await setup();
      seat(store, [player('me', 0, { isReady: true }), player('ann', 1, { isReady: true })], 'me');
      await settle();

      start(el)!.click();

      expect(hub.startGame).toHaveBeenCalled();
    });
  });

  it('shows "you left the room" with a way home when the seat is gone and joining again fails', async () => {
    const { el, hub, rooms, store, navigate, emit, settle } = await setup();
    hub.room.mockReturnValue('ABC123');
    rooms.join.mockRejectedValue(new HttpErrorResponse({ status: 404 }));

    emit('GameError', { code: 'NoSuchSeat', message: 'Join the room before connecting to it.' });
    await new Promise((resolve) => setTimeout(resolve));
    await settle();

    expect(el.querySelector('[data-testid="seat-lost"]')?.textContent).toContain('disconnected');
    expect(el.querySelector('[data-testid="start"]')).toBeNull();
    expect(el.querySelector('[data-testid="player"]')).toBeNull();
    el.querySelector<HTMLButtonElement>('[data-testid="home"]')!.click();
    await settle();
    expect(store.myPlayerId()).toBeNull();
    expect(navigate).toHaveBeenCalledWith(['/']);
  });

  it('navigates to /game/:roomCode when GameStarted arrives', async () => {
    const { emit, navigate, settle } = await setup();
    emit('GameStarted', {
      players: [player('me', 0), player('ann', 1)],
      turnOrder: ['me', 'ann'],
      hostPlayerId: 'me',
      startingCards: [],
    });
    await settle();
    expect(navigate).toHaveBeenCalledWith(['/game', 'ABC123']);
  });

  it('asks for no separate sound tap: readying up or starting is the gesture', async () => {
    const { el } = await setup();
    expect(el.querySelector('[data-testid="enable-sound"]')).toBeNull();
  });

  describe('audio mode', () => {
    const option = (el: HTMLElement, mode: string) =>
      el.querySelector<HTMLButtonElement>(`[data-testid="audio-mode-${mode}"]`);

    it('lets the host pick it, and shows what the server holds', async () => {
      const { store, el, hub, emit, settle } = await setup();
      seat(store, [player('me', 0, { isReady: true })], 'me');
      await settle();
      expect(option(el, 'AllDevices')!.getAttribute('aria-pressed')).toBe('true');
      expect(option(el, 'ActivePlayerOnly')!.getAttribute('aria-pressed')).toBe('false');

      option(el, 'ActivePlayerOnly')!.click();
      expect(hub.setAudioMode).toHaveBeenCalledWith('ActivePlayerOnly');
      await settle();
      // Nothing changes until the server says so.
      expect(option(el, 'AllDevices')!.getAttribute('aria-pressed')).toBe('true');

      emit('AudioModeChanged', { mode: 'ActivePlayerOnly' });
      await settle();
      expect(option(el, 'ActivePlayerOnly')!.getAttribute('aria-pressed')).toBe('true');
    });

    it('shows a guest the current mode without letting them change it', async () => {
      const { store, el, emit, settle } = await setup('ann');
      seat(store, [player('me', 0, { isReady: true }), player('ann', 1)], 'me', 'ann');
      await settle();
      const shown = () => el.querySelector('[data-testid="audio-mode"]')!.textContent;
      expect(option(el, 'AllDevices')).toBeNull();
      expect(shown()).toContain('every device');

      emit('AudioModeChanged', { mode: 'ActivePlayerOnly' });
      await settle();
      expect(shown()).toContain("only the device of the player whose turn it is");
    });
  });

  describe('deck', () => {
    const picker = (el: HTMLElement) => el.querySelector<HTMLSelectElement>('select[data-testid="deck"]');

    it('lets the host pick it from the decks on offer, and shows what the server holds', async () => {
      const { store, el, hub, emit, settle } = await setup();
      seat(store, [player('me', 0, { isReady: true })], 'me');
      await settle();
      expect([...picker(el)!.options].map((o) => o.textContent?.trim())).toEqual([
        'Hitster España (ES)',
        'Hitster English (EN)',
      ]);
      expect(picker(el)!.value).toBe('deck-en');

      picker(el)!.value = 'deck-es';
      picker(el)!.dispatchEvent(new Event('change'));
      expect(hub.setDeck).toHaveBeenCalledWith('deck-es');
      await settle();
      // Nothing changes until the server says so.
      expect(picker(el)!.value).toBe('deck-en');

      emit('DeckChanged', { deckId: 'deck-es' });
      await settle();
      expect(picker(el)!.value).toBe('deck-es');
    });

    it('shows a guest the current deck without letting them change it', async () => {
      const { store, el, emit, settle } = await setup('ann');
      seat(store, [player('me', 0, { isReady: true }), player('ann', 1)], 'me', 'ann');
      await settle();
      const shown = () => el.querySelector('[data-testid="deck"]')!.textContent;
      expect(picker(el)).toBeNull();
      expect(shown()).toContain('Hitster English');

      emit('DeckChanged', { deckId: 'deck-es' });
      await settle();
      expect(shown()).toContain('Hitster España');
    });

    it('says so when the decks cannot be loaded', async () => {
      TestBed.overrideProvider(RoomsApi, {
        useValue: {
          join: vi.fn().mockResolvedValue(joined('me')),
          decks: vi.fn().mockRejectedValue(new HttpErrorResponse({ status: 0 })),
        },
      });
      const { el } = await setup();
      expect(el.querySelector('[role="alert"]')?.textContent).toContain('Could not load the decks');
    });
  });

  it('leaving from the header menu tells the hub, drops the connection, clears the store and goes home', async () => {
    const { el, hub, store, navigate, settle } = await setup();
    seat(store, [player('me', 0)], 'me');
    await settle();

    el.querySelector<HTMLButtonElement>('[data-testid="menu-toggle"]')!.click();
    await settle();
    el.querySelector<HTMLButtonElement>('[data-testid="leave"]')!.click();
    await settle();

    expect(hub.leaveRoom).toHaveBeenCalled();
    expect(hub.disconnect).toHaveBeenCalled();
    expect(store.players()).toEqual([]);
    expect(navigate).toHaveBeenCalledWith(['/']);
  });

  it('shows an error when the hub cannot be reached', async () => {
    TestBed.resetTestingModule();
    const hub = {
      on: () => new Subject(),
      connect: vi.fn().mockRejectedValue(new Error('down')),
      joinRoom: vi.fn(),
      isInRoom: () => false,
    };
    TestBed.configureTestingModule({
      imports: [Lobby],
      providers: [
        provideRouter([]),
        {
          provide: RoomsApi,
          useValue: { join: vi.fn().mockResolvedValue(joined('me')), decks: vi.fn().mockResolvedValue(DECKS) },
        },
        { provide: SignalrService, useValue: hub },
      ],
    });
    const fixture = TestBed.createComponent(Lobby);
    fixture.componentRef.setInput('roomCode', 'ABC123');
    // The failure lands a few promise turns after the first render.
    await new Promise((resolve) => setTimeout(resolve));
    await fixture.whenStable();

    expect(fixture.nativeElement.querySelector('[role="alert"]')?.textContent).toContain('connect');
    expect(hub.joinRoom).not.toHaveBeenCalled();
  });
});
