import { Component, computed, input } from '@angular/core';
import { PlayerDto, RoundResolvedEvent } from '../../../core/api/contract';

/**
 * Shows a resolved round. Its only data source is the `reveal` input, which the orchestrator fills
 * from `RoundResolved`: the UI-layer echo of the anti-cheat invariant (spec §7.2, §9) that nothing
 * about the track exists on the client before the server reveals it.
 */
@Component({
  selector: 'app-reveal',
  styleUrl: './reveal.css',
  template: `
    @if (reveal(); as r) {
      <section class="reveal" aria-live="polite">
        <p class="year">{{ r.track.releaseYear }}</p>
        <p class="title">{{ r.track.title }}</p>
        <p class="artist">{{ r.track.artist }}</p>
        <p class="outcome" data-testid="outcome" [attr.data-outcome]="r.outcome" role="status">
          {{ r.outcome === 'Correct' ? '✓ Correct' : '✗ Incorrect' }}
        </p>
        @if (winnerName(); as name) {
          <p>{{ name }} keeps the card</p>
        }
        @if (r.tokenAwarded) {
          <p data-testid="token">🪙 Token earned for naming the track!</p>
        }
      </section>
    }
  `,
})
export class Reveal {
  readonly reveal = input.required<RoundResolvedEvent | null>();
  readonly players = input.required<readonly PlayerDto[]>();

  protected readonly winnerName = computed(() => {
    const id = this.reveal()?.awardedToPlayerId;
    return id ? (this.players().find((p) => p.playerId === id)?.displayName ?? null) : null;
  });
}
