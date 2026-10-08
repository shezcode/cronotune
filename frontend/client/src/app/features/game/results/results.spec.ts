import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { Subject } from 'rxjs';
import { Results } from './results';
import { GameStore } from '../../../state/game.store';
import { SignalrService } from '../../../core/realtime/signalr.service';
import { AuthService } from '../../../core/auth/auth.service';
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
      { provide: AuthService, useValue: { currentPlayerId: signal('me') } },
    ],
  });
  const store = TestBed.inject(GameStore);
  const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
  const emit = <K extends HubEventName>(name: K, payload: HubEventMap[K]) => subjects.get(name)!.next(payload);
  emit('GameStarted', {
    players: [
      { playerId: 'me', displayName: 'Me', turnOrder: 0, isConnected: true, isReady: true },
      { playerId: 'ann', displayName: 'Ann', turnOrder: 1, isConnected: true, isReady: true },
    ],
    turnOrder: ['me', 'ann'],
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
        { playerId: 'me', cardCount: 6 },
        { playerId: 'ann', cardCount: 10 },
      ],
    });
    await fixture.whenStable();

    const rows = [...el.querySelectorAll('[data-testid="standing"]')].map((r) => r.textContent);
    expect(rows[0]).toContain('Ann');
    expect(rows[0]).toContain('10');
    expect(rows[1]).toContain('Me');
    expect(el.querySelector('[data-testid="winner"]')?.textContent).toContain('Ann');
  });

  it('handles an abandoned game (no winner)', async () => {
    const { fixture, el, emit } = await setup();
    emit('GameEnded', { winnerId: null, finalStandings: [] });
    await fixture.whenStable();
    expect(el.querySelector('[data-testid="winner"]')).toBeNull();
    expect(el.textContent).toContain('ended');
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
