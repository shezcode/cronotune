import { Component, DestroyRef, computed, inject, input, signal } from '@angular/core';

const TICK_MS = 250;

/**
 * Seconds left until an absolute UTC deadline (spec §2.4): the client renders its own countdown and
 * the server stays authoritative about expiry.
 */
@Component({
  selector: 'app-countdown',
  template: `@if (seconds() !== null) {<span class="countdown" role="timer">{{ seconds() }}</span>}`,
})
export class Countdown {
  readonly deadlineUtc = input.required<string | null>();

  private readonly now = signal(Date.now());

  protected readonly seconds = computed(() => {
    const deadline = this.deadlineUtc();
    if (!deadline) return null;
    return Math.max(0, Math.ceil((Date.parse(deadline) - this.now()) / 1000));
  });

  constructor() {
    const timer = setInterval(() => this.now.set(Date.now()), TICK_MS);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
  }
}
