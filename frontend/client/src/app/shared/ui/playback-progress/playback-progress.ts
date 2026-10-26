import { Component, computed, input, model } from '@angular/core';

/** A labelled native seek control: pointer, touch and keyboard share the same elapsed seconds. */
@Component({
  selector: 'app-playback-progress',
  styleUrl: './playback-progress.css',
  template: `
    <input
      type="range"
      aria-label="Audio progress"
      min="0"
      [max]="duration()"
      step="0.1"
      [value]="elapsed()"
      [disabled]="duration() <= 0"
      [style.--progress]="progress() + '%'"
      [attr.aria-valuetext]="elapsed().toFixed(0) + ' of ' + duration().toFixed(0) + ' seconds'"
      (input)="seek($event)"
      i18n-aria-label
    />
  `,
})
export class PlaybackProgress {
  readonly duration = input.required<number>();
  readonly elapsed = model(0);

  protected readonly progress = computed(() =>
    this.duration() > 0 ? Math.min(100, Math.max(0, (100 * this.elapsed()) / this.duration())) : 0,
  );

  protected seek(event: Event): void {
    this.elapsed.set(Number((event.target as HTMLInputElement).value));
  }
}
