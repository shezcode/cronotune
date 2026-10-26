import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Subject } from 'rxjs';
import { GameHeader } from './game-header';
import { GameStore } from '../../../state/game.store';
import { SignalrService } from '../../../core/realtime/signalr.service';
import { HubEvent, HubEventName, PlayerDto } from '../../../core/api/contract';

const player = (playerId: string, displayName: string, turnOrder: number): PlayerDto => ({
  playerId,
  displayName,
  turnOrder,
  isConnected: true,
  isReady: true,
});

async function setup() {
  vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue();
  vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(() => {});
  const subjects = new Map<HubEventName, Subject<unknown>>(
    Object.values(HubEvent).map((n) => [n, new Subject<unknown>()]),
  );
  TestBed.configureTestingModule({
    imports: [GameHeader],
    providers: [
      provideRouter([]),
      {
        provide: SignalrService,
        useValue: { on: (n: HubEventName) => subjects.get(n)!.asObservable() },
      },
    ],
  });
  const store = TestBed.inject(GameStore);
  store.applyJoin({
    sessionId: 's',
    playerId: 'me',
    hostPlayerId: 'me',
    players: [player('me', 'Zoe', 0), player('maya', 'Maya', 1)],
    audioMode: 'AllDevices',
    turnDurationSeconds: 45,
    targetCards: 10,
    deckId: 'deck-en',
  });
  const fixture = TestBed.createComponent(GameHeader);
  const left = vi.fn();
  fixture.componentInstance.leave.subscribe(left);
  await fixture.whenStable();
  const el = fixture.nativeElement as HTMLElement;
  const emit = async (name: HubEventName, payload: unknown) => {
    subjects.get(name)!.next(payload);
    await fixture.whenStable();
  };
  const startTurn = (activePlayerId: string) =>
    emit('TurnStarted', {
      roundId: 'r1',
      activePlayerId,
      roundNumber: 1,
      deadlineUtc: '2099-01-01T00:00:45Z',
    });
  const toggle = el.querySelector<HTMLButtonElement>('[data-testid="menu-toggle"]')!;
  const menu = () => el.querySelector<HTMLElement>('#game-menu');
  const status = () => el.querySelector('[role="status"]')!;
  return { fixture, el, toggle, menu, status, emit, startTurn, left };
}

describe('GameHeader', () => {
  it('names whose turn it is, without the room code', async () => {
    const { status, startTurn } = await setup();
    await startTurn('maya');

    expect(status().querySelector('.visually-hidden')!.textContent).toBe("Maya's turn.");
    expect(status().querySelector('[data-testid="header-room-code"]')).toBeNull();
    expect(status().querySelector('[data-testid="turn-name"]')!.textContent).toBe('Maya');
    expect(status().querySelector('.avatar')!.textContent!.trim()).toBe('M');
    expect(status().querySelector('.avatar')!.classList).not.toContain('mine');
  });

  it('says "Your turn" and marks the avatar when it is my turn', async () => {
    const { status, startTurn } = await setup();
    await startTurn('me');

    expect(status().querySelector('.visually-hidden')!.textContent).toBe('Your turn.');
    expect(status().querySelector('[data-testid="turn-name"]')!.textContent).toBe('Your turn');
    expect(status().querySelector('.avatar')!.classList).toContain('mine');
  });

  it('keeps saying "Your turn" once my placement is locked and the reveal is up', async () => {
    const { status, startTurn, emit } = await setup();
    await startTurn('me');

    await emit('PlacementLocked', { playerId: 'me', lowerBoundYear: 1990, upperBoundYear: null });
    expect(status().querySelector('[data-testid="turn-name"]')!.textContent).toBe('Your turn');
    expect(status().querySelector('.avatar')!.classList).toContain('mine');

    await emit('RoundResolved', {
      roundId: 'r1',
      track: { title: 'Billie Jean', artist: 'Michael Jackson', releaseYear: 1983 },
      outcome: 'Correct',
      awardedToPlayerId: 'me',
      tokenAwarded: false,
    });
    expect(status().querySelector('.visually-hidden')!.textContent).toBe('Your turn.');
  });

  it('shows no turn owner between turns', async () => {
    const { status } = await setup();

    expect(status().querySelector('.avatar')).toBeNull();
    expect(status().querySelector('[data-testid="turn-name"]')!.textContent).toBe('–');
    expect(status().querySelector('.visually-hidden')!.textContent).toBe('');
  });

  it('opens and closes the menu from its toggle', async () => {
    const { fixture, toggle, menu } = await setup();
    expect(menu()).toBeNull();
    expect(toggle.getAttribute('aria-expanded')).toBe('false');

    toggle.click();
    await fixture.whenStable();
    expect(menu()).not.toBeNull();
    expect(toggle.getAttribute('aria-expanded')).toBe('true');

    toggle.click();
    await fixture.whenStable();
    expect(menu()).toBeNull();
  });

  it('closes the menu on Escape and returns focus to the toggle', async () => {
    const { fixture, toggle, menu } = await setup();
    toggle.click();
    await fixture.whenStable();
    menu()!.querySelector('a')!.focus();

    menu()!.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    await fixture.whenStable();
    expect(menu()).toBeNull();
    expect(document.activeElement).toBe(toggle);
  });

  it('closes the menu on a click elsewhere on the page', async () => {
    const { fixture, toggle, menu } = await setup();
    toggle.click();
    await fixture.whenStable();

    document.body.click();
    await fixture.whenStable();
    expect(menu()).toBeNull();
  });

  it('closes the menu when focus tabs out of it, but not on a focusout with no new target', async () => {
    const { fixture, toggle, menu } = await setup();
    toggle.click();
    await fixture.whenStable();

    menu()!.dispatchEvent(new FocusEvent('focusout', { bubbles: true, relatedTarget: null }));
    await fixture.whenStable();
    expect(menu()).not.toBeNull();

    menu()!.dispatchEvent(
      new FocusEvent('focusout', { bubbles: true, relatedTarget: document.body }),
    );
    await fixture.whenStable();
    expect(menu()).toBeNull();
  });

  it('opens the rules in a new tab from the menu, keeping the game', async () => {
    const { fixture, toggle, menu } = await setup();
    toggle.click();
    await fixture.whenStable();
    const link = menu()!.querySelector('a')!;
    expect(link.getAttribute('href')).toBe('/rules');
    expect(link.getAttribute('target')).toBe('_blank');
  });

  it('asks to leave the game from the menu', async () => {
    const { fixture, el, toggle, left } = await setup();
    toggle.click();
    await fixture.whenStable();
    el.querySelector<HTMLButtonElement>('[data-testid="leave"]')!.click();
    expect(left).toHaveBeenCalledOnce();
  });
});
