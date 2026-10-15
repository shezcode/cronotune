import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { HttpErrorResponse } from '@angular/common/http';
import { Home } from './home';
import { AuthService } from '../../core/auth/auth.service';
import { RoomsApi } from '../../core/api/rooms.api';
import { GameStore } from '../../state/game.store';
import { DeckDto, JoinRoomResponse } from '../../core/api/contract';

const DECKS: DeckDto[] = [
  { id: 'deck-es', name: 'España', region: 'ES', trackCount: 10 },
  { id: 'deck-en', name: 'English', region: 'EN', trackCount: 10 },
  { id: 'deck-en2', name: 'English 2', region: 'EN', trackCount: 10 },
];

const JOINED: JoinRoomResponse = {
  sessionId: 's',
  playerId: 'p1',
  hostPlayerId: 'p1',
  players: [{ playerId: 'p1', displayName: 'Me', turnOrder: 0, isConnected: true, isReady: false }],
};

async function setup(overrides: Partial<Record<keyof RoomsApi, unknown>> = {}) {
  const auth = { ensureSession: vi.fn().mockResolvedValue(undefined) };
  const api = {
    decks: vi.fn().mockResolvedValue(DECKS),
    createRoom: vi.fn().mockResolvedValue({ roomCode: 'ABC123', sessionId: 's' }),
    join: vi.fn().mockResolvedValue(JOINED),
    ...overrides,
  };
  const store = { applyJoin: vi.fn(), reset: vi.fn() };
  TestBed.configureTestingModule({
    imports: [Home],
    providers: [
      provideRouter([]),
      { provide: AuthService, useValue: auth },
      { provide: RoomsApi, useValue: api },
      { provide: GameStore, useValue: store },
    ],
  });
  const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
  const fixture = TestBed.createComponent(Home);
  await fixture.whenStable();
  const el = fixture.nativeElement as HTMLElement;
  const click = async (selector: string) => {
    el.querySelector<HTMLElement>(selector)!.click();
    await fixture.whenStable();
  };
  const type = async (selector: string, value: string) => {
    const input = el.querySelector<HTMLInputElement>(selector)!;
    input.value = value;
    input.dispatchEvent(new Event('input'));
    await fixture.whenStable();
  };
  return { fixture, el, auth, api, store, navigate, click, type };
}

describe('Home', () => {
  it('shows "create room" and "join by code" affordances', async () => {
    const { el } = await setup();
    expect(el.querySelector('[data-testid="create-room"]')?.textContent).toContain('Create room');
    expect(el.querySelector('[data-testid="join-code"]')).not.toBeNull();
    expect(el.querySelector('[data-testid="join-room"]')?.textContent).toContain('Join');
  });

  it('bootstraps a guest, loads the decks and preselects the first English one', async () => {
    const { el, auth, api } = await setup();
    expect(auth.ensureSession).toHaveBeenCalled();
    expect(api.decks).toHaveBeenCalled();
    const select = el.querySelector<HTMLSelectElement>('[data-testid="deck"]')!;
    expect(select.value).toBe('deck-en');
    expect(select.options).toHaveLength(3);
  });

  it('create room: ensures a session, POSTs the room, joins it, and navigates to the lobby', async () => {
    const { auth, api, store, navigate, click } = await setup();

    await click('[data-testid="create-room"]');

    expect(auth.ensureSession).toHaveBeenCalled();
    expect(api.createRoom).toHaveBeenCalledWith({ deckId: 'deck-en', targetCards: 10 });
    expect(api.join).toHaveBeenCalledWith('ABC123');
    expect(store.applyJoin).toHaveBeenCalledWith(JOINED);
    expect(navigate).toHaveBeenCalledWith(['/lobby', 'ABC123']);
  });

  it('create room uses the deck the user picked', async () => {
    const { api, click, el, fixture } = await setup();
    const select = el.querySelector<HTMLSelectElement>('[data-testid="deck"]')!;
    select.value = 'deck-es';
    select.dispatchEvent(new Event('change'));
    await fixture.whenStable();

    await click('[data-testid="create-room"]');

    expect(api.createRoom).toHaveBeenCalledWith({ deckId: 'deck-es', targetCards: 10 });
  });

  it('join by code: normalises the code, POSTs the join and navigates', async () => {
    const { api, store, navigate, click, type } = await setup();

    await type('[data-testid="join-code"]', ' abc123 ');
    await click('[data-testid="join-room"]');

    expect(api.join).toHaveBeenCalledWith('ABC123');
    expect(store.applyJoin).toHaveBeenCalledWith(JOINED);
    expect(navigate).toHaveBeenCalledWith(['/lobby', 'ABC123']);
  });

  it('shows an inline error and stays put when the room does not exist (404)', async () => {
    const { el, navigate, click, type } = await setup({
      join: vi.fn().mockRejectedValue(new HttpErrorResponse({ status: 404 })),
    });

    await type('[data-testid="join-code"]', 'NOPE12');
    await click('[data-testid="join-room"]');

    expect(el.querySelector('[role="alert"]')?.textContent).toContain('Room not found');
    expect(navigate).not.toHaveBeenCalled();
  });

  it('does not call the API for an empty code', async () => {
    const { api, click } = await setup();
    await click('[data-testid="join-room"]');
    expect(api.join).not.toHaveBeenCalled();
  });

  it('shows a generic error when creating a room fails', async () => {
    const { el, navigate, click } = await setup({
      createRoom: vi.fn().mockRejectedValue(new HttpErrorResponse({ status: 500 })),
    });

    await click('[data-testid="create-room"]');

    expect(el.querySelector('[role="alert"]')?.textContent).toContain('Something went wrong');
    expect(navigate).not.toHaveBeenCalled();
  });
});
