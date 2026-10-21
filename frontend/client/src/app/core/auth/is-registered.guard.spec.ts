import { TestBed } from '@angular/core/testing';
import { Router, UrlTree, provideRouter } from '@angular/router';
import { signal } from '@angular/core';
import { isRegistered } from './is-registered.guard';
import { AuthService } from './auth.service';

function run(registered: boolean) {
  TestBed.configureTestingModule({
    providers: [
      provideRouter([]),
      { provide: AuthService, useValue: { isRegistered: signal(registered) } },
    ],
  });
  return TestBed.runInInjectionContext(() => isRegistered({} as never, {} as never));
}

describe('isRegistered guard', () => {
  it('lets a logged-in user through', () => {
    expect(run(true)).toBe(true);
  });

  it('sends a guest to /login', () => {
    const result = run(false);
    expect(result).toBeInstanceOf(UrlTree);
    expect(TestBed.inject(Router).serializeUrl(result as UrlTree)).toBe('/login');
  });
});
