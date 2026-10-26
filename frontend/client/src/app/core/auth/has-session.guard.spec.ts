import { TestBed } from '@angular/core/testing';
import { Router, UrlTree, provideRouter } from '@angular/router';
import { hasSession } from './has-session.guard';
import { AuthService, SESSION_STORAGE, SESSION_STORAGE_KEY } from './auth.service';
import { provideHttpClient } from '@angular/common/http';

function run(has: boolean) {
  TestBed.configureTestingModule({
    providers: [
      provideRouter([]),
      { provide: AuthService, useValue: { hasUsableSession: () => has } },
    ],
  });
  return TestBed.runInInjectionContext(() => hasSession({} as never, {} as never));
}

describe('hasSession guard', () => {
  it('lets a request through when a session exists', () => {
    expect(run(true)).toBe(true);
  });

  it('redirects to / when there is no session', () => {
    const result = run(false);
    expect(result).toBeInstanceOf(UrlTree);
    expect(TestBed.inject(Router).serializeUrl(result as UrlTree)).toBe('/');
  });

  it('clears and redirects a guest that expires in an open tab', () => {
    vi.useFakeTimers();
    try {
      const exp = Math.floor(Date.now() / 1000) + 12 * 60 * 60;
      const session = {
        token: `h.${btoa(JSON.stringify({ exp }))}.s`,
        playerId: 'guest',
        displayName: 'Guest',
      };
      const items = new Map([[SESSION_STORAGE_KEY, JSON.stringify(session)]]);
      TestBed.configureTestingModule({
        providers: [
          provideRouter([]),
          provideHttpClient(),
          {
            provide: SESSION_STORAGE,
            useValue: {
              getItem: (key: string) => items.get(key) ?? null,
              removeItem: (key: string) => items.delete(key),
            },
          },
        ],
      });
      const auth = TestBed.inject(AuthService);
      expect(auth.hasSession()).toBe(true);
      vi.advanceTimersByTime(12 * 60 * 60 * 1000);

      const result = TestBed.runInInjectionContext(() => hasSession({} as never, {} as never));

      expect(result).toBeInstanceOf(UrlTree);
      expect(TestBed.inject(Router).serializeUrl(result as UrlTree)).toBe('/');
      expect(auth.currentToken()).toBeNull();
      expect(items.has(SESSION_STORAGE_KEY)).toBe(false);
    } finally {
      vi.useRealTimers();
    }
  });
});
