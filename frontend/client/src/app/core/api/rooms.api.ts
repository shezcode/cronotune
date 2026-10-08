import { HttpClient } from '@angular/common/http';
import { inject, Service } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { API_BASE } from './api-base';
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

  decks(): Promise<DeckDto[]> {
    return firstValueFrom(this.http.get<DeckDto[]>(`${this.base}${REST.decks}`));
  }

  createRoom(request: CreateRoomRequest): Promise<CreateRoomResponse> {
    return firstValueFrom(this.http.post<CreateRoomResponse>(`${this.base}${REST.rooms}`, request));
  }

  join(code: RoomCode): Promise<JoinRoomResponse> {
    return firstValueFrom(this.http.post<JoinRoomResponse>(`${this.base}${REST.joinRoom(code)}`, {}));
  }

  lobby(code: RoomCode): Promise<LobbyStateResponse> {
    return firstValueFrom(this.http.get<LobbyStateResponse>(`${this.base}${REST.room(code)}`));
  }
}
