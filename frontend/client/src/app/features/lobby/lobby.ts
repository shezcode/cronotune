import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, effect, inject, input, OnInit, signal } from '@angular/core';
import { Router } from '@angular/router';
import { Badge } from '../../shared/ui/badge/badge';
import { Button } from '../../shared/ui/button/button';
import { Icon } from '../../shared/ui/icon/icon';
import { Panel } from '../../shared/ui/panel/panel';
import { AudioMode } from '../../core/api/contract';
import { RoomsApi } from '../../core/api/rooms.api';
import { AudioUnlockService } from '../../core/audio/audio-unlock.service';
import { AuthService } from '../../core/auth/auth.service';
import { SignalrService } from '../../core/realtime/signalr.service';
import { GameStore } from '../../state/game.store';
import { PlayerNameEditor } from './player-name-editor';

/** Players needed ready before the host may start (spec §7.1; the server stays authoritative). */
const MIN_READY = 2;

const AUDIO_MODES: readonly { mode: AudioMode; label: string }[] = [
  { mode: 'AllDevices', label: 'every device' },
  { mode: 'ActivePlayerOnly', label: 'only the device of the player whose turn it is' },
];

@Component({
  selector: 'app-lobby',
  imports: [Badge, Button, Icon, Panel, PlayerNameEditor],
  styleUrl: './lobby.css',
  template: `
    <main class="lobby">
      <section class="room" appPanel tone="yellow" size="lg" aria-labelledby="room-heading">
        <div class="room-intro">
          <h1 id="room-heading">
            Room <span class="code" data-testid="room-code">{{ roomCode() }}</span>
          </h1>
          <button
            appButton
            type="button"
            data-testid="copy-code"
            [disabled]="copying()"
            (click)="copyCode()"
          >
            {{ copying() ? 'Copying…' : 'Copy code' }}
          </button>
          <p role="status">{{ copyFeedback() ?? 'Share this code with your friends.' }}</p>
        </div>

        <div class="controls">
          @if (store.amHost()) {
            <div class="audio-mode" role="group" aria-labelledby="audio-mode-label">
              <p id="audio-mode-label">Music plays on</p>
              @for (option of audioModes; track option.mode) {
                <button
                  appButton
                  type="button"
                  [variant]="store.audioMode() === option.mode ? 'cyan' : 'secondary'"
                  [attr.data-testid]="'audio-mode-' + option.mode"
                  [attr.aria-pressed]="store.audioMode() === option.mode"
                  (click)="setAudioMode(option.mode)"
                >
                  {{ option.label }}
                </button>
              }
            </div>
          } @else {
            <p data-testid="audio-mode">Music plays on {{ audioModeLabel() }}.</p>
          }

          <div class="actions">
            @if (!store.amHost()) {
              <button
                appButton
                variant="primary"
                data-testid="ready"
                [attr.aria-pressed]="amReady()"
                (click)="toggleReady()"
              >
                {{ amReady() ? 'Not ready' : "I'm ready" }}
              </button>
            }
            @if (store.amHost()) {
              <button
                appButton
                variant="primary"
                size="lg"
                data-testid="start"
                [disabled]="store.readyCount() < minReady"
                (click)="start()"
              >
                Start game
              </button>
            }
            <button appButton data-testid="leave" (click)="leave()">Leave</button>
          </div>
        </div>
      </section>

      <section class="players" aria-labelledby="players-heading">
        <h2 id="players-heading">Players</h2>
        <ul>
          @for (p of store.players(); track p.playerId) {
            <li appPanel data-testid="player" [class.offline]="!p.isConnected">
              <div class="player-name">
                {{ p.displayName }}
                @if (p.playerId === store.myPlayerId()) {
                  <span class="you">(you)</span>
                }
              </div>
              <div class="badges">
                @if (p.playerId === store.host()) {
                  <span appBadge tone="yellow"><app-icon name="crown" /> host</span>
                }
                @if (p.isReady) {
                  <span appBadge tone="lime">✓ ready</span>
                }
                @if (p.isConnected) {
                  <span appBadge tone="cyan"><app-icon name="dot" /> online</span>
                } @else {
                  <span appBadge><app-icon name="cross" /> (offline)</span>
                }
              </div>
              @if (p.playerId === store.myPlayerId() && !auth.isRegistered()) {
                <app-player-name-editor [name]="p.displayName" />
              }
            </li>
          }
        </ul>
      </section>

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
  protected readonly auth = inject(AuthService);
  private readonly rooms = inject(RoomsApi);
  private readonly hub = inject(SignalrService);
  private readonly router = inject(Router);

  protected readonly copying = signal(false);
  protected readonly copyFeedback = signal<string | null>(null);
  protected readonly minReady = MIN_READY;
  protected readonly audioModes = AUDIO_MODES;
  protected readonly audioModeLabel = computed(
    () => AUDIO_MODES.find((option) => option.mode === this.store.audioMode())!.label,
  );
  protected readonly error = signal<string | null>(null);
  protected readonly amReady = computed(
    () =>
      this.store.players().find((p) => p.playerId === this.store.myPlayerId())?.isReady ?? false,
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

  protected async copyCode(): Promise<void> {
    this.copying.set(true);
    this.copyFeedback.set(null);
    try {
      await navigator.clipboard.writeText(this.roomCode());
      this.copyFeedback.set('Room code copied to clipboard.');
    } catch {
      this.copyFeedback.set(
        'Could not copy the code. Select the room code above and copy it manually.',
      );
    } finally {
      this.copying.set(false);
    }
  }

  protected toggleReady(): Promise<void> {
    void this.audio.unlock();
    return this.call(() => this.hub.setReady(!this.amReady()));
  }

  protected setAudioMode(mode: AudioMode): Promise<void> {
    return this.call(() => this.hub.setAudioMode(mode));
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
      this.error.set(
        gone
          ? 'Room not found. It may have closed.'
          : 'Could not load the lobby. Refresh to try again.',
      );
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
