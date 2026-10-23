import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter, withComponentInputBinding } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { Play } from './play';
import { AuthService } from '../../core/auth/auth.service';
import { RoomsApi } from '../../core/api/rooms.api';
import { RoomSession } from '../../state/room-session';
import { JoinRoomResponse } from '../../core/api/contract';
import { JOIN_CODE_PARAM } from './room-code-input';

const JOINED: JoinRoomResponse = {
  sessionId: 's',
  playerId: 'p1',
  hostPlayerId: 'p1',
  audioMode: 'AllDevices',
  turnDurationSeconds: 45,
  targetCards: 10,
  deckId: 'deck-en',
  players: [{ playerId: 'p1', displayName: 'Me', turnOrder: 0, isConnected: true, isReady: false }],
};

/** Opens `url` through the router, as a visitor (or an invite link) would. */
async function setup(overrides: Partial<Record<keyof RoomsApi, unknown>> = {}, url = '/play') {
  const auth = { ensureSession: vi.fn().mockResolvedValue(undefined), isRegistered: signal(false) };
  const api = {
    decks: vi.fn(),
    createRoom: vi.fn().mockResolvedValue({ roomCode: 'ABC123', sessionId: 's' }),
    join: vi.fn().mockResolvedValue(JOINED),
    ...overrides,
  };
  // The REST join is the part of RoomSession.join that can refuse a room; the hub half is its own spec's.
  const session = {
    join: vi.fn(async (code: string) => void (await (api.join as RoomsApi['join'])(code))),
  };
  TestBed.configureTestingModule({
    providers: [
      provideRouter([{ path: 'play', component: Play }], withComponentInputBinding()),
      { provide: AuthService, useValue: auth },
      { provide: RoomsApi, useValue: api },
      { provide: RoomSession, useValue: session },
    ],
  });
  const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
  const harness = await RouterTestingHarness.create(url);
  const fixture = harness.fixture;
  await fixture.whenStable();
  const el = harness.routeNativeElement!;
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
  return { fixture, el, auth, api, session, navigate, click, type };
}

const invited = (code: string) => `/play?${JOIN_CODE_PARAM}=${encodeURIComponent(code)}`;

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

  it('offers no deck choice: the host picks the deck in the lobby', async () => {
    const { el, api } = await setup();
    expect(el.querySelector('[data-testid="deck"]')).toBeNull();
    expect(api.decks).not.toHaveBeenCalled();
    expect(el.querySelector<HTMLButtonElement>('[data-testid="create-room"]')!.disabled).toBe(false);
  });

  it('create room: ensures a session, POSTs the room on the default deck, joins it, and navigates to the lobby', async () => {
    const { auth, api, session, navigate, click } = await setup();

    await click('[data-testid="create-room"]');

    expect(auth.ensureSession).toHaveBeenCalled();
    expect(api.createRoom).toHaveBeenCalledWith({});
    expect(session.join).toHaveBeenCalledWith('ABC123', { fresh: true });
    expect(navigate).toHaveBeenCalledWith(['/lobby', 'ABC123']);
  });

  it('join by code: POSTs the join with the uppercased code and navigates to the lobby', async () => {
    const { api, session, navigate, click, type } = await setup();

    await type('[data-testid="join-code"]', 'abc234');
    await click('[data-testid="join-room"]');

    expect(api.join).toHaveBeenCalledWith('ABC234');
    expect(session.join).toHaveBeenCalledWith('ABC234', { fresh: true });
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

  describe('arriving from an invite link', () => {
    const codeField = (el: HTMLElement) => el.querySelector<HTMLInputElement>('[data-testid="join-code"]')!;
    const joinButton = (el: HTMLElement) => el.querySelector<HTMLButtonElement>('[data-testid="join-room"]')!;

    it('prefills a complete code, readies "Join room" and focuses the join panel, without joining', async () => {
      const { el, api } = await setup({}, invited('ABC234'));

      expect(codeField(el).value).toBe('ABC234');
      expect(joinButton(el).disabled).toBe(false);
      expect(joinButton(el).textContent).toContain('Join room');
      expect(document.activeElement).toBe(el.querySelector('[data-testid="join-panel"]'));
      expect(api.join).not.toHaveBeenCalled();
    });

    it('joins the prefilled room once the player taps "Join room"', async () => {
      const { api, navigate, click } = await setup({}, invited('ABC234'));

      await click('[data-testid="join-room"]');

      expect(api.join).toHaveBeenCalledWith('ABC234');
      expect(navigate).toHaveBeenCalledWith(['/lobby', 'ABC234']);
    });

    it('normalises a messy code like typed input', async () => {
      const { el } = await setup({}, invited(' kx-7q o1i0 m2pz9 '));

      expect(codeField(el).value).toBe('KX7QM2');
      expect(joinButton(el).disabled).toBe(false);
    });

    it('prefills what survives of a partial code and leaves join disabled, without moving focus', async () => {
      const { el } = await setup({}, invited('ab1'));

      expect(codeField(el).value).toBe('AB');
      expect(joinButton(el).disabled).toBe(true);
      expect(document.activeElement).not.toBe(el.querySelector('[data-testid="join-panel"]'));
    });

    it('leaves plain /play unchanged when there is no code', async () => {
      const { el } = await setup();

      expect(codeField(el).value).toBe('');
      expect(joinButton(el).disabled).toBe(true);
      expect(document.activeElement).not.toBe(el.querySelector('[data-testid="join-panel"]'));
    });
  });

  it('says the room is full or started on a 409, without marking the code invalid, and allows a retry', async () => {
    const join = vi.fn().mockRejectedValueOnce(new HttpErrorResponse({ status: 409 })).mockResolvedValue(JOINED);
    const { el, navigate, click, type } = await setup({ join });
    await type('[data-testid="join-code"]', 'ABC234');
    await click('[data-testid="join-room"]');

    expect(el.querySelector('[role="alert"]')?.textContent).toContain(
      'This room is full or its game has already started.',
    );
    expect(el.querySelector('[data-testid="join-code"]')?.getAttribute('aria-invalid')).toBe('false');
    expect(navigate).not.toHaveBeenCalled();

    await click('[data-testid="join-room"]');
    expect(join).toHaveBeenCalledTimes(2);
    expect(navigate).toHaveBeenCalledWith(['/lobby', 'ABC234']);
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
