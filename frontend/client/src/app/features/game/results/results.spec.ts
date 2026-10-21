import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { Subject } from 'rxjs';
import { Results } from './results';
import { GameStore } from '../../../state/game.store';
import { SignalrService } from '../../../core/realtime/signalr.service';
import { HubEvent, HubEventMap, HubEventName } from '../../../core/api/contract';

async function setup() {
  const subjects = new Map<HubEventName, Subject<unknown>>(
    Object.values(HubEvent).map((n) => [n, new Subject<unknown>()]),
  );
  const hub = {
    on: (name: HubEventName) => subjects.get(name)!.asObservable(),
    disconnect: vi.fn().mockResolvedValue(undefined),
  };
  TestBed.configureTestingModule({
    imports: [Results],
    providers: [
      provideRouter([]),
      { provide: SignalrService, useValue: hub },
    ],
  });
  const store = TestBed.inject(GameStore);
  store.applyJoin({ sessionId: 's', playerId: 'me', hostPlayerId: 'me', players: [] });
  const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
  const emit = <K extends HubEventName>(name: K, payload: HubEventMap[K]) => subjects.get(name)!.next(payload);
  emit('GameStarted', {
    players: [
      { playerId: 'me', displayName: 'Me', turnOrder: 0, isConnected: true, isReady: true },
      { playerId: 'ann', displayName: 'Ann', turnOrder: 1, isConnected: true, isReady: true },
    ],
    turnOrder: ['me', 'ann'],
    hostPlayerId: 'me',
    startingCards: [],
  });
  const fixture = TestBed.createComponent(Results);
  await fixture.whenStable();
  return { fixture, el: fixture.nativeElement as HTMLElement, hub, store, navigate, emit };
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
    expect(store.players()).toEqual([]);
    expect(navigate).toHaveBeenCalledWith(['/']);
  });
});
