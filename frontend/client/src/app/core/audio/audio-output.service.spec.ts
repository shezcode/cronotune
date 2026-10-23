import { TestBed } from '@angular/core/testing';
import { DOCUMENT } from '@angular/core';
import { AudioOutput } from './audio-output.service';

const blocked = () => Promise.reject(new DOMException('blocked', 'NotAllowedError'));

function setup(play: (this: HTMLMediaElement) => Promise<void> = () => Promise.resolve()) {
  let audio: HTMLAudioElement | undefined;
  const document = TestBed.inject(DOCUMENT);
  const create = document.createElement.bind(document);
  vi.spyOn(document, 'createElement').mockImplementation((tag: string) => {
    const el = create(tag);
    if (tag === 'audio') audio = el as HTMLAudioElement;
    return el;
  });
  const load = vi.spyOn(HTMLMediaElement.prototype, 'load').mockImplementation(() => {});
  const playSpy = vi.spyOn(HTMLMediaElement.prototype, 'play').mockImplementation(play);
  const pause = vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(() => {});
  const output = TestBed.inject(AudioOutput);
  const tapAnywhere = async () => {
    document.body.click();
    await Promise.resolve();
  };
  return { output, audio: () => audio!, load, play: playSpy, pause, tapAnywhere };
}

const settle = () => new Promise<void>((resolve) => setTimeout(resolve));

