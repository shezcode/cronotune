import { Component, input, output } from '@angular/core';
import { Icon } from '../icon/icon';

export type ToastKind = 'error' | 'notice';

/** One square, hard-shadowed toast. An error interrupts as an alert; a notice is a polite status. */
@Component({
  selector: 'app-toast',
  imports: [Icon],
  host: {
    '[class]': 'kind()',
    '[attr.role]': "kind() === 'error' ? 'alert' : 'status'",
  },
  styles: `
    :host {
      display: flex;
      align-items: center;
      gap: var(--space-3);
      padding: var(--space-2) var(--space-2) var(--space-2) var(--space-4);
      background: var(--surface-raised);
      color: var(--ink);
      border: var(--border);
      border-radius: var(--radius);
      box-shadow: var(--shadow-hard);
      font-weight: var(--font-weight-bold);
    }

    :host(.error) {
      background: var(--status-wrong);
    }

    p {
      flex: 1;
      margin: 0;
    }

    button {
      min-height: 44px;
      padding: 0 var(--space-3);
      font: inherit;
      color: var(--ink);
      background: var(--surface-raised);
      border: var(--border);
      border-radius: var(--radius);
      cursor: pointer;
      text-transform: uppercase;
    }

    button:hover {
      background: var(--accent-yellow);
    }
  `,
  template: `
    <app-icon [name]="kind() === 'error' ? 'cross' : 'dot'" />
    <p>{{ message() }}</p>
    <button type="button" (click)="dismissed.emit()" i18n>Dismiss</button>
  `,
})
export class Toast {
  readonly message = input.required<string>();
  readonly kind = input<ToastKind>('notice');
  readonly dismissed = output();
}
