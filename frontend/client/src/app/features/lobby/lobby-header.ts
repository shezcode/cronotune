import { Component, computed, ElementRef, inject, output, signal, viewChild } from '@angular/core';
import { RouterLink } from '@angular/router';
import { GameStore } from '../../state/game.store';

/**
 * The lobby's sticky header on one line: the wordmark, a ready meter with one segment per seat and a menu
 * with the rules and leaving the room. The room code is left to the lobby itself, which already shows it.
 */
@Component({
  selector: 'app-lobby-header',
  imports: [RouterLink],
  styleUrl: './lobby-header.css',
  host: { '(document:click)': 'closeIfOutside($event)' },
  template: `
    <header class="lobby-header">
      <div class="bar">
        <a class="wordmark press" routerLink="/" aria-label="Cronotune home" i18n i18n-aria-label
          >Cronotune</a
        >

        <div class="status" role="status">
          <span class="visually-hidden">{{ statusLabel() }}</span>
          <div class="ready" aria-hidden="true">
            <div class="ready-row">
              <span class="label" i18n>Ready</span>
              <span class="count">{{ ready() }}/{{ seats() }}</span>
            </div>
            <div class="meter">
              @for (on of slots(); track $index) {
                <span [class.on]="on"></span>
              }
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
            aria-controls="lobby-menu"
            [attr.aria-expanded]="open()"
            (click)="open.update((o) => !o)"
            i18n-aria-label
          >
            <span aria-hidden="true">{{ open() ? '✕' : '☰' }}</span>
          </button>
          @if (open()) {
            <ul id="lobby-menu" class="menu" aria-label="Lobby" i18n-aria-label>
              <li>
                <!-- A new tab, so the lobby stays put and still follows the game starting. -->
                <a routerLink="/rules" target="_blank" rel="noopener" (click)="close()" i18n
                  >How to play<span class="visually-hidden"> (opens in a new tab)</span></a
                >
              </li>
              <li>
                <button type="button" class="danger" data-testid="leave" (click)="leaveRoom()" i18n>
                  <span aria-hidden="true">✕</span> Leave room
                </button>
              </li>
            </ul>
          }
        </div>
      </div>
    </header>
  `,
})
export class LobbyHeader {
  /** The player asked to leave; the lobby owns telling the hub and going home. */
  readonly leave = output<void>();

  private readonly store = inject(GameStore);
  private readonly menuWrap = viewChild.required<ElementRef<HTMLElement>>('menuWrap');
  private readonly toggle = viewChild.required<ElementRef<HTMLButtonElement>>('toggle');

  protected readonly open = signal(false);
  protected readonly seats = computed(() => this.store.players().length);
  protected readonly ready = computed(() => this.store.readyCount());
  protected readonly slots = computed(() =>
    Array.from({ length: this.seats() }, (_, i) => i < this.ready()),
  );
  protected readonly statusLabel = computed(
    () => $localize`${this.ready()}:ready: of ${this.seats()}:seats: players ready.`,
  );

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

  protected leaveRoom(): void {
    this.open.set(false);
    this.leave.emit();
  }
}
