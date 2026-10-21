import { TestBed } from '@angular/core/testing';
import { AudioPlayer } from './audio-player';

async function setup() {
  vi.spyOn(HTMLMediaElement.prototype, 'load').mockImplementation(() => {});
  const play = vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue(undefined);
  const pause = vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(function (
    this: HTMLMediaElement,
  ) {
    this.dispatchEvent(new Event('pause'));
  });
  TestBed.configureTestingModule({ imports: [AudioPlayer] });
  const fixture = TestBed.createComponent(AudioPlayer);
  fixture.componentRef.setInput('token', 'tok-1');
  await fixture.whenStable();
  const el: HTMLElement = fixture.nativeElement;
  const audio = el.querySelector('audio')!;
  return { fixture, el, audio, play, pause };
}

describe('custom audio controls', () => {
  afterEach(() => vi.restoreAllMocks());

  it('pauses and resumes the same audio element, with an accessible action label', async () => {
    const { el, audio, fixture, play, pause } = await setup();
    const toggle = el.querySelector<HTMLButtonElement>('.toggle')!;
    expect(audio.controls).toBe(false);
    expect(toggle.getAttribute('aria-label')).toBe('Pause music');
    toggle.click();
    await fixture.whenStable();
    expect(pause).toHaveBeenCalledOnce();
    expect(toggle.getAttribute('aria-label')).toBe('Play music');
    toggle.click();
    await fixture.whenStable();
    expect(play).toHaveBeenCalledTimes(2);
    expect(el.querySelector('audio')).toBe(audio);
    audio.dispatchEvent(new Event('ended'));
    await fixture.whenStable();
    expect(toggle.getAttribute('aria-label')).toBe('Play music');
  });

  it('renders media progress and seeks through a labelled native range control', async () => {
    const { el, audio, fixture } = await setup();
    const progress = el.querySelector<HTMLInputElement>('[type="range"]')!;
    expect(progress.disabled).toBe(true);
    Object.defineProperty(audio, 'duration', { configurable: true, value: 30 });
    audio.currentTime = 12;
    audio.dispatchEvent(new Event('loadedmetadata'));
    await fixture.whenStable();
    expect(progress.disabled).toBe(false);
    expect(progress.getAttribute('aria-label')).toBe('Audio progress');
    expect(progress.value).toBe('12');
    expect(progress.max).toBe('30');
    progress.value = '20';
    progress.dispatchEvent(new Event('input'));
    await fixture.whenStable();
    expect(audio.currentTime).toBe(20);
    expect(progress.getAttribute('aria-valuetext')).toBe('20 of 30 seconds');
  });

  it('ignores a stale autoplay rejection after the token changes', async () => {
    const { fixture, play, el } = await setup();
    let rejectOld: (reason: Error) => void = () => {};
    play.mockImplementationOnce(
      () =>
        new Promise<void>((_, reject) => {
          rejectOld = reject;
        }),
    );
    fixture.componentRef.setInput('token', 'old');
    await fixture.whenStable();
    fixture.componentRef.setInput('token', 'new');
    await fixture.whenStable();
    rejectOld(new DOMException('interrupted', 'AbortError'));
    await fixture.whenStable();
    expect(el.querySelector('[data-testid="tap-to-start"]')).toBeNull();
    expect(el.querySelector('.toggle')?.getAttribute('aria-label')).toBe('Pause music');
  });
});
