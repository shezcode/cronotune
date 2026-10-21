import { Component, input } from '@angular/core';

export type BadgeTone = 'raised' | 'primary' | 'yellow' | 'cyan' | 'lime';

/** A small uppercase label block, e.g. "ready", "host" or "online". */
@Component({
  selector: '[appBadge]',
  host: { '[class]': 'tone()' },
  styles: `
    :host {
      display: inline-flex;
      align-items: center;
      gap: var(--space-1);
      padding: var(--space-1) var(--space-2);
      color: var(--ink);
      background: var(--surface-raised);
      border: var(--border);
      border-radius: var(--radius);
      font-size: var(--text-xs);
      font-weight: var(--font-weight-bold);
      line-height: var(--line-height-tight);
      text-transform: uppercase;
      letter-spacing: 0.08em;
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
export class Badge {
  readonly tone = input<BadgeTone>('raised');
}
