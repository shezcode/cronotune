import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ResultBar } from './result-bar';
import { RoundResolvedEvent } from '../../../core/api/contract';

const resolved = (extra: Partial<RoundResolvedEvent> = {}): RoundResolvedEvent => ({
  roundId: 'r1',
  track: { title: 'Billie Jean', artist: 'Michael Jackson', releaseYear: 1983 },
  outcome: 'Correct',
  awardedToPlayerId: 'me',
  tokenAwarded: false,
  ...extra,
});

@Component({
  imports: [ResultBar],
  template: `<app-result-bar [reveal]="reveal()" />`,
})
class Host {
  reveal = signal<RoundResolvedEvent | null>(null);
}

async function setup(initial: RoundResolvedEvent | null) {
  TestBed.configureTestingModule({ imports: [Host] });
  const fixture = TestBed.createComponent(Host);
  fixture.componentInstance.reveal.set(initial);
  await fixture.whenStable();
  const el = fixture.nativeElement as HTMLElement;
  const bar = () => el.querySelector<HTMLElement>('[data-testid="result-bar"]');
  const text = () => bar()!.textContent!.replace(/\s+/g, ' ').trim();
  return { fixture, host: fixture.componentInstance, bar, text };
}

describe('ResultBar', () => {
  it('sums up a correct round with the track', async () => {
    const { bar, text } = await setup(resolved());
    expect(bar()!.dataset['outcome']).toBe('Correct');
    expect(text()).toContain('✓ Correct');
    expect(text()).toContain('1983');
    expect(text()).toContain('Billie Jean');
    expect(text()).toContain('Michael Jackson');
  });

  it('sums up an incorrect round', async () => {
    const { bar, text } = await setup(resolved({ outcome: 'Incorrect' }));
    expect(bar()!.dataset['outcome']).toBe('Incorrect');
    expect(text()).toContain('✗ Incorrect');
  });

  it('shows nothing before the round resolves, or once the next one starts', async () => {
    const { fixture, host, bar } = await setup(null);
    expect(bar()).toBeNull();
    host.reveal.set(resolved());
    await fixture.whenStable();
    expect(bar()).not.toBeNull();
    host.reveal.set(null);
    await fixture.whenStable();
    expect(bar()).toBeNull();
  });

  it('stays silent for screen readers, which the reveal panel already told', async () => {
    const { bar } = await setup(resolved());
    expect(bar()!.getAttribute('aria-hidden')).toBe('true');
    expect(bar()!.querySelector('[role="status"]')).toBeNull();
  });

  it('keeps the track out of page translation', async () => {
    const { bar } = await setup(resolved());
    expect(bar()!.querySelector('[translate="no"]')!.textContent).toContain('Billie Jean');
  });
});
