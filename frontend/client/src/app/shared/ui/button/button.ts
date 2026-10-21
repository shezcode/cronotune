import { Component, input } from '@angular/core';

export type ButtonVariant = 'primary' | 'secondary' | 'yellow' | 'cyan';
export type ButtonSize = 'md' | 'lg';

/**
 * A native button or link styled as a hard-shadowed block that presses into its shadow.
 * `notReady` draws a dashed placeholder for an action that is waiting on the user (e.g. an incomplete code).
 */
@Component({
  selector: 'button[appButton], a[appButton]',
  host: {
    '[class]': "variant() + ' ' + size()",
    '[class.not-ready]': 'notReady()',
  },
  styles: `
    :host {
      display: inline-flex;
      align-items: center;
      justify-content: center;
      gap: var(--space-2);
      box-sizing: border-box;
      min-height: 44px;
      padding: 0 var(--space-4);
      font: inherit;
      font-weight: var(--font-weight-bold);
      color: var(--ink);
      text-decoration: none;
      background: var(--surface-raised);
      border: var(--border);
      border-radius: var(--radius);
      box-shadow: var(--shadow-hard);
      cursor: pointer;
      transition:
        transform var(--duration-fast) var(--ease-snap),
        box-shadow var(--duration-fast) var(--ease-snap);
    }

    :host(.lg) {
      min-height: 56px;
      padding: 0 var(--space-6);
      font-size: var(--text-lg);
      box-shadow: var(--shadow-hard-lg);
    }

    :host(.primary) {
      background: var(--accent-primary);
    }

    :host(.yellow) {
      background: var(--accent-yellow);
    }

    :host(.cyan) {
      background: var(--accent-cyan);
    }

    :host(:enabled:hover),
    :host(a:not([aria-disabled='true']):hover) {
      transform: translate(-2px, -2px);
    }

    :host(.md:enabled:hover),
    :host(a.md:not([aria-disabled='true']):hover) {
      box-shadow: var(--shadow-hard-lg);
    }

    :host(:enabled:active),
    :host(a:not([aria-disabled='true']):active) {
      transform: translate(4px, 4px);
      box-shadow: none;
    }

    :host(.lg:enabled:active),
    :host(a.lg:not([aria-disabled='true']):active) {
      transform: translate(6px, 6px);
    }

    :host(:disabled),
    :host([aria-disabled='true']) {
      background: var(--surface-page);
      box-shadow: none;
      transform: none;
      cursor: not-allowed;
    }

    /* Waiting on the user: a dashed outline with no fill or shadow reads as a placeholder, not a button. */
    :host(.not-ready) {
      background: transparent;
      border-style: dashed;
      box-shadow: none;
    }
  `,
  template: `<ng-content />`,
})
export class Button {
  readonly variant = input<ButtonVariant>('secondary');
  readonly size = input<ButtonSize>('md');
  readonly notReady = input(false);
}
