import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { MatButtonModule } from '@angular/material/button';
import { AuthService } from '../../core/auth/auth.service';
import { RoomsApi } from '../../core/api/rooms.api';
import { DeckDto, RoomCode } from '../../core/api/contract';
import { GameStore } from '../../state/game.store';

const TARGET_CARDS = 10;

@Component({
  selector: 'app-home',
  imports: [MatButtonModule],
  styleUrl: './home.css',
  template: `
    <main class="home">
      <h1>Hitster Online</h1>

      <section aria-labelledby="create-heading">
        <h2 id="create-heading">Start a game</h2>
        <label for="deck">Deck</label>
        <select id="deck" data-testid="deck" (change)="deckId.set(valueOf($event))">
          @for (deck of decks(); track deck.id) {
            <option [value]="deck.id" [selected]="deck.id === deckId()">
              {{ deck.name }} ({{ deck.region }})
            </option>
          }
        </select>
        <button matButton="filled" data-testid="create-room" [disabled]="busy()" (click)="create()">
          Create room
        </button>
      </section>

      <section aria-labelledby="join-heading">
        <h2 id="join-heading">Join a friend</h2>
        <form (submit)="$event.preventDefault(); join()">
          <label for="code">Room code</label>
          <input
            id="code"
            data-testid="join-code"
            autocomplete="off"
            autocapitalize="characters"
            [value]="code()"
            (input)="code.set(valueOf($event))"
          />
          <button matButton="outlined" type="submit" data-testid="join-room" [disabled]="busy()">
            Join room
          </button>
        </form>
      </section>

      @if (error()) {
        <p class="error" role="alert">{{ error() }}</p>
      }
    </main>
  `,
})
export class Home {
  protected valueOf(event: Event): string {
    return (event.target as HTMLInputElement | HTMLSelectElement).value;
  }

  private readonly auth = inject(AuthService);
  private readonly rooms = inject(RoomsApi);
  private readonly store = inject(GameStore);
  private readonly router = inject(Router);

  protected readonly decks = signal<DeckDto[]>([]);
  protected readonly deckId = signal<string | null>(null);
  protected readonly code = signal('');
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  constructor() {
    void this.loadDecks();
  }

  protected create(): Promise<void> {
    return this.run(async () => {
      const deckId = this.deckId();
      if (!deckId) throw new Error('No deck selected');
      const { roomCode } = await this.rooms.createRoom({ deckId, targetCards: TARGET_CARDS });
      // POST /api/rooms returns no playerId, so the creator joins like everyone else.
      await this.enter(roomCode);
    });
  }

  protected join(): Promise<void> {
    const roomCode = this.code().trim().toUpperCase();
    if (!roomCode) return Promise.resolve();
    return this.run(() => this.enter(roomCode));
  }

  private async enter(roomCode: RoomCode): Promise<void> {
    const joined = await this.rooms.join(roomCode);
    this.store.reset();
    this.store.applyLobby(joined.players);
    await this.router.navigate(['/lobby', roomCode]);
  }

  private async loadDecks(): Promise<void> {
    try {
      await this.auth.ensureSession();
      const decks = await this.rooms.decks();
      this.decks.set(decks);
      this.deckId.set((decks.find((d) => d.region === 'EN') ?? decks[0])?.id ?? null);
    } catch {
      this.error.set('Could not load the decks. Is the server running?');
    }
  }

  private async run(action: () => Promise<void>): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      await this.auth.ensureSession();
      await action();
    } catch (e) {
      const notFound = e instanceof HttpErrorResponse && e.status === 404;
      this.error.set(notFound ? 'Room not found. Check the code and try again.' : 'Something went wrong. Please try again.');
    } finally {
      this.busy.set(false);
    }
  }
}