describe('AudioOutput', () => {
  afterEach(() => vi.restoreAllMocks());

  it('plays a track on its one element, audibly by default', async () => {
    const { output, audio, load, play } = setup();

    output.play('https://api.example.com/api/audio/tok-1');
    await settle();

    expect(audio().getAttribute('src')).toBe('https://api.example.com/api/audio/tok-1');
    expect(load).toHaveBeenCalledOnce();
    expect(play).toHaveBeenCalledOnce();
    expect(output.audible()).toBe(true);
  });

  it('plays every round on the same element', () => {
    const { output, audio } = setup();
    output.play('a');
    const first = audio();

    output.play('b');

    expect(audio()).toBe(first);
    expect(first.getAttribute('src')).toBe('b');
  });

  it('a tap before round one plays a silent clip on that element, so later rounds may autoplay', async () => {
    const { audio, play, pause, tapAnywhere } = setup();

    await tapAnywhere();
    await settle();

    expect(play).toHaveBeenCalledOnce();
    expect(audio().getAttribute('src')).toMatch(/^data:audio\/wav/);
    expect(pause).toHaveBeenCalled();

    await tapAnywhere();
    expect(play).toHaveBeenCalledOnce();
  });

  it('when the browser blocks autoplay it is not audible, and the next tap anywhere starts the music', async () => {
    let allowed = false;
    const { output, play, tapAnywhere } = setup(() => (allowed ? Promise.resolve() : blocked()));
    output.play('a');
    await settle();
    expect(output.audible()).toBe(false);

    allowed = true;
    await tapAnywhere();
    await settle();

    expect(play).toHaveBeenCalledTimes(2);
    expect(output.audible()).toBe(true);
  });

  it('mutes and unmutes, and the choice carries to the next round', async () => {
    const { output, audio } = setup();
    output.play('a');
    await settle();

    output.toggleMute();
    expect(output.audible()).toBe(false);
    expect(audio().muted).toBe(true);

    output.play('b');
    await settle();
    expect(output.audible()).toBe(false);
    expect(audio().muted).toBe(true);

    output.toggleMute();
    expect(output.audible()).toBe(true);
    expect(audio().muted).toBe(false);
  });

  it('unmuting while blocked retries playback, since the tap is a gesture', async () => {
    let allowed = false;
    const { output, play } = setup(() => (allowed ? Promise.resolve() : blocked()));
    output.play('a');
    await settle();

    allowed = true;
    output.toggleMute();
    await settle();

    expect(play).toHaveBeenCalledTimes(2);
    expect(output.audible()).toBe(true);
  });

  it('a tap anywhere does not start music the player muted', async () => {
    const { output, play, tapAnywhere } = setup();
    output.play('a');
    await settle();
    output.toggleMute();
    play.mockImplementation(blocked);
    output.play('b');
    await settle();
    play.mockClear();

    await tapAnywhere();

    expect(play).not.toHaveBeenCalled();
  });

  it('muted playback does not count as unlocking, so a later tap still plays the silent clip', async () => {
    const { output, audio, play, tapAnywhere } = setup();
    output.toggleMute();
    output.play('a');
    await settle();
    output.stop('a');
    play.mockClear();

    await tapAnywhere();

    expect(play).toHaveBeenCalledOnce();
    expect(audio().getAttribute('src')).toMatch(/^data:audio\/wav/);
  });

  it('a touch and its click unlock with one silent play', async () => {
    const { play, tapAnywhere } = setup();
    document.body.dispatchEvent(new Event('touchend', { bubbles: true }));

    await tapAnywhere();

    expect(play).toHaveBeenCalledOnce();
  });

  it('a track that fails for any reason but autoplay is not reported as blocked', async () => {
    const { output } = setup(() => Promise.reject(new DOMException('bad source', 'NotSupportedError')));
    output.play('a');
    await settle();

    expect(output.blocked()).toBe(false);
  });

  it('a pause it did not ask for, such as a phone call, leaves the track waiting for a tap', async () => {
    const { output, audio, play, tapAnywhere } = setup();
    output.play('a');
    await settle();

    audio().dispatchEvent(new Event('pause'));
    expect(output.blocked()).toBe(true);
    expect(output.audible()).toBe(false);

    await tapAnywhere();
    await settle();
    expect(play).toHaveBeenCalledTimes(2);
    expect(output.audible()).toBe(true);
  });

  it('the track ending is not an interruption', async () => {
    const { output, audio } = setup();
    output.play('a');
    await settle();
    Object.defineProperty(audio(), 'ended', { configurable: true, value: true });

    audio().dispatchEvent(new Event('pause'));

    expect(output.blocked()).toBe(false);
  });

  it('reports a failed load as unavailable until the next track', () => {
    const { output, audio } = setup();
    output.play('a');

    audio().dispatchEvent(new Event('error'));
    expect(output.unavailable()).toBe(true);

    output.play('b');
    expect(output.unavailable()).toBe(false);
  });

  it('ignores a stale rejection after the track changes', async () => {
    let rejectOld: (reason: Error) => void = () => {};
    const { output, play } = setup();
    play.mockImplementationOnce(
      () =>
        new Promise<void>((_, reject) => {
          rejectOld = reject;
        }),
    );
    output.play('old');
    output.play('new');
    await settle();

    rejectOld(new DOMException('interrupted', 'AbortError'));
    await settle();

    expect(output.audible()).toBe(true);
  });

  it('stop pauses the element only for the track the caller started', () => {
    const { output, pause } = setup();
    output.play('a');
    output.play('b');

    output.stop('a');
    expect(pause).not.toHaveBeenCalled();

    output.stop('b');
    expect(pause).toHaveBeenCalledOnce();
  });

  describe('cue', () => {
    it('plays a clip on the same element in place of the track, and the track stopping late does not cut it', async () => {
      const { output, audio, play, pause } = setup();
      output.play('preview');
      const element = audio();
      await settle();

      output.cue('/sounds/correct.wav');
      output.stop('preview');
      await settle();

      expect(audio()).toBe(element);
      expect(element.getAttribute('src')).toBe('/sounds/correct.wav');
      expect(play).toHaveBeenCalledTimes(2);
      expect(pause).not.toHaveBeenCalled();
    });

    it('plays nothing for a muted player, and the next cue after unmuting plays', async () => {
      const { output, audio, play } = setup();
      output.play('preview');
      await settle();
      output.toggleMute();
      play.mockClear();

      output.cue('/sounds/correct.wav');
      expect(play).not.toHaveBeenCalled();
      expect(audio().getAttribute('src')).toBe('preview');

      output.toggleMute();
      play.mockClear();
      output.cue('/sounds/incorrect.wav');
      expect(play).toHaveBeenCalledOnce();
      expect(audio().getAttribute('src')).toBe('/sounds/incorrect.wav');
    });

    it('a blocked cue stays silent: not reported as blocked, and not retried on the next tap', async () => {
      const { output, play, tapAnywhere } = setup(blocked);

      output.cue('/sounds/correct.wav');
      await settle();
      expect(output.blocked()).toBe(false);

      play.mockClear();
      play.mockResolvedValue(undefined);
      await tapAnywhere();
      await settle();
      expect(play).toHaveBeenCalledOnce();
      expect(play.mock.contexts[0]).toHaveProperty('src', expect.stringMatching(/^data:audio\/wav/));
    });

    it('a tap while a cue is starting does not swap it for the silent unlock clip', async () => {
      const { output, audio, play, tapAnywhere } = setup();
      play.mockImplementationOnce(() => new Promise<void>(() => {}));
      output.cue('/sounds/correct.wav');

      await tapAnywhere();

      expect(play).toHaveBeenCalledOnce();
      expect(audio().getAttribute('src')).toBe('/sounds/correct.wav');
    });

    it('a cue interrupted or failing to load reports nothing, and the next track takes the element', async () => {
      const { output, audio } = setup();
      output.cue('/sounds/correct.wav');
      await settle();

      audio().dispatchEvent(new Event('pause'));
      audio().dispatchEvent(new Event('error'));
      expect(output.blocked()).toBe(false);
      expect(output.unavailable()).toBe(false);

      output.play('next');
      expect(audio().getAttribute('src')).toBe('next');
    });

    it('a preview refused before the cue does not flag the cue as blocked', async () => {
      let refuse: (reason: Error) => void = () => {};
      const { output, play } = setup();
      play.mockImplementationOnce(
        () =>
          new Promise<void>((_, reject) => {
            refuse = reject;
          }),
      );
      output.play('preview');
      output.cue('/sounds/correct.wav');

      refuse(new DOMException('blocked', 'NotAllowedError'));
      await settle();

      expect(output.blocked()).toBe(false);
    });
  });

  it('tracks progress and seeks', () => {
    const { output, audio } = setup();
    output.play('a');
    Object.defineProperty(audio(), 'duration', { configurable: true, value: 30 });
    audio().currentTime = 12;
    audio().dispatchEvent(new Event('loadedmetadata'));

    expect(output.duration()).toBe(30);
    expect(output.elapsed()).toBe(12);

    output.seek(20);
    expect(audio().currentTime).toBe(20);
    expect(output.elapsed()).toBe(20);
  });
});
