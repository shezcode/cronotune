import { Component } from '@angular/core';
import { RouterLink } from '@angular/router';
import { SiteFooter } from '../../shared/site-footer/site-footer';
import { SiteHeader } from '../../shared/site-header/site-header';
import { Button } from '../../shared/ui/button/button';
import { Panel } from '../../shared/ui/panel/panel';

/** The player-facing overview of the core game rules. */
@Component({
  selector: 'app-rules',
  imports: [RouterLink, SiteHeader, SiteFooter, Button, Panel],
  styleUrl: './rules.css',
  template: `
    <app-site-header />
    <main class="rules">
      <header class="intro">
        <p class="eyebrow">Listen close. Place wisely.</p>
        <h1>Game rules</h1>
        <p>Build your music timeline one mystery track at a time. First to 10 cards wins.</p>
      </header>

      <ol class="steps" aria-label="How to play">
        <li appPanel tone="cyan">
          <span class="number" aria-hidden="true">01</span>
          <div>
            <h2>Listen to the Track</h2>
            <p>A track plays. Work out when it was released and, if you can, name its song and artist.</p>
          </div>
        </li>
        <li appPanel tone="yellow">
          <span class="number" aria-hidden="true">02</span>
          <div>
            <h2>Place the Card</h2>
            <p>Put the Track's Card on your own Timeline, where you think its release year belongs: before, between, or after your other Cards.</p>
          </div>
        </li>
        <li appPanel tone="lime">
          <span class="number" aria-hidden="true">03</span>
          <div>
            <h2>Beat the clock</h2>
            <p>You have 45 seconds to name the song and artist and place the Card. If time runs out, it is placed after your latest Card as a normal attempt.</p>
          </div>
        </li>
        <li appPanel>
          <span class="number" aria-hidden="true">04</span>
          <div>
            <h2>Reveal the year</h2>
            <p>If the Card is in the right place, it stays on your Timeline. If not, it is discarded. Name both the song and artist correctly on your turn to earn a Token.</p>
          </div>
        </li>
      </ol>

      <section class="skip" aria-labelledby="skip-heading">
        <h2 id="skip-heading">Rather skip this Track?</h2>
        <p>Spend one Token to send it to the bottom of the Deck and draw a fresh Track. You can skip once per Turn.</p>
      </section>

      <section class="finish" appPanel tone="primary" size="lg" aria-labelledby="finish-heading">
        <p class="eyebrow">Your Timeline, your win</p>
        <h2 id="finish-heading">First to 10 Cards wins.</h2>
        <a appButton variant="yellow" size="lg" routerLink="/play">Play now</a>
      </section>
    </main>
    <app-site-footer />
  `,
})
export class Rules {}
