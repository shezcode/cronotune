import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { GuessPanel } from './guess-panel';
import { GamePhase } from '../../../state/game.store';
import { SubmitGuessArgs } from '../../../core/api/contract';

@Component({
  imports: [GuessPanel],
  template: `<app-guess-panel
    [phase]="phase()"
    [isMyTurn]="isMyTurn()"
    [tokens]="tokens()"
    [skippedThisTurn]="skipped()"
    [guessSubmitted]="guessSubmitted()"
    (guess)="guesses.push($event)"
    (skip)="skips = skips + 1"
  />`,
})
class Host {
  phase = signal<GamePhase>('awaitingPlacement');
  isMyTurn = signal(true);
  tokens = signal(1);
  skipped = signal(false);
  guessSubmitted = signal(false);
  guesses: SubmitGuessArgs[] = [];
  skips = 0;
}

async function setup() {
  TestBed.configureTestingModule({ imports: [Host] });
  const fixture = TestBed.createComponent(Host);
  await fixture.whenStable();
  const el = fixture.nativeElement as HTMLElement;
  const q = <T extends HTMLElement>(id: string) => el.querySelector<T>(`[data-testid="${id}"]`);
  const type = async (id: string, value: string) => {
    const input = q<HTMLInputElement>(id)!;
    input.value = value;
    input.dispatchEvent(new Event('input'));
    await fixture.whenStable();
  };
  return { fixture, host: fixture.componentInstance, el, q, type };
}

describe('GuessPanel', () => {
  it('collects title and artist and emits them on submit', async () => {
    const { fixture, host, q, type } = await setup();
    await type('title', 'Billie Jean');
    await type('artist', 'Michael Jackson');

    q('submit-guess')!.click();
    await fixture.whenStable();

    expect(host.guesses).toEqual([{ title: 'Billie Jean', artist: 'Michael Jackson' }]);
  });

  it('does not submit an empty guess', async () => {
    const { q } = await setup();
    expect(q<HTMLButtonElement>('submit-guess')!.disabled).toBe(true);
  });

  // The hub answers a guess missing its title or artist with GameError InvalidGuess, so the panel waits for both.
  it('needs both title and artist before it submits', async () => {
    const { q, type } = await setup();
    await type('title', 'Billie Jean');
    expect(q<HTMLButtonElement>('submit-guess')!.disabled).toBe(true);

    await type('artist', '   ');
    expect(q<HTMLButtonElement>('submit-guess')!.disabled).toBe(true);

    await type('artist', 'Michael Jackson');
    expect(q<HTMLButtonElement>('submit-guess')!.disabled).toBe(false);
  });

  // The server takes one guess per track (GuessAlreadySubmitted) and says nothing about a wrong one. The
  // store owns the lock (it survives a reconnect and learns of a spent guess from the server), the panel shows it.
  it('locks while the store says the guess is spent, until a skip brings a new track', async () => {
    const { fixture, host, q, type } = await setup();
    await type('title', 'a');
    await type('artist', 'b');
    q('submit-guess')!.click();
    await fixture.whenStable();
    expect(host.guesses).toHaveLength(1);

    host.guessSubmitted.set(true);
    await fixture.whenStable();

    expect(q<HTMLButtonElement>('submit-guess')!.disabled).toBe(true);
    expect(q<HTMLInputElement>('title')!.disabled).toBe(true);
    expect(q<HTMLButtonElement>('skip')!.disabled).toBe(false);

    host.skipped.set(true);
    host.guessSubmitted.set(false);
    host.tokens.set(0);
    await fixture.whenStable();

    expect(q<HTMLInputElement>('title')!.disabled).toBe(false);
    expect(q<HTMLInputElement>('title')!.value).toBe('');
  });

  it('opens locked when the guess was already spent (a refreshed tab that the server told so)', async () => {
    const { fixture, host, q } = await setup();
    host.guessSubmitted.set(true);
    await fixture.whenStable();
    expect(q<HTMLInputElement>('title')!.disabled).toBe(true);
    expect(q<HTMLButtonElement>('submit-guess')!.disabled).toBe(true);
  });

  it.each<GamePhase>(['placementLocked', 'revealed', 'ended', 'lobby'])(
    'is disabled in phase %s (guessing is only allowed before placement)',
    async (phase) => {
      const { fixture, host, q } = await setup();
      host.phase.set(phase);
      await fixture.whenStable();

      expect(q<HTMLInputElement>('title')!.disabled).toBe(true);
      expect(q<HTMLInputElement>('artist')!.disabled).toBe(true);
      expect(q<HTMLButtonElement>('submit-guess')!.disabled).toBe(true);
    },
  );

  it("is disabled when it is not my turn", async () => {
    const { fixture, host, q } = await setup();
    host.isMyTurn.set(false);
    await fixture.whenStable();
    expect(q<HTMLInputElement>('title')!.disabled).toBe(true);
  });

  it('clears the fields once guessing closes', async () => {
    const { fixture, host, q, type } = await setup();
    await type('title', 'x');

    host.phase.set('revealed');
    await fixture.whenStable();
    host.phase.set('awaitingPlacement');
    await fixture.whenStable();

    expect(q<HTMLInputElement>('title')!.value).toBe('');
  });

  describe('skip', () => {
    it('is enabled on my turn with a token, before placement, once', async () => {
      const { fixture, host, q } = await setup();
      const skip = q<HTMLButtonElement>('skip')!;
      expect(skip.disabled).toBe(false);

      skip.click();
      await fixture.whenStable();
      expect(host.skips).toBe(1);
    });

    it('is disabled without tokens', async () => {
      const { fixture, host, q } = await setup();
      host.tokens.set(0);
      await fixture.whenStable();
      expect(q<HTMLButtonElement>('skip')!.disabled).toBe(true);
    });

    it('is disabled once a skip was used this turn', async () => {
      const { fixture, host, q } = await setup();
      host.skipped.set(true);
      await fixture.whenStable();
      expect(q<HTMLButtonElement>('skip')!.disabled).toBe(true);
    });

    it('is disabled when it is not my turn or after placement', async () => {
      const { fixture, host, q } = await setup();
      host.isMyTurn.set(false);
      await fixture.whenStable();
      expect(q<HTMLButtonElement>('skip')!.disabled).toBe(true);

      host.isMyTurn.set(true);
      host.phase.set('placementLocked');
      await fixture.whenStable();
      expect(q<HTMLButtonElement>('skip')!.disabled).toBe(true);
    });

    it('shows how many tokens are held', async () => {
      const { q } = await setup();
      expect(q('skip')!.textContent).toContain('1');
    });

    it('keeps the count on a guess; only the held tokens, raised at the reveal, move it', async () => {
      const { fixture, host, q, type } = await setup();
      await type('title', 'Billie Jean');
      await type('artist', 'Michael Jackson');
      q('submit-guess')!.click();
      host.guessSubmitted.set(true);
      await fixture.whenStable();
      expect(q('skip')!.textContent).toContain('1');
      expect(q('skip')!.textContent).not.toContain('2');

      host.phase.set('revealed');
      host.tokens.set(2);
      await fixture.whenStable();
      expect(q('skip')!.textContent).toContain('2');
    });
  });
});
