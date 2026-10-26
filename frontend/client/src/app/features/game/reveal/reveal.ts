import { Component, computed, input } from '@angular/core';
import { Panel } from '../../../shared/ui/panel/panel';
import { Stamp } from '../../../shared/ui/stamp/stamp';
import { PlayerDto, RoundResolvedEvent } from '../../../core/api/contract';

/**
 * Shows a resolved round. Its only data source is the `reveal` input, which the orchestrator fills
 * from `RoundResolved`: the UI-layer echo of the anti-cheat invariant (spec §7.2, §9) that nothing
 * about the track exists on the client before the server reveals it.
 */
@Component({
  selector: 'app-reveal',
  imports: [Panel, Stamp],
  styleUrl: './reveal.css',
  template: `
    @if (reveal(); as r) {
      <section appPanel class="reveal">
        <p class="year">{{ r.track.releaseYear }}</p>
        <p class="title">{{ r.track.title }}</p>
        <p class="artist">{{ r.track.artist }}</p>
        <p class="outcome" data-testid="outcome" [attr.data-outcome]="r.outcome" role="status">
          <app-stamp
            size="sm"
            aria-hidden="true"
            [verdict]="r.outcome === 'Correct' ? 'correct' : 'wrong'"
          />
          <span class="outcome-text">{{
            r.outcome === 'Correct' ? correctLabel : incorrectLabel
          }}</span>
        </p>
        @if (winnerName(); as name) {
          <p class="award" i18n>{{ name }} keeps the card</p>
        }
        @if (r.tokenAwarded) {
          <p class="award" data-testid="token" i18n>🪙 Token earned for naming the track!</p>
        }
      </section>
    }
  `,
})
export class Reveal {
  protected readonly correctLabel = $localize`✓ Correct`;
  protected readonly incorrectLabel = $localize`✗ Incorrect`;
  readonly reveal = input.required<RoundResolvedEvent | null>();
  readonly players = input.required<readonly PlayerDto[]>();

  protected readonly winnerName = computed(() => {
    const id = this.reveal()?.awardedToPlayerId;
    return id ? (this.players().find((p) => p.playerId === id)?.displayName ?? null) : null;
  });
}
