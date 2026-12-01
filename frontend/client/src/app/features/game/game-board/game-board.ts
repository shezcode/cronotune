import { gameErrorMessage } from '../../../core/api/game-error-message';
import {
  afterRenderEffect,
  Component,
  computed,
  effect,
  ElementRef,
  inject,
  input,
  linkedSignal,
  OnInit,
  viewChild,
} from '@angular/core';
import { NgComponentOutlet } from '@angular/common';
import { Router } from '@angular/router';
import { devPanel } from '../../../../environments/dev-tools';
import { ToastService } from '../../../shared/ui/toast/toast.service';
import { Panel } from '../../../shared/ui/panel/panel';
import { Badge } from '../../../shared/ui/badge/badge';
import { Button } from '../../../shared/ui/button/button';
import { Icon } from '../../../shared/ui/icon/icon';
import { RoomsApi } from '../../../core/api/rooms.api';
import { SignalrService } from '../../../core/realtime/signalr.service';
import { SubmitGuessArgs, YearInterval } from '../../../core/api/contract';
import { GameStore } from '../../../state/game.store';
import { RoomSession } from '../../../state/room-session';
import { Countdown } from '../../../shared/ui/countdown/countdown';
import { AudioPlayer } from '../audio-player/audio-player';
import { GameHeader } from '../game-header/game-header';
import { GuessPanel } from '../guess-panel/guess-panel';
import { PausedOverlay } from '../paused-overlay/paused-overlay';
import { PersonalVolume } from '../personal-volume/personal-volume';
import { Reveal } from '../reveal/reveal';
import { ResultBar } from '../reveal/result-bar';
import { PlacementMark, Timeline } from '../timeline/timeline';

/** How long the last reveal stays up before the results view takes over. */
const RESULTS_DELAY_MS = 3000;

/**
 * Orchestrator: routes the store's round state to the child components and their outputs to hub
 * calls (spec §7.3). Holds no game state of its own.
 */
@Component({
  selector: 'app-game-board',
  imports: [
    AudioPlayer,
    Badge,
    Button,
    Countdown,
    Icon,
    NgComponentOutlet,
    GameHeader,
    GuessPanel,
    Panel,
    PausedOverlay,
    PersonalVolume,
    Reveal,
    ResultBar,
    Timeline,
  ],
  styleUrl: './game-board.css',
  template: `
    <app-game-header (leave)="leave()" />
    <main class="board">
      <h1 i18n>Round {{ store.roundState()?.roundNumber ?? '–' }}</h1>

      <div class="controls">
        <div role="status">
          @if (reconnecting()) {
            <span appBadge tone="yellow" data-testid="reconnecting" i18n>Reconnecting…</span>
          }
          @if (store.pausedAt()) {
            <span class="visually-hidden" i18n>The host paused the game.</span>
          }
        </div>
        @if (store.lastReveal(); as reveal) {
          <app-reveal [reveal]="reveal" [players]="store.players()" />
        }
        @if (canPause()) {
          <button
            #pauseButton
            appButton
            type="button"
            class="pause"
            data-testid="pause"
            (click)="pause()"
            i18n
          >
            <app-icon name="pause" /> Pause
          </button>
        }
        @if (store.phase() === 'awaitingPlacement' && !store.pausedAt()) {
          <div data-testid="countdown">
            <app-countdown
              [deadlineUtc]="store.roundState()?.deadlineUtc ?? null"
              [durationSeconds]="store.turnDurationSeconds()"
            />
          </div>
        }
        <!-- The volume stays reachable when no track plays here: between Tracks, during a Pause, on a
             device the Audio mode leaves silent. -->
        <div class="listening">
          @if (track(); as token) {
            <app-audio-player [token]="token" />
          }
          <app-personal-volume [attached]="!!track()" />
        </div>
        <app-guess-panel
          [phase]="store.phase()"
          [isMyTurn]="store.isMyTurn()"
          [tokens]="store.myTokens()"
          [skippedThisTurn]="store.skippedThisTurn()"
          [guessSubmitted]="store.guessSubmitted()"
          (guess)="guess($event)"
          (skip)="skip()"
        />
      </div>

      <app-timeline
        [showPlacement]="!store.lastReveal() && !store.placement() && !shown().watching"
        [ownerName]="shown().ownerName"
        [mark]="mark()"
        [cards]="store.timelineOf(shown().playerId)"
        [disabled]="!store.isMyTurn() || placing()"
        (placed)="place($event)"
        (picked)="pick($event)"
      >
        <app-result-bar [reveal]="store.lastReveal()" />
      </app-timeline>

      <ul appPanel class="scoreboard" data-testid="scoreboard" aria-label="Players" i18n-aria-label>
        @for (p of store.players(); track p.playerId) {
          <li [class.offline]="!p.isConnected">
            <strong>{{ p.displayName }}</strong>
            @if (p.isBot) {
              <span appBadge tone="lime" data-testid="bot-badge" i18n>Bot</span>
            }
            <span appBadge tone="cyan" i18n>{{ store.timelineOf(p.playerId).length }} cards</span>
            <span>{{ store.tokensOf(p.playerId) }} 🪙</span>
            @if (!p.isConnected) {
              <span class="connection" i18n>Offline</span>
            }
          </li>
        }
      </ul>

      @if (store.pausedAt(); as pausedAt) {
        <app-paused-overlay
          [pausedAtUtc]="pausedAt"
          [canResume]="store.amHost()"
          (resume)="resume()"
        />
      }

      @if (devPanel) {
        <ng-container *ngComponentOutlet="devPanel; inputs: { roomCode: roomCode() }" />
      }
    </main>
  `,
})
export class GameBoard implements OnInit {
  readonly roomCode = input.required<string>();

