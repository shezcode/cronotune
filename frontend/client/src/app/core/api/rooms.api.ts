import { HttpClient } from '@angular/common/http';
import { inject, Service } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { API_BASE } from './api-base';
import { AuthService } from '../auth/auth.service';
import { PlayerNameService } from '../auth/player-name.service';
import {
  CreateRoomRequest,
  CreateRoomResponse,
  DeckDto,
  JoinRoomResponse,
  LobbyStateResponse,
  REST,
  RoomCode,
} from './contract';

/** Typed REST client for the Decks and Rooms endpoints (spec §6). */
@Service()
export class RoomsApi {
  private readonly http = inject(HttpClient);
  private readonly base = inject(API_BASE);
  private readonly names = inject(PlayerNameService);
  private readonly auth = inject(AuthService);

  decks(): Promise<DeckDto[]> {
    return firstValueFrom(this.http.get<DeckDto[]>(`${this.base}${REST.decks}`));
  }

  createRoom(request: CreateRoomRequest): Promise<CreateRoomResponse> {
    return firstValueFrom(this.http.post<CreateRoomResponse>(`${this.base}${REST.rooms}`, request));
  }

  join(code: RoomCode): Promise<JoinRoomResponse> {
    // A logged-in user plays under their username; the remembered device name is a guest's.
    const displayName = this.auth.isRegistered() ? null : this.names.preferred();
    return firstValueFrom(
      this.http.post<JoinRoomResponse>(
        `${this.base}${REST.joinRoom(code)}`,
        displayName ? { displayName } : {},
      ),
    );
  }

  lobby(code: RoomCode): Promise<LobbyStateResponse> {
    return firstValueFrom(this.http.get<LobbyStateResponse>(`${this.base}${REST.room(code)}`));
  }
}
