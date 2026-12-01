import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { Subject } from 'rxjs';
import { Results } from './results';
import { GameStore } from '../../../state/game.store';
import { SignalrService } from '../../../core/realtime/signalr.service';
import { RoomsApi } from '../../../core/api/rooms.api';
import { HubEvent, HubEventMap, HubEventName, RoomStatus } from '../../../core/api/contract';
import { ToastService } from '../../../shared/ui/toast/toast.service';

const ME = { playerId: 'me', displayName: 'Me', turnOrder: 0, isConnected: true, isReady: true };

interface SetupOptions {
  amHost?: boolean;
  /** The results page itself was refreshed: the store is empty and nothing is connected. */
  refreshed?: boolean;
  status?: RoomStatus;
  /** `GET /api/rooms/:code` fails: the room is gone or the server is unreachable. */
  roomGone?: boolean;
  /** The other seat is the Bot. */
  solo?: boolean;
}

async function setup({
  amHost = true,
  refreshed = false,
  status = 'Finished',
  roomGone = false,
  solo = false,
}: SetupOptions = {}) {
  const subjects = new Map<HubEventName, Subject<unknown>>(
    Object.values(HubEvent).map((n) => [n, new Subject<unknown>()]),
  );
  const hub = {
    on: (name: HubEventName) => subjects.get(name)!.asObservable(),
    reconnected: new Subject<void>(),
    connect: vi.fn().mockResolvedValue(undefined),
    joinRoom: vi.fn().mockResolvedValue(undefined),
    isInRoom: vi.fn(() => false),
    room: vi.fn(() => null),
    disconnect: vi.fn().mockResolvedValue(undefined),
    returnToLobby: vi.fn().mockResolvedValue(undefined),
    leaveRoom: vi.fn().mockResolvedValue(undefined),
  };
  const rooms = {
    lobby: roomGone ? vi.fn().mockRejectedValue(new Error('404')) : vi.fn().mockResolvedValue({ status }),
    join: vi.fn().mockResolvedValue({
      sessionId: 's',
      playerId: 'me',
      hostPlayerId: amHost ? 'me' : 'ann',
      players: [ME],
      audioMode: 'AllDevices',
      turnDurationSeconds: 45,
      targetCards: 10,
      deckId: 'deck-en',
    }),
  };
  const toasts = { show: vi.fn() };
  TestBed.configureTestingModule({
    imports: [Results],
    providers: [
      provideRouter([]),
      { provide: SignalrService, useValue: hub },
      { provide: RoomsApi, useValue: rooms },
      { provide: ToastService, useValue: toasts },
    ],
  });
  const store = TestBed.inject(GameStore);
  const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
  const emit = <K extends HubEventName>(name: K, payload: HubEventMap[K]) => subjects.get(name)!.next(payload);
  const render = async () => {
    const fixture = TestBed.createComponent(Results);
    fixture.componentRef.setInput('roomCode', 'ABC234');
    await fixture.whenStable();
    return fixture;
  };
  const rendered = async () => {
    const fixture = await render();
    return { fixture, el: fixture.nativeElement as HTMLElement, hub, rooms, toasts, store, navigate, emit };
  };
  if (refreshed) return rendered();

  store.applyJoin({
    sessionId: 's',
    playerId: 'me',
    hostPlayerId: 'me',
    players: [],
    audioMode: 'AllDevices',
    turnDurationSeconds: 45,
    targetCards: 10,
    deckId: 'deck-en',
  });
  emit('GameStarted', {
    players: [
      ME,
      { playerId: 'ann', displayName: 'Ann', turnOrder: 1, isConnected: true, isReady: true, isBot: solo },
    ],
    turnOrder: ['me', 'ann'],
    hostPlayerId: amHost ? 'me' : 'ann',
    startingCards: [],
  });
  return rendered();
}