  protected readonly store = inject(GameStore);
  /** Dev mode's play-test panel; null outside the `development` build. */
  protected readonly devPanel = devPanel;
  private readonly rooms = inject(RoomsApi);
  private readonly hub = inject(SignalrService);
  private readonly session = inject(RoomSession);
  private readonly router = inject(Router);
  private readonly toasts = inject(ToastService);

  protected readonly reconnecting = computed(() => this.hub.connectionState() === 'reconnecting');
  protected readonly playing = computed(
    () =>
      (this.store.phase() === 'awaitingPlacement' || this.store.phase() === 'placementLocked') &&
      this.store.playsAudioHere(),
  );
  /** The Track playing on this device, whose player the volume strip joins; null when none does. */
  protected readonly track = computed(() => (this.playing() ? this.store.audioToken() : null));
  /**
   * Whose timeline the board shows: the active player's from TurnStarted through the reveal, mine when nobody
   * is up (a snapshot between turns does not say who just played). Every timeline is public.
   */
  protected readonly shown = computed(() => {
    const me = this.store.myPlayerId();
    const active = this.store.roundState()?.activePlayerId;
    if (active === undefined || active === me)
      return { playerId: me, ownerName: null, watching: false };
    const player = this.store.players().find((p) => p.playerId === active);
    return {
      playerId: active,
      ownerName: player?.displayName ?? $localize`Another player`,
      watching: true,
    };
  });
  /**
   * Where the Round's Track went, the same for everyone, the placer included: `PlacementLocked`'s gap, kept
   * through an incorrect reveal, and after a correct one the Card it became. The store drops the placement on
   * `TurnStarted` and on a `GameState` snapshot, which takes the mark with it.
   */
  protected readonly mark = computed((): PlacementMark | null => {
    const placement = this.store.placement();
    if (!placement || placement.playerId !== this.shown().playerId) return null;
    const reveal = this.store.lastReveal();
    if (reveal?.outcome === 'Correct') return { result: 'correct', card: reveal.track };
    return { result: reveal ? 'incorrect' : 'locked', gap: placement };
  });
  /** The Host may pause at any moment of a game in progress, the gap before the first Turn included. */
  protected readonly canPause = computed(
    () =>
      this.store.amHost() &&
      this.store.gameStarted() &&
      this.store.phase() !== 'ended' &&
      this.store.pausedAt() === null,
  );
  private readonly pauseButton = viewChild('pauseButton', { read: ElementRef<HTMLButtonElement> });
  private readonly pausedOverlay = viewChild(PausedOverlay);
  /** A placement is in flight: block a second SubmitPlacement until the server answers or the turn moves on. */
  protected readonly placing = linkedSignal<unknown, boolean>({
    source: () => [this.store.roundState(), this.store.phase()],
    computation: () => false,
  });

