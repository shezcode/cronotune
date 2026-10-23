import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Subject } from 'rxjs';
import { LobbyHeader } from './lobby-header';
import { GameStore } from '../../state/game.store';
import { SignalrService } from '../../core/realtime/signalr.service';
import { HubEvent, HubEventName, PlayerDto } from '../../core/api/contract';

const player = (
  playerId: string,
  turnOrder: number,
  isReady: boolean,
  isConnected = true,
): PlayerDto => ({ playerId, displayName: playerId, turnOrder, isConnected, isReady });

async function setup(players: PlayerDto[]) {
  const subjects = new Map<HubEventName, Subject<unknown>>(
    Object.values(HubEvent).map((n) => [n, new Subject<unknown>()]),
  );
  TestBed.configureTestingModule({
    imports: [LobbyHeader],
    providers: [
      provideRouter([]),
      {
        provide: SignalrService,
        useValue: { on: (n: HubEventName) => subjects.get(n)!.asObservable() },
      },
    ],
  });
  TestBed.inject(GameStore).applyJoin({
    sessionId: 's',
    playerId: 'me',
    hostPlayerId: 'me',
    players,
    audioMode: 'AllDevices',
    turnDurationSeconds: 45,
    targetCards: 10,
    deckId: 'deck-en',
  });
  const fixture = TestBed.createComponent(LobbyHeader);
  fixture.componentRef.setInput('roomCode', 'KX7Q');
  const left = vi.fn();
  fixture.componentInstance.leave.subscribe(left);
  await fixture.whenStable();
  const el = fixture.nativeElement as HTMLElement;
  const toggle = el.querySelector<HTMLButtonElement>('[data-testid="menu-toggle"]')!;
  const menu = () => el.querySelector<HTMLElement>('#lobby-menu');
  return { fixture, el, toggle, menu, left };
}

describe('LobbyHeader', () => {
  const roster = [player('me', 0, true), player('ann', 1, true), player('bob', 2, false)];

  it('shows the room code and how many seats are ready, with one meter segment per seat', async () => {
    const { el } = await setup(roster);
    const status = el.querySelector('[role="status"]')!;
    expect(status.querySelector('.visually-hidden')!.textContent).toBe(
      'Room KX7Q. 2 of 3 players ready.',
    );
    expect(status.textContent).toContain('KX7Q');
    expect(status.textContent).toContain('2/3');
    expect(el.querySelectorAll('.meter .on').length).toBe(2);
    expect(el.querySelectorAll('.meter span').length).toBe(3);
  });

  it('counts a disconnected seat as not ready, as the server does for starting', async () => {
    const { el } = await setup([player('me', 0, true), player('ann', 1, true, false)]);
    expect(el.querySelector('[role="status"]')!.textContent).toContain('1/2');
  });

  it('opens and closes the menu from its toggle', async () => {
    const { fixture, toggle, menu } = await setup(roster);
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
    const { fixture, toggle, menu } = await setup(roster);
    toggle.click();
    await fixture.whenStable();
    menu()!.querySelector('a')!.focus();

    menu()!.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    await fixture.whenStable();
    expect(menu()).toBeNull();
    expect(document.activeElement).toBe(toggle);
  });

  it('closes the menu on a click elsewhere on the page', async () => {
    const { fixture, toggle, menu } = await setup(roster);
    toggle.click();
    await fixture.whenStable();

    document.body.click();
    await fixture.whenStable();
    expect(menu()).toBeNull();
  });

  it('closes the menu when focus tabs out of it', async () => {
    const { fixture, toggle, menu } = await setup(roster);
    toggle.click();
    await fixture.whenStable();

    menu()!.dispatchEvent(
      new FocusEvent('focusout', { bubbles: true, relatedTarget: document.body }),
    );
    await fixture.whenStable();
    expect(menu()).toBeNull();
  });

  it('keeps the menu open on a focusout with no new target, so a Safari click on an item still lands', async () => {
    const { fixture, toggle, menu } = await setup(roster);
    toggle.click();
    await fixture.whenStable();

    menu()!.dispatchEvent(new FocusEvent('focusout', { bubbles: true, relatedTarget: null }));
    await fixture.whenStable();
    expect(menu()).not.toBeNull();
  });

  it('opens the rules in a new tab from the menu, keeping the lobby', async () => {
    const { fixture, toggle, menu } = await setup(roster);
    toggle.click();
    await fixture.whenStable();
    const link = menu()!.querySelector('a')!;
    expect(link.getAttribute('href')).toBe('/rules');
    expect(link.getAttribute('target')).toBe('_blank');
  });

  it('asks to leave the room from the menu', async () => {
    const { fixture, el, toggle, left } = await setup(roster);
    toggle.click();
    await fixture.whenStable();
    el.querySelector<HTMLButtonElement>('[data-testid="leave"]')!.click();
    expect(left).toHaveBeenCalledOnce();
  });
});
