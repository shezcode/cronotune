import { Component, computed, input, model } from '@angular/core';
import { FormValueControl, ValidationError } from '@angular/forms/signals';
import { Input } from '../../shared/ui/input/input';

export const ROOM_CODE_LENGTH = 6;

/** Error kind for a complete code the server has no room for; the only error that marks the field invalid. */
export const ROOM_NOT_FOUND = 'room-not-found';

/** The server's room code alphabet: uppercase alphanumerics without the ambiguous O/0 and I/1. */
const OUTSIDE_ROOM_CODE_ALPHABET = /[^A-HJ-NP-Z2-9]/g;

/** The /play query parameter that prefills the join form: the Lobby's invite link writes it, /play reads it. */
export const JOIN_CODE_PARAM = 'code';

/** The /play link that opens the join screen with `code` filled in, on `origin`. */
export function joinLink(origin: string, code: string): string {
  return `${origin}/play?${JOIN_CODE_PARAM}=${encodeURIComponent(code)}`;
}

/** Keeps a typed, pasted or linked room code inside the server's alphabet and length. */
export function normaliseRoomCode(raw: string): string {
  return raw.toUpperCase().replace(OUTSIDE_ROOM_CODE_ALPHABET, '').slice(0, ROOM_CODE_LENGTH);
}

/** Signal Forms control for a room code: keeps what is typed or pasted inside the server's alphabet. */
@Component({
  selector: 'app-room-code-input',
  imports: [Input],
  styles: `
    input {
      font-family: var(--font-display);
      font-size: var(--display-md);
      line-height: 1;
      letter-spacing: 0.25em;
      text-transform: uppercase;
      min-height: 80px;
      box-shadow: var(--shadow-hard);
    }
  `,
  template: `
    <input
      appInput
      data-testid="join-code"
      placeholder="ABCDEF"
      autocomplete="off"
      autocapitalize="characters"
      spellcheck="false"
      [attr.aria-invalid]="notFound()"
      [disabled]="disabled()"
      [value]="value()"
      (input)="onInput($event)"
      i18n-placeholder
    />
  `,
})
export class RoomCodeInput implements FormValueControl<string> {
  readonly value = model('');
  readonly disabled = input(false);
  readonly errors = input<readonly ValidationError.WithOptionalFieldTree[]>([]);

  protected readonly notFound = computed(() =>
    this.errors().some((e) => e.kind === ROOM_NOT_FOUND),
  );

  protected onInput(event: Event): void {
    const field = event.target as HTMLInputElement;
    const code = normaliseRoomCode(field.value);
    // A rejected keystroke leaves the value unchanged, so no binding would repaint the field: clear it here.
    field.value = code;
    this.value.set(code);
  }
}
