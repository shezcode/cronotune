import { TestBed } from '@angular/core/testing';
import { SignalrService } from './signalr.service';
import { HUB_CONNECTION_FACTORY, HubConnectionOptions } from './hub-connection';
import { FakeHubConnection } from './fake-hub-connection';
import { AuthService } from '../auth/auth.service';
import { API_BASE } from '../api/api-base';
import { HubEvent, HubEventName } from '../api/contract';
import { signal } from '@angular/core';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { authInterceptor } from '../auth/auth.interceptor';
import { SESSION_STORAGE, SESSION_STORAGE_KEY } from '../auth/auth.service';

function setup(apiBase = '') {
  const connection = new FakeHubConnection();
  const second = new FakeHubConnection();
  const created: HubConnectionOptions[] = [];
  const token = signal<string | null>('tok-1');
  const identityId = signal<string | null>('guest-1');
  TestBed.configureTestingModule({
    providers: [
      { provide: API_BASE, useValue: apiBase },
      {
        provide: AuthService,
        useValue: { freshToken: async () => token(), currentPlayerId: identityId.asReadonly() },
      },
      {
        provide: HUB_CONNECTION_FACTORY,
        useValue: (options: HubConnectionOptions) => {
          created.push(options);
          return created.length === 1 ? connection : second;
        },
      },
    ],
  });
  return { service: TestBed.inject(SignalrService), connection, second, created, token, identityId };
}

