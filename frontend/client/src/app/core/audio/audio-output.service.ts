import { computed, DestroyRef, DOCUMENT, inject, Service, signal } from '@angular/core';

/** A 1-sample silent WAV, enough for the browser to count a play() on this element as a gesture's. */
const SILENT_WAV =
  'data:audio/wav;base64,UklGRiQAAABXQVZFZm10IBAAAAABAAEAQB8AAEAfAAABAAgAZGF0YQAAAAA=';

/** Events the browser counts as the user's gesture for its autoplay rules. */
const GESTURES = ['click', 'keydown', 'touchend'] as const;

/**
 * The game's one audio element, shared by every round. Browsers play sound only after a user gesture, and
 * iOS Safari counts that gesture per element, so a fresh element each round would stay blocked on phones.
 * The first tap anywhere unlocks this one (with a silent clip before round one), and later rounds play on it
 * unprompted. A browser that still blocks a track leaves it unheard until the next tap. Muting carries across
 * rounds.
 */
@Service()
export class AudioOutput {
  private readonly el: HTMLAudioElement;
  /** The track a round asked for; null between rounds. */
  private track: string | null = null;
  private request = 0;
  /** An audible play has succeeded on this element, so the browser lets it play unprompted. */
  private unlocked = false;
  private unlocking = false;

  private readonly _muted = signal(false);
  private readonly _blocked = signal(false);
  private readonly _unavailable = signal(false);
  private readonly _duration = signal(0);
  private readonly _elapsed = signal(0);
  readonly muted = this._muted.asReadonly();
  /** The browser refused to play the track, or something like a phone call paused it; a tap resumes it. */
  readonly blocked = this._blocked.asReadonly();
  readonly unavailable = this._unavailable.asReadonly();
  readonly duration = this._duration.asReadonly();
  readonly elapsed = this._elapsed.asReadonly();
  /** The track is playing out loud: neither muted by the player nor blocked by the browser. */
  readonly audible = computed(() => !this._muted() && !this._blocked());

  constructor() {
    const document = inject(DOCUMENT);
    this.el = document.createElement('audio');
    this.el.addEventListener('error', () => {
      if (this.track !== null) this._unavailable.set(true);
    });
    // Its own pauses come with no track, and a track that ends is done, so any other pause is an interruption.
    this.el.addEventListener('pause', () => {
      if (this.track !== null && !this.el.ended) this._blocked.set(true);
    });
    for (const type of ['timeupdate', 'durationchange', 'loadedmetadata']) {
      this.el.addEventListener(type, () => this.updateProgress());
    }
    const onGesture = () => this.onGesture();
    for (const type of GESTURES) document.addEventListener(type, onGesture, { capture: true, passive: true });
    inject(DestroyRef).onDestroy(() => {
      for (const type of GESTURES) document.removeEventListener(type, onGesture, { capture: true });
      this.el.pause();
    });
  }

  play(track: string): void {
    this.track = track;
    this._blocked.set(false);
    this._unavailable.set(false);
    this._duration.set(0);
    this._elapsed.set(0);
    this.el.src = track;
    this.el.load();
    this.attempt();
  }

  /** Stops `track`; a no-op once another round's track has taken over. */
  stop(track: string): void {
    if (track !== this.track) return;
    this.track = null;
    this.request++;
    this._blocked.set(false);
    this.el.pause();
    this.el.removeAttribute('src');
    this.el.load();
  }

  /**
   * Plays a short clip once in place of any track, unless the player muted. A clip is not a track: whatever
   * stops it (the browser refusing it, a failed load, an interruption) leaves it unheard, with nothing
   * reported and no retry on the next tap, and a late `stop` of the track it replaced leaves it playing.
   */
  cue(clip: string): void {
    if (this._muted()) return;
    this.track = null;
    this.request++;
    this._blocked.set(false);
    this.el.src = clip;
    this.el.load();
    // An unlock attempt of its own, so a tap while it starts does not swap it for the silent clip.
    this.unlocking = true;
    this.el.play().then(
      () => {
        this.unlocking = false;
        this.unlocked = true;
      },
      () => (this.unlocking = false), // a cue missed is not worth a hint
    );
  }

  /** Mutes what is audible; otherwise unmutes and, since this runs in a tap, retries a blocked track. */
  toggleMute(): void {
    const mute = this.audible();
    this._muted.set(mute);
    this.el.muted = mute;
    if (!mute && this._blocked()) this.attempt();
  }

  seek(seconds: number): void {
    this.el.currentTime = seconds;
    this.updateProgress();
  }

  private onGesture(): void {
    if (this.track !== null) {
      if (this._blocked() && !this._muted()) this.attempt();
      return;
    }
    // A touch fires touchend and then click; one silent play is enough.
    if (this.unlocked || this.unlocking) return;
    this.unlocking = true;
    const request = ++this.request;
    this.el.src = SILENT_WAV;
    // Unmuted even for a player who has muted: a muted play unlocks nothing, and the clip is silent anyway.
    this.el.muted = false;
    const done = (unlocked: boolean) => {
      this.unlocking = false;
      this.unlocked ||= unlocked;
      this.el.muted = this._muted();
    };
    this.el.play().then(
      () => {
        done(true);
        if (request === this.request) this.el.pause();
      },
      () => done(false), // still blocked; the next tap tries again
    );
  }

  private attempt(): void {
    const request = ++this.request;
    this.el.play().then(
      () => {
        // Muted playback needs no gesture, so it unlocks nothing.
        if (!this.el.muted) this.unlocked = true;
        if (request === this.request) this._blocked.set(false);
      },
      (error: unknown) => {
        const refused = error instanceof DOMException && error.name === 'NotAllowedError';
        if (refused && request === this.request && !this._unavailable()) this._blocked.set(true);
      },
    );
  }

  private updateProgress(): void {
    const el = this.el;
    this._duration.set(Number.isFinite(el.duration) ? Math.max(0, el.duration) : 0);
    this._elapsed.set(Number.isFinite(el.currentTime) ? Math.max(0, el.currentTime) : 0);
  }
}
