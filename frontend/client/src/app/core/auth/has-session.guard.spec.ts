import { TestBed } from '@angular/core/testing';
import { Router, UrlTree, provideRouter } from '@angular/router';
import { signal } from '@angular/core';
import { hasSession } from './has-session.guard';
import { AuthService } from './auth.service';

function run(has: boolean) {
  TestBed.configureTestingModule({
    providers: [provideRouter([]), { provide: AuthService, useValue: { hasSession: signal(has) } }],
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
});
