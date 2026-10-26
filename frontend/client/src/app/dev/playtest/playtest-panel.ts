import { HttpClient } from '@angular/common/http';
import { Component, computed, effect, inject, input, signal } from '@angular/core';
import { JsonPipe } from '@angular/common';
import { firstValueFrom } from 'rxjs';
import { API_BASE } from '../../core/api/api-base';
import { SignalrService } from '../../core/realtime/signalr.service';
import { GameStore } from '../../state/game.store';
import { Panel } from '../../shared/ui/panel/panel';
import { HubTrace } from './hub-trace';

/** The shape of `GET /api/dev/rooms/{code}` (backend DevController). */
interface DevTrack {
  title: string;
  artist: string;
  releaseYear: number;
  deezerId: number | null;
  yearSource: string;
}

interface DevRoom {
  serverNow: string;
  phase: string;
  phaseDeadline: string | null;
  roundId: string | null;
  roundNumber: number;
  activePlayerId: string | null;
  placementLocked: boolean;
  pendingPlacement: { lowerBound: number | null; upperBound: number | null } | null;
  hasSkippedThisTurn: boolean;
  hasGuessedCurrentTrack: boolean;
  correctGuessForCurrentTrack: boolean;
  currentAudioToken: string | null;
  targetCards: number;
  currentTrack: DevTrack | null;
  skippedTrack: DevTrack | null;
  nextTracks: DevTrack[];
  drawPileCount: number;
  gaps: { lowerBound: number | null; upperBound: number | null; correct: boolean }[];
  players: {
    id: string;
    displayName: string;
    turnOrder: number;
    isConnected: boolean;
    tokens: number;
    isActive: boolean;
    isHost: boolean;
    timeline: DevTrack[];
  }[];
}

const POLL_MS = 1000;

/**
 * Dev mode's play-testing panel: the server's whole view of the room (mystery track included), this tab's
 * store, and its hub traffic. Only the `development` build renders it (environments/dev-tools.dev.ts).
 */