describe('Results', () => {
  it('lists the final standings with the winner first and named', async () => {
    const { fixture, el, emit } = await setup();
    emit('GameEnded', {
      winnerId: 'ann',
      finalStandings: [
        { playerId: 'me', cards: 6, finalRank: 2 },
        { playerId: 'ann', cards: 10, finalRank: 1 },
      ],
    });
    await fixture.whenStable();

    const rows = [...el.querySelectorAll('[data-testid="standing"]')].map((r) => r.textContent);
    expect(rows[0]).toContain('Ann');
    expect(rows[0]).toContain('10');
    expect(rows[0]).toContain('1.');
    expect(rows[1]).toContain('Me');
    expect(rows[1]).toContain('2.');
    expect(el.querySelector('[data-testid="winner"]')?.textContent).toContain('Ann');
  });

  it("shows the server's rank, so a tie for the lead stays a tie", async () => {
    const { fixture, el, emit } = await setup();
    // Deck ran dry with a tie for the lead: no winner, both rank 1 (competition ranking).
    emit('GameEnded', {
      winnerId: null,
      finalStandings: [
        { playerId: 'ann', cards: 4, finalRank: 1 },
        { playerId: 'me', cards: 4, finalRank: 1 },
      ],
    });
    await fixture.whenStable();

    const rows = [...el.querySelectorAll('[data-testid="standing"]')].map((r) => r.textContent);
    expect(rows).toHaveLength(2);
    expect(rows[0]).toContain('1.');
    expect(rows[1]).toContain('1.');
    expect(el.querySelector('[data-testid="winner"]')).toBeNull();
    expect(el.textContent).toContain('without a winner');
  });

  it('marks the winner\'s standing with the word "winner", not colour alone', async () => {
    const { fixture, el, emit } = await setup();
    emit('GameEnded', {
      winnerId: 'ann',
      finalStandings: [
        { playerId: 'ann', cards: 10, finalRank: 1 },
        { playerId: 'me', cards: 6, finalRank: 2 },
      ],
    });
    await fixture.whenStable();

    const rows = [...el.querySelectorAll('[data-testid="standing"]')];
    expect(rows[0].textContent?.toLowerCase()).toContain('winner');
    expect(rows[0].querySelector('app-icon')).not.toBeNull();
    expect(rows[1].textContent?.toLowerCase()).not.toContain('winner');
  });

  it('marks no standing as the winner in a tie', async () => {
    const { fixture, el, emit } = await setup();
    emit('GameEnded', {
      winnerId: null,
      finalStandings: [
        { playerId: 'ann', cards: 4, finalRank: 1 },
        { playerId: 'me', cards: 4, finalRank: 1 },
      ],
    });
    await fixture.whenStable();

    const rows = [...el.querySelectorAll('[data-testid="standing"]')];
    expect(rows.some((r) => r.textContent?.toLowerCase().includes('winner'))).toBe(false);
  });

  // The server abandons a session when too few seats stay connected (spec §7.6): GameEnded with no winner
  // and no standings, so this is neither a win nor a tie.
  it('says an abandoned game was abandoned, not that it ended in a tie', async () => {
    const { fixture, el, emit } = await setup();
    emit('GameEnded', { winnerId: null, finalStandings: [] });
    await fixture.whenStable();

    expect(el.querySelector('[data-testid="winner"]')).toBeNull();
    expect(el.querySelector('[data-testid="abandoned"]')?.textContent).toContain('abandoned');
    expect(el.textContent).not.toContain('without a winner');
    expect(el.querySelectorAll('[data-testid="standing"]')).toHaveLength(0);
  });

  it('does not call a tie or a win abandoned', async () => {
    const { fixture, el, emit } = await setup();
    emit('GameEnded', { winnerId: 'ann', finalStandings: [{ playerId: 'ann', cards: 10, finalRank: 1 }] });
    await fixture.whenStable();
    expect(el.querySelector('[data-testid="abandoned"]')).toBeNull();
  });

  it('with no result at all (a late rejoin of a finished game) says the standings are not available', async () => {
    const { fixture, el, store } = await setup();
    store.markEnded('Finished');
    await fixture.whenStable();
    expect(el.querySelector('[data-testid="abandoned"]')).toBeNull();
    expect(el.textContent).toContain('over');
    expect(el.textContent).toContain('not available');
  });

  it('shows an abandoned game that was found out on a late rejoin', async () => {
    const { fixture, el, store } = await setup();
    store.markEnded('Abandoned');
    await fixture.whenStable();
    expect(el.querySelector('[data-testid="abandoned"]')).not.toBeNull();
  });

  it('"Back to home" disconnects, clears the store and navigates home', async () => {
    const { fixture, el, hub, store, navigate } = await setup();
    el.querySelector<HTMLButtonElement>('[data-testid="home"]')!.click();
    await fixture.whenStable();

    expect(hub.disconnect).toHaveBeenCalled();
    expect(hub.leaveRoom).not.toHaveBeenCalled();
    expect(store.players()).toEqual([]);
    expect(navigate).toHaveBeenCalledWith(['/']);
  });

  it('"Back to home" from a Solo game leaves the room first, so the server removes it at once', async () => {
    const { fixture, el, hub, navigate } = await setup({ solo: true });
    el.querySelector<HTMLButtonElement>('[data-testid="home"]')!.click();
    await fixture.whenStable();

    expect(hub.leaveRoom).toHaveBeenCalledOnce();
    expect(hub.leaveRoom.mock.invocationCallOrder[0]).toBeLessThan(hub.disconnect.mock.invocationCallOrder[0]);
    expect(navigate).toHaveBeenCalledWith(['/']);
  });

  describe('back to the lobby', () => {
    it('the host asks the server to take everyone back to the lobby', async () => {
      const { fixture, el, hub } = await setup();
      el.querySelector<HTMLButtonElement>('[data-testid="back-to-lobby"]')!.click();
      await fixture.whenStable();

      expect(hub.returnToLobby).toHaveBeenCalled();
    });

    it('everyone else waits for the host instead of getting the button', async () => {
      const { el } = await setup({ amHost: false });

      expect(el.querySelector('[data-testid="back-to-lobby"]')).toBeNull();
      expect(el.querySelector('[data-testid="waiting-for-host"]')?.textContent).toContain('host');
    });

    it('a player who becomes host on the results gets the button', async () => {
      const { fixture, el, emit } = await setup({ amHost: false });
      emit('HostChanged', { playerId: 'me' });
      await fixture.whenStable();

      expect(el.querySelector('[data-testid="back-to-lobby"]')).not.toBeNull();
    });

    it('every player goes to the same room\'s lobby once the server says the room is back there', async () => {
      const { fixture, emit, navigate } = await setup({ amHost: false });
      emit('ReturnedToLobby', {});
      await fixture.whenStable();

      expect(navigate).toHaveBeenCalledWith(['/lobby', 'ABC234']);
    });

    it("shows the server's refusal", async () => {
      const { fixture, el, emit } = await setup();
      emit('GameError', { code: 'ReturnToLobbyFailed', message: 'The room could not return to the lobby.' });
      await fixture.whenStable();

      expect(el.querySelector('[role="alert"]')?.textContent).toContain('Could not return to the lobby. Try again.');
    });

    it('says so when the server cannot be reached', async () => {
      const { fixture, el, hub } = await setup();
      hub.returnToLobby.mockRejectedValue(new Error('offline'));
      el.querySelector<HTMLButtonElement>('[data-testid="back-to-lobby"]')!.click();
      await fixture.whenStable();

      expect(el.querySelector('[role="alert"]')?.textContent).toContain('Could not reach');
    });
  });

  describe('after the results page itself is refreshed', () => {
    it('takes its seat again over REST and the hub', async () => {
      const { hub, rooms } = await setup({ refreshed: true });

      expect(rooms.join).toHaveBeenCalledWith('ABC234');
      expect(hub.connect).toHaveBeenCalled();
      expect(hub.joinRoom).toHaveBeenCalledWith('ABC234');
    });

    it('gives the host the "Back to lobby" button again', async () => {
      const { fixture, el } = await setup({ refreshed: true });
      await fixture.whenStable();

      expect(el.querySelector('[data-testid="back-to-lobby"]')).not.toBeNull();
    });

    it('follows the room back to the lobby', async () => {
      const { fixture, emit, navigate } = await setup({ refreshed: true, amHost: false });
      emit('ReturnedToLobby', {});
      await fixture.whenStable();

      expect(navigate).toHaveBeenCalledWith(['/lobby', 'ABC234']);
    });

    it('says the standings are not available, even after the rejoin sends a game snapshot', async () => {
      const { fixture, el, emit, store } = await setup({ refreshed: true });
      emit('GameState', {
        players: [ME],
        turnOrder: ['me'],
        hostPlayerId: 'me',
        currentRound: null,
        tokens: { me: 2 },
        timelines: [{ playerId: 'me', cards: [] }],
        audioMode: 'AllDevices',
        turnDurationSeconds: 45,
        targetCards: 10,
        deckId: 'deck-en',
        serverNowUtc: new Date().toISOString(),
      });
      await fixture.whenStable();

      expect(store.phase()).toBe('ended');
      expect(el.textContent).toContain('not available');
    });

    it('shows an abandoned game as abandoned', async () => {
      const { el } = await setup({ refreshed: true, status: 'Abandoned' });

      expect(el.querySelector('[data-testid="abandoned"]')).not.toBeNull();
    });

    it('goes straight to the lobby when the room is already back there, without joining here', async () => {
      const { rooms, hub, navigate } = await setup({ refreshed: true, status: 'Lobby' });

      expect(navigate).toHaveBeenCalledWith(['/lobby', 'ABC234']);
      expect(rooms.join).not.toHaveBeenCalled();
      expect(hub.joinRoom).not.toHaveBeenCalled();
    });

    it('says so when the room cannot be reached', async () => {
      const { rooms, toasts } = await setup({ refreshed: true, roomGone: true });

      expect(rooms.join).not.toHaveBeenCalled();
      expect(toasts.show).toHaveBeenCalledWith(expect.stringContaining('Could not'), { kind: 'error' });
    });

    it('does not join again when the store still holds the seat (the game board handed over)', async () => {
      const { rooms, hub } = await setup();

      expect(rooms.lobby).not.toHaveBeenCalled();
      expect(rooms.join).not.toHaveBeenCalled();
      expect(hub.joinRoom).not.toHaveBeenCalled();
    });
  });
});
