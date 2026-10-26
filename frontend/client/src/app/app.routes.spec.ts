import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from './app.routes';
import { RoomsApi } from './core/api/rooms.api';
import { AuthService } from './core/auth/auth.service';

@Component({ template: 'room page' })
class RoomPageStub {}

describe('Room routes', () => {
  /** Visits `url` through the real route table, with the room pages themselves swapped for a stub. */
  async function visit(url: string, lobby: () => Promise<unknown>) {
    const roomPages = routes.map((route) =>
      route.path?.includes(':roomCode') ? { ...route, loadComponent: () => RoomPageStub } : route,
    );
    const rooms = { lobby: vi.fn(lobby) };
    TestBed.configureTestingModule({
      providers: [
        provideRouter(roomPages),
        provideHttpClient(),
        {
          provide: AuthService,
          useValue: { hasUsableSession: () => true, isRegistered: () => false },
        },
        { provide: RoomsApi, useValue: rooms },
      ],
    });
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl(url);
    return { router: TestBed.inject(Router), rooms };
  }

  const notFound = () => Promise.reject(new HttpErrorResponse({ status: 404 }));

  it.each(['lobby', 'game', 'results'])(
    'sends a visitor to the not-found page when /%s/:roomCode names no room',
    async (page) => {
      const { router, rooms } = await visit(`/${page}/XDXDD`, notFound);
      expect(rooms.lobby).toHaveBeenCalledWith('XDXDD');
      expect(router.url).toBe('/not-found');
    },
  );

  it.each(['lobby', 'game', 'results'])(
    'lets a visitor into /%s/:roomCode for a room that exists',
    async (page) => {
      const { router } = await visit(`/${page}/ABC234`, () => Promise.resolve({ status: 'Lobby' }));
      expect(router.url).toBe(`/${page}/ABC234`);
    },
  );

  it.each([500, 429, 0])(
    'lets the page report it itself when the server answers %i rather than 404',
    async (status) => {
      const { router } = await visit('/lobby/ABC234', () =>
        Promise.reject(new HttpErrorResponse({ status })),
      );
      expect(router.url).toBe('/lobby/ABC234');
    },
  );
});

describe('Public page routes', () => {
  it('keeps FAQ navigation at /faq from both public pages', async () => {
    TestBed.configureTestingModule({
      providers: [provideRouter(routes), provideHttpClient()],
    });
    const harness = await RouterTestingHarness.create();
    const router = TestBed.inject(Router);

    for (const url of ['/rules', '/faq']) {
      await harness.navigateByUrl(url);
      const faqLink =
        harness.routeNativeElement?.querySelector<HTMLAnchorElement>('a[href="/faq"]');
      expect(faqLink).not.toBeNull();
      faqLink!.click();
      await harness.fixture.whenStable();
      expect(router.url).toBe('/faq');
      expect(harness.routeNativeElement?.querySelector('h1')?.textContent).toBe(
        'Frequently asked questions',
      );
    }
  });
});
