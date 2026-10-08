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

function setup(apiBase = '', store: KeyValueStorage = storage) {
  TestBed.configureTestingModule({
    providers: [
      provideHttpClient(withInterceptors([authInterceptor])),
      provideHttpClientTesting(),
      { provide: API_BASE, useValue: apiBase },
      { provide: SESSION_STORAGE, useValue: store },
    ],
  });
  return {
    auth: TestBed.inject(AuthService),
    http: TestBed.inject(HttpClient),
    ctrl: TestBed.inject(HttpTestingController),
  };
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
});
