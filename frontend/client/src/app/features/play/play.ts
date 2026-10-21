import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, linkedSignal, signal } from '@angular/core';
import {
  form,
  FormField,
  FormRoot,
  required,
  TreeValidationResult,
  validate,
} from '@angular/forms/signals';
import { Router } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { RoomsApi } from '../../core/api/rooms.api';
import { DeckDto, RoomCode } from '../../core/api/contract';
import { GameStore } from '../../state/game.store';
import { SiteFooter } from '../../shared/site-footer/site-footer';
import { SiteHeader } from '../../shared/site-header/site-header';
import { Button } from '../../shared/ui/button/button';
import { Input } from '../../shared/ui/input/input';
import { ROOM_CODE_LENGTH, ROOM_NOT_FOUND, RoomCodeInput } from './room-code-input';

const TARGET_CARDS = 10;
const CODE_INCOMPLETE = 'code-incomplete';
const SOMETHING_WENT_WRONG = 'Something went wrong. Please try again.';

/** /play: split screen with "host a game" on one side and "join by code" on the other. */
@Component({
  selector: 'app-play',
  imports: [SiteHeader, SiteFooter, FormRoot, FormField, RoomCodeInput, Button, Input],
  styleUrl: './play.css',
  template: `
    <app-site-header />
    <main class="split">
      <section class="panel host" aria-labelledby="host-heading">
        <form class="panel-body" [formRoot]="hostForm">
          <div class="intro">
            <span class="eyebrow">Start a new room</span>
            <h1 id="host-heading">Host a game</h1>
            <p>You get a room code to share. Everyone joins from their own phone.</p>
          </div>

          <label class="field">
            Deck
            <select appInput data-testid="deck" [formField]="hostForm.deckId">
              @for (deck of decks(); track deck.id) {
                <option [value]="deck.id">{{ deck.name }} ({{ deck.region }})</option>
              }
            </select>
          </label>

          @if (hostError()) {
            <p class="alert" role="alert">✕ {{ hostError() }}</p>
          }

          <button
            type="submit"
            appButton
            variant="primary"
            size="lg"
            class="action"
            data-testid="create-room"
            [notReady]="hostForm().invalid()"
            [disabled]="busy() || hostForm().invalid()"
          >
            {{ hostLabel() }}
          </button>
        </form>
      </section>

      <section class="panel join" aria-labelledby="join-heading">
        <form class="panel-body" [formRoot]="joinForm">
          <div class="intro">
            <span class="eyebrow">Got a code?</span>
            <h2 id="join-heading">Join a game</h2>
            <p>Ask the host for the {{ codeLength }}-character room code.</p>
          </div>

          <label class="field">
            Room code
            <app-room-code-input [formField]="joinForm.code" />
          </label>

          @if (joinAlert(); as message) {
            <p class="alert" role="alert">✕ {{ message }}</p>
          }

          <button
            type="submit"
            appButton
            variant="yellow"
            size="lg"
            class="action"
            data-testid="join-room"
            [notReady]="!codeComplete()"
            [disabled]="busy() || joinForm().invalid()"
          >
            {{ joinLabel() }}
          </button>
        </form>
      </section>
    </main>
    <app-site-footer />
  `,
})
export class Play {
  private readonly auth = inject(AuthService);
  private readonly rooms = inject(RoomsApi);
  private readonly store = inject(GameStore);
  private readonly router = inject(Router);

  protected readonly codeLength = ROOM_CODE_LENGTH;
  protected readonly decks = signal<DeckDto[]>([]);

  protected readonly hostForm = form(
    signal({ deckId: '' }),
    (path) => {
      required(path.deckId);
    },
    { submission: { action: (host) => this.create(host.deckId().value()) } },
  );
  protected readonly joinForm = form(
    signal({ code: '' }),
    (path) => {
      validate(path.code, ({ value }) =>
        value().length === ROOM_CODE_LENGTH ? null : { kind: CODE_INCOMPLETE },
      );
    },
    { submission: { action: (join) => this.join(join.code().value()) } },
  );

  /** Failures other than "no such room". Not form errors, because those would block a plain retry. */
  protected readonly hostError = signal<string | null>(null);
  protected readonly joinError = linkedSignal<string, string | null>({
    source: () => this.joinForm.code().value(),
    computation: () => null,
  });

  protected readonly busy = computed(
    () => this.hostForm().submitting() || this.joinForm().submitting(),
  );
  protected readonly codeComplete = computed(
    () =>
      !this.joinForm
        .code()
        .errors()
        .some((e) => e.kind === CODE_INCOMPLETE),
  );
  protected readonly joinAlert = computed(
    () =>
      this.joinForm
        .code()
        .errors()
        .find((e) => e.kind === ROOM_NOT_FOUND)?.message ?? this.joinError(),
  );
  protected readonly hostLabel = computed(() => {
    if (this.hostForm().submitting()) return 'Creating room…';
    return this.hostForm().invalid() ? 'Loading decks…' : 'Create room';
  });
  protected readonly joinLabel = computed(() => {
    if (this.joinForm().submitting()) return 'Joining…';
    return this.codeComplete() ? 'Join room' : 'Enter the room code';
  });

  constructor() {
    void this.loadDecks();
  }

  private async create(deckId: string): Promise<TreeValidationResult> {
    this.hostError.set(null);
    try {
      await this.auth.ensureSession();
      const { roomCode } = await this.rooms.createRoom({ deckId, targetCards: TARGET_CARDS });
      // POST /api/rooms returns no playerId, so the creator joins like everyone else.
      await this.enter(roomCode);
    } catch {
      this.hostError.set(SOMETHING_WENT_WRONG);
    }
    return null;
  }

  private async join(code: RoomCode): Promise<TreeValidationResult> {
    this.joinError.set(null);
    try {
      await this.auth.ensureSession();
      await this.enter(code);
    } catch (e) {
      if (e instanceof HttpErrorResponse && e.status === 404) {
        // A field error: it clears as soon as the code changes, and resubmitting the same code is blocked.
        return {
          kind: ROOM_NOT_FOUND,
          message: 'No room with that code. Check it and try again.',
          fieldTree: this.joinForm.code,
        };
      }
      this.joinError.set(SOMETHING_WENT_WRONG);
    }
    return null;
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
      const preferred = decks.find((d) => d.region === 'EN') ?? decks[0];
      if (preferred) this.hostForm.deckId().value.set(preferred.id);
    } catch {
      this.hostError.set('Could not load the decks. Is the server running?');
    }
  }
}
