import { HttpErrorResponse } from '@angular/common/http';
import {
  afterNextRender,
  Component,
  computed,
  ElementRef,
  inject,
  Injector,
  input,
  linkedSignal,
  OnInit,
  signal,
  viewChild,
} from '@angular/core';
import { form, FormField, FormRoot, TreeValidationResult, validate } from '@angular/forms/signals';
import { Router } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { RoomsApi } from '../../core/api/rooms.api';
import { GameErrorCode, RoomCode } from '../../core/api/contract';
import { gameErrorMessage } from '../../core/api/game-error-message';
import { RoomSession } from '../../state/room-session';
import { SiteFooter } from '../../shared/site-footer/site-footer';
import { SiteHeader } from '../../shared/site-header/site-header';
import { Button } from '../../shared/ui/button/button';
import {
  normaliseRoomCode,
  ROOM_CODE_LENGTH,
  ROOM_NOT_FOUND,
  RoomCodeInput,
} from './room-code-input';

const CODE_INCOMPLETE = 'code-incomplete';
const SOMETHING_WENT_WRONG = $localize`Something went wrong. Please try again.`;
const ROOM_UNAVAILABLE = $localize`This room is full or its game has already started.`;

/** /play: split screen with "host a game" on one side and "join by code" on the other. */
@Component({
  selector: 'app-play',
  imports: [SiteHeader, SiteFooter, FormRoot, FormField, RoomCodeInput, Button],
  styleUrl: './play.css',
  template: `
    <app-site-header />
    <main class="split">
      <section class="panel host" aria-labelledby="host-heading">
        <div class="panel-body">
          <div class="intro">
            <span class="eyebrow" i18n>Start a new room</span>
            <h1 id="host-heading" i18n>Host a game</h1>
            <p i18n>
              You get a room code to share and pick the deck in the lobby. Everyone joins from their
              own phone.
            </p>
          </div>

          @if (hostError()) {
            <p class="alert" role="alert">✕ {{ hostError() }}</p>
          }

          <button
            type="button"
            appButton
            variant="yellow"
            size="lg"
            class="action"
            data-testid="create-room"
            [disabled]="busy()"
            (click)="create()"
          >
            {{ creating() ? creatingRoomLabel : createRoomLabel }}
          </button>
        </div>
      </section>

      <section
        #joinPanel
        class="panel join"
        tabindex="-1"
        data-testid="join-panel"
        aria-labelledby="join-heading"
      >
        <form class="panel-body" [formRoot]="joinForm">
          <div class="intro">
            <span class="eyebrow" i18n>Got a code?</span>
            <h2 id="join-heading" i18n>Join a game</h2>
            <p i18n>Ask the host for the {{ codeLength }}-character room code.</p>
          </div>

          <label class="field" i18n>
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
export class Play implements OnInit {
  protected readonly creatingRoomLabel = $localize`Creating room…`;
  protected readonly createRoomLabel = $localize`Create room`;
  /** The `code` query parameter (JOIN_CODE_PARAM) of an invite link, bound by the router. */
  readonly code = input<string>();

  private readonly auth = inject(AuthService);
  private readonly rooms = inject(RoomsApi);
  private readonly session = inject(RoomSession);
  private readonly router = inject(Router);
  private readonly injector = inject(Injector);
  private readonly joinPanel = viewChild.required<ElementRef<HTMLElement>>('joinPanel');

  protected readonly codeLength = ROOM_CODE_LENGTH;
  protected readonly creating = signal(false);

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

  protected readonly busy = computed(() => this.creating() || this.joinForm().submitting());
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
  protected readonly joinLabel = computed(() => {
    if (this.joinForm().submitting()) return $localize`Joining…`;
    return this.codeComplete() ? $localize`Join room` : $localize`Enter the room code`;
  });

  ngOnInit(): void {
    const code = this.code();
    if (code === undefined) return;
    this.joinForm.code().value.set(normaliseRoomCode(code));
    // On a phone the panels stack and the join panel can sit below the fold. Focusing it scrolls it into
    // view, so an invited player does not take "Create room" for the way in. Joining still takes a tap.
    if (this.codeComplete()) {
      afterNextRender(() => this.joinPanel().nativeElement.focus(), { injector: this.injector });
    }
  }

  protected async create(): Promise<void> {
    this.hostError.set(null);
    this.creating.set(true);
    try {
      await this.auth.ensureSession();
      // The room starts on the default deck; the host can change it in the lobby.
      const { roomCode } = await this.rooms.createRoom({});
      // POST /api/rooms returns no playerId, so the creator joins like everyone else.
      await this.enter(roomCode);
    } catch {
      this.hostError.set(SOMETHING_WENT_WRONG);
    } finally {
      this.creating.set(false);
    }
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
          message: $localize`No room with that code. Check it and try again.`,
          fieldTree: this.joinForm.code,
        };
      }
      // A full or started room's 409 has no body, so both get one message; a Solo game's names itself.
      this.joinError.set(
        !(e instanceof HttpErrorResponse && e.status === 409)
          ? SOMETHING_WENT_WRONG
          : e.error?.code === GameErrorCode.SoloGame
            ? gameErrorMessage(GameErrorCode.SoloGame)
            : ROOM_UNAVAILABLE,
      );
    }
    return null;
  }

  private async enter(roomCode: RoomCode): Promise<void> {
    await this.session.join(roomCode, { fresh: true });
    await this.router.navigate(['/lobby', roomCode]);
  }
}
