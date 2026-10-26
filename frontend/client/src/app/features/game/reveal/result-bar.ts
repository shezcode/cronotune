import { Component, input } from '@angular/core';
import { RoundResolvedEvent } from '../../../core/api/contract';

/**
 * A resolved round summed up at the bottom of the timeline, where the player just placed the card, so
 * they see the result without scrolling back up to the reveal. Hidden from screen readers: the
 * reveal panel already announces it.
 */
@Component({
  selector: 'app-result-bar',
  styleUrl: './result-bar.css',
  template: `
    @if (reveal(); as r) {
      <div class="bar" data-testid="result-bar" [attr.data-outcome]="r.outcome" aria-hidden="true">
        <p class="verdict">
          <span>{{ r.outcome === 'Correct' ? correctLabel : incorrectLabel }}</span>
          <span class="year">{{ r.track.releaseYear }}</span>
        </p>
        <p class="track" translate="no">{{ r.track.title }} – {{ r.track.artist }}</p>
      </div>
    }
  `,
})
export class ResultBar {
  protected readonly correctLabel = $localize`✓ Correct`;
  protected readonly incorrectLabel = $localize`✗ Incorrect`;
  readonly reveal = input.required<RoundResolvedEvent | null>();
}
