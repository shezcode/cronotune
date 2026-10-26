import { Component, inject } from '@angular/core';
import { AuthService } from '../../core/auth/auth.service';
import { SiteFooter } from '../../shared/site-footer/site-footer';
import { SiteHeader } from '../../shared/site-header/site-header';

/** /profile: the logged-in user's page. Stats and match history land here later (spec §9). */
@Component({
  selector: 'app-profile',
  imports: [SiteHeader, SiteFooter],
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      min-height: 100vh;
    }

    main {
      flex: 1;
      width: 100%;
      max-width: 720px;
      margin: 0 auto;
      padding: var(--space-6) var(--space-4) var(--space-7);
      box-sizing: border-box;
    }

    h1 {
      margin: 0 0 var(--space-3);
      font-family: var(--font-display);
      font-weight: var(--font-weight-regular);
      font-size: var(--text-2xl);
      text-transform: uppercase;
    }
  `,
  template: `
    <app-site-header />
    <main>
      <h1>{{ auth.displayName() }}</h1>
      <p i18n>Your stats and match history will show up here.</p>
    </main>
    <app-site-footer />
  `,
})
export class Profile {
  protected readonly auth = inject(AuthService);
}
