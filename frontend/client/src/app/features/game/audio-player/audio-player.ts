import { Component, DestroyRef, computed, effect, inject, input, untracked } from '@angular/core';
import { API_BASE } from '../../../core/api/api-base';
import { REST } from '../../../core/api/contract';
import { AudioOutput } from '../../../core/audio/audio-output.service';
import { Button } from '../../../shared/ui/button/button';
import { Icon } from '../../../shared/ui/icon/icon';
import { PlaybackProgress } from '../../../shared/ui/playback-progress/playback-progress';
import { Panel } from '../../../shared/ui/panel/panel';

/**
 * The round's track, playing by default through the shared `AudioOutput`, with a mute toggle and progress.
 * Failed loads leave placement available.
 */
@Component({
  selector: 'app-audio-player',
  imports: [Button, Icon, Panel, PlaybackProgress],
  styleUrl: './audio-player.css',
  template: `
    @if (output.unavailable()) {
      <p appPanel class="unavailable" data-testid="audio-unavailable" role="status">
        Audio unavailable — you can still place the card.
      </p>
    } @else {
      <div appPanel tone="cyan" class="player">
        <button
          appButton
          type="button"
          class="toggle"
          data-testid="mute-toggle"
          [attr.aria-label]="output.audible() ? 'Mute music' : 'Unmute music'"
          (click)="output.toggleMute()"
        >
          <app-icon [name]="output.audible() ? 'sound' : 'muted'" />
        </button>
        <app-playback-progress
          [duration]="output.duration()"
          [elapsed]="output.elapsed()"
          (elapsedChange)="output.seek($event)"
        />
        @if (output.blocked() && !output.muted()) {
          <p class="hint" data-testid="audio-blocked" role="status">Tap anywhere to hear the music.</p>
        }
      </div>
    }
  `,
})
export class AudioPlayer {
  readonly token = input.required<string>();
  protected readonly output = inject(AudioOutput);
  private readonly apiBase = inject(API_BASE);
  private readonly track = computed(() => `${this.apiBase}${REST.audio(this.token())}`);

  constructor() {
    effect(() => {
      const track = this.track();
      untracked(() => this.output.play(track));
    });
    inject(DestroyRef).onDestroy(() => this.output.stop(this.track()));
  }
}
