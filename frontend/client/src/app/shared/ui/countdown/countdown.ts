import { Component, DestroyRef, computed, inject, input, signal } from '@angular/core';
import { ServerClock } from '../../../core/realtime/server-clock';

const TICK_MS = 250;
const WARN_SECONDS = 10;
const DANGER_SECONDS = 5;

function secondsUntil(deadline: string, now: number): number {
  return Math.max(0, Math.ceil((Date.parse(deadline) - now) / 1000));
}

/**
 * Seconds left until an absolute UTC deadline (spec §2.4): the client renders its own countdown, on the
 * server's clock rather than the device's, and the server stays authoritative about expiry. Shown as the
 * number beside a draining bar that turns yellow under 10 seconds and red-orange in the last 5.
 */
@Component({
  selector: 'app-countdown',
  styles: `
    :host {
      display: flex;
      align-items: center;
      gap: var(--space-2);
    }

    .countdown {
      min-width: 2ch;
      font-family: var(--font-display);
      font-size: var(--text-2xl);
      line-height: 1;
      text-align: end;
      font-variant-numeric: tabular-nums;
    }

    .track {
      display: block;
      flex: 1;
      min-width: 6rem;
      height: var(--space-5);
      background: var(--surface-raised);
      border: var(--border);
      box-shadow: var(--shadow-hard);
    }

    .fill {
      display: block;
      height: 100%;
      background: var(--accent-cyan);
      transition:
        width var(--duration-slow) linear,
        background-color var(--duration-fast) var(--ease-snap);
    }

    .fill[data-level='warn'] {
      background: var(--timer-warn);
    }

    .fill[data-level='danger'] {
      background: var(--timer-danger);
    }
  `,
  template: `
    @if (seconds() !== null) {
      <span class="countdown" role="timer">{{ seconds() }}</span>
      <span class="track" aria-hidden="true">
        <span class="fill" data-testid="countdown-fill" [attr.data-level]="level()" [style.width.%]="fill()"></span>
      </span>
    }
  `,
})
export class Countdown {
  readonly deadlineUtc = input.required<string | null>();
  /** The whole countdown's length, so the bar shows how much is gone. Without it the bar starts full. */
  readonly durationSeconds = input<number>();

  private readonly clock = inject(ServerClock);
  private readonly now = signal(this.clock.now());

  protected readonly seconds = computed(() => {
    const deadline = this.deadlineUtc();
    if (!deadline) return null;
    return secondsUntil(deadline, this.now());
  });

  /** What was left when this deadline arrived: the fallback length for the bar. */
  private readonly startSeconds = computed(() => {
    const deadline = this.deadlineUtc();
    return deadline ? secondsUntil(deadline, this.clock.now()) : 0;
  });

  protected readonly fill = computed(() => {
    const total = this.durationSeconds() ?? this.startSeconds();
    return total > 0 ? Math.min(100, ((this.seconds() ?? 0) / total) * 100) : 0;
  });

  protected readonly level = computed(() => {
    const left = this.seconds() ?? 0;
    if (left <= DANGER_SECONDS) return 'danger';
    return left < WARN_SECONDS ? 'warn' : 'calm';
  });

  constructor() {
    const timer = setInterval(() => this.now.set(this.clock.now()), TICK_MS);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
  }
}