describe('SignalrService', () => {
  it('connect() builds a connection to API_BASE + /hubs/game with the current auth token', async () => {
    const { service, connection, created, token } = setup('https://api.example.com');

    await service.connect();

    expect(created).toHaveLength(1);
    expect(created[0].url).toBe('https://api.example.com/hubs/game');
    expect(await created[0].accessTokenFactory()).toBe('tok-1');
    token.set('tok-2');
    expect(await created[0].accessTokenFactory()).toBe('tok-2');
    expect(connection.started).toBe(true);
    expect(service.connectionState()).toBe('connected');
  });

  it('connect() is idempotent', async () => {
    const { service, created } = setup();
    await service.connect();
    await service.connect();
    expect(created).toHaveLength(1);
  });

  it('stays disconnected when start fails, and the error propagates', async () => {
    const { service, connection } = setup();
    connection.startError = new Error('no route');

    await expect(service.connect()).rejects.toThrow('no route');
    expect(service.connectionState()).toBe('disconnected');
  });

  it.each(Object.values(HubEvent))('exposes %s as a typed observable', async (name) => {
    const { service, connection } = setup();
    await service.connect();
    const received: unknown[] = [];
    service.on(name as HubEventName).subscribe((p) => received.push(p));

    connection.emit(name, { sample: 1 });

    expect(received).toEqual([{ sample: 1 }]);
  });

  it('delivers events to subscribers made before connect()', async () => {
    const { service, connection } = setup();
    const received: unknown[] = [];
    service.on('PlayerLeft').subscribe((p) => received.push(p));

    await service.connect();
    connection.emit('PlayerLeft', { playerId: 'p2' });

    expect(received).toEqual([{ playerId: 'p2' }]);
  });

  it('tracks reconnecting, reconnected and closed in connectionState', async () => {
    const { service, connection } = setup();
    await service.connect();

    connection.simulateReconnecting();
    expect(service.connectionState()).toBe('reconnecting');
    connection.simulateReconnected();
    expect(service.connectionState()).toBe('connected');
    connection.simulateClosed();
    expect(service.connectionState()).toBe('disconnected');
  });

  it('wraps the client->server methods with one object argument each', async () => {
    const { service, connection } = setup();
    await service.connect();

    await service.joinRoom('ABC123');
    await service.setReady(true);
    await service.setTurnDuration(60);
    await service.setTargetCards(15);
    await service.startGame();
    await service.submitGuess({ title: 'T', artist: 'A' });
    await service.submitPlacement({ lowerBoundYear: 1985, upperBoundYear: 1992 });
    await service.useSkipToken();
    await service.returnToLobby();
    await service.leaveRoom();

    expect(connection.invocations).toEqual([
      { method: 'JoinRoom', args: [{ roomCode: 'ABC123' }] },
      { method: 'SetReady', args: [{ ready: true }] },
      { method: 'SetTurnDuration', args: [{ seconds: 60 }] },
      { method: 'SetTargetCards', args: [{ targetCards: 15 }] },
      { method: 'StartGame', args: [] },
      { method: 'SubmitGuess', args: [{ title: 'T', artist: 'A' }] },
      { method: 'SubmitPlacement', args: [{ lowerBoundYear: 1985, upperBoundYear: 1992 }] },
      { method: 'UseSkipToken', args: [] },
      { method: 'ReturnToLobby', args: [] },
      { method: 'LeaveRoom', args: [] },
    ]);
  });

  it('rejoins the current room after an automatic reconnect', async () => {
    const { service, connection } = setup();
    await service.connect();
    await service.joinRoom('ABC123');
    connection.invocations.length = 0;

    connection.simulateReconnecting();
    connection.simulateReconnected();

    expect(connection.invocations).toEqual([{ method: 'JoinRoom', args: [{ roomCode: 'ABC123' }] }]);
  });

  it('says it reconnected once it rejoined the room, and not for a reconnect outside one', async () => {
    const { service, connection } = setup();
    let reconnects = 0;
    service.reconnected.subscribe(() => reconnects++);
    await service.connect();

    connection.simulateReconnected();
    expect(reconnects).toBe(0);

    await service.joinRoom('ABC123');
    connection.simulateReconnected();
    expect(reconnects).toBe(1);
  });

  it('knows the room it joined until it leaves, and is only in it while connected', async () => {
    const { service } = setup();
    expect(service.room()).toBeNull();
    await service.connect();
    await service.joinRoom('ABC123');

    expect(service.room()).toBe('ABC123');
    expect(service.isInRoom('ABC123')).toBe(true);
    expect(service.isInRoom('XYZ789')).toBe(false);

    await service.leaveRoom();
    expect(service.room()).toBeNull();
    expect(service.isInRoom('ABC123')).toBe(false);
  });

  it('does not rejoin after leaving the room', async () => {
    const { service, connection } = setup();
    await service.connect();
    await service.joinRoom('ABC123');
    await service.leaveRoom();
    connection.invocations.length = 0;

    connection.simulateReconnected();

    expect(connection.invocations).toEqual([]);
  });

  describe('when the automatic retries give up (a phone locked through the whole retry window)', () => {
    const setVisibility = (state: DocumentVisibilityState) => {
      Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => state });
      document.dispatchEvent(new Event('visibilitychange'));
    };
    const flush = () => new Promise((resolve) => setTimeout(resolve));

    afterEach(() => {
      Reflect.deleteProperty(document, 'visibilityState');
    });

    it('opens a fresh connection and rejoins the room once the tab is visible again', async () => {
      const { service, connection, second, created } = setup();
      let reconnects = 0;
      service.reconnected.subscribe(() => reconnects++);
      await service.connect();
      await service.joinRoom('ABC123');

      connection.simulateClosed();
      expect(service.connectionState()).toBe('disconnected');
      setVisibility('hidden');
      await flush();
      expect(created).toHaveLength(1);

      setVisibility('visible');
      await flush();

      expect(created).toHaveLength(2);
      expect(second.started).toBe(true);
      expect(second.invocations).toEqual([{ method: 'JoinRoom', args: [{ roomCode: 'ABC123' }] }]);
      expect(service.connectionState()).toBe('connected');
      expect(reconnects).toBe(1);
    });

    it('resumes only once, however often the tab flips back and forth', async () => {
      const { service, connection, created } = setup();
      await service.connect();
      await service.joinRoom('ABC123');
      connection.simulateClosed();

      setVisibility('visible');
      setVisibility('visible');
      await flush();

      expect(created).toHaveLength(2);
    });

    it('tries again on the next visibility change when the server is still unreachable', async () => {
      const { service, connection, second, created } = setup();
      await service.connect();
      await service.joinRoom('ABC123');
      connection.simulateClosed();
      second.startError = new Error('still down');

      setVisibility('visible');
      await flush();
      expect(service.connectionState()).toBe('disconnected');

      second.startError = null;
      setVisibility('visible');
      await flush();

      expect(created).toHaveLength(3);
      expect(service.connectionState()).toBe('connected');
    });

    it('forgets the room when the identity changes meanwhile (logged out or in)', async () => {
      const { service, connection, created, identityId } = setup();
      await service.connect();
      await service.joinRoom('ABC123');
      connection.simulateClosed();

      identityId.set(null);
      TestBed.tick();
      setVisibility('visible');
      await flush();

      expect(created).toHaveLength(1);
      expect(service.room()).toBeNull();
    });

    it.each([
      ['leaving the room', (service: SignalrService) => service.leaveRoom()],
      ['disconnecting on purpose', (service: SignalrService) => service.disconnect()],
    ])('stops waiting for the tab once the player is done: %s', async (_name, finish) => {
      const { service, connection, created } = setup();
      await service.connect();
      await service.joinRoom('ABC123');
      connection.simulateClosed(); // retries gave up: now waiting for the tab
      await finish(service).catch(() => undefined); // leaveRoom has no connection left to tell

      setVisibility('visible');
      await flush();

      expect(created).toHaveLength(1);
    });

    it('does nothing when no room was joined', async () => {
      const { service, connection, created } = setup();
      await service.connect();
      connection.simulateClosed();

      setVisibility('visible');
      await flush();

      expect(created).toHaveLength(1);
    });
  });

  describe('SeatTakenOver (a newer connection took this seat)', () => {
    const takenOver = { code: 'SeatTakenOver', message: 'This seat was opened somewhere else.' };

    it('still delivers the GameError, then stops the connection and does not come back', async () => {
      const { service, connection } = setup();
      await service.connect();
      await service.joinRoom('ABC123');
      const errors: unknown[] = [];
      service.on('GameError').subscribe((e) => errors.push(e));
      connection.invocations.length = 0;

      connection.emit('GameError', takenOver);

      expect(errors).toEqual([takenOver]);
      expect(connection.stopped).toBe(true);
      expect(service.connectionState()).toBe('disconnected');
      // a late reconnect callback must not reclaim the seat from the newer tab
      connection.simulateReconnected();
      expect(connection.invocations).toEqual([]);
    });

    it('leaves the connection alone for every other GameError', async () => {
      const { service, connection } = setup();
      await service.connect();

      connection.emit('GameError', { code: 'NotHost', message: 'Only the host can start.' });

      expect(connection.stopped).toBe(false);
      expect(service.connectionState()).toBe('connected');
    });

    it('allows a deliberate connect() afterwards', async () => {
      const { service, connection, created } = setup();
      await service.connect();
      connection.emit('GameError', takenOver);

      await service.connect();

      expect(created).toHaveLength(2);
    });
  });

  describe('when the auth identity changes (the connection is authenticated as whoever opened it)', () => {
    it('connect() replaces a connection opened as someone else, and forgets their room', async () => {
      const { service, connection, second, created, identityId } = setup();
      await service.connect();
      await service.joinRoom('ABC123');

      identityId.set('user-1');
      await service.connect();

      expect(connection.stopped).toBe(true);
      expect(created).toHaveLength(2);
      expect(second.started).toBe(true);
      expect(service.room()).toBeNull();
      expect(service.connectionState()).toBe('connected');
    });

    it('keeps the connection when only the token is renewed', async () => {
      const { service, connection, created, token } = setup();
      await service.connect();

      token.set('tok-2');
      TestBed.tick();
      await service.connect();

      expect(connection.stopped).toBe(false);
      expect(created).toHaveLength(1);
    });

    it('stops the connection on logout, without waiting for the next connect()', async () => {
      const { service, connection, identityId } = setup();
      await service.connect();

      identityId.set(null);
      TestBed.tick();

      expect(connection.stopped).toBe(true);
      expect(service.connectionState()).toBe('disconnected');
    });
  });

  it('disconnect() stops the connection and allows a fresh connect()', async () => {
    const { service, connection, created } = setup();
    await service.connect();

    await service.disconnect();
    expect(connection.stopped).toBe(true);
    expect(service.connectionState()).toBe('disconnected');

    await service.connect();
    expect(created).toHaveLength(2);
  });
});

