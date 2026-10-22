import { Component, computed, input, linkedSignal, output } from '@angular/core';
import { CdkDrag, CdkDragDrop, CdkDropList, CdkDropListGroup } from '@angular/cdk/drag-drop';
import { Card, YearInterval } from '../../../core/api/contract';
import { Button } from '../../../shared/ui/button/button';
import { placementIntervals } from '../../../core/game/placement-intervals';

type Slot =
  | { kind: 'zone'; key: string; index: number; zone: YearInterval }
  | { kind: 'card'; key: string; card: Card };

/**
 * A player's timeline with a drop zone in every gap (spec §10.4). Each zone carries the
 * `{ lowerBoundYear, upperBoundYear }` that `SubmitPlacement` needs, so no index-to-bounds translation
 * exists anywhere. Placing works by dragging the Mystery Track onto a zone, or on touch devices by
 * tapping a zone and confirming.
 *
 * Cards are tracked by identity, never by position, and opted out of page translation: Google
 * Translate swaps text nodes for translated copies, so a row whose text Angular rewrites in place
 * would keep showing the old card (#49).
 */
@Component({
  selector: 'app-timeline',
  imports: [Button, CdkDrag, CdkDropList, CdkDropListGroup],
  styleUrl: './timeline.css',
  template: `
    <div cdkDropListGroup class="timeline">
      @if (showPlacement()) {
        <div cdkDropList cdkDropListData="source" class="source" [cdkDropListDisabled]="disabled()">
          <div cdkDrag class="mystery-track" [cdkDragDisabled]="disabled()" aria-hidden="true">
            ?
          </div>
        </div>
      }

      <ol class="track" tabindex="0" aria-label="Your timeline">
        @for (slot of slots(); track slot.key) {
          @if (slot.kind === 'zone') {
            <li class="slot">
              <button
                cdkDropList
                type="button"
                data-testid="zone"
                class="zone"
                [attr.data-lower]="slot.zone.lowerBoundYear ?? ''"
                [attr.data-upper]="slot.zone.upperBoundYear ?? ''"
                [attr.aria-label]="label(slot.zone)"
                [attr.aria-pressed]="selected() === slot.index"
                [disabled]="disabled()"
                [cdkDropListDisabled]="disabled()"
                (click)="select(slot.index)"
                (cdkDropListDropped)="dropped($event, slot.zone)"
              ></button>
            </li>
          } @else {
            <li class="slot card-slot">
              <div class="card" data-testid="card" translate="no">
                <strong>{{ slot.card.releaseYear }}</strong>
                <span>{{ slot.card.title }}</span>
              </div>
            </li>
          }
        }
      </ol>

      @if (showPlacement()) {
        <button
          type="button"
          appButton
          variant="primary"
          data-testid="confirm"
          class="confirm"
          [disabled]="disabled() || selected() === null"
          (click)="confirm()"
        >
          Place card here
        </button>
      }
    </div>
  `,
})
export class Timeline {
  /** The owned cards (any order; zones are derived from their years). */
  readonly cards = input.required<readonly Card[]>();
  readonly disabled = input(false);
  /** Resolved rounds keep owned Cards visible without offering another placement. */
  readonly showPlacement = input(true);
  /** Emits exactly the payload `SubmitPlacement` needs. */
  readonly placed = output<YearInterval>();

  protected readonly zones = computed(() => placementIntervals(this.cards()));
  /** Zones and cards interleaved in year order: zone, card, zone, …, card, zone. */
  protected readonly slots = computed<Slot[]>(() => {
    const cards = [...this.cards()].sort((a, b) => a.releaseYear - b.releaseYear);
    const seen = new Map<string, number>();
    return this.zones().flatMap((zone, index): Slot[] => {
      const slot: Slot = { kind: 'zone', key: `zone:${index}`, index, zone };
      const card = cards[index];
      if (!card) return [slot];
      // Identity, not position: an inserted card must get a new row, never rewrite an existing one.
      const id = `${card.releaseYear}:${card.artist}:${card.title}`;
      const copy = seen.get(id) ?? 0;
      seen.set(id, copy + 1);
      return [slot, { kind: 'card', key: `card:${id}:${copy}`, card }];
    });
  });
  protected readonly selected = linkedSignal<YearInterval[], number | null>({
    source: this.zones,
    computation: () => null,
  });

  protected select(index: number): void {
    if (!this.disabled()) this.selected.set(index);
  }

  protected confirm(): void {
    const index = this.selected();
    if (this.disabled() || index === null) return;
    this.placed.emit(this.zones()[index]);
    this.selected.set(null);
  }

  protected dropped(event: CdkDragDrop<unknown>, zone: YearInterval): void {
    // The Mystery Track goes back to its tray; the server decides whether it stays on the timeline.
    event.item.reset();
    if (this.disabled() || event.previousContainer === event.container) return;
    this.placed.emit(zone);
  }

  protected label(zone: YearInterval): string {
    if (zone.lowerBoundYear === null) return `Place before ${zone.upperBoundYear}`;
    if (zone.upperBoundYear === null) return `Place after ${zone.lowerBoundYear}`;
    return `Place between ${zone.lowerBoundYear} and ${zone.upperBoundYear}`;
  }
}
