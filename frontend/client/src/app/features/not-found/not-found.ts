import { Component } from '@angular/core';
import { RouterLink } from '@angular/router';
import { SiteHeader } from '../../shared/site-header/site-header';
import { Button } from '../../shared/ui/button/button';

/** Where a link that names nothing lands, such as a room that does not exist (any more): a 404 drawn as a Track card. */
@Component({
  selector: 'app-not-found',
  imports: [SiteHeader, Button, RouterLink],
  styleUrl: './not-found.css',
  template: `
    <app-site-header />
    <main class="not-found">
      <div class="card" aria-hidden="true">
        <span class="card-label" i18n>Unknown track</span>
        <span class="card-code">404</span>
        <span class="card-meta" i18n>Artist unknown · Year unknown</span>
      </div>
      <div class="message">
        <p class="eyebrow" i18n>Error 404</p>
        <h1 i18n>This page isn't in the deck</h1>
        <p class="lead" i18n>
          The link may be broken, or the room you're looking for has already ended.
        </p>
        <div class="buttons">
          <a appButton variant="primary" size="lg" routerLink="/" i18n>Back to home</a>
          <a appButton size="lg" routerLink="/play" i18n>Join a game</a>
        </div>
      </div>
    </main>
  `,
})
export class NotFound {}
