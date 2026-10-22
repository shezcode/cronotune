import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, DOCUMENT, effect, inject, input, OnInit, signal } from '@angular/core';
import { Router } from '@angular/router';
import { Badge } from '../../shared/ui/badge/badge';
import { Button } from '../../shared/ui/button/button';
import { Icon } from '../../shared/ui/icon/icon';
import { Input } from '../../shared/ui/input/input';
import { Panel } from '../../shared/ui/panel/panel';
import { AudioMode, DeckDto } from '../../core/api/contract';
import { RoomsApi } from '../../core/api/rooms.api';
import { AuthService } from '../../core/auth/auth.service';
import { SignalrService } from '../../core/realtime/signalr.service';
import { GameStore } from '../../state/game.store';
import { RoomSession } from '../../state/room-session';
import { joinLink } from '../play/room-code-input';
import { LobbyHeader } from './lobby-header';
import { PlayerNameEditor } from './player-name-editor';

const AUDIO_MODE_LABELS: Record<AudioMode, string> = {
  AllDevices: 'every device',
  ActivePlayerOnly: 'only the device of the player whose turn it is',
};

@Component({
  selector: 'app-lobby',
  imports: [Badge, Button, Icon, Input, LobbyHeader, Panel, PlayerNameEditor],
  styleUrl: './lobby.css',
  template: `
    <app-lobby-header [roomCode]="roomCode()" (leave)="leave()" />
    @if (session.seatLost()) {
      <main class="lobby">
        <section class="room" appPanel tone="yellow" size="lg" aria-labelledby="left-heading">
          <h1 id="left-heading">You left the room</h1>
          <p role="alert" data-testid="seat-lost">
            You were disconnected for too long and could not get your seat back.
          </p>
          <button appButton variant="primary" type="button" data-testid="home" (click)="home()">
            Back home
          </button>
        </section>
      </main>
    } @else {
        <main class="lobby">
          <section class="room" appPanel tone="yellow" size="lg" aria-labelledby="room-heading">
            <div class="room-intro">
              <h1 id="room-heading">
                Room <span class="code" data-testid="room-code">{{ roomCode() }}</span>
              </h1>
              <button
                appButton
                type="button"
                data-testid="copy-invite"
                [disabled]="copying()"
                (click)="copyInvite()"
              >
                {{ copying() ? 'Copying…' : 'Copy invite' }}
              </button>
              <p role="status">{{ copyFeedback() ?? 'Send the invite to your friends.' }}</p>
            </div>

            <div class="controls">
              @if (store.amHost()) {
                <label class="deck">
                  Deck
                  <select appInput data-testid="deck" (change)="setDeck($event)">
                    @for (deck of decks(); track deck.id) {
                      <option [value]="deck.id" [selected]="deck.id === store.deckId()">
                        {{ deck.name }} ({{ deck.region }})
                      </option>
                    }
                  </select>
                </label>
              } @else if (currentDeck(); as deck) {
                <p data-testid="deck">Deck: {{ deck.name }} ({{ deck.region }})</p>
              }

              @if (store.amHost()) {
                <div class="audio-mode" role="group" aria-labelledby="audio-mode-label">
                  <p id="audio-mode-label">Music plays on</p>
                  @for (option of audioModes; track option.mode) {
                    <button
                      appButton
                      type="button"
                      [variant]="store.audioMode() === option.mode ? 'cyan' : 'secondary'"
                      [attr.data-testid]="'audio-mode-' + option.mode"
                      [attr.aria-pressed]="store.audioMode() === option.mode"
                      (click)="setAudioMode(option.mode)"
                    >
                      {{ option.label }}
                    </button>
                  }
                </div>
              } @else {
                <p data-testid="audio-mode">Music plays on {{ audioModeLabel() }}.</p>
              }

              <div class="actions">
                @if (!store.amHost()) {
                  <button
                    appButton
                    variant="primary"
                    data-testid="ready"
                    [attr.aria-pressed]="amReady()"
                    (click)="toggleReady()"
                  >
                    {{ amReady() ? 'Not ready' : "I'm ready" }}
                  </button>
                }
                @if (store.amHost()) {
                  <button
                    appButton
                    variant="primary"
                    size="lg"
                    data-testid="start"
                    [disabled]="!store.canStart()"
                    (click)="start()"
                  >
                    Start game
                  </button>
                }
              </div>
            </div>
          </section>

          <section class="players" aria-labelledby="players-heading">
            <h2 id="players-heading">Players</h2>
            <ul>
              @for (p of store.players(); track p.playerId) {
                <li appPanel data-testid="player" [class.offline]="!p.isConnected">
                  <div class="player-name">
                    {{ p.displayName }}
                    @if (p.playerId === store.myPlayerId()) {
                      <span class="you">(you)</span>
                    }
                  </div>
                  <div class="badges">
                    @if (p.playerId === store.host()) {
                      <span appBadge tone="yellow"><app-icon name="crown" /> host</span>
                    }
                    @if (p.isReady) {
                      <span appBadge tone="lime">✓ ready</span>
                    }
                    @if (p.isConnected) {
                      <span appBadge tone="cyan"><app-icon name="dot" /> online</span>
                    } @else {
                      <span appBadge><app-icon name="cross" /> (offline)</span>
                    }
                  </div>
                  @if (p.playerId === store.myPlayerId() && !auth.isRegistered()) {
                    <app-player-name-editor [name]="p.displayName" />
                  }
                </li>
              }
            </ul>
          </section>

          @if (error()) {
            <p class="error" role="alert">{{ error() }}</p>
          }
        </main>
    }
  `,
})
export class Lobby implements OnInit {
  readonly roomCode = input.required<string>();

