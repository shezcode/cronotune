import { createEnvironmentInjector, EnvironmentInjector } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { AuthService, KeyValueStorage, SESSION_STORAGE, SESSION_STORAGE_KEY } from './auth.service';
import { authInterceptor } from './auth.interceptor';
import { API_BASE } from '../api/api-base';
import { GuestAuthResponse } from '../api/contract';

function jwt(expSecondsFromNow: number): string {
  const payload = { exp: Math.floor(Date.now() / 1000) + expSecondsFromNow };
  return `h.${btoa(JSON.stringify(payload))}.s`;
}

function guest(expSecondsFromNow = 3600): GuestAuthResponse {
  return { token: jwt(expSecondsFromNow), playerId: 'p1', displayName: 'Guest 1' };
}

function memoryStorage(): KeyValueStorage {
  const items = new Map<string, string>();
  return {
    getItem: (key) => items.get(key) ?? null,
    setItem: (key, value) => void items.set(key, value),
    removeItem: (key) => void items.delete(key),
  };
}

function brokenStorage(): KeyValueStorage {
  const fail = () => {
    throw new Error('denied');
  };
  return { getItem: fail, setItem: fail, removeItem: fail };
}

let storage: KeyValueStorage;

/** Lets the promise-based refresh hand over to the request it was holding back. */
const settle = () => new Promise((resolve) => setTimeout(resolve));

async function logIn(auth: AuthService, ctrl: HttpTestingController, accessToken = jwt(900)) {
  const done = auth.login('ann@example.com', 'hunter22');
  ctrl.expectOne('/api/auth/login').flush({
    accessToken,
    refreshToken: 'r1',
    user: { id: 'u1', email: 'ann@example.com', displayName: 'Ann' },
  });
  await done;
}

function providers(apiBase: string, store: KeyValueStorage) {
  return [
    provideHttpClient(withInterceptors([authInterceptor])),
    provideHttpClientTesting(),
    { provide: API_BASE, useValue: apiBase },
    { provide: SESSION_STORAGE, useValue: store },
  ];
}

function setup(apiBase = '', store: KeyValueStorage = storage) {
  TestBed.configureTestingModule({ providers: providers(apiBase, store) });
  return {
    auth: TestBed.inject(AuthService),
    http: TestBed.inject(HttpClient),
    ctrl: TestBed.inject(HttpTestingController),
  };
}

/** Another browser tab: its own AuthService and HTTP backend, sharing the session storage of `setup()`'s. */
function secondTab() {
  const injector = createEnvironmentInjector(
    [AuthService, ...providers('', storage)],
    TestBed.inject(EnvironmentInjector),
  );
  return { auth: injector.get(AuthService), ctrl: injector.get(HttpTestingController) };
}

