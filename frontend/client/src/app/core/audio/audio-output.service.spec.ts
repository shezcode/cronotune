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
  beforeEach(() => localStorage.clear());
  afterEach(() => {
    vi.restoreAllMocks();
    vi.unstubAllGlobals();
  });

  it('plays a track on its one element, audibly by default', async () => {
    const { output, audio, load, play } = setup();

    output.play('https://api.example.com/api/audio/tok-1');
    await settle();

    expect(audio().getAttribute('src')).toBe('https://api.example.com/api/audio/tok-1');
    expect(load).toHaveBeenCalledOnce();
    expect(play).toHaveBeenCalledOnce();
    expect(output.audible()).toBe(true);
    expect(audio().volume).toBe(0.5);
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
    const { output } = setup(() =>
      Promise.reject(new DOMException('bad source', 'NotSupportedError')),
    );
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

  it('pausing holds the track without reporting it blocked, until the player resumes it', async () => {
    const { output, audio, play, pause, tapAnywhere } = setup();
    output.play('a');
    await settle();

    output.togglePause();
    audio().dispatchEvent(new Event('pause'));
    expect(output.paused()).toBe(true);
    expect(pause).toHaveBeenCalledOnce();
    expect(output.blocked()).toBe(false);

    await tapAnywhere();
    await settle();
    expect(play).toHaveBeenCalledOnce();

    output.togglePause();
    await settle();
    expect(output.paused()).toBe(false);
    expect(play).toHaveBeenCalledTimes(2);
  });

  it('a blocked track is not playing, so the toggle starts it rather than pausing it', async () => {
    const { output, play, pause } = setup(blocked);
    output.play('a');
    await settle();
    expect(output.blocked()).toBe(true);
    play.mockResolvedValue();

    output.togglePause();
    await settle();

    expect(pause).not.toHaveBeenCalled();
    expect(output.paused()).toBe(false);
    expect(output.audible()).toBe(true);
  });

  it('the next track plays even if the last one was paused', async () => {
    const { output, play } = setup();
    output.play('a');
    await settle();
    output.togglePause();

    output.play('b');
    await settle();

    expect(output.paused()).toBe(false);
    expect(play).toHaveBeenCalledTimes(2);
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
      expect(play.mock.contexts[0]).toHaveProperty(
        'src',
        expect.stringMatching(/^data:audio\/wav/),
      );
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

describe('personal volume', () => {
  const gain = { gain: { value: 1 }, connect: vi.fn() };
  let context: {
    state: string;
    resume: ReturnType<typeof vi.fn>;
    close: ReturnType<typeof vi.fn>;
    createMediaElementSource: ReturnType<typeof vi.fn>;
    addEventListener: ReturnType<typeof vi.fn>;
  };
  beforeEach(() => {
    localStorage.clear();
    gain.gain.value = 1;
    context = {
      state: 'suspended',
      resume: vi.fn(async () => {
        context.state = 'running';
      }),
      close: vi.fn(async () => {}),
      createMediaElementSource: vi.fn(() => ({ connect: vi.fn() })),
      addEventListener: vi.fn(),
    };
    vi.stubGlobal(
      'AudioContext',
      class {
        constructor() {
          return Object.assign(context, { createGain: () => gain, destination: {} });
        }
      },
    );
  });
  afterEach(() => {
    vi.restoreAllMocks();
    vi.unstubAllGlobals();
    localStorage.clear();
  });

  it('attenuates before the first playback and shares the gain with previews and both cues', async () => {
    const { output, audio, tapAnywhere } = setup();
    expect(output.volume()).toBe(50);
    expect(gain.gain.value).toBe(0.5);
    await tapAnywhere();
    expect(context.resume).toHaveBeenCalled();
    output.play('preview');
    output.setVolume(23);
    expect(gain.gain.value).toBe(0.23);
    output.cue('/sounds/outcome-correct.mp3');
    expect(gain.gain.value).toBe(0.23);
    output.setVolume(71);
    expect(gain.gain.value).toBe(0.71);
    output.cue('/sounds/outcome-incorrect.mp3');
    expect(gain.gain.value).toBe(0.71);
    expect(context.createMediaElementSource).toHaveBeenCalledExactlyOnceWith(audio());
  });

  it.each(['27', '0', '100'])('restores %s before playing', (saved) => {
    localStorage.setItem('cronotune.personal-volume', saved);
    const { output } = setup();
    expect(output.volume()).toBe(Number(saved));
    expect(gain.gain.value).toBe(Number(saved) / 100);
  });

  it.each(['', 'oops', '-1', '101', 'NaN', '{}'])('defaults malformed preference %s', (saved) => {
    localStorage.setItem('cronotune.personal-volume', saved);
    expect(setup().output.volume()).toBe(50);
  });

  it('persists changes and preserves selected level through mute, but resets zero to 50 on unmute', () => {
    const { output } = setup();
    output.setVolume(32);
    expect(localStorage.getItem('cronotune.personal-volume')).toBe('32');
    output.toggleMute();
    expect(output.volume()).toBe(32);
    expect(gain.gain.value).toBe(0);
    output.toggleMute();
    expect(gain.gain.value).toBe(0.32);
    output.toggleMute();
    output.setVolume(12);
    expect(output.muted()).toBe(false);
    expect(gain.gain.value).toBe(0.12);
    output.setVolume(0);
    expect(gain.gain.value).toBe(0);
    output.toggleMute();
    expect(output.volume()).toBe(50);
    expect(gain.gain.value).toBe(0.5);
  });

  it('retains the in-memory preference when reading and writing storage throw', () => {
    vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
      throw new Error('denied');
    });
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new Error('quota');
    });
    const { output } = setup();
    expect(output.volume()).toBe(50);
    output.setVolume(18);
    output.play('first');
    output.play('next');
    expect(output.volume()).toBe(18);
    expect(gain.gain.value).toBe(0.18);
  });

  it('uses memory when access to localStorage itself is denied', () => {
    vi.spyOn(window, 'localStorage', 'get').mockImplementation(() => {
      throw new Error('denied');
    });
    const { output } = setup();
    output.setVolume(41);
    output.play('preview');
    expect(gain.gain.value).toBe(0.41);
  });

  it('resuming the context cannot clear a separate media autoplay refusal', async () => {
    let resume = () => {};
    context.resume.mockImplementation(
      () =>
        new Promise<void>((resolve) => {
          resume = resolve;
        }),
    );
    const { output, play, tapAnywhere } = setup(blocked);
    output.play('preview');
    await settle();
    expect(output.blocked()).toBe(true);
    context.state = 'running';
    resume();
    await settle();
    expect(output.blocked()).toBe(true);
    play.mockResolvedValue();
    await tapAnywhere();
    expect(output.blocked()).toBe(false);
  });

  it('recovers an interrupted context on the next gesture with the selected gain', async () => {
    const { output, tapAnywhere } = setup();
    output.play('preview');
    await settle();
    output.setVolume(19);
    context.state = 'interrupted';
    context.addEventListener.mock.calls[0][1]();
    expect(output.blocked()).toBe(true);
    await tapAnywhere();
    expect(context.state).toBe('running');
    expect(gain.gain.value).toBe(0.19);
    expect(output.blocked()).toBe(false);
  });
});
