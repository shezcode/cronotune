import { Component } from '@angular/core';
import { RouterLink } from '@angular/router';
import { SiteFooter } from '../../shared/site-footer/site-footer';
import { SiteHeader } from '../../shared/site-header/site-header';
import { Badge } from '../../shared/ui/badge/badge';
import { Button } from '../../shared/ui/button/button';
import { Panel } from '../../shared/ui/panel/panel';
import { HeroTimeline } from './hero-timeline/hero-timeline';

/** Logged-out landing page: hero with an animated turn, how it works, play CTA and footer. */
@Component({
  selector: 'app-landing',
  imports: [RouterLink, SiteHeader, SiteFooter, HeroTimeline, Badge, Button, Panel],
  styleUrl: './landing.css',
  template: `
    <app-site-header />
    <main>
      <section class="hero wrap" aria-labelledby="hero-heading">
        <div class="hero-copy">
          <span appBadge tone="cyan">The party music game</span>
          <h1 id="hero-heading">
            <span class="line">Guess the <span class="mark">year</span>.</span>
            <span class="line">Build the <span class="mark timeline">timeline</span>.</span>
          </h1>
          <p class="lead">
            A track starts playing.
            <strong class="keep-together">What year did it come out?</strong>
            Slot it into your timeline, settle the argument, and race your friends to
            <em>the card target</em>.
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
          <h2 id="how-heading">Three steps, endless arguments</h2>
          <ol>
            <li appPanel tone="cyan">
              <span class="step-number">1</span>
              <h3>Hit play</h3>
              <p>
                A mystery track kicks in. Name <strong>the title and artist</strong> on your turn to
                earn a <em>token</em>: spend it to skip a track you can't place.
              </p>
            </li>
            <li appPanel tone="yellow">
              <span class="step-number">2</span>
              <h3>Place it</h3>
              <p>
                <strong>Before or after the last one?</strong> Slide the track into the gap where
                you think it fits.
              </p>
            </li>
            <li appPanel tone="lime">
              <span class="step-number">3</span>
              <h3>Grow your timeline</h3>
              <p>
                Nail it and the track <em>joins your timeline</em> as a card.
                <strong>First to the card target</strong> takes the crown.
              </p>
            </li>
          </ol>
        </div>
      </section>

      <section class="wrap" aria-labelledby="cta-heading">
        <div class="cta" appPanel tone="primary" size="lg">
          <h2 id="cta-heading">Your phones are the game board</h2>
          <p class="lead">
            One person hosts, everyone else <em>types in the code</em>.
            <strong>No cards to shuffle, no box to lose.</strong>
          </p>
          <div class="buttons">
            <a appButton size="lg" routerLink="/play">Host a game</a>
            <a appButton variant="yellow" size="lg" routerLink="/play">Join with a code</a>
          </div>
        </div>
      </section>
    </main>

    <app-site-footer />
  `,
})
export class Landing {}
