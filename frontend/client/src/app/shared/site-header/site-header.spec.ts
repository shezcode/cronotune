import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { SiteHeader } from './site-header';

async function setup() {
  TestBed.configureTestingModule({ imports: [SiteHeader], providers: [provideRouter([])] });
  const fixture = TestBed.createComponent(SiteHeader);
  await fixture.whenStable();
  const el = fixture.nativeElement as HTMLElement;
  const toggle = el.querySelector<HTMLButtonElement>('.menu-toggle')!;
  const clickToggle = async () => {
    toggle.click();
    await fixture.whenStable();
  };
  return { el, toggle, clickToggle };
}

describe('SiteHeader', () => {
  it('links the wordmark home', async () => {
    const { el } = await setup();
    expect(el.querySelector('a[aria-label="Hitster home"]')?.getAttribute('href')).toBe('/');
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
});
