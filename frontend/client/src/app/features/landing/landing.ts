import { Component, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { RoomsApi } from '../../core/api/rooms.api';
import { AuthService } from '../../core/auth/auth.service';
import { RoomSession } from '../../state/room-session';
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
          <span appBadge tone="cyan" i18n>The party music game</span>
          <h1 id="hero-heading">
            <span class="line" i18n>Guess the <span class="mark">year</span>.</span>
            <span class="line" i18n>Build the <span class="mark timeline">timeline</span>.</span>
          </h1>
          <p class="lead" i18n>
            A track starts playing.
            <strong class="keep-together">What year did it come out?</strong>
            Slot it into your timeline, settle the argument, and race your friends to
            <em>the card target</em>.
          </p>
          <div class="buttons">
            <a appButton variant="primary" size="lg" routerLink="/play" i18n>Play now</a>
            <button
              type="button"
              appButton
              variant="yellow"
              size="lg"
              data-testid="try-solo"
              [disabled]="startingSolo()"
              (click)="trySolo()"
              i18n
            >
              Try it solo
            </button>
            <a appButton size="lg" routerLink="/rules" i18n>Game rules</a>
          </div>
          @if (soloError()) {
            <p class="alert" role="alert" i18n>✕ Something went wrong. Please try again.</p>
          }
        </div>

        <app-hero-timeline class="hero-visual" />
      </section>

      <section class="how" aria-labelledby="how-heading">
        <div class="wrap">
          <h2 id="how-heading" i18n>Three steps, endless arguments</h2>
          <ol>
            <li appPanel tone="cyan">
              <span class="step-number">1</span>
              <h3 i18n>Hit play</h3>
              <p i18n>
                A mystery track kicks in. Name <strong>the title and artist</strong> on your turn to
                earn a <em>token</em>: spend it to skip a track you can't place.
              </p>
            </li>
            <li appPanel tone="yellow">
              <span class="step-number">2</span>
              <h3 i18n>Place it</h3>
              <p i18n>
                <strong>Before or after the last one?</strong> Slide the track into the gap where
                you think it fits.
              </p>
            </li>
            <li appPanel tone="lime">
              <span class="step-number">3</span>
              <h3 i18n>Grow your timeline</h3>
              <p i18n>
                Nail it and the track <em>joins your timeline</em> as a card.
                <strong>First to the card target</strong> takes the crown.
              </p>
            </li>
          </ol>
        </div>
      </section>

      <section class="wrap" aria-labelledby="cta-heading">
        <div class="cta" appPanel tone="primary" size="lg">
          <h2 id="cta-heading" i18n>Get a room going</h2>
          <p class="lead" i18n>
            Host on one device, share the code, and everyone joins from their own.
          </p>
          <div class="buttons">
            <a appButton size="lg" routerLink="/play" i18n>Host a game</a>
            <a appButton variant="yellow" size="lg" routerLink="/play" i18n>Join with a code</a>
          </div>
        </div>
      </section>
    </main>

    <app-site-footer />
  `,
})
export class Landing {
  private readonly auth = inject(AuthService);
  private readonly rooms = inject(RoomsApi);
  private readonly session = inject(RoomSession);
  private readonly router = inject(Router);

  protected readonly startingSolo = signal(false);
  protected readonly soloError = signal(false);

  /** A Solo game (CONTEXT.md): the server seats the Bot once we join, so the Lobby opens ready to start. */
  protected async trySolo(): Promise<void> {
    this.soloError.set(false);
    this.startingSolo.set(true);
    try {
      await this.auth.ensureSession();
      const { roomCode } = await this.rooms.createRoom({ solo: true });
      await this.session.join(roomCode, { fresh: true });
      await this.router.navigate(['/lobby', roomCode]);
    } catch {
      this.soloError.set(true);
    } finally {
      this.startingSolo.set(false);
    }
  }
}
