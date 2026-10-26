import { gameErrorMessage } from '../../core/api/game-error-message';
import { Component, inject, input, linkedSignal, signal } from '@angular/core';
import { form, FormField, FormRoot, maxLength, validate } from '@angular/forms/signals';
import { normalizePlayerName, PlayerNameService } from '../../core/auth/player-name.service';
import { SignalrService } from '../../core/realtime/signalr.service';
import { GameStore } from '../../state/game.store';
import { Button } from '../../shared/ui/button/button';
import { Input } from '../../shared/ui/input/input';

@Component({
  selector: 'app-player-name-editor',
  imports: [FormField, FormRoot, Button, Input],
  styles: `
    :host,
    form,
    label {
      display: grid;
      gap: var(--space-2);
      min-width: 0;
    }

    form {
      border-top: var(--border);
      padding-top: var(--space-4);
    }

    label,
    button {
      font-weight: var(--font-weight-bold);
    }

    button {
      text-transform: uppercase;
    }

    p {
      margin: 0;
      font-size: var(--text-sm);
    }

    .error {
      padding: var(--space-2);
      border: var(--border);
      background: var(--status-wrong);
    }
  `,
  template: `
    <form [formRoot]="nameForm">
      <label i18n>
        Your name
        <input
          appInput
          data-testid="player-name"
          [formField]="nameForm.displayName"
          (input)="clearFeedback()"
          autocomplete="nickname"
          aria-describedby="player-name-hint"
        />
      </label>
      <p id="player-name-hint" i18n>2–32 characters. Remembered on this device.</p>
      @if (nameForm.displayName().touched() && nameForm.displayName().invalid()) {
        <p class="error" role="alert" i18n>
          Use 2–32 characters without control characters for your name.
        </p>
      }
      <button
        appButton
        type="submit"
        data-testid="save-name"
        [disabled]="nameForm().invalid() || nameForm().submitting() || unchanged()"
      >
        {{ nameForm().submitting() ? savingLabel : saveNameLabel }}
      </button>
      @if (error()) {
        <p class="error" role="alert">{{ error() }}</p>
      }
      @if (saved()) {
        <p role="status" i18n>Name saved on this device.</p>
      }
    </form>
  `,
})
export class PlayerNameEditor {
  protected readonly savingLabel = $localize`Saving…`;
  protected readonly saveNameLabel = $localize`Save name`;
  readonly name = input.required<string>();
  private readonly hub = inject(SignalrService);
  private readonly store = inject(GameStore);
  private readonly names = inject(PlayerNameService);
  private readonly model = linkedSignal(() => ({ displayName: this.name() }));

  protected readonly error = signal<string | null>(null);
  protected readonly saved = signal(false);
  protected readonly nameForm = form(
    this.model,
    (path) => {
      maxLength(path.displayName, 32);
      validate(path.displayName, ({ value }) =>
        normalizePlayerName(value()) ? null : { kind: 'invalid-name' },
      );
    },
    { submission: { action: async () => this.save() } },
  );

  protected clearFeedback(): void {
    this.saved.set(false);
    this.error.set(null);
  }

  protected unchanged(): boolean {
    return normalizePlayerName(this.model().displayName) === this.name();
  }

  private async save(): Promise<void> {
    const name = normalizePlayerName(this.model().displayName);
    if (!name) return;
    this.error.set(null);
    this.saved.set(false);
    this.store.clearError();
    try {
      await this.hub.setDisplayName(name);
      const failure = this.store.lastError();
      if (failure) {
        this.error.set(gameErrorMessage(failure.code));
        return;
      }
      this.names.remember(name);
      this.saved.set(true);
    } catch {
      this.error.set($localize`Could not save your name. Try again.`);
    }
  }
}
