import {
  Component,
  computed,
  ElementRef,
  inject,
  input,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { GameStore } from '../../../state/game.store';

/**
 * The game board's sticky header on one line: the wordmark, the room's status (whose turn it is, and the
 * room code from tablet width up) and a menu with the rules and leaving the game.
 */
@Component({
  selector: 'app-game-header',
  imports: [RouterLink],
  styleUrl: './game-header.css',
  host: { '(document:click)': 'closeIfOutside($event)' },
  template: `
    <header class="game-header">
      <div class="bar">
        <a class="wordmark press" routerLink="/" aria-label="Hitster home">Hitster</a>

        <div class="status" role="status">
          <span class="visually-hidden">{{ statusLabel() }}</span>
          <div class="code" aria-hidden="true">
            <span class="label">Room</span>
            <span class="value" data-testid="header-room-code">{{ roomCode() }}</span>
          </div>
          <div class="turn" aria-hidden="true">
            @if (turnInitial(); as initial) {
              <span class="avatar" [class.mine]="myTurn()">{{ initial }}</span>
            }
            <div class="turn-text">
              <span class="label">Turn</span>
              <span class="turn-name" data-testid="turn-name">{{ turnText() }}</span>
            </div>
          </div>
        </div>

        <div
          #menuWrap
          class="menu-wrap"
          (keydown.escape)="close(true)"
          (focusout)="closeIfOutside($event)"
        >
          <button
            #toggle
            type="button"
            class="menu-toggle press"
            data-testid="menu-toggle"
            aria-label="Menu"
            aria-controls="game-menu"
            [attr.aria-expanded]="open()"
            (click)="open.update((o) => !o)"
          >
            <span aria-hidden="true">{{ open() ? '✕' : '☰' }}</span>
          </button>
          @if (open()) {
            <ul id="game-menu" class="menu" aria-label="Game">
              <li>
                <!-- A new tab, so the game stays put and the player keeps their seat and the clock. -->
                <a routerLink="/rules" target="_blank" rel="noopener" (click)="close()"
                  >How to play<span class="visually-hidden"> (opens in a new tab)</span></a
                >
              </li>
              <li>
                <button type="button" class="danger" data-testid="leave" (click)="leaveGame()">
                  <span aria-hidden="true">✕</span> Leave game
                </button>
              </li>
            </ul>
          }
        </div>
      </div>
    </header>
  `,
})
export class GameHeader {
  readonly roomCode = input.required<string>();
  /** The player asked to leave; the board owns disconnecting from the hub and going home. */
  readonly leave = output<void>();

  private readonly store = inject(GameStore);
  private readonly menuWrap = viewChild.required<ElementRef<HTMLElement>>('menuWrap');
  private readonly toggle = viewChild.required<ElementRef<HTMLButtonElement>>('toggle');

  protected readonly open = signal(false);
  private readonly activeId = computed(() => this.store.roundState()?.activePlayerId ?? null);
  /** Mine from the turn starting until the next one, not `store.isMyTurn`, which ends when I lock a placement. */
  protected readonly myTurn = computed(
    () => this.activeId() !== null && this.activeId() === this.store.myPlayerId(),
  );
  /** The active player's name; null between turns, when nobody is up. */
  private readonly activeName = computed(
    () => this.store.players().find((p) => p.playerId === this.activeId())?.displayName ?? null,
  );
  protected readonly turnInitial = computed(() => this.activeName()?.trim()[0]?.toUpperCase() ?? null);
  protected readonly turnText = computed(() =>
    this.myTurn() ? 'Your turn' : (this.activeName() ?? '–'),
  );
  protected readonly statusLabel = computed(() => {
    const room = `Room ${this.roomCode()}.`;
    if (this.myTurn()) return `${room} Your turn.`;
    const name = this.activeName();
    return name ? `${room} ${name}'s turn.` : room;
  });

  protected close(refocus = false): void {
    if (!this.open()) return;
    this.open.set(false);
    if (refocus) this.toggle().nativeElement.focus();
  }

  /**
   * A click elsewhere, or focus tabbing out of the menu, closes it. A focusout with no new target is left to
   * the click: Safari does not focus a clicked button, so closing then would swallow the click on an item.
   */
  protected closeIfOutside(event: MouseEvent | FocusEvent): void {
    const target = event instanceof FocusEvent ? event.relatedTarget : event.target;
    if (target === null) return;
    if (!this.menuWrap().nativeElement.contains(target as Node)) this.close();
  }

  protected leaveGame(): void {
    this.open.set(false);
    this.leave.emit();
  }
}
