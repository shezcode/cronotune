import { Component } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Panel } from '../ui/panel/panel';

// Secondary links only: the header already carries Play, Game rules and FAQ.
const LINKS = [
  { path: '/about', label: $localize`About` },
  { path: '/contact', label: $localize`Contact` },
  { path: '/privacy', label: $localize`Privacy` },
  { path: '/terms', label: $localize`Terms` },
];

/** Site footer: wordmark and tagline, secondary links (about, contact, legal) and the copyright line. */
@Component({
  selector: 'app-site-footer',
  imports: [RouterLink, Panel],
  styleUrl: './site-footer.css',
  template: `
    <footer class="site-footer">
      <div class="bar">
        <div class="brand">
          <a
            appPanel
            tone="primary"
            class="wordmark"
            routerLink="/"
            aria-label="Cronotune home"
            i18n
            i18n-aria-label
            >Cronotune</a
          >
          <p class="tagline">
            <span class="sentence" i18n>You swore it came out in '98.</span>&ngsp;<span
              class="sentence"
              i18n
              >It didn't.</span
            >
          </p>
        </div>
        <nav aria-label="Footer" i18n-aria-label>
          <ul>
            @for (link of links; track link.path) {
              <li>
                <a [routerLink]="link.path">{{ link.label }}</a>
              </li>
            }
          </ul>
        </nav>
      </div>
      <div class="copyright" i18n>© 2026 Cronotune</div>
    </footer>
  `,
})
export class SiteFooter {
  protected readonly links = LINKS;
}
