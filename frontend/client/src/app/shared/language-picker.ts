import { Component, DOCUMENT, inject, LOCALE_ID } from '@angular/core';
import { Router } from '@angular/router';

type Locale = 'en' | 'es';

/** Read by nginx.conf (and proxy.locales.mjs in dev) to pick the locale for unprefixed URLs over Accept-Language. */
export const LOCALE_COOKIE = 'cronotune_locale';

/** Locale builds share the API and stored identity; switching reloads the same client route. */
@Component({
  selector: 'app-language-picker',
  template: `
    <nav aria-label="Language" i18n-aria-label>
      @for (option of options; track option.locale) {
        <a
          [href]="href(option.locale)"
          [lang]="option.locale"
          [hreflang]="option.locale"
          [title]="option.name"
          translate="no"
          [attr.aria-current]="locale === option.locale ? 'true' : null"
          (click)="remember(option.locale)"
          >{{ option.code }}</a
        >
      }
    </nav>
  `,
  styles: `
    /* Same outer size as the appButton beside it: 44px including the border. */
    nav {
      display: inline-flex;
      box-sizing: border-box;
      min-height: 44px;
      border: var(--border);
      background: var(--surface-raised);
      box-shadow: var(--shadow-hard);
    }
    a {
      display: inline-flex;
      align-items: center;
      justify-content: center;
      min-width: 44px;
      box-sizing: border-box;
      color: var(--ink);
      font-size: var(--text-sm);
      font-weight: var(--font-weight-bold);
      text-decoration: none;
    }
    a + a {
      border-left: var(--border);
    }
    a:hover {
      text-decoration: underline;
      text-decoration-thickness: 2px;
    }
    a:focus-visible {
      outline: var(--focus-ring);
      outline-offset: var(--focus-ring-offset);
    }
    a[aria-current] {
      background: var(--accent-yellow);
    }
  `,
})
export class LanguagePicker {
  protected readonly locale = inject(LOCALE_ID);
  private readonly router = inject(Router);
  private readonly document = inject(DOCUMENT);

  protected readonly options: readonly { locale: Locale; code: string; name: string }[] = [
    { locale: 'en', code: 'EN', name: 'English' },
    { locale: 'es', code: 'ES', name: 'Español' },
  ];

  protected href(locale: Locale): string {
    return `/${locale}${this.router.url}`;
  }

  /** An explicit choice outranks the browser's language the next time an unprefixed link (such as an invite) opens. */
  protected remember(locale: Locale): void {
    this.document.cookie = `${LOCALE_COOKIE}=${locale}; path=/; max-age=31536000; SameSite=Lax`;
  }
}
