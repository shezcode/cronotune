import { Component, computed, input, linkedSignal, output } from '@angular/core';
import { Button } from '../../../shared/ui/button/button';
import { Input } from '../../../shared/ui/input/input';
import { Panel } from '../../../shared/ui/panel/panel';
import { GamePhase } from '../../../state/game.store';
import { SubmitGuessArgs } from '../../../core/api/contract';

/**
 * Collects the optional title/artist guess and the skip action. Matching is server-side
 * (GuessMatcher); this only gathers input, and which actions are open comes from the inputs the
 * orchestrator derives from the store, never from local state that could drift from the server.
 */
@Component({
  selector: 'app-guess-panel',
  imports: [Button, Input, Panel],
  styleUrl: './guess-panel.css',
  template: `
    <form appPanel class="guess" (submit)="$event.preventDefault(); submit()">
      <label for="guess-title" i18n>Title</label>
      <input
        appInput
        id="guess-title"
        data-testid="title"
        autocomplete="off"
        maxlength="200"
        [disabled]="!canGuess()"
        [value]="title()"
        (input)="title.set(valueOf($event))"
      />
      <label for="guess-artist" i18n>Artist</label>
      <input
        appInput
        id="guess-artist"
        data-testid="artist"
        autocomplete="off"
        maxlength="200"
        [disabled]="!canGuess()"
        [value]="artist()"
        (input)="artist.set(valueOf($event))"
      />
      <div class="actions">
        <button
          appButton
          variant="yellow"
          type="submit"
          data-testid="submit-guess"
          [disabled]="!canGuess() || !hasText()"
          i18n
        >
          Submit guess
        </button>
        <button
          appButton
          type="button"
          data-testid="skip"
          [disabled]="!canSkip()"
          (click)="skip.emit()"
          i18n
        >
          Skip track ({{ tokens() }} 🪙)
        </button>
      </div>
    </form>
  `,
})
export class GuessPanel {
  protected valueOf(event: Event): string {
    return (event.target as HTMLInputElement | HTMLSelectElement).value;
  }

  readonly phase = input.required<GamePhase>();
  readonly isMyTurn = input.required<boolean>();
  readonly tokens = input.required<number>();
  readonly skippedThisTurn = input.required<boolean>();
  /** The server takes one guess per track; the store knows whether mine is spent, even after a refresh. */
  readonly guessSubmitted = input.required<boolean>();

  readonly guess = output<SubmitGuessArgs>();
  readonly skip = output<void>();

  /** Guessing and skipping are only open to the active player before placement (spec §7.1). */
  protected readonly open = computed(() => this.isMyTurn() && this.phase() === 'awaitingPlacement');
  protected readonly canSkip = computed(
    () => this.open() && this.tokens() >= 1 && !this.skippedThisTurn(),
  );

  /** Changes when guessing reopens or a skip draws a new track, which is when the fields start empty. */
  private readonly guessKey = computed(() => [this.open(), this.skippedThisTurn()] as const);
  protected readonly canGuess = computed(() => this.open() && !this.guessSubmitted());

  protected readonly title = linkedSignal<readonly [boolean, boolean], string>({
    source: this.guessKey,
    computation: () => '',
  });
  protected readonly artist = linkedSignal<readonly [boolean, boolean], string>({
    source: this.guessKey,
    computation: () => '',
  });
  /** The hub rejects a guess missing either field (InvalidGuess). */
  protected readonly hasText = computed(
    () => this.title().trim() !== '' && this.artist().trim() !== '',
  );

  protected submit(): void {
    if (!this.canGuess() || !this.hasText()) return;
    this.guess.emit({ title: this.title().trim(), artist: this.artist().trim() });
  }
}
