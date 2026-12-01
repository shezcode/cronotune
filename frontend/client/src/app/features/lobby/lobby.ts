import { gameErrorMessage } from '../../core/api/game-error-message';
import { HttpErrorResponse } from '@angular/common/http';
import {
  Component,
  computed,
  DestroyRef,
  DOCUMENT,
  effect,
  ElementRef,
  inject,
  input,
  OnInit,
  signal,
  viewChild,
} from '@angular/core';
import { Router } from '@angular/router';
import { Badge } from '../../shared/ui/badge/badge';
import { Button } from '../../shared/ui/button/button';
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
  AllDevices: $localize`every device`,
  ActivePlayerOnly: $localize`only the device of the player whose turn it is`,
};

/** The values the server accepts for the two numeric Room settings. */
const TURN_DURATIONS = [30, 45, 60, 90];
const TARGET_CARDS = [5, 10, 15, 20];

/** How long the copy button says "Copied" before it offers the code again. */
const COPIED_MS = 1500;

@Component({
  selector: 'app-lobby',
  imports: [Badge, Button, LobbyHeader, Panel, PlayerNameEditor],
  styleUrl: './lobby.css',
  host: { '(document:mousedown)': 'closeDeckIfOutside($event)' },
  template: `
    <app-lobby-header (leave)="leave()" />
    @if (session.seatLost()) {
      <main class="lobby">
        <section appPanel tone="yellow" size="lg" aria-labelledby="left-heading">
          <h1 id="left-heading" i18n>You left the room</h1>
          <p role="alert" data-testid="seat-lost" i18n>
            You were disconnected for too long and could not get your seat back.
          </p>
          <button
            appButton
            variant="primary"
            type="button"
            data-testid="home"
            (click)="home()"
            i18n
          >
            Back home
          </button>
        </section>
      </main>
    } @else {
      <main class="lobby columns">
        <header class="intro">
          <span class="eyebrow" i18n>Lobby</span>
          <h1 i18n>Waiting for players</h1>
        </header>

        <div class="setup">
          @if (!store.isSolo()) {
            <section class="room-code" aria-label="Room code" i18n-aria-label>
              <span class="label" i18n>Room code</span>
              <span class="code" data-testid="room-code">{{ roomCode() }}</span>
              <div class="room-code-actions">
                <button
                  appButton
                  type="button"
                  data-testid="copy-invite"
                  [disabled]="copying()"
                  (click)="copyInvite()"
                >
                  {{ copied() ? copiedLabel : copyCodeLabel }}
                </button>
              </div>
              <p class="copy-feedback" role="status" [class.visually-hidden]="!copyFailed()">
                {{ copyFeedback() }}
              </p>
            </section>
          }

          <section class="section" aria-labelledby="deck-heading">
            <div class="section-head">
              <h2 id="deck-heading" i18n>Deck</h2>
              @if (!store.amHost()) {
                <span class="note" i18n>Chosen by {{ hostName() }}</span>
              }
            </div>
            @if (store.amHost()) {
              <div class="field">
                <span id="deck-label" class="label" i18n>Deck to play</span>
                <div #deckWrap class="deck-picker">
                  <button
                    #deckTrigger
                    type="button"
                    class="deck-trigger press"
                    data-testid="deck"
                    aria-haspopup="listbox"
                    aria-labelledby="deck-label"
                    [attr.aria-expanded]="deckOpen()"
                    (click)="deckOpen.set(!deckOpen())"
                    (keydown)="deckKey($event)"
                  >
                    <span class="deck-text">
                      <span class="deck-name">{{ currentDeck()?.name ?? loadingDecksLabel }}</span>
                      @if (currentDeck(); as deck) {
                        <span class="deck-meta">{{ deckMeta(deck) }}</span>
                      }
                    </span>
                    <span class="deck-caret" aria-hidden="true">{{ deckOpen() ? '▴' : '▾' }}</span>
                  </button>
                  @if (deckOpen()) {
                    <div class="deck-list" role="listbox" aria-labelledby="deck-label">
                      @for (deck of decks(); track deck.id) {
                        <button
                          type="button"
                          role="option"
                          class="deck-option"
                          [attr.data-testid]="'deck-option-' + deck.id"
                          [class.selected]="deck.id === store.deckId()"
                          [attr.aria-selected]="deck.id === store.deckId()"
                          (click)="pickDeck(deck.id)"
                        >
                          <span class="deck-text">
                            <span class="deck-name">{{ deck.name }}</span>
                            <span class="deck-meta">{{ deckMeta(deck) }}</span>
                          </span>
                          @if (deck.id === store.deckId()) {
                            <span class="check" aria-hidden="true">✓</span>
                          }
                        </button>
                      }
                    </div>
                  }
                </div>
              </div>
            } @else if (currentDeck(); as deck) {
              <div class="deck-card" data-testid="deck">
                <span class="deck-name">{{ deck.name }}</span>
                <span class="deck-meta">{{ deckMeta(deck) }}</span>
              </div>
            }
          </section>

          <section class="section" aria-labelledby="rules-heading">
            <div class="section-head">
              <h2 id="rules-heading" i18n>Rules</h2>
              @if (!store.amHost()) {
                <span class="note" i18n>Set by {{ hostName() }}</span>
              }
            </div>
            @if (store.amHost()) {
              <div class="rules">
                <div class="field" role="radiogroup" aria-labelledby="turn-duration-label">
                  <span id="turn-duration-label" class="label" i18n>Turn duration</span>
                  <div class="segmented">
                    @for (seconds of turnDurations; track seconds) {
                      <button
                        type="button"
                        role="radio"
                        class="cell"
                        [attr.data-testid]="'turn-duration-' + seconds"
                        [attr.aria-checked]="store.turnDurationSeconds() === seconds"
                        [class.selected]="store.turnDurationSeconds() === seconds"
                        (click)="setTurnDuration(seconds)"
                        i18n
                      >
                        {{ seconds }} sec
                      </button>
                    }
                  </div>
                </div>

                <div class="field">
                  <span id="target-cards-label" class="label" i18n>Target cards</span>
                  <div class="stepper" role="group" aria-labelledby="target-cards-label">
                    <button
                      type="button"
                      class="step"
                      data-testid="target-cards-fewer"
                      aria-label="Fewer cards"
                      [disabled]="fewerCards() === null"
                      (click)="stepTargetCards(fewerCards())"
                      i18n-aria-label
                    >
                      −
                    </button>
                    <span class="stepper-value" aria-live="polite">
                      <span class="amount" data-testid="target-cards">{{
                        store.targetCards()
                      }}</span>
                      <span class="unit" i18n>cards</span>
                    </span>
                    <button
                      type="button"
                      class="step"
                      data-testid="target-cards-more"
                      aria-label="More cards"
                      [disabled]="moreCards() === null"
                      (click)="stepTargetCards(moreCards())"
                      i18n-aria-label
                    >
                      +
                    </button>
                  </div>
                </div>

                @if (!store.isSolo()) {
                  <div class="field" role="radiogroup" aria-labelledby="audio-mode-label">
                    <span id="audio-mode-label" class="label" i18n>Music plays on</span>
                    <div class="segmented">
                      @for (option of audioModes; track option.mode) {
                        <button
                          type="button"
                          role="radio"
                          class="cell audio"
                          [attr.data-testid]="'audio-mode-' + option.mode"
                          [attr.aria-checked]="store.audioMode() === option.mode"
                          [class.selected]="store.audioMode() === option.mode"
                          (click)="setAudioMode(option.mode)"
                        >
                          {{ option.label }}
                        </button>
                      }
                    </div>
                  </div>
                }
              </div>
            } @else {
              <dl class="rules-card">
                <div class="rule">
                  <dt i18n>Turn duration</dt>
                  <dd data-testid="turn-duration" i18n>{{ store.turnDurationSeconds() }}s</dd>
                </div>
                <div class="rule">
                  <dt i18n>Target cards</dt>
                  <dd data-testid="target-cards">{{ store.targetCards() }}</dd>
                </div>
                <div class="rule wide" data-testid="audio-mode">
                  <dt i18n>Audio mode</dt>
                  <dd i18n>Music plays on {{ audioModeLabel() }}.</dd>
                </div>
              </dl>
            }
          </section>
        </div>

        <section class="section players" aria-labelledby="players-heading">
          <div class="section-head">
            <h2 id="players-heading" i18n>Players</h2>
            <span class="note" i18n
              >{{ store.readyCount() }} of {{ store.players().length }} ready</span
            >
          </div>
          <div class="roster">
            <ul>
              @for (p of store.players(); track p.playerId) {
                <li data-testid="player" [class.offline]="!p.isConnected">
                  <div class="player">
                    <span
                      class="avatar"
                      aria-hidden="true"
                      [class.me]="p.playerId === store.myPlayerId()"
                    >
                      {{ initialOf(p.displayName) }}
                    </span>
                    <span class="player-text">
                      <span class="player-name">
                        {{ p.displayName }}
                        @if (p.playerId === store.myPlayerId()) {
                          <span class="you" i18n>(you)</span>
                        }
                      </span>
                      @if (p.playerId === store.host()) {
                        <span class="eyebrow" i18n>Host</span>
                      }
                      @if (p.isBot) {
                        <span appBadge tone="lime" data-testid="bot-badge" i18n>Bot</span>
                      }
                      @if (!p.isConnected) {
                        <span class="eyebrow" i18n>(offline)</span>
                      }
                    </span>
                    @if (p.isReady) {
                      <span class="tag ready" i18n>✓ Ready</span>
                    } @else {
                      <span class="tag" i18n>… Waiting</span>
                    }
                  </div>
                  @if (p.playerId === store.myPlayerId() && !auth.isRegistered()) {
                    <div class="editor">
                      <app-player-name-editor [name]="p.displayName" />
                    </div>
                  }
                </li>
              }
            </ul>

            <section class="actions" aria-label="Actions" i18n-aria-label>
              @if (!store.amHost()) {
                <button
                  type="button"
                  class="action press"
                  [class.ready]="amReady()"
                  data-testid="ready"
                  [attr.aria-pressed]="amReady()"
                  (click)="toggleReady()"
                >
                  {{ amReady() ? "✓ I'm ready" : 'Mark me ready' }}
                </button>
                <p class="waiting" i18n>Waiting for {{ hostName() }} to start the game.</p>
              } @else {
                <button
                  type="button"
                  class="action press start"
                  [class.blocked]="!store.canStart()"
                  data-testid="start"
                  [disabled]="!store.canStart()"
                  (click)="start()"
                >
                  {{ store.canStart() ? startGameLabel : "Start when everyone's ready" }}
                </button>
              }
            </section>
          </div>
        </section>

        @if (error()) {
          <p class="error" role="alert">{{ error() }}</p>
        }
      </main>
    }
  `,
})
export class Lobby implements OnInit {
  protected readonly copiedLabel = $localize`✓ Copied`;
  protected readonly copyCodeLabel = $localize`Copy code`;
  protected readonly loadingDecksLabel = $localize`Loading decks…`;
  protected readonly startGameLabel = $localize`Start game`;
  readonly roomCode = input.required<string>();

