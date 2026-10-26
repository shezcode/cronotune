import { Component, ElementRef, inject, signal, viewChild } from '@angular/core';
import { Router, RouterLink, RouterLinkActive } from '@angular/router';
import { LanguagePicker } from '../language-picker';
import { AuthService } from '../../core/auth/auth.service';
import { Button } from '../ui/button/button';
import { Panel } from '../ui/panel/panel';

const LINKS = [
  { path: '/play', label: $localize`Play` },
  { path: '/rules', label: $localize`Game rules` },
  { path: '/faq', label: $localize`FAQ` },
];

/**
 * Sticky site header: inline nav at the wide layout, a toggled menu panel on phones. A logged-in user gets
 * their name, opening Profile and Log out, where everyone else gets Log in.
 */
@Component({
  selector: 'app-site-header',
  imports: [LanguagePicker, RouterLink, RouterLinkActive, Button, Panel],
  styleUrl: './site-header.css',
  host: { '(document:click)': 'closeAccountIfOutside($event)' },
  template: `
    <header class="site-header">
      <div class="bar">
        <a
          appPanel
          tone="primary"
          class="wordmark press"
          routerLink="/"
          aria-label="Cronotune home"
          i18n
          i18n-aria-label
          >Cronotune</a
        >

        <nav class="wide-only nav" aria-label="Main" i18n-aria-label>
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
          @if (auth.isRegistered()) {
            <div
              #account
              class="account"
              (keydown.escape)="closeAccount(true)"
              (focusout)="closeAccountIfOutside($event)"
            >
              <button
                #accountToggle
                type="button"
                appButton
                class="account-toggle"
                aria-controls="account-menu"
                [attr.aria-expanded]="accountOpen()"
                (click)="accountOpen.update((o) => !o)"
              >
                <span class="name" i18n>{{ auth.displayName() }}</span
                ><span aria-hidden="true">{{ accountOpen() ? '▴' : '▾' }}</span>
              </button>
              @if (accountOpen()) {
                <ul
                  appPanel
                  id="account-menu"
                  class="account-menu"
                  aria-label="Account"
                  i18n-aria-label
                >
                  <li>
                    <a routerLink="/profile" (click)="closeAccount()" i18n>Profile</a>
                  </li>
                  <li>
                    <button type="button" (click)="logOut()" i18n>Log out</button>
                  </li>
                </ul>
              }
            </div>
          } @else {
            <a appButton routerLink="/login" i18n>Log in</a>
          }
          <a appButton variant="primary" routerLink="/play" i18n>Play now</a>
        </div>

        <app-language-picker />

        <button
          type="button"
          appButton
          class="menu-toggle"
          aria-controls="site-menu"
          [attr.aria-expanded]="open()"
          (click)="open.update((o) => !o)"
        >
          {{ open() ? closeLabel : menuLabel
          }}<span aria-hidden="true">{{ open() ? '✕' : '☰' }}</span>
        </button>
      </div>

      @if (open()) {
        <nav id="site-menu" class="panel" aria-label="Main" i18n-aria-label>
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
          @if (auth.isRegistered()) {
            <p class="signed-in" i18n>
              Logged in as <strong>{{ auth.displayName() }}</strong>
            </p>
          }
          <div class="panel-actions">
            @if (auth.isRegistered()) {
              <a appButton routerLink="/profile" (click)="open.set(false)" i18n>Profile</a>
              <button type="button" appButton (click)="logOut()" i18n>Log out</button>
            } @else {
              <a appButton routerLink="/login" (click)="open.set(false)" i18n>Log in</a>
            }
            <a appButton variant="primary" routerLink="/play" (click)="open.set(false)" i18n
              >Play now</a
            >
          </div>
        </nav>
      }
    </header>
  `,
})
export class SiteHeader {
  protected readonly closeLabel = $localize`Close`;
  protected readonly menuLabel = $localize`Menu`;
  protected readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly account = viewChild<ElementRef<HTMLElement>>('account');
  private readonly accountToggle = viewChild('accountToggle', {
    read: ElementRef<HTMLButtonElement>,
  });

  protected readonly links = LINKS;
  protected readonly open = signal(false);
  protected readonly accountOpen = signal(false);

  protected closeAccount(refocus = false): void {
    if (!this.accountOpen()) return;
    this.accountOpen.set(false);
    if (refocus) this.accountToggle()?.nativeElement.focus();
  }

  /** A click elsewhere, or focus tabbing out of the dropdown, closes it. */
  protected closeAccountIfOutside(event: MouseEvent | FocusEvent): void {
    const target = event instanceof FocusEvent ? event.relatedTarget : event.target;
    if (!this.account()?.nativeElement.contains(target as Node | null)) this.closeAccount();
  }

  protected async logOut(): Promise<void> {
    this.accountOpen.set(false);
    this.open.set(false);
    await this.auth.logout();
    await this.router.navigateByUrl('/');
  }
}
