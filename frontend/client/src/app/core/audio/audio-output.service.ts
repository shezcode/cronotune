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
  private readonly context: AudioContext | null;
  private readonly gain: GainNode | null;
  private readonly storage: Storage | null;
  private readonly _volume = signal(50);
  readonly volume = this._volume.asReadonly();
  /** The track a round asked for; null between rounds. */
  private track: string | null = null;
  private request = 0;
  /** An audible play has succeeded on this element, so the browser lets it play unprompted. */
  private unlocked = false;
  private unlocking = false;

  private readonly _muted = signal(false);
  private readonly _paused = signal(false);
  private readonly _blocked = signal(false);
  private readonly contextBlocked = signal(false);
  private readonly _unavailable = signal(false);
  private readonly _duration = signal(0);
  private readonly _elapsed = signal(0);
  readonly muted = this._muted.asReadonly();
  /** The player paused the track; only resuming it plays it again, not any tap. */
  readonly paused = this._paused.asReadonly();
  /** The browser refused to play the track, or something like a phone call paused it; a tap resumes it. */
  readonly blocked = computed(() => !this._paused() && (this._blocked() || this.contextBlocked()));
  readonly unavailable = this._unavailable.asReadonly();
  readonly duration = this._duration.asReadonly();
  readonly elapsed = this._elapsed.asReadonly();
  /** The track is playing out loud: neither muted by the player nor blocked by the browser. */
  readonly audible = computed(() => !this._muted() && this._volume() > 0 && !this.blocked());

  constructor() {
    const document = inject(DOCUMENT);
    this.el = document.createElement('audio');
    let storage: Storage | null = null;
    try {
      storage = document.defaultView?.localStorage ?? null;
      const saved = storage?.getItem('cronotune.personal-volume');
      if (saved !== null && saved !== undefined && saved.trim() !== '') {
        const value = Number(saved);
        if (Number.isFinite(value) && value >= 0 && value <= 100) this._volume.set(value);
      }
    } catch {
      /* Storage is optional; the signal retains the preference for this visit. */
    }
    this.storage = storage;
    // Route the existing element (including its silent unlock clip and cues) through one gain.
    // HTMLMediaElement.volume alone is ignored by iOS Safari.
    const AudioContextClass = document.defaultView?.AudioContext;
    this.context = AudioContextClass ? new AudioContextClass() : null;
    this.gain = this.context?.createGain() ?? null;
    if (this.context && this.gain) {
      this.gain.gain.value = this._volume() / 100;
      this.context.createMediaElementSource(this.el).connect(this.gain);
      this.gain.connect(this.context.destination);
      this.context.addEventListener('statechange', () => {
        this.contextBlocked.set(this.context?.state !== 'running' && this.track !== null);
      });
    }
    this.applyVolume();
    this.el.addEventListener('error', () => {
      if (this.track !== null) this._unavailable.set(true);
    });
    // Its own pauses come with no track or the player's pause, and a track that ends is done, so any other
    // pause is an interruption.
    this.el.addEventListener('pause', () => {
      if (this.track !== null && !this.el.ended && !this._paused()) this._blocked.set(true);
    });
    for (const type of ['timeupdate', 'durationchange', 'loadedmetadata']) {
      this.el.addEventListener(type, () => this.updateProgress());
    }
    const onGesture = () => this.onGesture();
    for (const type of GESTURES)
      document.addEventListener(type, onGesture, { capture: true, passive: true });
    inject(DestroyRef).onDestroy(() => {
      for (const type of GESTURES) document.removeEventListener(type, onGesture, { capture: true });
      this.el.pause();
      void this.context?.close().catch(() => undefined);
    });
  }

  play(track: string): void {
    this.track = track;
    this._paused.set(false);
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
    this._paused.set(false);
    this._blocked.set(false);
    this.contextBlocked.set(false);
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
    if (this._muted() || this._volume() === 0) return;
    this.track = null;
    this.request++;
    this._paused.set(false);
    this._blocked.set(false);
    this.el.src = clip;
    this.el.load();
    // An unlock attempt of its own, so a tap while it starts does not swap it for the silent clip.
    this.unlocking = true;
    this.resumeContext();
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
    if (!mute && this._volume() === 0) this.setVolume(50);
    this._muted.set(mute);
    this.el.muted = mute;
    this.applyVolume();
    this.resumeContext();
    if (!mute && this._blocked()) this.attempt();
  }

  /** Pauses the track where it is, or starts it again; a blocked track is not playing, so this starts it. */
  togglePause(): void {
    if (this.track === null) return;
    if (this._paused() || this.blocked()) {
      this._paused.set(false);
      this.attempt();
      return;
    }
    this._paused.set(true);
    this.request++; // a play still settling must not report the paused track as blocked
    this._blocked.set(false);
    this.el.pause();
  }

  setVolume(value: number): void {
    if (!Number.isFinite(value)) return;
    this._volume.set(Math.min(100, Math.max(0, value)));
    if (this._volume() > 0) {
      this._muted.set(false);
      this.el.muted = false;
    }
    this.applyVolume();
    try {
      this.storage?.setItem('cronotune.personal-volume', String(this._volume()));
    } catch {
      /* In-memory fallback. */
    }
  }

  private applyVolume(): void {
    const level = this._muted() ? 0 : this._volume() / 100;
    if (this.gain) this.gain.gain.value = level;
    else this.el.volume = level;
  }

  private resumeContext(): void {
    if (this.context && this.context.state !== 'running') {
      this.contextBlocked.set(this.track !== null);
      void this.context.resume().then(
        () => {
          if (this.context?.state === 'running') this.contextBlocked.set(false);
        },
        () => {
          if (this.track !== null) this.contextBlocked.set(true);
        },
      );
    }
  }

  seek(seconds: number): void {
    this.el.currentTime = seconds;
    this.updateProgress();
  }

  private onGesture(): void {
    this.resumeContext();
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
    this.resumeContext();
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
