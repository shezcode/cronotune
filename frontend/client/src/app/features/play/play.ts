import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { RoomsApi } from '../../core/api/rooms.api';
import { DeckDto, RoomCode } from '../../core/api/contract';
import { GameStore } from '../../state/game.store';
import { SiteHeader } from '../../shared/site-header/site-header';

const TARGET_CARDS = 10;
const CODE_LENGTH = 6;
/** The server's room code alphabet: uppercase alphanumerics without the ambiguous O/0 and I/1. */
const CODE_DISALLOWED = /[^A-HJ-NP-Z2-9]/g;

/** /play: split screen with "host a game" on one side and "join by code" on the other. */
@Component({
  selector: 'app-play',
  imports: [SiteHeader],
  styleUrl: './play.css',
  template: `
    <app-site-header />
    <main class="split">
      <section class="panel host" aria-labelledby="host-heading">
        <div class="panel-body">
          <div class="intro">
            <span class="eyebrow">Start a new room</span>
            <h1 id="host-heading">Host a game</h1>
            <p>You get a room code to share. Everyone joins from their own phone.</p>
          </div>

          <label class="field">
            Deck
            <select data-testid="deck" (change)="deckId.set(valueOf($event))">
              @for (deck of decks(); track deck.id) {
                <option [value]="deck.id" [selected]="deck.id === deckId()">
                  {{ deck.name }} ({{ deck.region }})
                </option>
              }
            </select>
          </label>

          @if (hostError()) {
            <p class="alert" role="alert">✕ {{ hostError() }}</p>
          }

          <button
            type="button"
            class="action press"
            data-testid="create-room"
            [class.not-ready]="!deckId()"
            [disabled]="busy() || !deckId()"
            (click)="create()"
          >
            {{ hostLabel() }}
          </button>
        </div>
      </section>

      <section class="panel join" aria-labelledby="join-heading">
        <form class="panel-body" (submit)="$event.preventDefault(); join()">
          <div class="intro">
            <span class="eyebrow">Got a code?</span>
            <h2 id="join-heading">Join a game</h2>
            <p>Ask the host for the {{ codeLength }}-character room code.</p>
          </div>

          <label class="field">
            Room code
            <input
              class="code"
              data-testid="join-code"
              placeholder="ABCDEF"
              autocomplete="off"
              autocapitalize="characters"
              spellcheck="false"
              [attr.aria-invalid]="codeNotFound()"
              [value]="code()"
              (input)="onCode($event)"
            />
          </label>

          @if (joinError()) {
            <p class="alert" role="alert">✕ {{ joinError() }}</p>
          }

          <button
            type="submit"
            class="action yellow press"
            data-testid="join-room"
            [class.not-ready]="!codeComplete()"
            [disabled]="busy() || !codeComplete()"
          >
            {{ joinLabel() }}
          </button>
        </form>
      </section>
    </main>
  `,
})
export class Play {
  protected valueOf(event: Event): string {
    return (event.target as HTMLInputElement | HTMLSelectElement).value;
  }

  protected onCode(event: Event): void {
    const input = event.target as HTMLInputElement;
    const code = input.value.toUpperCase().replace(CODE_DISALLOWED, '').slice(0, CODE_LENGTH);
    // Write back even when the signal is unchanged, so a rejected keystroke disappears from the field.
    input.value = code;
    if (code === this.code()) return;
    this.code.set(code);
    this.joinError.set(null);
    this.codeNotFound.set(false);
  }

  private readonly auth = inject(AuthService);
  private readonly rooms = inject(RoomsApi);
  private readonly store = inject(GameStore);
  private readonly router = inject(Router);

  protected readonly codeLength = CODE_LENGTH;
  protected readonly decks = signal<DeckDto[]>([]);
  protected readonly deckId = signal<string | null>(null);
  protected readonly code = signal('');
  protected readonly pending = signal<'create' | 'join' | null>(null);
  protected readonly hostError = signal<string | null>(null);
  protected readonly joinError = signal<string | null>(null);
  protected readonly codeNotFound = signal(false);

  protected readonly busy = computed(() => this.pending() !== null);
  protected readonly codeComplete = computed(() => this.code().length === CODE_LENGTH);
  protected readonly hostLabel = computed(() => {
    if (this.pending() === 'create') return 'Creating room…';
    return this.deckId() ? 'Create room' : 'Loading decks…';
  });
  protected readonly joinLabel = computed(() => {
    if (this.pending() === 'join') return 'Joining…';
    return this.codeComplete() ? 'Join room' : 'Enter the room code';
  });

  constructor() {
    void this.loadDecks();
  }

  protected create(): Promise<void> {
    return this.run('create', async () => {
      const deckId = this.deckId();
      if (!deckId) throw new Error('No deck selected');
      const { roomCode } = await this.rooms.createRoom({ deckId, targetCards: TARGET_CARDS });
      // POST /api/rooms returns no playerId, so the creator joins like everyone else.
      await this.enter(roomCode);
    });
  }

  protected join(): Promise<void> {
    if (!this.codeComplete()) return Promise.resolve();
    return this.run('join', () => this.enter(this.code()));
  }

  private async enter(roomCode: RoomCode): Promise<void> {
    const joined = await this.rooms.join(roomCode);
    this.store.reset();
    this.store.applyJoin(joined);
    await this.router.navigate(['/lobby', roomCode]);
  }

  private async loadDecks(): Promise<void> {
    try {
      await this.auth.ensureSession();
      const decks = await this.rooms.decks();
      this.decks.set(decks);
      this.deckId.set((decks.find((d) => d.region === 'EN') ?? decks[0])?.id ?? null);
    } catch {
      this.hostError.set('Could not load the decks. Is the server running?');
    }
  }

  private async run(action: 'create' | 'join', body: () => Promise<void>): Promise<void> {
    const error = action === 'create' ? this.hostError : this.joinError;
    this.pending.set(action);
    error.set(null);
    try {
      await this.auth.ensureSession();
      await body();
    } catch (e) {
      const notFound = action === 'join' && e instanceof HttpErrorResponse && e.status === 404;
      this.codeNotFound.set(notFound);
      error.set(notFound ? 'No room with that code. Check it and try again.' : 'Something went wrong. Please try again.');
    } finally {
      this.pending.set(null);
    }
  }
}
