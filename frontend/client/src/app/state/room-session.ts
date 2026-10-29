import { HttpErrorResponse } from '@angular/common/http';
import { DestroyRef, inject, Service, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router } from '@angular/router';
import { filter } from 'rxjs';
import { GameErrorCode, RoomCode } from '../core/api/contract';
import { RoomsApi } from '../core/api/rooms.api';
import { SignalrService } from '../core/realtime/signalr.service';
import { ToastService } from '../shared/ui/toast/toast.service';
import { GameStore } from './game.store';

/** The pages that show a room: being on one of them is being in that room. */
const ROOM_PAGES = new Set(['lobby', 'game', 'results']);

export interface JoinOptions {
  /** Joining a room from the home screen: forget whatever room the store held and join over REST. */
  fresh?: boolean;
}

/**
 * Taking a seat in a room: the REST join (idempotent on identity, and the only place the client learns its
 * seat id), then `hub.connect` and `JoinRoom` (spec §6, §7.6). Play, the lobby and the game board all come
 * through `join`, and so does the lobby's recovery when the server no longer has the seat.
 */
@Service()
export class RoomSession {
  private readonly rooms = inject(RoomsApi);
  private readonly hub = inject(SignalrService);
  private readonly store = inject(GameStore);
  private readonly toasts = inject(ToastService);
  private readonly router = inject(Router);

  private recovering = false;
  private refusedWhileRecovering = false;

  private readonly _seatLost = signal(false);
  /** The seat is gone for good and joining again failed (the room is gone or full). Cleared by the next join. */
  readonly seatLost = this._seatLost.asReadonly();

  constructor() {
    this.hub
      .on('RoomClosed')
      .pipe(takeUntilDestroyed(inject(DestroyRef)))
      .subscribe(() => {
        this.toasts.show($localize`This room closed.`);
        void this.leave();
        void this.router.navigateByUrl('/');
      });

    this.hub
      .on('GameError')
      .pipe(
        filter((e) => e.code === GameErrorCode.NoSuchSeat),
        takeUntilDestroyed(inject(DestroyRef)),
      )
      .subscribe(() => void this.recover());

    this.hub.reconnected
      .pipe(takeUntilDestroyed(inject(DestroyRef)))
      .subscribe(() => void this.catchUp());

    // Leaving the room's pages by any way but its Leave button (the header's wordmark, Back, a typed URL) leaves
    // the room as that button does: otherwise the seat stays connected, so the server counts the player as
    // present and the room's events, sounds included, follow them around the app. Within the grace window the
    // seat is still theirs to reclaim by coming back.
    this.router.events
      .pipe(
        filter((e) => e instanceof NavigationEnd),
        takeUntilDestroyed(inject(DestroyRef)),
      )
      .subscribe(() => {
        const code = this.hub.room();
        if (code && !this.onPageOf(code)) void this.leave();
      });
  }

  async join(code: RoomCode, { fresh = false }: JoinOptions = {}): Promise<void> {
    this._seatLost.set(false);
    // Already seated and attached here, as when play hands over to the lobby or the lobby to the game.
    const seated = !fresh && this.store.myPlayerId() !== null;
    if (seated && this.hub.isInRoom(code)) return;
    if (!seated) {
      const joined = await this.rooms.join(code);
      if (fresh) this.store.reset();
      this.store.applyJoin(joined);
    }
    await this.hub.connect();
    await this.hub.joinRoom(code);
  }

  /**
   * A lobby `JoinRoom` (a reconnect's, or any call's) answered `NoSuchSeat`: the grace window ran out, or the
   * room is gone. Join again over REST and attach to the seat it gives, or say the seat is lost. Never a
   * silent stale lobby (spec §7.6). In a game the board handles its own seat.
   */
  private async recover(): Promise<void> {
    if (this.recovering) {
      this.refusedWhileRecovering = true;
      return;
    }
    const code = this.hub.room();
    // No seat to recover after a missed ReturnedToLobby (see catchUp): the lobby page joins over REST.
    if (!code || this.store.gameStarted() || this.store.myPlayerId() === null) return;
    this.recovering = true;
    this.refusedWhileRecovering = false;
    try {
      this.store.applyJoin(await this.rooms.join(code));
      await this.hub.joinRoom(code);
      if (this.refusedWhileRecovering) {
        this.markSeatLost();
      } else {
        this.toasts.show($localize`You were disconnected and rejoined the room.`, {
          kind: 'notice',
        });
      }
    } catch (e) {
      if (e instanceof HttpErrorResponse && (e.status === 404 || e.status === 409)) {
        this.markSeatLost();
      } else {
        this.toasts.show($localize`Could not rejoin the room. Refresh to try again.`, {
          kind: 'error',
        });
      }
    } finally {
      this.recovering = false;
    }
  }

  /**
   * A reconnect may have missed `ReturnedToLobby`, the one event that says the game this tab still shows is
   * over and its seats are gone. The reconnect's `JoinRoom` answers with a lobby snapshot the store cannot
   * apply (it does not name my new seat) or `NoSuchSeat`, so ask the room: if it is a Lobby again, follow it
   * there as if the event had arrived, and the lobby's REST join gives this tab its current seat.
   */
  private async catchUp(): Promise<void> {
    const code = this.hub.room();
    if (!code || !this.store.gameStarted()) return;
    try {
      const { status } = await this.rooms.lobby(code);
      if (status === 'Lobby' && this.hub.room() === code && this.store.gameStarted()) {
        this.store.noteReturnedToLobby();
      }
    } catch (e) {
      // The room is gone: the lobby page says so and offers the way out. Any other failure is the game
      // screens' to report; an unreadable status is no reason to leave the game.
      if (e instanceof HttpErrorResponse && e.status === 404 && this.hub.room() === code) {
        this.store.noteReturnedToLobby();
      }
    }
  }

  private onPageOf(code: RoomCode): boolean {
    const [page, room] =
      this.router.parseUrl(this.router.url).root.children['primary']?.segments ?? [];
    return ROOM_PAGES.has(page?.path) && room?.path === code;
  }

  private async leave(): Promise<void> {
    await this.hub.disconnect();
    this.store.reset();
  }

  private markSeatLost(): void {
    this._seatLost.set(true);
    void this.hub.disconnect();
  }
}