describe('AuthService', () => {
  beforeEach(() => (storage = memoryStorage()));

  it('starts without a session', () => {
    const { auth } = setup();
    expect(auth.currentToken()).toBeNull();
    expect(auth.hasSession()).toBe(false);
  });

  it('bootstrapGuest POSTs /api/auth/guest and stores the session', async () => {
    const { auth, ctrl } = setup();
    const response = guest();

    const done = auth.bootstrapGuest();
    const req = ctrl.expectOne('/api/auth/guest');
    expect(req.request.method).toBe('POST');
    req.flush(response);
    await done;

    expect(auth.currentToken()).toBe(response.token);
    expect(auth.currentPlayerId()).toBe('p1');
    expect(auth.displayName()).toBe('Guest 1');
    expect(auth.hasSession()).toBe(true);
    expect(JSON.parse(storage.getItem(SESSION_STORAGE_KEY)!)).toEqual(response);
  });

  it('restores the session after a simulated page reload', async () => {
    const first = setup();
    const done = first.auth.bootstrapGuest();
    first.ctrl.expectOne('/api/auth/guest').flush(guest());
    await done;
    const token = first.auth.currentToken();

    TestBed.resetTestingModule();
    const { auth } = setup();

    expect(auth.currentToken()).toBe(token);
    expect(auth.currentPlayerId()).toBe('p1');
    expect(auth.displayName()).toBe('Guest 1');
  });

  it('discards an expired token on restore', () => {
    storage.setItem(SESSION_STORAGE_KEY, JSON.stringify(guest(-10)));
    const { auth } = setup();

    expect(auth.hasSession()).toBe(false);
    expect(storage.getItem(SESSION_STORAGE_KEY)).toBeNull();
  });

  it("keeps a user's session on restore after the access token expired, while it has a refresh token", () => {
    storage.setItem(
      SESSION_STORAGE_KEY,
      JSON.stringify({ token: jwt(-10), playerId: 'u1', displayName: 'Ann', refreshToken: 'r1' }),
    );
    const { auth } = setup();

    expect(auth.isRegistered()).toBe(true);
    expect(auth.displayName()).toBe('Ann');
    expect(storage.getItem(SESSION_STORAGE_KEY)).not.toBeNull();
  });

  it('discards a stored session that is not valid JSON or a JWT', () => {
    storage.setItem(SESSION_STORAGE_KEY, '{nope');
    expect(setup().auth.hasSession()).toBe(false);

    TestBed.resetTestingModule();
    storage.setItem(
      SESSION_STORAGE_KEY,
      JSON.stringify({ token: 'garbage', playerId: 'p', displayName: 'n' }),
    );
    expect(setup().auth.hasSession()).toBe(false);
  });

  it('works when localStorage throws (private browsing)', async () => {
    const { auth, ctrl } = setup('', brokenStorage());

    const done = auth.bootstrapGuest();
    ctrl.expectOne('/api/auth/guest').flush(guest());
    await done;

    expect(auth.hasSession()).toBe(true);
  });

  it('ensureSession only bootstraps when there is no session', async () => {
    const { auth, ctrl } = setup();

    const first = auth.ensureSession();
    ctrl.expectOne('/api/auth/guest').flush(guest());
    await first;

    await auth.ensureSession();
    ctrl.expectNone('/api/auth/guest');
  });

  it('ensureSession replaces a guest that expires while the tab stays open', async () => {
    vi.useFakeTimers();
    try {
      storage.setItem(SESSION_STORAGE_KEY, JSON.stringify(guest(12 * 60 * 60)));
      const { auth, ctrl } = setup();
      expect(auth.hasSession()).toBe(true);

      vi.advanceTimersByTime(12 * 60 * 60 * 1000);
      const replacement = guest();
      const done = auth.ensureSession();

      expect(auth.currentToken()).toBeNull();
      expect(storage.getItem(SESSION_STORAGE_KEY)).toBeNull();
      ctrl.expectOne('/api/auth/guest').flush(replacement);
      await done;

      expect(auth.currentToken()).toBe(replacement.token);
      expect(JSON.parse(storage.getItem(SESSION_STORAGE_KEY)!)).toEqual(replacement);
      ctrl.verify();
    } finally {
      vi.useRealTimers();
    }
  });

  it('ensureSession keeps a registered session after its access token expires', async () => {
    vi.useFakeTimers();
    try {
      const { auth, ctrl } = setup();
      await logIn(auth, ctrl);
      vi.advanceTimersByTime(901_000);

      await auth.ensureSession();

      expect(auth.hasUsableSession()).toBe(true);
      expect(auth.isRegistered()).toBe(true);
      expect(auth.currentPlayerId()).toBe('u1');
      ctrl.expectNone('/api/auth/guest');
      ctrl.verify();
    } finally {
      vi.useRealTimers();
    }
  });

  it('login POSTs the credentials and replaces the guest session with the user', async () => {
    const { auth, ctrl } = setup();
    const signedIn = auth.bootstrapGuest();
    ctrl.expectOne('/api/auth/guest').flush(guest());
    await signedIn;
    const accessToken = jwt(900);

    const done = auth.login('ann@example.com', 'hunter22');
    const req = ctrl.expectOne('/api/auth/login');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ email: 'ann@example.com', password: 'hunter22' });
    req.flush({
      accessToken,
      refreshToken: 'r1',
      user: { id: 'u1', email: 'ann@example.com', displayName: 'Ann' },
    });
    await done;

    expect(auth.currentToken()).toBe(accessToken);
    expect(auth.currentPlayerId()).toBe('u1');
    expect(auth.displayName()).toBe('Ann');
    expect(JSON.parse(storage.getItem(SESSION_STORAGE_KEY)!)).toEqual({
      token: accessToken,
      playerId: 'u1',
      displayName: 'Ann',
      refreshToken: 'r1',
    });
  });

  it('a rejected login keeps the current session and rejects with the HTTP error', async () => {
    const { auth, ctrl } = setup();
    const signedIn = auth.bootstrapGuest();
    const response = guest();
    ctrl.expectOne('/api/auth/guest').flush(response);
    await signedIn;

    const done = auth.login('ann@example.com', 'wrong');
    ctrl.expectOne('/api/auth/login').flush(null, { status: 401, statusText: 'Unauthorized' });

    await expect(done).rejects.toMatchObject({ status: 401 });
    expect(auth.currentToken()).toBe(response.token);
  });

  it('register creates the account without logging in', async () => {
    const { auth, ctrl } = setup();

    const done = auth.register('ann@example.com', 'hunter22', 'Ann');
    const create = ctrl.expectOne('/api/auth/register');
    expect(create.request.method).toBe('POST');
    expect(create.request.body).toEqual({
      email: 'ann@example.com',
      password: 'hunter22',
      displayName: 'Ann',
    });
    create.flush(null, { status: 201, statusText: 'Created' });
    await done;

    ctrl.expectNone('/api/auth/login');
    expect(auth.hasSession()).toBe(false);
  });

  it('a rejected registration rejects with the HTTP error', async () => {
    const { auth, ctrl } = setup();

    const done = auth.register('ann@example.com', 'hunter22', 'Ann');
    ctrl.expectOne('/api/auth/register').flush(null, { status: 409, statusText: 'Conflict' });

    await expect(done).rejects.toMatchObject({ status: 409 });
  });

  it('isRegistered is true only for a logged-in user, across a reload', async () => {
    const { auth, ctrl } = setup();
    const signedIn = auth.bootstrapGuest();
    ctrl.expectOne('/api/auth/guest').flush(guest());
    await signedIn;
    expect(auth.isRegistered()).toBe(false);

    await logIn(auth, ctrl);
    expect(auth.isRegistered()).toBe(true);

    TestBed.resetTestingModule();
    expect(setup().auth.isRegistered()).toBe(true);
  });

  it('logout revokes the refresh token and forgets the session', async () => {
    const { auth, ctrl } = setup();
    await logIn(auth, ctrl);

    const done = auth.logout();
    const req = ctrl.expectOne('/api/auth/logout');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ refreshToken: 'r1' });
    req.flush(null, { status: 204, statusText: 'No Content' });
    await done;

    expect(auth.hasSession()).toBe(false);
    expect(auth.isRegistered()).toBe(false);
    expect(storage.getItem(SESSION_STORAGE_KEY)).toBeNull();
  });

  it('logout forgets the session even when the server cannot be reached', async () => {
    const { auth, ctrl } = setup();
    await logIn(auth, ctrl);

    const done = auth.logout();
    ctrl.expectOne('/api/auth/logout').error(new ProgressEvent('error'));

    await expect(done).resolves.toBeUndefined();
    expect(auth.hasSession()).toBe(false);
  });

  it('refresh POSTs the refresh token, then stores and persists the rotated pair', async () => {
    const { auth, ctrl } = setup();
    await logIn(auth, ctrl);
    const renewed = jwt(900);

    const done = auth.refresh();
    const req = ctrl.expectOne('/api/auth/refresh');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ refreshToken: 'r1' });
    req.flush({ accessToken: renewed, refreshToken: 'r2' });
    await done;

    expect(auth.currentToken()).toBe(renewed);
    expect(auth.displayName()).toBe('Ann');
    expect(JSON.parse(storage.getItem(SESSION_STORAGE_KEY)!)).toEqual({
      token: renewed,
      playerId: 'u1',
      displayName: 'Ann',
      refreshToken: 'r2',
    });
  });

  it('concurrent refresh calls share one request, since rotation makes a replay fail', async () => {
    const { auth, ctrl } = setup();
    await logIn(auth, ctrl);
    const renewed = jwt(900);

    const both = Promise.all([auth.refresh(), auth.refresh()]);
    ctrl.expectOne('/api/auth/refresh').flush({ accessToken: renewed, refreshToken: 'r2' });

    expect(await both).toEqual([renewed, renewed]);
  });

  it('a rejected refresh logs the user out', async () => {
    const { auth, ctrl } = setup();
    await logIn(auth, ctrl);

    const done = auth.refresh();
    ctrl.expectOne('/api/auth/refresh').flush(null, { status: 401, statusText: 'Unauthorized' });

    expect(await done).toBeNull();
    expect(auth.hasSession()).toBe(false);
    expect(storage.getItem(SESSION_STORAGE_KEY)).toBeNull();
  });

  it('a logout while a refresh is out revokes the rotated token as well', async () => {
    const { auth, ctrl } = setup();
    await logIn(auth, ctrl);

    const renewal = auth.refresh();
    const refresh = ctrl.expectOne('/api/auth/refresh');
    void auth.logout();
    expect(ctrl.expectOne('/api/auth/logout').request.body).toEqual({ refreshToken: 'r1' });
    refresh.flush({ accessToken: jwt(900), refreshToken: 'r2' });
    await renewal;

    expect(ctrl.expectOne('/api/auth/logout').request.body).toEqual({ refreshToken: 'r2' });
    expect(auth.hasSession()).toBe(false);
  });

  it('a refresh that cannot reach the server keeps the session for a later try', async () => {
    const { auth, ctrl } = setup();
    await logIn(auth, ctrl);
    const token = auth.currentToken();

    const done = auth.refresh();
    ctrl.expectOne('/api/auth/refresh').error(new ProgressEvent('error'));

    await expect(done).rejects.toMatchObject({ status: 0 });
    expect(auth.currentToken()).toBe(token);
    expect(auth.isRegistered()).toBe(true);
  });

  it('adopts the pair another tab rotated instead of logging out when its own refresh token is rejected', async () => {
    const a = setup();
    await logIn(a.auth, a.ctrl);
    const b = secondTab();
    const renewedByA = jwt(900);

    const rotated = a.auth.refresh();
    a.ctrl.expectOne('/api/auth/refresh').flush({ accessToken: renewedByA, refreshToken: 'r2' });
    await rotated;
    const renewal = b.auth.refresh();
    const stale = b.ctrl.expectOne('/api/auth/refresh');
    expect(stale.request.body).toEqual({ refreshToken: 'r1' });
    stale.flush(null, { status: 401, statusText: 'Unauthorized' });

    expect(await renewal).toBe(renewedByA);
    b.ctrl.expectNone('/api/auth/refresh');
    expect(b.auth.currentToken()).toBe(renewedByA);
    expect(b.auth.isRegistered()).toBe(true);
    expect(JSON.parse(storage.getItem(SESSION_STORAGE_KEY)!)).toMatchObject({
      token: renewedByA,
      refreshToken: 'r2',
    });
  });

  it("renews once more with the other tab's refresh token when its access token is expiring too", async () => {
    const a = setup();
    await logIn(a.auth, a.ctrl);
    const b = secondTab();
    const renewed = jwt(900);

    const rotated = a.auth.refresh();
    a.ctrl.expectOne('/api/auth/refresh').flush({ accessToken: jwt(-10), refreshToken: 'r2' });
    await rotated;
    const renewal = b.auth.refresh();
    b.ctrl.expectOne('/api/auth/refresh').flush(null, { status: 401, statusText: 'Unauthorized' });
    await settle();
    const retry = b.ctrl.expectOne('/api/auth/refresh');
    expect(retry.request.body).toEqual({ refreshToken: 'r2' });
    retry.flush({ accessToken: renewed, refreshToken: 'r3' });

    expect(await renewal).toBe(renewed);
    expect(JSON.parse(storage.getItem(SESSION_STORAGE_KEY)!)).toMatchObject({ refreshToken: 'r3' });
  });

  it("logs out without wiping another user's session that another tab stored", async () => {
    const a = setup();
    await logIn(a.auth, a.ctrl);
    const b = secondTab();
    const other = { token: jwt(900), playerId: 'u2', displayName: 'Bob', refreshToken: 'q1' };
    storage.setItem(SESSION_STORAGE_KEY, JSON.stringify(other));

    const renewal = b.auth.refresh();
    b.ctrl.expectOne('/api/auth/refresh').flush(null, { status: 401, statusText: 'Unauthorized' });

    expect(await renewal).toBeNull();
    expect(b.auth.hasSession()).toBe(false);
    expect(JSON.parse(storage.getItem(SESSION_STORAGE_KEY)!)).toEqual(other);
  });

  it('clear() forgets the session', async () => {
    const { auth, ctrl } = setup();
    const done = auth.bootstrapGuest();
    ctrl.expectOne('/api/auth/guest').flush(guest());
    await done;

    auth.clear();

    expect(auth.hasSession()).toBe(false);
    expect(storage.getItem(SESSION_STORAGE_KEY)).toBeNull();
  });
});

