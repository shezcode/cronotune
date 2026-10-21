import { Component, signal } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';

const LINKS = [
  { path: '/play', label: 'Play' },
  { path: '/rules', label: 'Game rules' },
  { path: '/faq', label: 'FAQ' },
];

/** Sticky logged-out site header: inline nav at the wide layout, a toggled menu panel on phones. */
@Component({
  selector: 'app-site-header',
  imports: [RouterLink, RouterLinkActive],
  styleUrl: './site-header.css',
  template: `
    <header class="site-header">
      <div class="bar">
        <a class="wordmark press" routerLink="/" aria-label="Hitster home">Hitster</a>

        <nav class="wide-only nav" aria-label="Main">
          <ul>
            @for (link of links; track link.path) {
              <li>
                <a [routerLink]="link.path" routerLinkActive="active" ariaCurrentWhenActive="page">
                  {{ link.label }}
                </a>
              </li>
            }
          </ul>
        </nav>
        <div class="wide-only actions">
          <a class="button press" routerLink="/login">Log in</a>
          <a class="button primary press" routerLink="/play">Play now</a>
        </div>

        <button
          type="button"
          class="menu-toggle press"
          aria-controls="site-menu"
          [attr.aria-expanded]="open()"
          (click)="open.update((o) => !o)"
        >
          {{ open() ? 'Close' : 'Menu' }}<span aria-hidden="true">{{ open() ? '✕' : '☰' }}</span>
        </button>
      </div>

      @if (open()) {
        <nav id="site-menu" class="panel" aria-label="Main">
          <ul>
            @for (link of links; track link.path) {
              <li>
                <a
                  [routerLink]="link.path"
                  routerLinkActive="active"
                  ariaCurrentWhenActive="page"
                  (click)="open.set(false)"
                >
                  {{ link.label }}
                </a>
              </li>
            }
          </ul>
          <div class="panel-actions">
            <a class="button" routerLink="/login" (click)="open.set(false)">Log in</a>
            <a class="button primary" routerLink="/play" (click)="open.set(false)">Play now</a>
          </div>
        </nav>
      }
    </header>
  `,
})
export class SiteHeader {
  protected readonly links = LINKS;
  protected readonly open = signal(false);
}
