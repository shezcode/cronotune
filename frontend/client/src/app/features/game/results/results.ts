import { Component, computed, effect, inject, input, signal } from '@angular/core';
import { Router } from '@angular/router';
import { Badge } from '../../../shared/ui/badge/badge';
import { Button } from '../../../shared/ui/button/button';
import { Icon } from '../../../shared/ui/icon/icon';
import { Panel, PanelTone } from '../../../shared/ui/panel/panel';
import { SignalrService } from '../../../core/realtime/signalr.service';
import { GameStore } from '../../../state/game.store';

/** Results view: the server's final standings (the store never computes a winner). */
@Component({
  selector: 'app-results',
  imports: [Badge, Button, Icon, Panel],
  styleUrl: './results.css',
  template: `
    <main class="results" [class.split]="hasStandings()">
      <section
        class="outcome"
        appPanel
        size="lg"
        [tone]="outcomeTone()"
        [class.abandoned]="store.abandoned()"
        aria-labelledby="results-heading"
      >
        <h1 id="results-heading">Game over</h1>
        @if (store.abandoned()) {
          <p class="message" data-testid="abandoned">
            <app-icon name="cross" /> The game was abandoned: too few players stayed connected.
          </p>
        } @else if (!hasResult()) {
          <p class="message">The game is over. The final standings are not available.</p>
        } @else if (winnerName(); as name) {
          <p class="headline" data-testid="winner"><app-icon name="crown" /> {{ name }} wins!</p>
        } @else {
          <p class="message">The game ended without a winner.</p>
        }
      </section>

      @if (hasStandings()) {
        <section class="standings" aria-labelledby="standings-heading">
          <h2 id="standings-heading">Final standings</h2>
          <ol>
            @for (s of standings(); track s.playerId) {
              <li
                appPanel
                data-testid="standing"
                [tone]="s.isWinner ? 'yellow' : 'raised'"
                [class.winner]="s.isWinner"
              >
                <span class="rank">{{ s.finalRank }}.</span>
                <span class="player">
                  <span class="name">{{ s.name }}</span>
                  @if (s.isWinner) {
                    <span appBadge><app-icon name="crown" /> winner</span>
                  }
                </span>
                <span class="card-total"><span class="card-total-value">{{ s.cards }}</span> cards</span>
              </li>
            }
          </ol>
        </section>
      }

      <div class="actions">
        @if (store.amHost()) {
          <button
            appButton
            variant="primary"
            size="lg"
            data-testid="back-to-lobby"
            [disabled]="returning()"
            (click)="backToLobby()"
          >
            Back to lobby
          </button>
        } @else {
          <p class="waiting" role="status" data-testid="waiting-for-host">
            Waiting for the host to take everyone back to the lobby.
          </p>
        }
        <button
          appButton
          [variant]="store.amHost() ? 'secondary' : 'primary'"
          size="lg"
          data-testid="home"
          (click)="home()"
        >
          Back to home
        </button>
        @if (error()) {
          <p class="error" role="alert">{{ error() }}</p>
        }
      </div>
    </main>
  `,
})
export class Results {
  readonly roomCode = input.required<string>();

  protected readonly store = inject(GameStore);
  private readonly hub = inject(SignalrService);
  private readonly router = inject(Router);

  private readonly nameOf = (id: string | null) =>
    this.store.players().find((p) => p.playerId === id)?.displayName ?? 'Unknown player';

  protected readonly hasResult = computed(() => this.store.result() !== null);
  private readonly winnerId = computed(() => this.store.result()?.winnerId ?? null);
  protected readonly winnerName = computed(() => {
    const id = this.winnerId();
    return id ? this.nameOf(id) : null;
  });

  /** Only a win gets the accent, so a tie or a missing result never looks like one. */
  protected readonly outcomeTone = computed<PanelTone>(() => (this.winnerId() ? 'primary' : 'raised'));

  protected readonly standings = computed(() =>
    [...(this.store.result()?.finalStandings ?? [])]
      .sort((a, b) => a.finalRank - b.finalRank)
      .map((s) => ({
        ...s,
        name: this.nameOf(s.playerId),
        isWinner: s.playerId === this.winnerId(),
      })),
  );
  protected readonly hasStandings = computed(() => this.standings().length > 0);

  protected readonly returning = signal(false);
  protected readonly error = signal<string | null>(null);

  constructor() {
    // The server moves the whole room, so every player follows here, not only the host who asked.
    effect(() => {
      if (this.store.returnedToLobby()) void this.router.navigate(['/lobby', this.roomCode()]);
    });

    effect(() => {
      const failure = this.store.lastError();
      if (!failure) return;
      this.error.set(failure.message);
      this.returning.set(false);
      this.store.clearError();
    });
  }

  protected async backToLobby(): Promise<void> {
    this.error.set(null);
    this.returning.set(true);
    try {
      await this.hub.returnToLobby();
    } catch {
      this.error.set('Could not reach the game server. Try again.');
      this.returning.set(false);
    }
  }

  protected async home(): Promise<void> {
    await this.hub.disconnect();
    this.store.reset();
    await this.router.navigate(['/']);
  }
}
