import { Component } from '@angular/core';
import { RouterLink } from '@angular/router';
import { SiteFooter } from '../../shared/site-footer/site-footer';
import { SiteHeader } from '../../shared/site-header/site-header';
import { Button } from '../../shared/ui/button/button';
import { Panel } from '../../shared/ui/panel/panel';

/** What Cronotune is: the game, its decks, how years are verified, and that it is still a work in progress. */
@Component({
  selector: 'app-about',
  imports: [RouterLink, SiteHeader, SiteFooter, Button, Panel],
  styleUrl: './about.css',
  template: `
    <app-site-header />
    <main class="about">
      <header class="intro">
        <p class="eyebrow" i18n>Behind the music</p>
        <h1 i18n>About Cronotune</h1>
        <p i18n>
          Cronotune is a real-time online party game. Listen to a mystery track, then place it on
          your timeline where you think its release year belongs. Play with 2 to 6 friends, right in
          the browser.
        </p>
      </header>

      <section class="wip" appPanel tone="yellow" aria-labelledby="wip-heading">
        <p class="eyebrow" i18n>Heads up</p>
        <h2 id="wip-heading" i18n>Work in progress</h2>
        <p i18n>
          Cronotune is under active development. Expect bugs, rough edges and changes from one visit
          to the next. Rooms and games can be reset without warning, so do not rely on a game
          surviving an update. If something breaks, thanks for your patience.
        </p>
      </section>

      <section aria-labelledby="decks-heading">
        <h2 id="decks-heading" i18n>The decks</h2>
        <p i18n>
          Three curated decks ship with the game, and a Mix pools every deck of a language. The host
          picks one in the lobby.
        </p>
        <ul class="decks">
          <li appPanel tone="cyan">Cronotune Español</li>
          <li appPanel tone="lime">Cronotune US</li>
          <li appPanel>Cronotune Platinum</li>
        </ul>
      </section>

      <section aria-labelledby="years-heading">
        <h2 id="years-heading" i18n>How years are verified</h2>
        <p i18n>
          Only tracks with a verified release year are ever played. Each year is checked against
          MusicBrainz, Wikidata, Spotify and Deezer. It counts as verified when at least two sources
          agree within a year, one of them is MusicBrainz or Wikidata, and none dates the track
          earlier. A human correction always wins.
        </p>
      </section>

      <section aria-labelledby="independent-heading">
        <h2 id="independent-heading" i18n>An independent project</h2>
        <p i18n>
          Cronotune is a small independent project. You can join a room as a guest, no account
          needed. It is not affiliated with, or endorsed by, Spotify, Deezer, MusicBrainz, Wikidata
          or any commercial music game. Previews are streamed from Deezer and never stored.
        </p>
      </section>

      <section class="finish" appPanel tone="primary" size="lg" aria-labelledby="finish-heading">
        <p class="eyebrow" i18n>Ready when you are</p>
        <h2 id="finish-heading" i18n>Start your timeline.</h2>
        <a appButton variant="yellow" size="lg" routerLink="/play" i18n>Play now</a>
      </section>
    </main>
    <app-site-footer />
  `,
})
export class About {}
