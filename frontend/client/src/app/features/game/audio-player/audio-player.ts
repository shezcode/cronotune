import {
  Component,
  DestroyRef,
  ElementRef,
  computed,
  effect,
  inject,
  input,
  signal,
  viewChild,
} from '@angular/core';
import { API_BASE } from '../../../core/api/api-base';
import { REST } from '../../../core/api/contract';
import { Button } from '../../../shared/ui/button/button';
import { Icon } from '../../../shared/ui/icon/icon';
import { Panel } from '../../../shared/ui/panel/panel';

/** Opaque-token audio with custom controls. Failed loads leave placement available. */
@Component({
  selector: 'app-audio-player',
  imports: [Button, Icon, Panel],
  styleUrl: './audio-player.css',
  template: `
    <audio
      #player
      (error)="failed()"
      (play)="playing.set(true)"
      (pause)="playing.set(false)"
      (ended)="playing.set(false)"
      (timeupdate)="updateProgress()"
      (durationchange)="updateProgress()"
      (loadedmetadata)="updateProgress()"
    ></audio>
    @if (unavailable()) {
      <p appPanel class="unavailable" data-testid="audio-unavailable" role="status">
        Audio unavailable — you can still place the card.
      </p>
    } @else {
      <div appPanel tone="cyan" class="player">
        <button
          appButton
          type="button"
          class="toggle"
          [attr.aria-label]="playing() ? 'Pause music' : 'Play music'"
          (click)="toggle()"
        >
          <app-icon [name]="playing() ? 'pause' : 'play'" />
        </button>
        <input
          class="progress"
          type="range"
          aria-label="Audio progress"
          min="0"
          [max]="duration()"
          step="0.1"
          [value]="elapsed()"
          [disabled]="duration() === 0"
          [style.--progress]="progress() + '%'"
          [attr.aria-valuetext]="elapsed().toFixed(0) + ' of ' + duration().toFixed(0) + ' seconds'"
          (input)="seek($event)"
        />
        @if (needsUserGesture()) {
          <button appButton type="button" class="tap" data-testid="tap-to-start" (click)="start()">
            Tap to start the music
          </button>
        }
      </div>
    }
  `,
})
export class AudioPlayer {
  readonly token = input.required<string>();
  private readonly audio = viewChild.required<ElementRef<HTMLAudioElement>>('player');
  private readonly apiBase = inject(API_BASE);
  protected readonly needsUserGesture = signal(false);
  protected readonly unavailable = signal(false);
  protected readonly playing = signal(false);
  protected readonly duration = signal(0);
  protected readonly elapsed = signal(0);
  protected readonly progress = computed(() =>
    this.duration() > 0 ? (100 * this.elapsed()) / this.duration() : 0,
  );

  constructor() {
    inject(DestroyRef).onDestroy(() => this.audio().nativeElement.pause());
    effect((onCleanup) => {
      const el = this.audio().nativeElement;
      let current = true;
      onCleanup(() => {
        current = false;
      });
      this.needsUserGesture.set(false);
      this.unavailable.set(false);
      this.playing.set(false);
      this.duration.set(0);
      this.elapsed.set(0);
      el.src = `${this.apiBase}${REST.audio(this.token())}`;
      el.load();
      el.play().then(
        () => {
          if (current) this.playing.set(true);
        },
        () => {
          if (current && !this.unavailable()) this.needsUserGesture.set(true);
        },
      );
    });
  }

  protected failed(): void {
    this.needsUserGesture.set(false);
    this.playing.set(false);
    this.unavailable.set(true);
  }

  protected toggle(): void {
    if (this.playing()) this.audio().nativeElement.pause();
    else this.start();
  }

  protected updateProgress(): void {
    const el = this.audio().nativeElement;
    this.duration.set(Number.isFinite(el.duration) ? Math.max(0, el.duration) : 0);
    this.elapsed.set(Number.isFinite(el.currentTime) ? Math.max(0, el.currentTime) : 0);
  }

  protected seek(event: Event): void {
    this.audio().nativeElement.currentTime = Number((event.target as HTMLInputElement).value);
    this.updateProgress();
  }

  protected start(): void {
    const token = this.token();
    this.audio()
      .nativeElement.play()
      .then(
        () => {
          if (token !== this.token()) return;
          this.playing.set(true);
          this.needsUserGesture.set(false);
        },
        () => {
          if (token === this.token()) this.failed();
        },
      );
  }
}