  constructor() {
    // Pause and Resume each take the button just pressed away with them, so a host whose focus went with it gets
    // the other one. Only on that change: a game starting takes nobody's focus.
    let wasPaused = false;
    afterRenderEffect(() => {
      const paused = this.store.pausedAt() !== null;
      const overlay = this.pausedOverlay();
      const pauseButton = this.pauseButton()?.nativeElement;
      const focusLost = document.activeElement === null || document.activeElement === document.body;
      if (paused !== wasPaused && focusLost) {
        if (paused) overlay?.focusResume();
        else pauseButton?.focus();
      }
      wasPaused = paused;
    });

    effect(() => {
      const error = this.store.lastError();
      if (!error) return;
      this.toasts.show(gameErrorMessage(error.code), { kind: 'error' });
      this.store.clearError();
      this.placing.set(false);
    });

    // A snapshot between turns with no live reveal behind it is either the pause before the next TurnStarted
    // or a game that ended while this tab was away: GameState carries no phase and the server keeps no result
    // to resend. The room's status tells them apart.
    effect(() => {
      if (this.store.phase() === 'revealed' && this.store.lastReveal() === null) {
        void this.endIfFinished();
      }
    });

    effect((onCleanup) => {
      if (this.store.phase() !== 'ended') return;
      const timer = setTimeout(
        () => void this.router.navigate(['/results', this.roomCode()]),
        RESULTS_DELAY_MS,
      );
      onCleanup(() => clearTimeout(timer));
    });

    // The host can take the room back to the lobby before this tab's results delay is over.
    effect(() => {
      if (this.store.returnedToLobby()) void this.router.navigate(['/lobby', this.roomCode()]);
    });
  }

  ngOnInit(): void {
    // A refreshed tab has an empty store: JoinRoom is idempotent and answers with a GameState snapshot.
    void this.rejoin();
  }

  /**
   * The server refuses `LeaveRoom` once a game has started, so a player leaves by dropping the connection; the
   * seat goes when the reconnect grace window ends and the others see them as offline until then. A Pause holds
   * every seat however long it lasts, so leaving a paused game gives it up with `LeaveRoom` first; if that fails
   * the player still goes, and the seat waits for the Resume's grace window. A Solo game follows its one person, so
   * it takes `LeaveRoom` too: the server ends the game and removes the room at once.
   */
  protected async leave(): Promise<void> {
    if (this.store.pausedAt() !== null || this.store.players().some((p) => p.isBot)) {
      await this.hub.leaveRoom().catch(() => undefined);
    }
    await this.hub.disconnect();
    this.store.reset();
    await this.router.navigate(['/']);
  }

  protected async place(zone: YearInterval): Promise<void> {
    this.placing.set(true);
    try {
      await this.hub.submitPlacement(zone);
    } catch {
      this.placing.set(false);
      this.toastNotSent($localize`Your placement was not sent. Try again.`);
    }
  }

  /**
   * Tells the server the pick so the deadline places the card there. No toast if it fails: the socket is down,
   * which the reconnecting badge shows, and confirming the pick is still the way to place.
   */
  protected pick(zone: YearInterval): void {
    this.hub.selectPlacement(zone).catch(() => undefined);
  }

  protected async guess(guess: SubmitGuessArgs): Promise<void> {
    this.store.noteGuessSent();
    try {
      await this.hub.submitGuess(guess);
    } catch {
      this.store.noteGuessUnsent();
      this.toastNotSent($localize`Your guess was not sent. Try again.`);
    }
  }

  protected async pause(): Promise<void> {
    try {
      await this.hub.pauseGame();
    } catch {
      this.toastNotSent($localize`Your pause was not sent. Try again.`);
    }
  }

  protected async resume(): Promise<void> {
    try {
      await this.hub.resumeGame();
    } catch {
      this.toastNotSent($localize`Your resume was not sent. Try again.`);
    }
  }

  protected async skip(): Promise<void> {
    try {
      await this.hub.useSkipToken();
    } catch {
      this.toastNotSent($localize`Your skip was not sent. Try again.`);
    }
  }

  /**
   * A hub call rejects only when the socket is down (the server reports refusals as `GameError`), so the
   * caller undoes what its control assumed and the player can try again. If a call dropped mid-flight did
   * reach the server, the retry is refused (`GuessAlreadySubmitted`, say) and the store locks again.
   */
  private toastNotSent(message: string): void {
    this.toasts.show(message, { kind: 'error' });
  }

  private async endIfFinished(): Promise<void> {
    try {
      const { status } = await this.rooms.lobby(this.roomCode());
      if (status === 'Finished' || status === 'Abandoned') this.store.markEnded(status);
    } catch {
      // the hub path reports connection trouble; an unreachable status is not a reason to end the game
    }
  }

  private async rejoin(): Promise<void> {
    try {
      // The store learns my seat id only from the REST join response; JoinRoom is idempotent on it.
      await this.session.join(this.roomCode());
    } catch {
      this.toasts.show($localize`Could not connect to the game server.`, { kind: 'error' });
    }
  }
}
