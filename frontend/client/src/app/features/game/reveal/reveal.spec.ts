import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Reveal } from './reveal';
import { PlayerDto, RoundResolvedEvent } from '../../../core/api/contract';

const PLAYERS: PlayerDto[] = [
  { playerId: 'me', displayName: 'Me', turnOrder: 0, isConnected: true, isReady: true },
  { playerId: 'ann', displayName: 'Ann', turnOrder: 1, isConnected: true, isReady: true },
];

const resolved = (extra: Partial<RoundResolvedEvent> = {}): RoundResolvedEvent => ({
  roundId: 'r1',
  track: { title: 'Billie Jean', artist: 'Michael Jackson', releaseYear: 1983 },
  outcome: 'Correct',
  awardedToPlayerId: 'me',
  tokenAwarded: false,
  ...extra,
});

@Component({
  imports: [Reveal],
  template: `<app-reveal [reveal]="reveal()" [players]="players" />`,
})
class Host {
  reveal = signal<RoundResolvedEvent | null>(null);
  players = PLAYERS;
}

async function setup(initial: RoundResolvedEvent | null = null) {
  TestBed.configureTestingModule({ imports: [Host] });
  const fixture = TestBed.createComponent(Host);
  fixture.componentInstance.reveal.set(initial);
  await fixture.whenStable();
  const el = fixture.nativeElement as HTMLElement;
  return { fixture, host: fixture.componentInstance, el };
}

describe('Reveal', () => {
  it('renders the revealed track and a correct indicator', async () => {
    const { el } = await setup(resolved());
    expect(el.textContent).toContain('Billie Jean');
    expect(el.textContent).toContain('Michael Jackson');
    expect(el.textContent).toContain('1983');
    expect(el.querySelector('[data-testid="outcome"]')?.textContent).toContain('Correct');
    expect(el.querySelector('[data-testid="outcome"]')?.getAttribute('data-outcome')).toBe('Correct');
  });

  it('renders an incorrect indicator and no card award', async () => {
    const { el } = await setup(resolved({ outcome: 'Incorrect', awardedToPlayerId: null }));
    expect(el.querySelector('[data-testid="outcome"]')?.textContent).toContain('Incorrect');
    expect(el.textContent).not.toContain('keeps the card');
  });

  it('says who keeps the card', async () => {
    const { el } = await setup(resolved({ awardedToPlayerId: 'ann' }));
    expect(el.textContent).toContain('Ann keeps the card');
  });

  it('announces a token when one was awarded', async () => {
    const { el } = await setup(resolved({ tokenAwarded: true }));
    expect(el.querySelector('[data-testid="token"]')).not.toBeNull();
  });

  it('renders nothing about any track before a reveal arrives', async () => {
    const { el } = await setup(null);
    expect(el.textContent?.trim()).toBe('');
    expect(el.querySelector('[data-testid="outcome"]')).toBeNull();
  });

  it('takes the track only from its reveal input (the component has no other source)', async () => {
    const { fixture, host, el } = await setup(null);
    host.reveal.set(resolved());
    await fixture.whenStable();
    expect(el.textContent).toContain('Billie Jean');

    host.reveal.set(null);
    await fixture.whenStable();
    expect(el.textContent?.trim()).toBe('');
  });
});
