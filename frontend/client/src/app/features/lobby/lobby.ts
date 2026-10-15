import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, effect, inject, input, OnInit, signal } from '@angular/core';
import { Router } from '@angular/router';
import { MatButtonModule } from '@angular/material/button';
import { RoomsApi } from '../../core/api/rooms.api';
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
        @if (!store.amHost()) {
          <button matButton="outlined" data-testid="ready" (click)="toggleReady()">
            {{ amReady() ? 'Not ready' : "I'm ready" }}
          </button>
        }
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
export class Lobby implements OnInit {
  readonly roomCode = input.required<string>();

  protected readonly store = inject(GameStore);
  protected readonly audio = inject(AudioUnlockService);
  private readonly rooms = inject(RoomsApi);
  private readonly hub = inject(SignalrService);
  private readonly router = inject(Router);

  protected readonly minReady = MIN_READY;
  protected readonly error = signal<string | null>(null);
  protected readonly amReady = computed(
    () => this.store.players().find((p) => p.playerId === this.store.myPlayerId())?.isReady ?? false,
  );

  constructor() {
    effect(() => {
      if (this.store.gameStarted()) void this.router.navigate(['/game', this.roomCode()]);
    });
  }

  ngOnInit(): void {
    // Idempotent on the server, so a page refresh rebuilds the lobby (or the game, via GameState).
    void this.join();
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
      // Hub events only report changes and never name my seat, so a refreshed tab (empty store) re-joins
      // over REST first. That is idempotent on the identity and returns my seat id, the roster and the host.
      if (!this.store.myPlayerId()) this.store.applyJoin(await this.rooms.join(this.roomCode()));
    } catch (e) {
      const gone = e instanceof HttpErrorResponse && e.status === 404;
      this.error.set(gone ? 'Room not found. It may have closed.' : 'Could not load the lobby. Refresh to try again.');
      return;
    }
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
