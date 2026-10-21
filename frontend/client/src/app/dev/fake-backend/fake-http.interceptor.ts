import { HttpErrorResponse, HttpInterceptorFn, HttpResponse } from '@angular/common/http';
import { inject } from '@angular/core';
import { Observable, delay, of, throwError } from 'rxjs';
import {
  CreateRoomRequest,
  GuestAuthResponse,
  LoginRequest,
  LoginResponse,
  LogoutRequest,
  RefreshRequest,
  RegisterRequest,
  REST,
  TokenPairResponse,
} from '../../core/api/contract';
import { normalizePlayerName } from '../../core/auth/player-name.service';
import { FAKE_DECKS, FakeGameServer, FakeHttpError } from './fake-game-server';

const b64url = (value: object) => btoa(JSON.stringify(value));

export function fakeToken(playerId: string, name: string): string {
  return `h.${b64url({ sub: playerId, name, exp: Math.floor(Date.now() / 1000) + 12 * 3600 })}.s`;
}

export function playerIdOf(token: string | null | undefined): string | null {
  try {
    return JSON.parse(atob(token!.split('.')[1])).sub ?? null;
  } catch {
    return null;
  }
}

/** Answers the spec §6 Auth, Decks and Rooms endpoints from `FakeGameServer`. */
export const fakeHttpInterceptor: HttpInterceptorFn = (req, next) => {
  const server = inject(FakeGameServer);
  const url = new URL(req.url, 'http://fake.local').pathname;
  if (!url.startsWith('/api/')) return next(req);

  const bearer = req.headers.get('Authorization')?.replace('Bearer ', '');
  const callerId = playerIdOf(bearer);

  const respond = (build: () => { status: number; body: unknown }): Observable<HttpResponse<unknown>> => {
    let result;
    try {
      result = build();
    } catch (error) {
      if (!(error instanceof FakeHttpError)) throw error;
      const failure = throwError(
        () => new HttpErrorResponse({ status: error.status, url: req.url, error: { message: error.message } }),
      );
      return server.options.latencyMs ? failure.pipe(delay(server.options.latencyMs)) : failure;
    }
    const ok = of(new HttpResponse({ status: result.status, body: result.body, url: req.url }));
    return server.options.latencyMs ? ok.pipe(delay(server.options.latencyMs)) : ok;
  };

  if (req.method === 'POST' && url === REST.guest) {
    return respond(() => {
      const playerId = `guest-${Math.floor(server.options.random() * 1e9)}`;
      const displayName = `Guest ${100 + Math.floor(server.options.random() * 900)}`;
      const body: GuestAuthResponse = { token: fakeToken(playerId, displayName), playerId, displayName };
      return { status: 200, body };
    });
  }
  if (req.method === 'POST' && url === REST.register) {
    return respond(() => {
      const { email, password, displayName } = req.body as RegisterRequest;
      server.register(email, password, displayName);
      return { status: 201, body: null };
    });
  }
  if (req.method === 'POST' && url === REST.login) {
    return respond(() => {
      const { email, password } = req.body as LoginRequest;
      const user = server.login(email, password);
      const body: LoginResponse = {
        accessToken: fakeToken(user.id, user.displayName),
        refreshToken: server.issueRefreshToken(user),
        user,
      };
      return { status: 200, body };
    });
  }
  if (req.method === 'POST' && url === REST.refresh) {
    return respond(() => {
      const { user, refreshToken } = server.refresh((req.body as RefreshRequest).refreshToken);
      const body: TokenPairResponse = { accessToken: fakeToken(user.id, user.displayName), refreshToken };
      return { status: 200, body };
    });
  }
  if (req.method === 'POST' && url === REST.logout) {
    return respond(() => {
      server.logout((req.body as LogoutRequest).refreshToken);
      return { status: 204, body: null };
    });
  }
  if (req.method === 'GET' && url === REST.decks) {
    return respond(() => ({ status: 200, body: FAKE_DECKS }));
  }
  if (req.method === 'POST' && url === REST.rooms) {
    return respond(() => {
      const { deckId, targetCards } = req.body as CreateRoomRequest;
      return { status: 201, body: server.createRoom(deckId, targetCards) };
    });
  }
  const join = /^\/api\/rooms\/([^/]+)\/join$/.exec(url);
  if (req.method === 'POST' && join) {
    return respond(() => {
      if (!callerId) throw new FakeHttpError(401, 'Unauthorized');
      const preferred = (req.body as { displayName?: string } | null)?.displayName;
      if (preferred !== undefined && !normalizePlayerName(preferred)) {
        throw new FakeHttpError(400, 'Use 2–32 characters without control characters for your name.');
      }
      const name = preferred?.trim() ?? JSON.parse(atob(bearer!.split('.')[1])).name ?? `Guest ${callerId.slice(-3)}`;
      return { status: 200, body: server.joinRoom(join[1], callerId, name) };
    });
  }
  const room = /^\/api\/rooms\/([^/]+)$/.exec(url);
  if (req.method === 'GET' && room) {
    return respond(() => ({ status: 200, body: server.lobbyState(room[1]) }));
  }
  return respond(() => {
    throw new FakeHttpError(404, `Fake backend has no ${req.method} ${url}`);
  });
};
