import { Component } from '@angular/core';

/**
 * A native text input or select with a thick border. It is marked as an error with
 * `aria-invalid="true"`, so the state screen readers hear and the one users see stay the same.
 */
@Component({
  selector: 'input[appInput], select[appInput]',
  styles: `
    :host {
      box-sizing: border-box;
      width: 100%;
      min-height: 52px;
      padding: var(--space-2) var(--space-3);
      font: inherit;
      font-size: var(--text-md);
      font-weight: var(--font-weight-regular);
      color: var(--ink);
      background: var(--surface-raised);
      border: var(--border);
      border-radius: var(--radius);
    }

    :host::placeholder {
      color: var(--ink);
      opacity: 0.6;
    }

    :host(select) {
      appearance: none;
      padding-inline-end: var(--space-7);
      /* A chevron from two ink half-squares, so the arrow is drawn with tokens rather than an image. */
      background-image:
        linear-gradient(45deg, transparent 50%, var(--ink) 50%),
        linear-gradient(135deg, var(--ink) 50%, transparent 50%);
      background-position:
        right calc(var(--space-4) + 6px) center,
        right var(--space-4) center;
      background-size: 6px 6px;
      background-repeat: no-repeat;
      cursor: pointer;
    }

    :host(:focus-visible) {
      box-shadow: var(--shadow-hard);
    }

    :host([aria-invalid='true']) {
      background-color: var(--status-wrong);
    }

    :host(:disabled) {
      background-color: var(--surface-page);
      border-style: dashed;
      cursor: not-allowed;
    }
  `,
  // Projects a select's options; an input has no children.
  template: `<ng-content />`,
})
export class Input {}
