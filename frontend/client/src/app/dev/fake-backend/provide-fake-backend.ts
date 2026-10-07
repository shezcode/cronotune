import { Provider } from '@angular/core';
import { AuthService } from '../../core/auth/auth.service';
import { HUB_CONNECTION_FACTORY } from '../../core/realtime/hub-connection';
import { DEFAULT_FAKE_OPTIONS, FakeGameServer, FakeServerOptions } from './fake-game-server';
import { FakeServerHubConnection } from './fake-hub-connection';
import { fakeHttpInterceptor, playerIdOf } from './fake-http.interceptor';

/** Providers that swap the real API and hub for `FakeGameServer`. Pair with `fakeHttpInterceptor`. */
export function provideFakeBackend(options: Partial<FakeServerOptions> = {}): Provider[] {
  return [
    { provide: FakeGameServer, useFactory: () => new FakeGameServer({ ...DEFAULT_FAKE_OPTIONS, ...options }) },
    {
      provide: HUB_CONNECTION_FACTORY,
      deps: [FakeGameServer, AuthService],
      useFactory: (server: FakeGameServer, auth: AuthService) => () =>
        new FakeServerHubConnection(server, () => playerIdOf(auth.currentToken()) ?? ''),
    },
  ];
}

export { fakeHttpInterceptor };
