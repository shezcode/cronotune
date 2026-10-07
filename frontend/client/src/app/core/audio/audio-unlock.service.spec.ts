import { TestBed } from '@angular/core/testing';
import { AudioUnlockService } from './audio-unlock.service';

function stubAudio(play: () => Promise<void>) {
  const instances: { src: string; play: () => Promise<void> }[] = [];
  vi.stubGlobal(
    'Audio',
    class {
      src: string;
      play = vi.fn(play);
      constructor(src: string) {
        this.src = src;
        instances.push(this);
      }
    },
  );
  return instances;
}

describe('AudioUnlockService', () => {
  afterEach(() => vi.unstubAllGlobals());

  it('starts locked and unlocks after a gesture-driven silent play', async () => {
    const played = stubAudio(() => Promise.resolve());
    const service = TestBed.inject(AudioUnlockService);
    expect(service.unlocked()).toBe(false);

    await service.unlock();

    expect(played).toHaveLength(1);
    expect(played[0].play).toHaveBeenCalled();
    expect(service.unlocked()).toBe(true);
  });

  it('stays locked when the browser still refuses to play', async () => {
    stubAudio(() => Promise.reject(new Error('NotAllowedError')));
    const service = TestBed.inject(AudioUnlockService);

    await service.unlock();

    expect(service.unlocked()).toBe(false);
  });
});
