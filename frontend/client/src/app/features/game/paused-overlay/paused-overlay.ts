import {
  Component,
  computed,
  DestroyRef,
  ElementRef,
  inject,
  input,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { ServerClock } from '../../../core/realtime/server-clock';
import { Button } from '../../../shared/ui/button/button';
import { Icon } from '../../../shared/ui/icon/icon';
import { Panel } from '../../../shared/ui/panel/panel';

const TICK_MS = 1000;

/** Whole minutes and seconds since `since`, as `4:12`; never negative, even if `now` lags the server by a moment. */
function elapsedSince(since: string, now: number): string {
  const seconds = Math.max(0, Math.floor((now - Date.parse(since)) / 1000));
  return `${Math.floor(seconds / 60)}:${String(seconds % 60).padStart(2, '0')}`;
}

/**
 * The Host's Pause (CONTEXT.md) over the game board: how long it has been paused, no countdown, and Resume
 * for the host. Only its card takes the pointer, so the board behind it stays there to look at. The board's
 * live region announces the pause, since one created with its text is not reliably read out.
 */
@Component({
  selector: 'app-paused-overlay',
  imports: [Button, Icon, Panel],
  styles: `
    :host {
      position: absolute;
      inset: 0;
      z-index: 1;
      display: flex;
      justify-content: center;
      align-items: flex-start;
      padding: var(--space-5) var(--space-4);
      background: color-mix(in srgb, var(--surface-page) 70%, transparent);
      pointer-events: none;
    }

    .card {
      position: sticky;
      top: var(--space-5);
      display: grid;
      justify-items: center;
      gap: var(--space-3);
      text-align: center;
      pointer-events: auto;
    }

    h2 {
      margin: 0;
      font-family: var(--font-display);
      font-weight: var(--font-weight-regular);
      font-size: var(--display-sm);
      line-height: var(--line-height-tight);
      text-transform: uppercase;
    }

    .elapsed {
      margin: 0;
      font-size: var(--text-lg);
      font-variant-numeric: tabular-nums;
    }
  `,
  template: `
    <section appPanel tone="yellow" size="lg" class="card" aria-labelledby="paused-title">
      <h2 id="paused-title" i18n>Paused by the host</h2>
      <p class="elapsed" data-testid="paused-elapsed" i18n>Paused · {{ elapsed() }}</p>
      @if (canResume()) {
        <p i18n>The game ends if it stays paused for 30 minutes.</p>
        <button
          #resumeButton
          appButton
          variant="primary"
          type="button"
          data-testid="resume"
          (click)="resume.emit()"
          i18n
        >
          <app-icon name="play" /> Resume
        </button>
      }
    </section>
  `,
  host: { 'data-testid': 'paused-overlay' },
})
export class PausedOverlay {
  /** When the Host paused, as the server says. */
  readonly pausedAtUtc = input.required<string>();
  /** I am the Host, so the Resume is mine. */
  readonly canResume = input(false);
  readonly resume = output<void>();

  private readonly clock = inject(ServerClock);
  private readonly now = signal(this.clock.now());
  private readonly resumeButton = viewChild('resumeButton', {
    read: ElementRef<HTMLButtonElement>,
  });
  protected readonly elapsed = computed(() => elapsedSince(this.pausedAtUtc(), this.now()));

  constructor() {
    const timer = setInterval(() => this.now.set(this.clock.now()), TICK_MS);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
  }

  /** The way back, for the host whose Pause button the overlay just replaced. */
  focusResume(): void {
    this.resumeButton()?.nativeElement.focus();
  }
}
