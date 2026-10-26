import { Component, computed, input } from '@angular/core';

export type StampVerdict = 'correct' | 'wrong';

const WORDS: Record<StampVerdict, string> = { correct: $localize`Correct!`, wrong: $localize`Nope` };

/** The reveal's verdict: a rotated block that slams in. It always spells the word, so colour is never the only signal. */
@Component({
  selector: 'app-stamp',
  host: { '[class]': "verdict() + ' ' + size()" },
  styles: `
    :host {
      display: inline-block;
      padding: var(--space-3) var(--space-6);
      border: var(--border);
      border-radius: var(--radius);
      box-shadow: var(--shadow-hard-lg);
      color: var(--ink);
      font-family: var(--font-display);
      font-weight: var(--font-weight-regular);
      font-size: var(--display-md);
      line-height: var(--line-height-tight);
      text-transform: uppercase;
      transform: rotate(-6deg);
      animation: slam var(--duration-slow) var(--ease-snap) both;
    }

    :host(.sm) {
      padding: var(--space-2) var(--space-3);
      font-size: var(--display-sm);
    }

    :host(.correct) {
      background: var(--status-correct);
    }

    :host(.wrong) {
      background: var(--status-wrong);
      animation:
        slam var(--duration-slow) var(--ease-snap) both,
        shake var(--duration-slow) var(--ease-snap) var(--duration-slow);
    }

    @keyframes slam {
      from {
        opacity: 0;
        transform: rotate(-14deg) scale(2.4);
      }
    }

    @keyframes shake {
      25% {
        transform: rotate(-6deg) translateX(-6px);
      }
      50% {
        transform: rotate(-6deg) translateX(6px);
      }
      75% {
        transform: rotate(-6deg) translateX(-3px);
      }
    }

    @media (prefers-reduced-motion: reduce) {
      :host,
      :host(.wrong) {
        animation: none;
      }
    }
  `,
  template: `{{ word() }}`,
})
export class Stamp {
  readonly verdict = input.required<StampVerdict>();
  readonly size = input<'md' | 'sm'>('md');

  protected readonly word = computed(() => WORDS[this.verdict()]);
}
