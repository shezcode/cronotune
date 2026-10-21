import { Component } from '@angular/core';
import { RouterLink } from '@angular/router';
import { SiteHeader } from '../../shared/site-header/site-header';
import { Badge } from '../../shared/ui/badge/badge';
import { Button } from '../../shared/ui/button/button';
import { Panel, PanelTone } from '../../shared/ui/panel/panel';
import { HeroTimeline } from './hero-timeline/hero-timeline';

const STEPS: { title: string; text: string; fill: PanelTone }[] = [
  {
    title: 'Listen',
    text: 'A mystery track plays. Name the song and artist for a bonus.',
    fill: 'cyan',
  },
  {
    title: 'Place it',
    text: 'Drop the card where you think it belongs on your timeline.',
    fill: 'yellow',
  },
  {
    title: 'Collect 10',
    text: 'Get it right and the card is yours. First to 10 cards wins.',
    fill: 'lime',
  },
];

/** Logged-out landing page: hero with an animated turn, how it works, play CTA and footer. */
@Component({
  selector: 'app-landing',
  imports: [RouterLink, SiteHeader, HeroTimeline, Badge, Button, Panel],
  styleUrl: './landing.css',
  template: `
    <app-site-header />
    <main>
      <section class="hero wrap" aria-labelledby="hero-heading">
        <div class="hero-copy">
          <span appBadge tone="cyan">Party music game</span>
          <h1 id="hero-heading">Guess the year. Build the timeline.</h1>
          <p class="lead">
            Listen to a song, place it where it belongs in music history, and be the first to
            collect 10 cards.
          </p>
          <div class="buttons">
            <a appButton variant="primary" size="lg" routerLink="/play">Play now</a>
            <a appButton size="lg" routerLink="/rules">Game rules</a>
          </div>
        </div>

        <app-hero-timeline class="hero-visual" />
      </section>

      <section class="how" aria-labelledby="how-heading">
        <div class="wrap">
          <h2 id="how-heading">How it works</h2>
          <ol>
            @for (step of steps; track step.title; let i = $index) {
              <li appPanel [tone]="step.fill">
                <span class="step-number">{{ i + 1 }}</span>
                <h3>{{ step.title }}</h3>
                <p>{{ step.text }}</p>
              </li>
            }
          </ol>
        </div>
      </section>

      <section class="wrap" aria-labelledby="cta-heading">
        <div class="cta" appPanel tone="primary" size="lg">
          <h2 id="cta-heading">Get a room going</h2>
          <p class="lead">Host on one phone, share the code, and everyone joins from their own.</p>
          <div class="buttons">
            <a appButton size="lg" routerLink="/play">Host a game</a>
            <a appButton variant="yellow" size="lg" routerLink="/play">Join with a code</a>
          </div>
        </div>
      </section>
    </main>

    <footer>
      <div class="wrap footer-bar">
        <span class="footer-mark">Hitster</span>
        <nav aria-label="Footer">
          <a routerLink="/play">Play</a>
          <a routerLink="/rules">Game rules</a>
          <a routerLink="/faq">FAQ</a>
          <a routerLink="/login">Log in</a>
        </nav>
      </div>
    </footer>
  `,
})
export class Landing {
  protected readonly steps = STEPS;
}