describe('SignalrService across a guest leaving a room and logging in', () => {
  it('joins the next room as the user, on a fresh connection', async () => {
    const items = new Map<string, string>();
    const created: HubConnectionOptions[] = [];
    const connections: FakeHubConnection[] = [];
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
        { provide: API_BASE, useValue: '' },
        {
          provide: SESSION_STORAGE,
          useValue: {
            getItem: (key: string) => items.get(key) ?? null,
            setItem: (key: string, value: string) => void items.set(key, value),
            removeItem: (key: string) => void items.delete(key),
          },
        },
        {
          provide: HUB_CONNECTION_FACTORY,
          useValue: (options: HubConnectionOptions) => {
            created.push(options);
            connections.push(new FakeHubConnection());
            return connections.at(-1)!;
          },
        },
      ],
    });
    const auth = TestBed.inject(AuthService);
    const hub = TestBed.inject(SignalrService);
    const http = TestBed.inject(HttpTestingController);
    const jwt = `h.${btoa(JSON.stringify({ exp: Math.floor(Date.now() / 1000) + 900 }))}.s`;

    const guest = auth.bootstrapGuest();
    http.expectOne('/api/auth/guest').flush({ token: 'guest-tok', playerId: 'g1', displayName: 'Guest' });
    await guest;
    await hub.connect();
    await hub.joinRoom('ABC123');
    await hub.leaveRoom();

    const login = auth.login('ann@example.com', 'pw');
    http.expectOne('/api/auth/login').flush({
      accessToken: jwt,
      refreshToken: 'r1',
      user: { id: 'u1', displayName: 'Ann' },
    });
    await login;
    await hub.connect();
    await hub.joinRoom('XYZ789');

    expect(connections).toHaveLength(2);
    expect(connections[0].stopped).toBe(true);
    expect(await created[1].accessTokenFactory()).toBe(jwt);
    expect(connections[1].invocations).toEqual([{ method: 'JoinRoom', args: [{ roomCode: 'XYZ789' }] }]);
    http.verify();
  });
});

