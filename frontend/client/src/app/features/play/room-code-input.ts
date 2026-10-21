import { Component, computed, input, model } from '@angular/core';
import { FormValueControl, ValidationError } from '@angular/forms/signals';

export const ROOM_CODE_LENGTH = 6;

/** Error kind for a complete code the server has no room for; the only error that marks the field invalid. */
export const ROOM_NOT_FOUND = 'room-not-found';

/** The server's room code alphabet: uppercase alphanumerics without the ambiguous O/0 and I/1. */
const OUTSIDE_ROOM_CODE_ALPHABET = /[^A-HJ-NP-Z2-9]/g;

function normaliseRoomCode(raw: string): string {
  return raw.toUpperCase().replace(OUTSIDE_ROOM_CODE_ALPHABET, '').slice(0, ROOM_CODE_LENGTH);
}

/** Signal Forms control for a room code: keeps what is typed or pasted inside the server's alphabet. */
@Component({
  selector: 'app-room-code-input',
  styles: `
    input {
      font-family: var(--font-display);
      font-size: var(--display-md);
      line-height: 1;
      letter-spacing: 0.25em;
      text-transform: uppercase;
      width: 100%;
      box-sizing: border-box;
      min-height: 80px;
      background: var(--surface-raised);
      color: var(--ink);
      border: var(--border);
      border-radius: var(--radius);
      box-shadow: var(--shadow-hard);
      padding: var(--space-2) var(--space-3);
    }
  `,
  template: `
    <input
      data-testid="join-code"
      placeholder="ABCDEF"
      autocomplete="off"
      autocapitalize="characters"
      spellcheck="false"
      [attr.aria-invalid]="notFound()"
      [disabled]="disabled()"
      [value]="value()"
      (input)="onInput($event)"
    />
  `,
})
export class RoomCodeInput implements FormValueControl<string> {
  readonly value = model('');
  readonly disabled = input(false);
  readonly errors = input<readonly ValidationError.WithOptionalFieldTree[]>([]);

  protected readonly notFound = computed(() => this.errors().some((e) => e.kind === ROOM_NOT_FOUND));

  protected onInput(event: Event): void {
    const field = event.target as HTMLInputElement;
    const code = normaliseRoomCode(field.value);
    // A rejected keystroke leaves the value unchanged, so no binding would repaint the field: clear it here.
    field.value = code;
    this.value.set(code);
  }
}
