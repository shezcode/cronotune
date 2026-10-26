import { Component, computed, inject, input } from '@angular/core';
import { Button } from '../../../shared/ui/button/button';
import { Icon } from '../../../shared/ui/icon/icon';
import { AudioOutput } from '../../../core/audio/audio-output.service';

/**
 * The player's own volume strip: mute, a labelled range and the level, reading 0% while muted. `attached`
 * joins it to the bottom of the audio player; otherwise it stands as its own panel.
 */
@Component({
  selector: 'app-personal-volume',
  imports: [Button, Icon],
  host: { '[class.attached]': 'attached()' },
  template: `
    <button
      appButton
      type="button"
      class="mute"
      [class.muted]="!output.audible()"
      (click)="output.toggleMute()"
      [attr.aria-label]="output.audible() ? muteAudioLabel : unmuteAudioLabel"
    >
      <app-icon [name]="output.audible() ? 'sound' : 'muted'" />
    </button>
    <label>
      <span class="caption" i18n><span class="visually-hidden">Personal </span>volume</span>
      <span class="level" aria-hidden="true">{{ level() }}%</span>
      <input
        #slider
        type="range"
        min="0"
        max="100"
        step="1"
        [value]="level()"
        [style.--level]="level() + '%'"
        [attr.aria-valuetext]="level() + '%'"
        (input)="output.setVolume(+slider.value)"
      />
    </label>
  `,
  styles: `
    :host {
      display: flex;
      align-items: center;
      gap: var(--space-3);
      box-sizing: border-box;
      min-width: 0;
      padding: var(--space-3) var(--space-4);
      color: var(--ink);
      background: var(--surface-raised);
      border: var(--border);
      border-radius: var(--radius);
      box-shadow: var(--shadow-hard-lg);
    }

    :host(.attached) {
      border-top: none;
    }

    .mute {
      flex: none;
      width: 44px;
      height: 44px;
      padding: 0;
      font-size: 22px;
    }

    .mute.muted {
      background: var(--accent-yellow);
    }

    /* The caption and level share a row above a full-width slider. */
    label {
      flex: 1;
      display: grid;
      grid-template-columns: minmax(0, 1fr) auto;
      align-items: baseline;
      row-gap: var(--space-2);
      min-width: 0;
    }

    .caption,
    .level {
      font-size: var(--text-xs);
      font-weight: var(--font-weight-bold);
      letter-spacing: 0.08em;
    }

    .level {
      font-variant-numeric: tabular-nums;
    }

    .caption {
      text-transform: uppercase;
    }

    /* A 24px target, the thumb's height, around a 16px track. The fill stops at the thumb's centre, which
       travels half a thumb in from either end. */
    input {
      --thumb: 16px;
      grid-column: 1 / -1;
      min-width: 0;
      height: 24px;
      margin: 0;
      appearance: none;
      background: transparent;
      cursor: pointer;
    }

    input::-webkit-slider-runnable-track {
      height: 16px;
      box-sizing: border-box;
      border: var(--border);
      background: linear-gradient(
        to right,
        var(--accent-primary) calc(var(--thumb) / 2 + (100% - var(--thumb)) * var(--level) / 100%),
        var(--surface-page) 0
      );
    }

    input::-webkit-slider-thumb {
      appearance: none;
      width: var(--thumb);
      height: 24px;
      margin-top: -7px;
      box-sizing: border-box;
      border: var(--border);
      background: var(--accent-yellow);
    }

    input::-moz-range-track {
      height: 16px;
      box-sizing: border-box;
      border: var(--border);
      background: var(--surface-page);
    }

    input::-moz-range-progress {
      height: 10px;
      background: var(--accent-primary);
    }

    input::-moz-range-thumb {
      width: 10px;
      height: 18px;
      border: var(--border);
      border-radius: 0;
      background: var(--accent-yellow);
    }

    .visually-hidden {
      position: absolute;
      width: 1px;
      height: 1px;
      overflow: hidden;
      clip-path: inset(50%);
      white-space: nowrap;
    }
  `,
})
export class PersonalVolume {
  protected readonly muteAudioLabel = $localize`Mute audio`;
  protected readonly unmuteAudioLabel = $localize`Unmute audio`;
  /** Sits flush under the audio player, sharing its border. */
  readonly attached = input(false);

  protected readonly output = inject(AudioOutput);
  /** What is heard: the kept level, or 0 while muted. */
  protected readonly level = computed(() => (this.output.muted() ? 0 : this.output.volume()));
}