describe('SignalrService with a user whose access token expired', () => {
  const jwt = (expSecondsFromNow: number) =>
    `h.${btoa(JSON.stringify({ exp: Math.floor(Date.now() / 1000) + expSecondsFromNow }))}.s`;

  it('renews the token before handing it to the hub (on connect and every reconnect)', async () => {
    const stored = { token: jwt(-10), playerId: 'u1', displayName: 'Ann', refreshToken: 'r1' };
    const items = new Map([[SESSION_STORAGE_KEY, JSON.stringify(stored)]]);
    const created: HubConnectionOptions[] = [];
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
        { provide: API_BASE, useValue: '' },
        {
          provide: SESSION_STORAGE,
          useValue: {
            getItem: (key: string) => items.get(key) ?? null,
            setItem: (key: string, value: string) => void items.set(key, value),
            removeItem: (key: string) => void items.delete(key),
          },
        },
        {
          provide: HUB_CONNECTION_FACTORY,
          useValue: (options: HubConnectionOptions) => {
            created.push(options);
            return new FakeHubConnection();
          },
        },
      ],
    });
    await TestBed.inject(SignalrService).connect();
    const renewed = jwt(900);

    const token = created[0].accessTokenFactory();
    TestBed.inject(HttpTestingController)
      .expectOne('/api/auth/refresh')
      .flush({ accessToken: renewed, refreshToken: 'r2' });

    expect(await token).toBe(renewed);
    expect(await created[0].accessTokenFactory()).toBe(renewed);
    TestBed.inject(HttpTestingController).verify();
  });
});
