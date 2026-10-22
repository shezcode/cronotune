import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { HttpErrorResponse } from '@angular/common/http';
import { Play } from './play';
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
  audioMode: 'AllDevices',
  players: [{ playerId: 'p1', displayName: 'Me', turnOrder: 0, isConnected: true, isReady: false }],
};

async function setup(overrides: Partial<Record<keyof RoomsApi, unknown>> = {}) {
  const auth = { ensureSession: vi.fn().mockResolvedValue(undefined), isRegistered: signal(false) };
  const api = {
    decks: vi.fn().mockResolvedValue(DECKS),
    createRoom: vi.fn().mockResolvedValue({ roomCode: 'ABC123', sessionId: 's' }),
    join: vi.fn().mockResolvedValue(JOINED),
    ...overrides,
  };
  const store = { applyJoin: vi.fn(), reset: vi.fn() };
  TestBed.configureTestingModule({
    imports: [Play],
    providers: [
      provideRouter([]),
      { provide: AuthService, useValue: auth },
      { provide: RoomsApi, useValue: api },
      { provide: GameStore, useValue: store },
    ],
  });
  const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
  const fixture = TestBed.createComponent(Play);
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

describe('Play', () => {
  it('normalises the room code to the server alphabet: uppercase, no ambiguous characters, 6 long', async () => {
    const { el, type } = await setup();

    await type('[data-testid="join-code"]', ' kx-7q o1i0 m2pz9 ');

    expect(el.querySelector<HTMLInputElement>('[data-testid="join-code"]')!.value).toBe('KX7QM2');
  });

  it('shows a "host a game" panel and a "join a game" panel', async () => {
    const { el } = await setup();
    expect(el.querySelector('h1')?.textContent).toContain('Host a game');
    expect(el.querySelector('[data-testid="create-room"]')?.textContent).toContain('Create room');
    expect(el.querySelector('h2')?.textContent).toContain('Join a game');
    expect(el.querySelector('[data-testid="join-code"]')).not.toBeNull();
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
    // A browser fires both when the user picks an option.
    select.dispatchEvent(new Event('input'));
    select.dispatchEvent(new Event('change'));
    await fixture.whenStable();

    await click('[data-testid="create-room"]');

    expect(api.createRoom).toHaveBeenCalledWith({ deckId: 'deck-es', targetCards: 10 });
  });

  it('join by code: POSTs the join with the uppercased code and navigates to the lobby', async () => {
    const { api, store, navigate, click, type } = await setup();

    await type('[data-testid="join-code"]', 'abc234');
    await click('[data-testid="join-room"]');

    expect(api.join).toHaveBeenCalledWith('ABC234');
    expect(store.applyJoin).toHaveBeenCalledWith(JOINED);
    expect(navigate).toHaveBeenCalledWith(['/lobby', 'ABC234']);
  });

  it('shows an inline error and stays put when the room does not exist (404)', async () => {
    const { el, navigate, click, type } = await setup({
      join: vi.fn().mockRejectedValue(new HttpErrorResponse({ status: 404 })),
    });

    await type('[data-testid="join-code"]', 'NPEQ23');
    await click('[data-testid="join-room"]');

    expect(el.querySelector('[role="alert"]')?.textContent).toContain('No room with that code');
    expect(el.querySelector('[data-testid="join-code"]')?.getAttribute('aria-invalid')).toBe('true');
    expect(navigate).not.toHaveBeenCalled();
  });

  it('does not mark the code invalid when joining fails for another reason', async () => {
    const { el, click, type } = await setup({
      join: vi.fn().mockRejectedValue(new HttpErrorResponse({ status: 500 })),
    });

    await type('[data-testid="join-code"]', 'NPEQ23');
    await click('[data-testid="join-room"]');

    expect(el.querySelector('[role="alert"]')?.textContent).toContain('Something went wrong');
    expect(el.querySelector('[data-testid="join-code"]')?.getAttribute('aria-invalid')).toBe('false');
  });

  it('keeps the not-found error when a keystroke is rejected and the code is unchanged', async () => {
    const { el, click, type } = await setup({
      join: vi.fn().mockRejectedValue(new HttpErrorResponse({ status: 404 })),
    });
    await type('[data-testid="join-code"]', 'NPEQ23');
    await click('[data-testid="join-room"]');

    await type('[data-testid="join-code"]', 'NPEQ23O');

    expect(el.querySelector('[role="alert"]')?.textContent).toContain('No room with that code');
  });

  it('will not resend a code the server has already said does not exist', async () => {
    const join = vi.fn().mockRejectedValue(new HttpErrorResponse({ status: 404 }));
    const { el, click, type } = await setup({ join });
    await type('[data-testid="join-code"]', 'NPEQ23');
    await click('[data-testid="join-room"]');

    expect(el.querySelector<HTMLButtonElement>('[data-testid="join-room"]')!.disabled).toBe(true);

    await type('[data-testid="join-code"]', 'NPEQ24');
    await click('[data-testid="join-room"]');
    expect(join).toHaveBeenCalledTimes(2);
  });

  it('lets the player retry the same code after a failure that was not "not found"', async () => {
    const join = vi.fn().mockRejectedValueOnce(new HttpErrorResponse({ status: 500 })).mockResolvedValue(JOINED);
    const { navigate, click, type } = await setup({ join });
    await type('[data-testid="join-code"]', 'ABC234');
    await click('[data-testid="join-room"]');

    await click('[data-testid="join-room"]');

    expect(join).toHaveBeenCalledTimes(2);
    expect(navigate).toHaveBeenCalledWith(['/lobby', 'ABC234']);
  });

  it('clears the not-found error once the code is edited', async () => {
    const { el, click, type } = await setup({
      join: vi.fn().mockRejectedValue(new HttpErrorResponse({ status: 404 })),
    });
    await type('[data-testid="join-code"]', 'NPEQ23');
    await click('[data-testid="join-room"]');

    await type('[data-testid="join-code"]', 'NPEQ2');

    expect(el.querySelector('[role="alert"]')).toBeNull();
    expect(el.querySelector('[data-testid="join-code"]')?.getAttribute('aria-invalid')).toBe('false');
  });

  it('keeps join disabled until the code is complete', async () => {
    const { el, api, click, type } = await setup();
    const joinButton = () => el.querySelector<HTMLButtonElement>('[data-testid="join-room"]')!;

    await type('[data-testid="join-code"]', 'ABC23');
    expect(joinButton().disabled).toBe(true);
    expect(joinButton().textContent).toContain('Enter the room code');
    await click('[data-testid="join-room"]');
    expect(api.join).not.toHaveBeenCalled();

    await type('[data-testid="join-code"]', 'ABC234');
    expect(joinButton().disabled).toBe(false);
    expect(joinButton().textContent).toContain('Join room');
  });

  it('says it is creating the room and blocks both actions while the request is in flight', async () => {
    let finish!: () => void;
    const createRoom = vi.fn(
      () => new Promise((resolve) => (finish = () => resolve({ roomCode: 'ABC234', sessionId: 's' }))),
    );
    const { el, type, fixture } = await setup({ createRoom });
    await type('[data-testid="join-code"]', 'ABC234');

    el.querySelector<HTMLButtonElement>('[data-testid="create-room"]')!.click();
    await vi.waitFor(() => expect(createRoom).toHaveBeenCalled());
    fixture.detectChanges();

    const create = el.querySelector<HTMLButtonElement>('[data-testid="create-room"]')!;
    expect(create.textContent).toContain('Creating room…');
    expect(create.disabled).toBe(true);
    expect(el.querySelector<HTMLButtonElement>('[data-testid="join-room"]')!.disabled).toBe(true);

    finish();
    await fixture.whenStable();
  });

  it('cannot create a room until the decks have loaded, and says why when they fail', async () => {
    const { el } = await setup({ decks: vi.fn().mockRejectedValue(new HttpErrorResponse({ status: 0 })) });

    const create = el.querySelector<HTMLButtonElement>('[data-testid="create-room"]')!;
    expect(create.disabled).toBe(true);
    expect(create.textContent).toContain('Loading decks…');
    expect(el.querySelector('[role="alert"]')?.textContent).toContain('Could not load the decks');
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
