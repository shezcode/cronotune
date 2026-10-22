import { Service, signal } from '@angular/core';

/** A 1-sample silent WAV, enough for the browser to count a play() as the page's first audio gesture. */
const SILENT_WAV =
  'data:audio/wav;base64,UklGRiQAAABXQVZFZm10IBAAAAABAAEAQB8AAEAfAAABAAgAZGF0YQAAAAA=';

/**
 * Spec §10.5's "tap to start" gate: browsers block autoplay until the user has interacted, so the
 * lobby's ready and start buttons count as that tap before round one. Call `unlock()` from a click
 * handler; the player's own "Tap to start the music" covers a browser that still refuses.
 */
@Service()
export class AudioUnlockService {
  private readonly _unlocked = signal(false);
  readonly unlocked = this._unlocked.asReadonly();

  async unlock(): Promise<void> {
    try {
      await new Audio(SILENT_WAV).play();
      this._unlocked.set(true);
    } catch {
      // still blocked; the player falls back to its own tap
    }
  }
}
