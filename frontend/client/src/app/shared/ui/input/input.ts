import { Component } from '@angular/core';

/**
 * A native text input, textarea or select with a thick border. It is marked as an error with
 * `aria-invalid="true"`, so the state screen readers hear and the one users see stay the same.
 */
@Component({
  selector: 'input[appInput], select[appInput], textarea[appInput]',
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

    :host(textarea) {
      resize: vertical;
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

    /*
     * Customizable select: browsers that support it let us style the open list too. Everywhere else the
     * rules above still apply and the browser draws its own list.
     */
    @supports (appearance: base-select) {
      :host(select),
      :host(select)::picker(select) {
        appearance: base-select;
      }

      :host(select) {
        display: flex;
        align-items: center;
        justify-content: space-between;
        gap: var(--space-3);
        padding-inline-end: var(--space-4);
        background-image: none;
      }

      /* The arrow is a token-coloured triangle that flips while the list is open. */
      :host(select)::picker-icon {
        content: '';
        width: 14px;
        height: 10px;
        background: var(--ink);
        clip-path: polygon(0 0, 100% 0, 50% 100%);
        transition: rotate var(--duration-base) var(--ease-snap);
      }

      :host(select:open)::picker-icon {
        rotate: 180deg;
      }

      :host(select)::picker(select) {
        box-sizing: border-box;
        /* Always open below the select; a long list scrolls in the space left rather than flipping over the form. */
        position-area: block-end;
        position-try-fallbacks: none;
        margin-block: var(--space-2);
        padding: 0;
        color: var(--ink);
        background: var(--surface-raised);
        border: var(--border);
        border-radius: var(--radius);
        box-shadow: var(--shadow-hard);
      }

      /* The options belong to the host component's template, so only ::ng-deep reaches them. */
      :host(select) ::ng-deep option {
        box-sizing: border-box;
        display: flex;
        align-items: center;
        justify-content: space-between;
        gap: var(--space-3);
        min-height: 48px;
        padding: var(--space-2) var(--space-3);
        font-weight: var(--font-weight-medium);
        cursor: pointer;
      }

      :host(select) ::ng-deep option + option {
        border-top: var(--border);
      }

      /* Before the hover rule, so the highlight still shows on the selected option. */
      :host(select) ::ng-deep option:checked {
        font-weight: var(--font-weight-bold);
        background: var(--accent-cyan);
      }

      :host(select) ::ng-deep option:hover,
      :host(select) ::ng-deep option:focus-visible {
        background: var(--accent-yellow);
      }

      :host(select) ::ng-deep option:focus-visible {
        outline: var(--focus-ring);
        outline-offset: calc(-1 * var(--focus-ring-width));
      }

      /* The empty alt keeps screen readers from announcing the tick; the option's checked state already says it. */
      :host(select) ::ng-deep option::checkmark {
        content: '✓' / '';
        order: 1;
      }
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
