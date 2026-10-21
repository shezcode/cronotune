import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { RoomsApi } from './rooms.api';
import { API_BASE } from './api-base';
import { AuthService } from '../auth/auth.service';
import { PlayerNameService } from '../auth/player-name.service';

function setup(apiBase = '') {
  TestBed.configureTestingModule({
    providers: [provideHttpClient(), provideHttpClientTesting(), { provide: API_BASE, useValue: apiBase }],
  });
  return { api: TestBed.inject(RoomsApi), ctrl: TestBed.inject(HttpTestingController) };
}

describe('RoomsApi', () => {
  it('GET /api/decks', async () => {
    const { api, ctrl } = setup();
    const result = api.decks();
    ctrl.expectOne('/api/decks').flush([{ id: 'd', name: 'N', region: 'EN', trackCount: 3 }]);
    expect(await result).toEqual([{ id: 'd', name: 'N', region: 'EN', trackCount: 3 }]);
  });

  it('POST /api/rooms with the deck and target', async () => {
    const { api, ctrl } = setup();
    const result = api.createRoom({ deckId: 'd', targetCards: 10 });
    const req = ctrl.expectOne('/api/rooms');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ deckId: 'd', targetCards: 10 });
    req.flush({ roomCode: 'ABC123', sessionId: 's' });
    expect(await result).toEqual({ roomCode: 'ABC123', sessionId: 's' });
  });

  it('POST /api/rooms/{code}/join under API_BASE', async () => {
    const { api, ctrl } = setup('https://api.example.com');
    const result = api.join('ABC123');
    const req = ctrl.expectOne('https://api.example.com/api/rooms/ABC123/join');
    expect(req.request.method).toBe('POST');
    req.flush({ sessionId: 's', playerId: 'p', hostPlayerId: 'p', players: [] });
    expect((await result).playerId).toBe('p');
  });

  describe('join with a remembered device name', () => {
    const joinBody = (registered: boolean) => {
      TestBed.configureTestingModule({
        providers: [
          provideHttpClient(),
          provideHttpClientTesting(),
          { provide: API_BASE, useValue: '' },
          { provide: PlayerNameService, useValue: { preferred: signal('Zed') } },
          { provide: AuthService, useValue: { isRegistered: signal(registered) } },
        ],
      });
      const api = TestBed.inject(RoomsApi);
      const ctrl = TestBed.inject(HttpTestingController);
      void api.join('ABC123');
      return ctrl.expectOne('/api/rooms/ABC123/join').request.body;
    };

    it('sends it for a guest', () => {
      expect(joinBody(false)).toEqual({ displayName: 'Zed' });
    });

    it('leaves it out for a logged-in user, whose username is their name', () => {
      expect(joinBody(true)).toEqual({});
    });
  });

  it('GET /api/rooms/{code}', async () => {
    const { api, ctrl } = setup();
    const result = api.lobby('ABC123');
    ctrl.expectOne('/api/rooms/ABC123').flush({ roomCode: 'ABC123' });
    expect((await result).roomCode).toBe('ABC123');
  });
});
