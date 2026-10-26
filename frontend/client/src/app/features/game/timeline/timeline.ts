import { Component, computed, input, linkedSignal, output } from '@angular/core';
import { CdkDrag, CdkDragDrop, CdkDropList, CdkDropListGroup } from '@angular/cdk/drag-drop';
import { Card, YearInterval } from '../../../core/api/contract';
import { Button } from '../../../shared/ui/button/button';
import { placementIntervals } from '../../../core/game/placement-intervals';

type Slot =
  | { kind: 'zone'; key: string; index: number; zone: YearInterval; range: string; phrase: string }
  | { kind: 'mark'; key: string; result: 'locked' | 'incorrect'; range: string }
  | { kind: 'card'; key: string; card: Card; placed: boolean };

/**
 * Where the Round's Track went, for everyone to see: the locked gap until the reveal, and through it either
 * that gap again (incorrect) or the Card it became (correct). The unconfirmed pick is never one: it stays the
 * active player's own.
 */
export type PlacementMark =
  { result: 'locked' | 'incorrect'; gap: YearInterval } | { result: 'correct'; card: Card };

/**
 * A player's timeline, the viewer's own or another player's, with a drop zone in every gap (spec §10.4).
 * Each zone carries the `{ lowerBoundYear, upperBoundYear }` that `SubmitPlacement` needs, so no
 * index-to-bounds translation exists anywhere. Placing works by dragging the Mystery Track onto a zone, or on touch devices by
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
      <div class="head">
        <div class="heading">
          <h2>{{ heading() }}</h2>
          <span class="count" data-testid="count">
            {{ cards().length }} {{ cards().length === 1 ? cardLabel : cardsLabel }}
          </span>
        </div>
        @if (showPlacement()) {
          <div
            cdkDropList
            cdkDropListData="source"
            class="source"
            [cdkDropListDisabled]="disabled()"
          >
            <div cdkDrag class="mystery-track" [cdkDragDisabled]="disabled()" aria-hidden="true">
              ?
            </div>
          </div>
        }
      </div>

      <ol class="track" [attr.aria-label]="heading()">
        @for (slot of slots(); track slot.key) {
          @if (slot.kind === 'zone') {
            <li>
              <button
                cdkDropList
                type="button"
                data-testid="zone"
                class="zone"
                [attr.data-lower]="slot.zone.lowerBoundYear ?? ''"
                [attr.data-upper]="slot.zone.upperBoundYear ?? ''"
                [attr.aria-label]="label(slot, selected() === slot.index)"
                [attr.aria-pressed]="selected() === slot.index"
                [disabled]="disabled()"
                [cdkDropListDisabled]="disabled()"
                (click)="select(slot.index)"
                (cdkDropListDropped)="dropped($event, slot.zone)"
              >
                <span [class.guess]="selected() === slot.index">
                  @if (selected() === slot.index) {
                    <strong i18n>Your guess</strong>&ngsp;
                  }
                  <span>{{ slot.range }}</span>
                </span>
              </button>
            </li>
          } @else if (slot.kind === 'mark') {
            <li>
              <div class="mark" data-testid="placed-gap" [attr.data-result]="slot.result">
                <strong>{{ slot.result === 'locked' ? lockedLabel : placedLabel }}</strong
                >&ngsp;
                <span>{{ slot.range }}</span>
              </div>
            </li>
          } @else {
            <li>
              <div class="card" data-testid="card" translate="no" [class.placed]="slot.placed">
                @if (slot.placed) {
                  <span class="visually-hidden" i18n>Placed correctly:</span>
                }
                <strong class="year">{{ slot.card.releaseYear }}</strong>
                <span class="song">
                  <span class="title">{{ slot.card.title }}</span>
                  <span class="artist">{{ slot.card.artist }}</span>
                </span>
              </div>
            </li>
          }
        }
      </ol>

      @if (showConfirm()) {
        <button
          type="button"
          appButton
          variant="primary"
          data-testid="confirm"
          class="confirm"
          size="lg"
          [notReady]="selected() === null"
          [disabled]="disabled() || selected() === null"
          (click)="confirm()"
        >
          {{ selected() === null ? pickSpotLabel + whose() : placeHereLabel }}
        </button>
      }
      <!-- Whatever the board shows in the confirm button's place once the round resolves. -->
      <ng-content />
    </div>
  `,
})
export class Timeline {
  protected readonly cardLabel = $localize`card`;
  protected readonly cardsLabel = $localize`cards`;
  protected readonly lockedLabel = $localize`Locked in`;
  protected readonly placedLabel = $localize`Placed here`;
  protected readonly pickSpotLabel = $localize`Pick a spot on `;
  protected readonly placeHereLabel = $localize`Place card here`;
  /** The owned cards (any order; zones are derived from their years). */
  readonly cards = input.required<readonly Card[]>();
  /** Whose timeline it is: another player's display name, or null for the viewer's own. */
  readonly ownerName = input<string | null>(null);
  readonly disabled = input(false);
  /** Resolved rounds keep owned Cards visible without offering another placement. */
  readonly showPlacement = input(true);
  /** Where the Round's Track went, once its placement has locked. */
  readonly mark = input<PlacementMark | null>(null);
  /** Emits exactly the payload `SubmitPlacement` needs. */
  readonly placed = output<YearInterval>();
  /** Every pick, before it is confirmed: the turn's deadline places the card at the latest one. */
  readonly picked = output<YearInterval>();

  /** "your timeline" or "Alex's timeline", mid-sentence. */
  protected readonly whose = computed(() => {
    const owner = this.ownerName();
    return owner === null ? $localize`your timeline` : $localize`${owner}:owner:'s timeline`;
  });
  protected readonly heading = computed(
    () => this.whose()[0].toUpperCase() + this.whose().slice(1),
  );
  protected readonly zones = computed(() => placementIntervals(this.cards()));
  /**
   * Zones and cards interleaved in year order: zone, card, zone, …, card, zone. Cards only when not placing,
   * but a marked gap shows either way.
   */
  protected readonly slots = computed<Slot[]>(() => {
    const cards = [...this.cards()].sort((a, b) => a.releaseYear - b.releaseYear);
    const showPlacement = this.showPlacement();
    const mark = this.mark();
    const placedId = mark?.result === 'correct' ? cardKey(mark.card) : null;
    const markedGap = mark?.result === 'correct' ? null : mark;
    const seen = new Map<string, number>();
    return this.zones().flatMap((zone, index): Slot[] => {
      const zoneSlots: Slot[] =
        markedGap && sameGap(markedGap.gap, zone)
          ? [
              {
                kind: 'mark',
                key: `mark:${index}`,
                result: markedGap.result,
                range: describe(zone).range,
              },
            ]
          : showPlacement
            ? [{ kind: 'zone', key: `zone:${index}`, index, zone, ...describe(zone) }]
            : [];
      const card = cards[index];
      if (!card) return zoneSlots;
      // Identity, not position: an inserted card must get a new row, never rewrite an existing one.
      const id = cardKey(card);
      const copy = seen.get(id) ?? 0;
      seen.set(id, copy + 1);
      const placed = id === placedId && copy === 0;
      return [...zoneSlots, { kind: 'card', key: `card:${id}:${copy}`, card, placed }];
    });
  });
  /** Kept through the placement's round trip; a new timeline or round starts with no pick. */
  protected readonly selected = linkedSignal<[YearInterval[], boolean], number | null>({
    source: () => [this.zones(), this.showPlacement()],
    computation: () => null,
  });
  /** Only the player making a move needs it, and a picked spot keeps it while the placement is in flight. */
  protected readonly showConfirm = computed(
    () => this.showPlacement() && (!this.disabled() || this.selected() !== null),
  );

  protected select(index: number): void {
    if (this.disabled()) return;
    this.selected.set(index);
    this.picked.emit(this.zones()[index]);
  }

  protected confirm(): void {
    const index = this.selected();
    if (this.disabled() || index === null) return;
    this.placed.emit(this.zones()[index]);
  }

  protected dropped(event: CdkDragDrop<unknown>, zone: YearInterval): void {
    // The Mystery Track goes back to its tray; the server decides whether it stays on the timeline.
    event.item.reset();
    if (this.disabled() || event.previousContainer === event.container) return;
    this.placed.emit(zone);
  }

  /** Contains the gap's visible text, so speech-input users can say what they see (WCAG 2.5.3). */
  protected label({ phrase }: { phrase: string }, selected: boolean): string {
    return selected ? $localize`Your guess, ${phrase}` : $localize`Place ${phrase}`;
  }
}

/** A Card's identity: its row key, and how the Card a correct placement became is found. */
function cardKey(card: Card): string {
  return `${card.releaseYear}:${card.artist}:${card.title}`;
}

function sameGap(a: YearInterval, b: YearInterval): boolean {
  return a.lowerBoundYear === b.lowerBoundYear && a.upperBoundYear === b.upperBoundYear;
}

/** A gap as visible text ("Between 1985 and 1992") and as the same words mid-sentence. */
function describe(zone: YearInterval): { range: string; phrase: string } {
  const [word, years] = words(zone);
  return { range: `${word} ${years}`.trim(), phrase: `${word.toLowerCase()} ${years}`.trim() };
}

function words({ lowerBoundYear: lower, upperBoundYear: upper }: YearInterval): [string, string] {
  if (lower === null && upper === null) return [$localize`Anywhere`, ''];
  if (lower === null) return [$localize`Before`, `${upper}`];
  if (upper === null) return [$localize`After`, `${lower}`];
  if (lower === upper) return [$localize`In`, `${lower}`];
  return [$localize`Between`, $localize`${lower}:lower: and ${upper}:upper:`];
}
