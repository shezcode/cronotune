import { Component, inject, LOCALE_ID } from '@angular/core';
import { Router } from '@angular/router';

/** Locale builds share the API and stored identity; switching reloads the same client route. */
@Component({
  selector: 'app-language-picker',
  template: `
    <nav aria-label="Language" i18n-aria-label>
      <a
        [href]="href('en')"
        lang="en"
        hreflang="en"
        translate="no"
        [attr.aria-current]="locale === 'en' ? 'true' : null"
        >English</a
      >
      <a
        [href]="href('es')"
        lang="es"
        hreflang="es"
        translate="no"
        [attr.aria-current]="locale === 'es' ? 'true' : null"
        >Español</a
      >
    </nav>
  `,
  styles: `
    nav {
      display: flex;
      gap: var(--space-2);
      font-size: var(--text-xs);
    }
    a {
      display: inline-flex;
      align-items: center;
      min-height: 44px;
      color: inherit;
    }
    a[aria-current] {
      font-weight: bold;
      text-decoration-thickness: 3px;
    }
  `,
})
export class LanguagePicker {
  protected readonly locale = inject(LOCALE_ID);
  private readonly router = inject(Router);

  protected href(locale: 'en' | 'es'): string {
    return `/${locale}${this.router.url}`;
  }
}