  protected readonly store = inject(GameStore);
  protected readonly auth = inject(AuthService);
  protected readonly session = inject(RoomSession);
  private readonly rooms = inject(RoomsApi);
  private readonly hub = inject(SignalrService);
  private readonly router = inject(Router);
  private readonly document = inject(DOCUMENT);
  private readonly destroyRef = inject(DestroyRef);

  private readonly deckWrap = viewChild<ElementRef<HTMLElement>>('deckWrap');
  private readonly deckTrigger = viewChild<ElementRef<HTMLButtonElement>>('deckTrigger');

  protected readonly copying = signal(false);
  protected readonly copied = signal(false);
  protected readonly copyFailed = signal(false);
  protected readonly copyFeedback = signal<string | null>(null);
  private copiedTimer: ReturnType<typeof setTimeout> | undefined;
  protected readonly turnDurations = TURN_DURATIONS;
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
  protected readonly deckOpen = signal(false);
  /** The next preset down or up from Target cards, or null at the end. A room made over the API may sit between presets. */
  protected readonly fewerCards = computed(
    () => [...TARGET_CARDS].reverse().find((n) => n < this.store.targetCards()) ?? null,
  );
  protected readonly moreCards = computed(
    () => TARGET_CARDS.find((n) => n > this.store.targetCards()) ?? null,
  );
  protected readonly hostName = computed(
    () =>
      this.store.players().find((p) => p.playerId === this.store.host())?.displayName ??
      $localize`the host`,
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
    this.destroyRef.onDestroy(() => clearTimeout(this.copiedTimer));
  }

