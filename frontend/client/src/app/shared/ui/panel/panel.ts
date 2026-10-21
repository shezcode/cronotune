import { Component, input } from '@angular/core';

export type PanelTone = 'raised' | 'primary' | 'yellow' | 'cyan' | 'lime';
export type PanelSize = 'md' | 'lg';

/** A surface block on any element: 3px ink border and a hard shadow, 6px at the `lg` size. */
@Component({
  selector: '[appPanel]',
  host: { '[class]': "tone() + ' ' + size()" },
  styles: `
    :host {
      display: block;
      box-sizing: border-box;
      padding: var(--space-5);
      color: var(--ink);
      background: var(--surface-raised);
      border: var(--border);
      border-radius: var(--radius);
      box-shadow: var(--shadow-hard);
    }

    :host(.lg) {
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

    :host(.lime) {
      background: var(--accent-lime);
    }
  `,
  template: `<ng-content />`,
})
export class Panel {
  readonly tone = input<PanelTone>('raised');
  readonly size = input<PanelSize>('md');
}
