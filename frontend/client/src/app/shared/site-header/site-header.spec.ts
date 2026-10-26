import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { SiteHeader } from './site-header';

async function setup({ registered = false } = {}) {
  const auth = {
    isRegistered: signal(registered),
    displayName: signal<string | null>(registered ? 'Ann' : 'Guest 1'),
    logout: vi.fn(() => Promise.resolve()),
  };
  TestBed.configureTestingModule({
    imports: [SiteHeader],
    providers: [provideRouter([]), { provide: AuthService, useValue: auth }],
  });
  const fixture = TestBed.createComponent(SiteHeader);
  await fixture.whenStable();
  const el = fixture.nativeElement as HTMLElement;
  const toggle = el.querySelector<HTMLButtonElement>('.menu-toggle')!;
  const click = async (target: HTMLElement) => {
    target.click();
    await fixture.whenStable();
  };
  const clickToggle = () => click(toggle);
  const accountToggle = () => el.querySelector<HTMLButtonElement>('.account-toggle');
  const accountMenu = () => el.querySelector<HTMLElement>('#account-menu');
  const links = (label: string) =>
    [...el.querySelectorAll<HTMLElement>('a, button')].filter(
      (a) => a.textContent?.trim() === label,
    );
  return { el, auth, fixture, toggle, click, clickToggle, accountToggle, accountMenu, links };
}

describe('SiteHeader', () => {
  it('links the wordmark home', async () => {
    const { el } = await setup();
    expect(el.querySelector('a[aria-label="Cronotune home"]')?.getAttribute('href')).toBe('/');
  });

  it('opens and closes the phone menu, reflecting it in aria-expanded', async () => {
    const { el, toggle, clickToggle } = await setup();
    expect(toggle.getAttribute('aria-expanded')).toBe('false');
    expect(el.querySelector('#site-menu')).toBeNull();

    await clickToggle();
    expect(toggle.getAttribute('aria-expanded')).toBe('true');
    expect(toggle.textContent).toContain('Close');
    expect(el.querySelector('#site-menu')?.textContent).toContain('Game rules');

    await clickToggle();
    expect(el.querySelector('#site-menu')).toBeNull();
  });

  describe('without an account (guest or no session)', () => {
    it('offers Log in and no account menu', async () => {
      const { links, accountToggle, clickToggle } = await setup();
      expect(links('Log in')[0]?.getAttribute('href')).toBe('/login');
      expect(accountToggle()).toBeNull();

      await clickToggle();
      expect(links('Log in')).toHaveLength(2);
      expect(links('Log out')).toHaveLength(0);
    });
  });

  describe('logged in', () => {
    it('shows the user name instead of Log in', async () => {
      const { links, accountToggle } = await setup({ registered: true });
      expect(links('Log in')).toHaveLength(0);
      expect(accountToggle()?.textContent).toContain('Ann');
      expect(accountToggle()?.getAttribute('aria-expanded')).toBe('false');
    });

    it('opens a dropdown with Profile and Log out from the name', async () => {
      const { click, accountToggle, accountMenu } = await setup({ registered: true });
      expect(accountMenu()).toBeNull();

      await click(accountToggle()!);
      expect(accountToggle()?.getAttribute('aria-expanded')).toBe('true');
      expect(accountMenu()?.querySelector('a')?.textContent?.trim()).toBe('Profile');
      expect(accountMenu()?.querySelector('a')?.getAttribute('href')).toBe('/profile');
      expect(accountMenu()?.querySelector('button')?.textContent?.trim()).toBe('Log out');

      await click(accountToggle()!);
      expect(accountMenu()).toBeNull();
    });

    it('closes the dropdown on Escape, returning focus to the name', async () => {
      const { fixture, click, accountToggle, accountMenu } = await setup({ registered: true });
      await click(accountToggle()!);

      accountMenu()!.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
      await fixture.whenStable();

      expect(accountMenu()).toBeNull();
      expect(document.activeElement).toBe(accountToggle());
    });

    it('closes the dropdown on a click outside it', async () => {
      const { el, click, accountToggle, accountMenu } = await setup({ registered: true });
      await click(accountToggle()!);

      await click(el.querySelector<HTMLElement>('a[aria-label="Cronotune home"]')!);

      expect(accountMenu()).toBeNull();
    });

    it('closes the dropdown when focus tabs out of it', async () => {
      const { el, fixture, click, accountToggle, accountMenu } = await setup({ registered: true });
      await click(accountToggle()!);
      const home = el.querySelector<HTMLElement>('a[aria-label="Cronotune home"]')!;

      accountMenu()!
        .querySelector('button')!
        .dispatchEvent(new FocusEvent('focusout', { bubbles: true, relatedTarget: home }));
      await fixture.whenStable();

      expect(accountMenu()).toBeNull();
    });

    it('logs out and goes home', async () => {
      const { auth, click, accountToggle, accountMenu } = await setup({ registered: true });
      const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl');
      await click(accountToggle()!);

      await click(accountMenu()!.querySelector('button')!);

      expect(auth.logout).toHaveBeenCalledOnce();
      expect(navigate).toHaveBeenCalledWith('/');
      expect(accountMenu()).toBeNull();
    });

    it('offers Profile and Log out in the phone menu instead of Log in', async () => {
      const { el, auth, click, clickToggle } = await setup({ registered: true });
      await clickToggle();
      const menu = el.querySelector<HTMLElement>('#site-menu')!;

      expect(menu.textContent).toContain('Ann');
      expect(menu.textContent).not.toContain('Log in');
      expect(menu.querySelector('a[href="/profile"]')?.textContent?.trim()).toBe('Profile');

      const logOut = [...menu.querySelectorAll('button')].find(
        (b) => b.textContent?.trim() === 'Log out',
      )!;
      await click(logOut);
      expect(auth.logout).toHaveBeenCalledOnce();
      expect(el.querySelector('#site-menu')).toBeNull();
    });
  });
});
