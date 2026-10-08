import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { AudioPlayer } from './audio-player';
import { API_BASE } from '../../../core/api/api-base';

@Component({ imports: [AudioPlayer], template: `<app-audio-player [token]="token()" />` })
class Host {
  token = signal('tok-1');
}

async function setup(play: () => Promise<void> = () => Promise.resolve()) {
  const load = vi.spyOn(HTMLMediaElement.prototype, 'load').mockImplementation(() => {});
  const playSpy = vi.spyOn(HTMLMediaElement.prototype, 'play').mockImplementation(play);
  TestBed.configureTestingModule({
    imports: [Host],
    providers: [{ provide: API_BASE, useValue: 'https://api.example.com' }],
  });
  const fixture = TestBed.createComponent(Host);
  await fixture.whenStable();
  const el = fixture.nativeElement as HTMLElement;
  return {
    fixture,
    host: fixture.componentInstance,
    el,
    audio: () => el.querySelector('audio')!,
    load,
    play: playSpy,
    tap: () => el.querySelector<HTMLButtonElement>('[data-testid="tap-to-start"]'),
    unavailable: () => el.querySelector('[data-testid="audio-unavailable"]'),
  };
}

describe('AudioPlayer', () => {
  afterEach(() => vi.restoreAllMocks());

  it('sets src imperatively from API_BASE and the token, then load() and play()', async () => {
    const { audio, load, play } = await setup();
    expect(audio().getAttribute('src')).toBe('https://api.example.com/api/audio/tok-1');
    expect(load).toHaveBeenCalledTimes(1);
    expect(play).toHaveBeenCalledTimes(1);
  });

  it('shows "tap to start" when autoplay is blocked, and tapping retries play()', async () => {
    let allowed = false;
    const { tap, play, fixture } = await setup(() =>
      allowed ? Promise.resolve() : Promise.reject(new DOMException('blocked', 'NotAllowedError')),
    );
    expect(tap()).not.toBeNull();

    allowed = true;
    tap()!.click();
    await fixture.whenStable();

    expect(play).toHaveBeenCalledTimes(2);
    expect(tap()).toBeNull();
  });

  it('a new token re-triggers src, load and play', async () => {
    const { host, fixture, audio, load, play } = await setup();

    host.token.set('tok-2');
    await fixture.whenStable();

    expect(audio().getAttribute('src')).toBe('https://api.example.com/api/audio/tok-2');
    expect(load).toHaveBeenCalledTimes(2);
    expect(play).toHaveBeenCalledTimes(2);
  });

  it('shows a quiet "audio unavailable" state when the stream fails to load', async () => {
    const { audio, fixture, unavailable } = await setup();
    expect(unavailable()).toBeNull();

    audio().dispatchEvent(new Event('error'));
    await fixture.whenStable();

    expect(unavailable()?.textContent).toContain('Audio unavailable');
  });

  it('forgets the failure when the next round brings a new token', async () => {
    const { host, audio, fixture, unavailable } = await setup();
    audio().dispatchEvent(new Event('error'));
    await fixture.whenStable();

    host.token.set('tok-2');
    await fixture.whenStable();

    expect(unavailable()).toBeNull();
  });
});