@Component({
  selector: 'app-playtest-panel',
  imports: [JsonPipe, Panel],
  styles: `
    :host {
      display: block;
      font-family: var(--font-mono, monospace);
      font-size: 0.8125rem;
    }
    summary {
      cursor: pointer;
      font-weight: bold;
    }
    .grid {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(18rem, 1fr));
      gap: var(--space-3);
      margin-top: var(--space-3);
    }
    h2 {
      margin: 0 0 var(--space-2);
      font-size: 0.875rem;
      text-transform: uppercase;
    }
    table {
      border-collapse: collapse;
      width: 100%;
    }
    th,
    td {
      padding: 2px 6px;
      text-align: left;
      vertical-align: top;
      border-bottom: 1px solid currentColor;
    }
    th {
      font-weight: bold;
      white-space: nowrap;
    }
    .correct {
      font-weight: bold;
      text-decoration: underline;
    }
    .log {
      max-height: 24rem;
      overflow: auto;
    }
    .log pre {
      margin: 0;
      white-space: pre-wrap;
      word-break: break-all;
    }
    .error {
      font-weight: bold;
    }
  `,
  template: `
    <details open>
      <summary>Dev mode: play-test panel</summary>
      @if (fetchError(); as e) {
        <p class="error" role="alert">Inspector unavailable: {{ e }}</p>
      }
      <div class="grid">
        @if (room(); as r) {
          <section appPanel tone="yellow" aria-labelledby="dev-track">
            <h2 id="dev-track">Mystery track</h2>
            <table>
              <tr>
                <th scope="row">Current</th>
                <td>{{ describe(r.currentTrack) }}</td>
              </tr>
              <tr>
                <th scope="row">Skipped</th>
                <td>{{ describe(r.skippedTrack) }}</td>
              </tr>
              <tr>
                <th scope="row">Next</th>
                <td>
                  @for (t of r.nextTracks; track $index) {
                    <div>{{ describe(t) }}</div>
                  }
                </td>
              </tr>
              <tr>
                <th scope="row">Pile</th>
                <td>{{ r.drawPileCount }} tracks</td>
              </tr>
            </table>
            <h2>Active player's gaps</h2>
            <table>
              <tr>
                <th scope="col">Lower</th>
                <th scope="col">Upper</th>
                <th scope="col">Verdict</th>
              </tr>
              @for (g of r.gaps; track $index) {
                <tr [class.correct]="g.correct">
                  <td>{{ g.lowerBound ?? '−∞' }}</td>
                  <td>{{ g.upperBound ?? '+∞' }}</td>
                  <td>{{ g.correct ? '✓ correct' : '✗' }}</td>
                </tr>
              }
            </table>
          </section>

          <section appPanel aria-labelledby="dev-server">
            <h2 id="dev-server">Server state</h2>
            <table>
              <tr>
                <th scope="row">Phase</th>
                <td>{{ r.phase }}</td>
              </tr>
              <tr>
                <th scope="row">Deadline in</th>
                <td>{{ deadlineIn() }}</td>
              </tr>
              <tr>
                <th scope="row">Round</th>
                <td>#{{ r.roundNumber }} {{ r.roundId }}</td>
              </tr>
              <tr>
                <th scope="row">Active</th>
                <td>{{ nameOf(r, r.activePlayerId) }}</td>
              </tr>
              <tr>
                <th scope="row">Placement locked</th>
                <td>{{ r.placementLocked }}</td>
              </tr>
              <tr>
                <th scope="row">Pending pick (deadline places here)</th>
                <td>
                  {{
                    r.pendingPlacement
                      ? (r.pendingPlacement.lowerBound ?? '−∞') + ' … ' + (r.pendingPlacement.upperBound ?? '+∞')
                      : 'none: after the latest card'
                  }}
                </td>
              </tr>
              <tr>
                <th scope="row">Skipped this turn</th>
                <td>{{ r.hasSkippedThisTurn }}</td>
              </tr>
              <tr>
                <th scope="row">Guessed current track</th>
                <td>{{ r.hasGuessedCurrentTrack }}</td>
              </tr>
              <tr>
                <th scope="row">Guess right (token at reveal)</th>
                <td>{{ r.correctGuessForCurrentTrack }}</td>
              </tr>
              <tr>
                <th scope="row">Audio token</th>
                <td>{{ r.currentAudioToken ?? '–' }}</td>
              </tr>
              <tr>
                <th scope="row">Target cards</th>
                <td>{{ r.targetCards }}</td>
              </tr>
            </table>
          </section>

          <section appPanel aria-labelledby="dev-players">
            <h2 id="dev-players">Players (server)</h2>
            <table>
              <tr>
                <th scope="col">Player</th>
                <th scope="col">🪙</th>
                <th scope="col">Timeline</th>
              </tr>
              @for (p of r.players; track p.id) {
                <tr>
                  <td>
                    {{ p.isActive ? '▶ ' : '' }}{{ p.displayName }}{{ p.isHost ? ' (host)' : ''
                    }}{{ p.isConnected ? '' : ' (offline)' }}
                  </td>
                  <td>{{ p.tokens }}</td>
                  <td>{{ years(p.timeline) }}</td>
                </tr>
              }
            </table>
          </section>
        }

        <section appPanel aria-labelledby="dev-client">
          <h2 id="dev-client">This tab (store)</h2>
          <table>
            <tr>
              <th scope="row">Connection</th>
              <td>{{ hub.connectionState() }}</td>
            </tr>
            <tr>
              <th scope="row">Phase</th>
              <td>{{ store.phase() }}</td>
            </tr>
            <tr>
              <th scope="row">Round</th>
              <td>{{ store.roundState() | json }}</td>
            </tr>
            <tr>
              <th scope="row">My seat</th>
              <td>{{ store.myPlayerId() }}</td>
            </tr>
            <tr>
              <th scope="row">My turn</th>
              <td>{{ store.isMyTurn() }}</td>
            </tr>
            <tr>
              <th scope="row">My tokens</th>
              <td>{{ store.myTokens() }}</td>
            </tr>
            <tr>
              <th scope="row">Skipped</th>
              <td>{{ store.skippedThisTurn() }}</td>
            </tr>
            <tr>
              <th scope="row">Guess submitted</th>
              <td>{{ store.guessSubmitted() }}</td>
            </tr>
            <tr>
              <th scope="row">Audio token</th>
              <td>{{ store.audioToken() ?? '–' }}</td>
            </tr>
            <tr>
              <th scope="row">My timeline</th>
              <td>{{ years(store.myTimeline()) }}</td>
            </tr>
            <tr>
              <th scope="row">Placement</th>
              <td>{{ store.placement() | json }}</td>
            </tr>
          </table>
        </section>
      </div>

      <section appPanel class="log" aria-labelledby="dev-log">
        <h2 id="dev-log">
          Hub traffic ({{ trace.entries().length }})
          <button type="button" (click)="trace.clear()">Clear</button>
        </h2>
        <table>
          @for (e of trace.entries(); track e.id) {
            <tr>
              <td>{{ time(e.at) }}</td>
              <td>{{ arrow(e.direction) }}</td>
              <th scope="row">{{ e.name }}</th>
              <td>
                <pre>{{ e.payload | json }}</pre>
              </td>
            </tr>
          }
        </table>
      </section>
    </details>
  `,
})
export class PlaytestPanel {
  readonly roomCode = input.required<string>();