  ngOnInit(): void {
    // Idempotent on the server, so a page refresh rebuilds the lobby (or the game, via GameState).
    void this.join();
    void this.loadDecks();
  }

  protected async copyInvite(): Promise<void> {
    this.copying.set(true);
    this.copyFailed.set(false);
    this.copyFeedback.set(null);
    try {
      await navigator.clipboard.writeText(this.invite());
      this.copyFeedback.set($localize`Invite copied to clipboard.`);
      this.copied.set(true);
      clearTimeout(this.copiedTimer);
      this.copiedTimer = setTimeout(() => this.copied.set(false), COPIED_MS);
    } catch {
      this.copyFailed.set(true);
      this.copyFeedback.set(
        $localize`Could not copy the invite. Select the room code above and copy it manually.`,
      );
    } finally {
      this.copying.set(false);
    }
  }

  /** The room code plus a link to the join screen with it filled in, on this origin (ADR-0009). */
  private invite(): string {
    const code = this.roomCode();
    return $localize`Join my Cronotune game! Code: ${code} — ${joinLink(this.document.location.origin, code)}`;
  }

  protected initialOf(name: string): string {
    return (name.trim()[0] ?? '?').toUpperCase();
  }

  protected deckMeta(deck: DeckDto): string {
    return $localize`${deck.trackCount}:count: songs · ${deck.region}:region:`;
  }