describe('authInterceptor', () => {
  beforeEach(() => (storage = memoryStorage()));

  it('attaches nothing when there is no token', () => {
    const { http, ctrl } = setup();
    http.get('/api/decks').subscribe();
    expect(ctrl.expectOne('/api/decks').request.headers.has('Authorization')).toBe(false);
  });

  it('attaches Authorization: Bearer once a token exists', async () => {
    const { auth, http, ctrl } = setup();
    const done = auth.bootstrapGuest();
    const response = guest();
    ctrl.expectOne('/api/auth/guest').flush(response);
    await done;

    http.get('/api/decks').subscribe();

    expect(ctrl.expectOne('/api/decks').request.headers.get('Authorization')).toBe(
      `Bearer ${response.token}`,
    );
  });

  it('attaches the header only to requests under API_BASE', async () => {
    const { auth, http, ctrl } = setup('https://api.example.com');
    const done = auth.bootstrapGuest();
    ctrl.expectOne('https://api.example.com/api/auth/guest').flush(guest());
    await done;

    http.get('https://api.example.com/api/decks').subscribe();
    http.get('https://other.example.com/thing').subscribe();

    expect(
      ctrl.expectOne('https://api.example.com/api/decks').request.headers.has('Authorization'),
    ).toBe(true);
    expect(
      ctrl.expectOne('https://other.example.com/thing').request.headers.has('Authorization'),
    ).toBe(false);
  });

  it("renews a user's expired token before the request, which then carries the new one", async () => {
    const { auth, http, ctrl } = setup();
    await logIn(auth, ctrl, jwt(-10));
    const renewed = jwt(900);

    http.get('/api/decks').subscribe();
    ctrl.expectNone('/api/decks');
    const refresh = ctrl.expectOne('/api/auth/refresh');
    expect(refresh.request.headers.has('Authorization')).toBe(false);
    refresh.flush({ accessToken: renewed, refreshToken: 'r2' });
    await settle();

    expect(ctrl.expectOne('/api/decks').request.headers.get('Authorization')).toBe(
      `Bearer ${renewed}`,
    );
  });

  it('renews a token that is about to expire, too', async () => {
    const { auth, http, ctrl } = setup();
    await logIn(auth, ctrl, jwt(5));

    http.get('/api/decks').subscribe();

    ctrl.expectOne('/api/auth/refresh');
  });

  it('two simultaneous requests after expiry trigger exactly one refresh', async () => {
    const { auth, http, ctrl } = setup();
    await logIn(auth, ctrl, jwt(-10));
    const renewed = jwt(900);

    http.get('/api/decks').subscribe();
    http.get('/api/rooms/ABC').subscribe();
    ctrl.expectOne('/api/auth/refresh').flush({ accessToken: renewed, refreshToken: 'r2' });
    await settle();

    expect(ctrl.expectOne('/api/decks').request.headers.get('Authorization')).toBe(
      `Bearer ${renewed}`,
    );
    expect(ctrl.expectOne('/api/rooms/ABC').request.headers.get('Authorization')).toBe(
      `Bearer ${renewed}`,
    );
  });

  it("retries a user's request once with a renewed token when the server answers 401", async () => {
    const { auth, http, ctrl } = setup();
    await logIn(auth, ctrl);
    const renewed = jwt(1800);
    let body: unknown;

    http.get('/api/decks').subscribe((b) => (body = b));
    ctrl.expectOne('/api/decks').flush(null, { status: 401, statusText: 'Unauthorized' });
    ctrl.expectOne('/api/auth/refresh').flush({ accessToken: renewed, refreshToken: 'r2' });
    await settle();
    const retry = ctrl.expectOne('/api/decks');
    expect(retry.request.headers.get('Authorization')).toBe(`Bearer ${renewed}`);
    retry.flush(['deck']);

    expect(body).toEqual(['deck']);
  });

  it('gives up after the retry, passing the second 401 on', async () => {
    const { auth, http, ctrl } = setup();
    await logIn(auth, ctrl);
    let failure: unknown;

    http.get('/api/decks').subscribe({ error: (e) => (failure = e) });
    ctrl.expectOne('/api/decks').flush(null, { status: 401, statusText: 'Unauthorized' });
    ctrl.expectOne('/api/auth/refresh').flush({ accessToken: jwt(900), refreshToken: 'r2' });
    await settle();
    ctrl.expectOne('/api/decks').flush(null, { status: 401, statusText: 'Unauthorized' });

    ctrl.expectNone('/api/auth/refresh');
    expect(failure).toMatchObject({ status: 401 });
  });

  it('retries with a token another request already renewed instead of refreshing again', async () => {
    const { auth, http, ctrl } = setup();
    await logIn(auth, ctrl);
    const renewed = jwt(1800);

    http.get('/api/decks').subscribe();
    http.get('/api/rooms/ABC').subscribe();
    const [decks, room] = [ctrl.expectOne('/api/decks'), ctrl.expectOne('/api/rooms/ABC')];
    decks.flush(null, { status: 401, statusText: 'Unauthorized' });
    ctrl.expectOne('/api/auth/refresh').flush({ accessToken: renewed, refreshToken: 'r2' });
    await settle();
    ctrl.expectOne('/api/decks');
    room.flush(null, { status: 401, statusText: 'Unauthorized' });
    await settle();

    ctrl.expectNone('/api/auth/refresh');
    expect(ctrl.expectOne('/api/rooms/ABC').request.headers.get('Authorization')).toBe(
      `Bearer ${renewed}`,
    );
  });

  it("passes a wrong password's 401 on without renewing the logged-in user's token", async () => {
    const { auth, ctrl } = setup();
    await logIn(auth, ctrl);

    const done = auth.login('ann@example.com', 'wrong');
    ctrl.expectOne('/api/auth/login').flush(null, { status: 401, statusText: 'Unauthorized' });

    await expect(done).rejects.toMatchObject({ status: 401 });
    ctrl.expectNone('/api/auth/refresh');
  });

  it("passes a guest's 401 on without trying to renew", async () => {
    const { auth, http, ctrl } = setup();
    const done = auth.bootstrapGuest();
    ctrl.expectOne('/api/auth/guest').flush(guest());
    await done;
    let failure: unknown;

    http.get('/api/decks').subscribe({ error: (e) => (failure = e) });
    ctrl.expectOne('/api/decks').flush(null, { status: 401, statusText: 'Unauthorized' });
    await settle();

    ctrl.expectNone('/api/auth/refresh');
    expect(failure).toMatchObject({ status: 401 });
    expect(auth.hasSession()).toBe(true);
  });

  it('logs the user out when the refresh token is rejected, and sends the request without a token', async () => {
    const { auth, http, ctrl } = setup();
    await logIn(auth, ctrl, jwt(-10));

    http.get('/api/decks').subscribe();
    ctrl.expectOne('/api/auth/refresh').flush(null, { status: 401, statusText: 'Unauthorized' });
    await settle();

    expect(auth.hasSession()).toBe(false);
    expect(ctrl.expectOne('/api/decks').request.headers.has('Authorization')).toBe(false);
  });
});
