import { Component, DestroyRef, ElementRef, effect, inject, input, signal, viewChild } from '@angular/core';
import { API_BASE } from '../../../core/api/api-base';
import { REST } from '../../../core/api/contract';

/**
 * Opaque-token player (spec §10.5). The `src` is set imperatively and followed by `load()`: binding
 * `[src]` in the template fights the media element's loading state. A failed load never blocks the
 * round; the placement UI works without sound.
 */
@Component({
  selector: 'app-audio-player',
  template: `
    <audio #player (error)="failed()"></audio>
    @if (needsUserGesture()) {
      <button type="button" data-testid="tap-to-start" (click)="start()">Tap to start the music</button>
    }
    @if (unavailable()) {
      <p class="muted" data-testid="audio-unavailable">Audio unavailable — you can still place the card.</p>
    }
  `,
  styles: `
    .muted {
      margin: 0;
    }
  `,
})
export class AudioPlayer {
  readonly token = input.required<string>();

  private readonly audio = viewChild.required<ElementRef<HTMLAudioElement>>('player');
  private readonly apiBase = inject(API_BASE);

  protected readonly needsUserGesture = signal(false);
  protected readonly unavailable = signal(false);

  constructor() {
    inject(DestroyRef).onDestroy(() => this.audio().nativeElement.pause());
    effect(() => {
      const el = this.audio().nativeElement;
      this.needsUserGesture.set(false);
      this.unavailable.set(false);
      el.src = `${this.apiBase}${REST.audio(this.token())}`;
      el.load();
      el.play().catch(() => this.needsUserGesture.set(true));
    });
  }

  protected failed(): void {
    this.needsUserGesture.set(false);
    this.unavailable.set(true);
  }

  protected start(): void {
    this.audio()
      .nativeElement.play()
      .then(() => this.needsUserGesture.set(false))
      .catch(() => {
        this.needsUserGesture.set(false);
        this.unavailable.set(true);
      });
  }
}