  protected toggleReady(): Promise<void> {
    return this.call(() => this.hub.setReady(!this.amReady()));
  }

  protected setAudioMode(mode: AudioMode): Promise<void> {
    return this.call(() => this.hub.setAudioMode(mode));
  }

  protected setTurnDuration(seconds: number): Promise<void> {
    return this.call(() => this.hub.setTurnDuration(seconds));
  }

  protected stepTargetCards(targetCards: number | null): Promise<void> | void {
    if (targetCards === null) return;
    return this.call(() => this.hub.setTargetCards(targetCards));
  }

  /** The picker shows the server's deck: it moves when DeckChanged arrives, and stays put on a refusal. */
  protected pickDeck(deckId: string): Promise<void> {
    this.closeDeck();
    return this.call(() => this.hub.setDeck(deckId));
  }

  protected deckKey(event: KeyboardEvent): void {
    if (event.key === 'Escape') {
      if (this.deckOpen()) this.closeDeck();
      return;
    }
    const step = event.key === 'ArrowDown' ? 1 : event.key === 'ArrowUp' ? -1 : 0;
    const decks = this.decks();
    if (!step || decks.length === 0) return;
    event.preventDefault();
    const at = decks.findIndex((d) => d.id === this.store.deckId());
    const next = decks[(at + step + decks.length) % decks.length];
    void this.call(() => this.hub.setDeck(next.id));
  }

  protected closeDeckIfOutside(event: Event): void {
    if (this.deckOpen() && !this.deckWrap()?.nativeElement.contains(event.target as Node)) {
      this.deckOpen.set(false);
    }
  }

  private closeDeck(): void {
    this.deckOpen.set(false);
    this.deckTrigger()?.nativeElement.focus();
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
        this.error.set($localize`Could not connect to the game server. Refresh to try again.`);
        return;
      }
      this.error.set(
        e.status === 404
          ? $localize`Room not found. It may have closed.`
          : e.status === 409
            ? $localize`This room is full or its game has already started.`
            : $localize`Could not load the lobby. Refresh to try again.`,
      );
    }
  }

  private async loadDecks(): Promise<void> {
    try {
      this.decks.set(await this.rooms.decks());
    } catch {
      this.error.set($localize`Could not load the decks. Refresh to try again.`);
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
        this.error.set(gameErrorMessage(failure.code));
        this.store.clearError();
      }
    } catch {
      this.error.set($localize`Could not reach the game server. Try again.`);
    }
  }
}
