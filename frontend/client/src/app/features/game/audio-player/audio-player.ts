import {
  Component,
  DestroyRef,
  ElementRef,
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
import { PlaybackProgress } from '../../../shared/ui/playback-progress/playback-progress';
import { Panel } from '../../../shared/ui/panel/panel';

/** Opaque-token audio with custom controls. Failed loads leave placement available. */
@Component({
  selector: 'app-audio-player',
  imports: [Button, Icon, Panel, PlaybackProgress],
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
        <app-playback-progress
          [duration]="duration()"
          [elapsed]="elapsed()"
          (elapsedChange)="seek($event)"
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
  private playRequest = 0;

  constructor() {
    inject(DestroyRef).onDestroy(() => {
      this.playRequest++;
      this.audio().nativeElement.pause();
    });
    effect((onCleanup) => {
      const el = this.audio().nativeElement;
      onCleanup(() => {
        this.playRequest++;
      });
      this.needsUserGesture.set(false);
      this.unavailable.set(false);
      this.playing.set(false);
      this.duration.set(0);
      this.elapsed.set(0);
      el.src = `${this.apiBase}${REST.audio(this.token())}`;
      el.load();
      this.requestPlayback(false);
    });
  }

  protected failed(): void {
    this.needsUserGesture.set(false);
    this.playing.set(false);
    this.unavailable.set(true);
  }

  protected toggle(): void {
    if (this.playing()) {
      this.playRequest++;
      this.audio().nativeElement.pause();
    } else this.start();
  }

  protected updateProgress(): void {
    const el = this.audio().nativeElement;
    this.duration.set(Number.isFinite(el.duration) ? Math.max(0, el.duration) : 0);
    this.elapsed.set(Number.isFinite(el.currentTime) ? Math.max(0, el.currentTime) : 0);
  }

  protected seek(seconds: number): void {
    this.audio().nativeElement.currentTime = seconds;
    this.updateProgress();
  }

  protected start(): void {
    this.requestPlayback(true);
  }

  private requestPlayback(userInitiated: boolean): void {
    const request = ++this.playRequest;
    this.audio()
      .nativeElement.play()
      .then(
        () => {
          if (request !== this.playRequest || this.unavailable()) return;
          this.playing.set(true);
          this.needsUserGesture.set(false);
        },
        () => {
          if (request !== this.playRequest || this.unavailable()) return;
          if (userInitiated) this.failed();
          else this.needsUserGesture.set(true);
        },
      );
  }
}
