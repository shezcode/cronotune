import { Component, input, output } from '@angular/core';
import { Toast, ToastKind } from './toast';

export interface ToastItem {
  id: number;
  message: string;
  kind: ToastKind;
}

/** The overlay pane's content: the open toasts, newest last. */
@Component({
  selector: 'app-toast-stack',
  imports: [Toast],
  styles: `
    :host {
      display: grid;
      gap: var(--space-3);
      width: min(28rem, calc(100vw - 2 * var(--space-4)));
    }
  `,
  template: `
    @for (toast of toasts(); track toast.id) {
      <app-toast [message]="toast.message" [kind]="toast.kind" (dismissed)="dismissed.emit(toast.id)" />
    }
  `,
})
export class ToastStack {
  readonly toasts = input.required<readonly ToastItem[]>();
  readonly dismissed = output<number>();
}
