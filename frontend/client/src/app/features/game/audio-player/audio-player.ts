import { Component, DestroyRef, computed, effect, inject, input, untracked } from '@angular/core';
import { API_BASE } from '../../../core/api/api-base';
import { REST } from '../../../core/api/contract';
import { AudioOutput } from '../../../core/audio/audio-output.service';
import { Button } from '../../../shared/ui/button/button';
import { Icon } from '../../../shared/ui/icon/icon';
import { PlaybackProgress } from '../../../shared/ui/playback-progress/playback-progress';
import { Panel } from '../../../shared/ui/panel/panel';

/**
 * The round's track, playing by default through the shared `AudioOutput`, with play/pause and progress; the
 * board puts the personal volume right under it. Failed loads leave placement available.
 */
@Component({
  selector: 'app-audio-player',
  imports: [Button, Icon, Panel, PlaybackProgress],
  styleUrl: './audio-player.css',
  template: `
    @if (output.unavailable()) {
      <p appPanel class="unavailable" data-testid="audio-unavailable" role="status" i18n>
        Audio unavailable — you can still place the card.
      </p>
    } @else {
      <div appPanel tone="cyan" class="player">
        <button
          appButton
          type="button"
          class="toggle"
          data-testid="play-toggle"
          [attr.aria-label]="stopped() ? playMusicLabel : pauseMusicLabel"
          (click)="output.togglePause()"
        >
          <app-icon [name]="stopped() ? 'play' : 'pause'" />
        </button>
        <app-playback-progress
          [duration]="output.duration()"
          [elapsed]="output.elapsed()"
          (elapsedChange)="output.seek($event)"
        />
        @if (output.blocked() && !output.muted()) {
          <p class="hint" data-testid="audio-blocked" role="status" i18n>
            Tap anywhere to hear the music.
          </p>
        }
      </div>
    }
  `,
})
export class AudioPlayer {
  protected readonly playMusicLabel = $localize`Play music`;
  protected readonly pauseMusicLabel = $localize`Pause music`;
  readonly token = input.required<string>();
  protected readonly output = inject(AudioOutput);
  private readonly apiBase = inject(API_BASE);
  private readonly track = computed(() => `${this.apiBase}${REST.audio(this.token())}`);
  /** Not playing, whether the player paused it or the browser holds it back: the toggle offers to play. */
  protected readonly stopped = computed(() => this.output.paused() || this.output.blocked());

  constructor() {
    effect(() => {
      const track = this.track();
      untracked(() => this.output.play(track));
    });
    inject(DestroyRef).onDestroy(() => this.output.stop(this.track()));
  }
}
