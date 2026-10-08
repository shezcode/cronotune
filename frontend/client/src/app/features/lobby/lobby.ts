import { Component, computed, effect, inject, input, signal } from '@angular/core';
import { Router } from '@angular/router';
import { MatButtonModule } from '@angular/material/button';
import { AudioUnlockService } from '../../core/audio/audio-unlock.service';
import { SignalrService } from '../../core/realtime/signalr.service';
import { GameStore } from '../../state/game.store';

/** Players needed ready before the host may start (spec §7.1; the server stays authoritative). */
const MIN_READY = 2;

@Component({
  selector: 'app-lobby',
  imports: [MatButtonModule],
  styleUrl: './lobby.css',
  template: `
    <main class="lobby">
      <h1>Room <span class="code" data-testid="room-code">{{ roomCode() }}</span></h1>
      <p>Share this code with your friends.</p>

      @if (!audio.unlocked()) {
        <button matButton="tonal" data-testid="enable-sound" (click)="audio.unlock()">
          Tap to enable sound
        </button>
      }

      <h2>Players</h2>
      <ul>
        @for (p of store.players(); track p.playerId) {
          <li data-testid="player" [class.offline]="!p.isConnected">
            {{ p.displayName }}
            @if (p.playerId === store.myPlayerId()) { (you) }
            @if (p.isReady) { <span class="ready">✓ ready</span> }
            @if (!p.isConnected) { <span>(offline)</span> }
          </li>
        }
      </ul>

      <div class="actions">
        <button matButton="outlined" data-testid="ready" (click)="toggleReady()">
          {{ amReady() ? 'Not ready' : "I'm ready" }}
        </button>
        @if (store.amHost()) {
          <button
            matButton="filled"
            data-testid="start"
            [disabled]="store.readyCount() < minReady"
            (click)="start()"
          >
            Start game
          </button>
        }
        <button matButton data-testid="leave" (click)="leave()">Leave</button>
      </div>

      @if (error()) {
        <p class="error" role="alert">{{ error() }}</p>
      }
    </main>
  `,
})
export class Lobby {
  readonly roomCode = input.required<string>();

  protected readonly store = inject(GameStore);
  protected readonly audio = inject(AudioUnlockService);
  private readonly hub = inject(SignalrService);
  private readonly router = inject(Router);

  protected readonly minReady = MIN_READY;
  protected readonly error = signal<string | null>(null);
  protected readonly amReady = computed(
    () => this.store.players().find((p) => p.playerId === this.store.myPlayerId())?.isReady ?? false,
  );

  constructor() {
    // Idempotent on the server, so a page refresh rebuilds the lobby (or the game, via GameState).
    void this.join();

    effect(() => {
      if (this.store.gameStarted()) void this.router.navigate(['/game', this.roomCode()]);
    });
  }

  protected toggleReady(): Promise<void> {
    void this.audio.unlock();
    return this.call(() => this.hub.setReady(!this.amReady()));
  }

  protected start(): Promise<void> {
    void this.audio.unlock();
    return this.call(() => this.hub.startGame());
  }

  protected async leave(): Promise<void> {
    try {
      await this.hub.leaveRoom();
    } catch {
      // not connected: nothing to leave
    }
    this.store.reset();
    await this.router.navigate(['/']);
  }

  private async join(): Promise<void> {
    try {
      await this.hub.connect();
      await this.hub.joinRoom(this.roomCode());
    } catch {
      this.error.set('Could not connect to the game server. Refresh to try again.');
    }
  }

  private async call(action: () => Promise<void>): Promise<void> {
    this.error.set(null);
    try {
      await action();
    } catch {
      this.error.set('Could not reach the game server. Try again.');
    }
  }
}
