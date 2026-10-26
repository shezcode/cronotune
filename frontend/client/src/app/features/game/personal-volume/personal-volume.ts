import { Component, inject } from '@angular/core';
import { Button } from '../../../shared/ui/button/button';
import { AudioOutput } from '../../../core/audio/audio-output.service';

@Component({
  selector: 'app-personal-volume',
  imports: [Button],
  template: `
    <div class="volume">
      <button
        appButton
        type="button"
        (click)="output.toggleMute()"
        [attr.aria-label]="output.audible() ? 'Mute audio' : 'Unmute audio'"
      >
        {{ output.audible() ? 'Mute' : 'Unmute' }}
      </button>
      <label>
        <span class="caption">Personal volume</span>
        <input
          #slider
          type="range"
          min="0"
          max="100"
          step="1"
          [value]="output.volume()"
          [attr.aria-valuetext]="output.volume() + '%'"
          (input)="output.setVolume(+slider.value)"
        />
        <span aria-hidden="true">{{ output.volume() }}%</span>
      </label>
    </div>
  `,
  styles: `
    :host {
      display: block;
      box-sizing: border-box;
      width: 100%;
      max-width: 440px;
      padding: 0 var(--space-4) var(--space-2);
    }
    .volume {
      display: grid;
      grid-template-columns: auto minmax(0, 1fr);
      align-items: center;
      gap: var(--space-3);
    }
    label {
      display: grid;
      grid-template-columns: minmax(0, 1fr) auto;
      align-items: center;
      column-gap: var(--space-3);
      font-weight: 700;
    }
    .caption {
      grid-column: 1 / -1;
    }
    input {
      min-height: 44px;
      width: 100%;
      min-width: 0;
      accent-color: var(--ink);
    }
    span {
      min-width: 4ch;
      font-variant-numeric: tabular-nums;
    }
  `,
})
export class PersonalVolume {
  protected readonly output = inject(AudioOutput);
}
