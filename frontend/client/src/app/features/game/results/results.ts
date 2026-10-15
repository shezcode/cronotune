import { Component, computed, inject } from '@angular/core';
import { Router } from '@angular/router';
import { MatButtonModule } from '@angular/material/button';
import { SignalrService } from '../../../core/realtime/signalr.service';
import { GameStore } from '../../../state/game.store';

/** Minimal results view: the server's final standings (the store never computes a winner). */
@Component({
  selector: 'app-results',
  imports: [MatButtonModule],
  styleUrl: './results.css',
  template: `
    <main class="results">
      <h1>Game over</h1>
      @if (store.abandoned()) {
        <p data-testid="abandoned">The game was abandoned: too few players stayed connected.</p>
      } @else if (!hasResult()) {
        <p>The game is over. The final standings are not available.</p>
      } @else if (winnerName(); as name) {
        <p data-testid="winner">🏆 {{ name }} wins!</p>
      } @else {
        <p>The game ended without a winner.</p>
      }
      <ol>
        @for (s of standings(); track s.playerId) {
          <li data-testid="standing">{{ s.finalRank }}. {{ s.name }} — {{ s.cards }} cards</li>
        }
      </ol>
      <button matButton="filled" data-testid="home" (click)="home()">Back to home</button>
    </main>
  `,
})
export class Results {
  protected readonly store = inject(GameStore);
  private readonly hub = inject(SignalrService);
  private readonly router = inject(Router);

  private readonly nameOf = (id: string | null) =>
    this.store.players().find((p) => p.playerId === id)?.displayName ?? 'Unknown player';

  protected readonly hasResult = computed(() => this.store.result() !== null);
  protected readonly winnerName = computed(() => {
    const id = this.store.result()?.winnerId ?? null;
    return id ? this.nameOf(id) : null;
  });

  protected readonly standings = computed(() =>
    [...(this.store.result()?.finalStandings ?? [])]
      .sort((a, b) => a.finalRank - b.finalRank)
      .map((s) => ({ ...s, name: this.nameOf(s.playerId) })),
  );

  protected async home(): Promise<void> {
    await this.hub.disconnect();
    this.store.reset();
    await this.router.navigate(['/']);
  }
}
