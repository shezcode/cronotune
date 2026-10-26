import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { AudioPlayer } from './audio-player';
import { API_BASE } from '../../../core/api/api-base';
import { AudioOutput } from '../../../core/audio/audio-output.service';

@Component({
  imports: [AudioPlayer],
  template: `@if (shown()) {
    <app-audio-player [token]="token()" />
  }`,
})
class Host {
  token = signal('tok-1');
  shown = signal(true);
}

async function setup() {
  const output = {
    audible: signal(true),
    blocked: signal(false),
    muted: signal(false),
    paused: signal(false),
    unavailable: signal(false),
    duration: signal(0),
    elapsed: signal(0),
    play: vi.fn(),
    stop: vi.fn(),
    togglePause: vi.fn(),
    seek: vi.fn(),
  };
  TestBed.configureTestingModule({
    imports: [Host],
    providers: [
      { provide: API_BASE, useValue: 'https://api.example.com' },
      { provide: AudioOutput, useValue: output },
    ],
  });
  const fixture = TestBed.createComponent(Host);
  await fixture.whenStable();
  const el = fixture.nativeElement as HTMLElement;
  return {
    fixture,
    host: fixture.componentInstance,
    el,
    output,
    toggle: () => el.querySelector<HTMLButtonElement>('[data-testid="play-toggle"]'),
    unavailable: () => el.querySelector('[data-testid="audio-unavailable"]'),
  };
}

describe('AudioPlayer', () => {
  it('plays the round’s track through the shared output, built from API_BASE and the token', async () => {
    const { output } = await setup();
    expect(output.play).toHaveBeenCalledExactlyOnceWith('https://api.example.com/api/audio/tok-1');
  });

  it('a new token plays the new track', async () => {
    const { host, fixture, output } = await setup();

    host.token.set('tok-2');
    await fixture.whenStable();

    expect(output.play).toHaveBeenLastCalledWith('https://api.example.com/api/audio/tok-2');
  });

  it('stops its own track when the round’s player goes away', async () => {
    const { host, fixture, output } = await setup();

    host.shown.set(false);
    await fixture.whenStable();

    expect(output.stop).toHaveBeenCalledExactlyOnceWith('https://api.example.com/api/audio/tok-1');
  });

  it('offers to pause while the music plays, and to play it while paused', async () => {
    const { fixture, output, toggle } = await setup();
    expect(toggle()!.getAttribute('aria-label')).toBe('Pause music');

    toggle()!.click();
    expect(output.togglePause).toHaveBeenCalledOnce();

    output.paused.set(true);
    await fixture.whenStable();
    expect(toggle()!.getAttribute('aria-label')).toBe('Play music');

    output.paused.set(false);
    output.blocked.set(true);
    await fixture.whenStable();
    expect(toggle()!.getAttribute('aria-label')).toBe('Play music');
  });

  it('when the browser holds the music back, hints that a tap plays it, with no separate button', async () => {
    const { el, fixture, output } = await setup();
    const hint = () => el.querySelector('[data-testid="audio-blocked"]');
    expect(hint()).toBeNull();

    output.blocked.set(true);
    output.audible.set(false);
    await fixture.whenStable();
    expect(hint()?.textContent).toContain('Tap anywhere to hear the music');
    expect(el.querySelectorAll('button')).toHaveLength(1);

    output.muted.set(true);
    await fixture.whenStable();
    expect(hint()).toBeNull();
  });

  it('renders progress and seeks through the labelled range control', async () => {
    const { el, fixture, output } = await setup();
    output.duration.set(30);
    output.elapsed.set(12);
    await fixture.whenStable();
    const progress = el.querySelector<HTMLInputElement>('[type="range"]')!;
    expect(progress.getAttribute('aria-label')).toBe('Audio progress');
    expect(progress.value).toBe('12');

    progress.value = '20';
    progress.dispatchEvent(new Event('input'));

    expect(output.seek).toHaveBeenCalledWith(20);
  });

  it('shows a quiet "audio unavailable" state when the track fails to load', async () => {
    const { fixture, output, unavailable, toggle } = await setup();
    expect(unavailable()).toBeNull();

    output.unavailable.set(true);
    await fixture.whenStable();

    expect(unavailable()?.textContent).toContain('Audio unavailable');
    expect(toggle()).toBeNull();
  });
});
