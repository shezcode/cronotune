import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { SiteFooter } from './site-footer';

async function setup() {
  TestBed.configureTestingModule({ imports: [SiteFooter], providers: [provideRouter([])] });
  const fixture = TestBed.createComponent(SiteFooter);
  await fixture.whenStable();
  return fixture.nativeElement as HTMLElement;
}

describe('SiteFooter', () => {
  it('links the wordmark home', async () => {
    const el = await setup();
    expect(el.querySelector('a[aria-label="Cronotune home"]')?.getAttribute('href')).toBe('/');
  });

  it('shows the tagline and the copyright', async () => {
    const el = await setup();
    expect(el.textContent).toContain("You swore it came out in '98. It didn't.");
    expect(el.querySelector('.copyright')?.textContent).toContain('© 2026 Cronotune');
  });

  it('offers the secondary links in a labelled footer nav, without repeating the header nav', async () => {
    const el = await setup();
    const nav = el.querySelector('nav[aria-label="Footer"]')!;
    const links = [...nav.querySelectorAll('a')].map((a) => [
      a.textContent?.trim(),
      a.getAttribute('href'),
    ]);
    expect(links).toEqual([
      ['About', '/about'],
      ['Contact', '/contact'],
      ['Privacy', '/privacy'],
      ['Terms', '/terms'],
    ]);
  });
});
