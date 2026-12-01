import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { Landing } from './landing';
import { AuthService } from '../../core/auth/auth.service';
import { RoomsApi } from '../../core/api/rooms.api';
import { RoomSession } from '../../state/room-session';

describe('Landing', () => {
  const auth = { ensureSession: vi.fn().mockResolvedValue(undefined), isRegistered: signal(false) };
  const rooms = { createRoom: vi.fn().mockResolvedValue({ roomCode: 'SOLO12', sessionId: 's' }) };
  const session = { join: vi.fn().mockResolvedValue(undefined) };

  async function render() {
    TestBed.configureTestingModule({
      imports: [Landing],
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: auth },
        { provide: RoomsApi, useValue: rooms },
        { provide: RoomSession, useValue: session },
      ],
    });
    const fixture = TestBed.createComponent(Landing);
    await fixture.whenStable();
    return fixture.nativeElement as HTMLElement;
  }

  it('shows the headline and sends every game CTA to /play', async () => {
    const el = await render();
    expect(el.querySelector('h1')?.textContent).toContain('Guess the year');
    const ctas = ['Play now', 'Host a game', 'Join with a code'].map((label) =>
      [...el.querySelectorAll('main a')].find((a) => a.textContent?.trim() === label),
    );
    expect(ctas.map((a) => a?.getAttribute('href'))).toEqual(['/play', '/play', '/play']);
  });

  it('sets the headline on two lines, highlighting the year and the timeline', async () => {
    const el = await render();
    const lines = [...el.querySelectorAll('h1 .line')].map((l) => l.textContent?.trim());
    expect(lines).toEqual(['Guess the year.', 'Build the timeline.']);
    const marked = [...el.querySelectorAll('h1 .mark')].map((m) => m.textContent);
    expect(marked).toEqual(['year', 'timeline']);
  });

  it('lists the three steps in order', async () => {
    const el = await render();
    expect(el.querySelector('#how-heading')?.textContent).toBe('Three steps, endless arguments');
    const steps = [...el.querySelectorAll('.how h3')].map((h) => h.textContent?.trim());
    expect(steps).toEqual(['Hit play', 'Place it', 'Grow your timeline']);
  });

  // CONTEXT.md: a Track (not a song), a Token for naming it, and a host-set Target cards.
  it('uses the game glossary in the copy', async () => {
    const el = await render();
    const text = el.querySelector('main')?.textContent ?? '';
    // Players may be on a desktop too, so the copy says devices rather than phones.
    expect(text).not.toMatch(/\bsong\b|\bbonus\b|\b10\b|\bphones?\b/i);
    expect(text).toContain('token');
  });

  it('"Try it solo" creates a Solo room, joins it and opens its Lobby', async () => {
    const el = await render();
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);

    el.querySelector<HTMLButtonElement>('[data-testid="try-solo"]')!.click();
    await vi.waitFor(() => expect(navigate).toHaveBeenCalledWith(['/lobby', 'SOLO12']));

    expect(el.querySelector('[data-testid="try-solo"]')?.textContent?.trim()).toBe('Try it solo');
    expect(auth.ensureSession).toHaveBeenCalled();
    expect(rooms.createRoom).toHaveBeenCalledWith({ solo: true });
    expect(session.join).toHaveBeenCalledWith('SOLO12', { fresh: true });
  });

  it('says so when the Solo room cannot be created', async () => {
    rooms.createRoom.mockRejectedValueOnce(new Error('429'));
    const el = await render();

    el.querySelector<HTMLButtonElement>('[data-testid="try-solo"]')!.click();

    await vi.waitFor(() => expect(el.querySelector('[role="alert"]')?.textContent).toContain('Something went wrong'));
  });
});