  protected readonly store = inject(GameStore);
  protected readonly auth = inject(AuthService);
  protected readonly session = inject(RoomSession);
  private readonly rooms = inject(RoomsApi);
  private readonly hub = inject(SignalrService);
  private readonly router = inject(Router);
  private readonly document = inject(DOCUMENT);

  protected readonly copying = signal(false);
  protected readonly copyFeedback = signal<string | null>(null);
  protected readonly audioModes = Object.entries(AUDIO_MODE_LABELS).map(([mode, label]) => ({
    mode: mode as AudioMode,
    label,
  }));
  protected readonly audioModeLabel = computed(() => AUDIO_MODE_LABELS[this.store.audioMode()]);
  /** The decks on offer, for the host's picker and for naming the room's deck to everyone else. */
  protected readonly decks = signal<DeckDto[]>([]);
  protected readonly currentDeck = computed(() =>
    this.decks().find((d) => d.id === this.store.deckId()),
  );
  protected readonly error = signal<string | null>(null);
  protected readonly amReady = computed(
    () =>
      this.store.players().find((p) => p.playerId === this.store.myPlayerId())?.isReady ?? false,
  );

  constructor() {
    effect(() => {
      if (this.store.gameStarted()) void this.router.navigate(['/game', this.roomCode()]);
    });
  }

  ngOnInit(): void {
    // Idempotent on the server, so a page refresh rebuilds the lobby (or the game, via GameState).
    void this.join();
    void this.loadDecks();
  }

  protected async copyInvite(): Promise<void> {
    this.copying.set(true);
    this.copyFeedback.set(null);
    try {
      await navigator.clipboard.writeText(this.invite());
      this.copyFeedback.set('Invite copied to clipboard.');
    } catch {
      this.copyFeedback.set(
        'Could not copy the invite. Select the room code above and copy it manually.',
      );
    } finally {
      this.copying.set(false);
    }
  }

  /** The room code plus a link to the join screen with it filled in, on this origin (ADR-0009). */
  private invite(): string {
    const code = this.roomCode();
    return `Join my Hitster game! Code: ${code} — ${joinLink(this.document.location.origin, code)}`;
  }

  protected toggleReady(): Promise<void> {
    return this.call(() => this.hub.setReady(!this.amReady()));
  }

  protected setAudioMode(mode: AudioMode): Promise<void> {
    return this.call(() => this.hub.setAudioMode(mode));
  }

  protected setDeck(event: Event): Promise<void> {
    const select = event.target as HTMLSelectElement;
    const deckId = select.value;
    // The picker shows the server's deck: it moves when DeckChanged arrives, and stays put on a refusal.
    select.value = this.store.deckId() ?? '';
    return this.call(() => this.hub.setDeck(deckId));
  }

  protected start(): Promise<void> {
    return this.call(() => this.hub.startGame());
  }

  protected async leave(): Promise<void> {
    try {
      await this.hub.leaveRoom();
    } catch {
      // not connected: nothing to leave
    }
    // The next room may be joined as someone else (a guest who logs in), so don't keep this connection.
    await this.hub.disconnect();
    await this.home();
  }

  protected async home(): Promise<void> {
    this.store.reset();
    await this.router.navigate(['/']);
  }

  private async join(): Promise<void> {
    try {
      // Hub events only report changes and never name my seat, so a refreshed tab (empty store) re-joins
      // over REST first. That is idempotent on the identity and returns my seat id, the roster and the host.
      await this.session.join(this.roomCode());
    } catch (e) {
      if (!(e instanceof HttpErrorResponse)) {
        this.error.set('Could not connect to the game server. Refresh to try again.');
        return;
      }
      this.error.set(
        e.status === 404
          ? 'Room not found. It may have closed.'
          : 'Could not load the lobby. Refresh to try again.',
      );
    }
  }

  private async loadDecks(): Promise<void> {
    try {
      this.decks.set(await this.rooms.decks());
    } catch {
      this.error.set('Could not load the decks. Refresh to try again.');
    }
  }

  private async call(action: () => Promise<void>): Promise<void> {
    this.error.set(null);
    this.store.clearError();
    try {
      await action();
      // A refusal reaches the caller as a GameError before the invocation completes.
      const failure = this.store.lastError();
      if (failure) {
        this.error.set(failure.message);
        this.store.clearError();
      }
    } catch {
      this.error.set('Could not reach the game server. Try again.');
    }
  }
}