  protected readonly store = inject(GameStore);
  protected readonly hub = inject(SignalrService);
  protected readonly trace = inject(HubTrace);
  private readonly http = inject(HttpClient);
  private readonly base = inject(API_BASE);

  protected readonly room = signal<DevRoom | null>(null);
  protected readonly fetchError = signal<string | null>(null);

  /** Read against the server's own clock, so a skewed device clock cannot mislead. */
  protected readonly deadlineIn = computed(() => {
    const r = this.room();
    if (!r?.phaseDeadline) return '–';
    const seconds = (Date.parse(r.phaseDeadline) - Date.parse(r.serverNow)) / 1000;
    return `${seconds.toFixed(1)} s`;
  });

  constructor() {
    effect((onCleanup) => {
      const code = this.roomCode();
      let stopped = false;
      const poll = async () => {
        try {
          this.room.set(
            await firstValueFrom(this.http.get<DevRoom>(`${this.base}/api/dev/rooms/${code}`)),
          );
          this.fetchError.set(null);
        } catch (error) {
          this.fetchError.set(
            error instanceof Error
              ? error.message
              : 'request failed (is DevMode:Enabled set on the API?)',
          );
        }
        if (!stopped) timer = setTimeout(poll, POLL_MS);
      };
      let timer = setTimeout(poll, 0);
      onCleanup(() => {
        stopped = true;
        clearTimeout(timer);
      });
    });
  }

  protected describe(track: DevTrack | null): string {
    return track
      ? `${track.releaseYear} · ${track.title} — ${track.artist} (${track.yearSource})`
      : '–';
  }

  protected years(cards: readonly { releaseYear: number }[]): string {
    return cards.map((card) => card.releaseYear).join(', ') || '–';
  }

  protected nameOf(room: DevRoom, id: string | null): string {
    return room.players.find((p) => p.id === id)?.displayName ?? '–';
  }

  protected time(at: Date): string {
    return (
      at.toLocaleTimeString(undefined, { hour12: false }) +
      '.' +
      String(at.getMilliseconds()).padStart(3, '0')
    );
  }

  protected arrow(direction: string): string {
    return direction === 'in' ? '⬇ in' : direction === 'out' ? '⬆ out' : '⚠ out failed';
  }
}
