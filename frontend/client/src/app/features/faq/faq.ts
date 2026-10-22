import { Component } from '@angular/core';
import { SiteFooter } from '../../shared/site-footer/site-footer';
import { SiteHeader } from '../../shared/site-header/site-header';
import { Panel } from '../../shared/ui/panel/panel';

/** Short answers to common questions about playing Hitster Online. */
@Component({
  selector: 'app-faq',
  imports: [SiteHeader, SiteFooter, Panel],
  styleUrl: './faq.css',
  template: `
    <app-site-header />
    <main class="faq">
      <header class="intro">
        <p class="eyebrow">Good to know</p>
        <h1>Frequently asked questions</h1>
        <p>Quick answers before you start your music timeline.</p>
      </header>

      <section class="questions" aria-label="Frequently asked questions">
        <details appPanel tone="cyan">
          <summary>Do I need an account to play?</summary>
          <p>No. You can play as a guest, create a room, and invite friends with its room code. An account is optional.</p>
        </details>
        <details appPanel tone="yellow">
          <summary>Where do the Tracks and previews come from?</summary>
          <p>The catalogue is curated from music metadata. Deezer provides the 30-second audio previews at play time. Previews are streamed through the game and are not stored.</p>
        </details>
        <details appPanel tone="lime">
          <summary>How are release years checked?</summary>
          <p>Years are compared across MusicBrainz, Wikidata, Spotify, and Deezer. A year is verified when at least two sources agree within a year, one is MusicBrainz or Wikidata, and no source gives an earlier year. A human correction takes precedence.</p>
        </details>
        <details appPanel>
          <summary>How many people can play, and what devices do we need?</summary>
          <p>Each room supports 2 to 6 players. Play in a browser on your own devices; the host can choose whether a preview plays on every device or only on the active player's device.</p>
        </details>
        <details appPanel tone="cyan">
          <summary>What happens if I disconnect?</summary>
          <p>Your seat is kept for two minutes so you can reconnect and continue. If you do not return before then, your seat is removed. Reconnection is not available after a server restart.</p>
        </details>
      </section>
    </main>
    <app-site-footer />
  `,
})
export class Faq {}
