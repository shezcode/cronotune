import { DOCUMENT, LOCALE_ID } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { LanguagePicker, LOCALE_COOKIE } from './language-picker';

async function render(locale: 'en' | 'es'): Promise<HTMLElement> {
  TestBed.configureTestingModule({
    providers: [
      provideRouter([{ path: 'play', component: LanguagePicker }]),
      { provide: LOCALE_ID, useValue: locale },
    ],
  });
  await TestBed.inject(Router).navigateByUrl('/play?code=ABCDEF#join');
  const fixture = TestBed.createComponent(LanguagePicker);
  await fixture.whenStable();
  return fixture.nativeElement as HTMLElement;
}

afterEach(() => {
  TestBed.inject(DOCUMENT).cookie = `${LOCALE_COOKIE}=; path=/; max-age=0`;
});

it('switches locale while preserving the current invite URL, query and fragment', async () => {
  const el = await render('es');
  expect(el.querySelector('a[lang="en"]')?.getAttribute('href')).toBe('/en/play?code=ABCDEF#join');
  const spanish = el.querySelector('a[lang="es"]');
  expect(spanish?.getAttribute('href')).toBe('/es/play?code=ABCDEF#join');
  expect(spanish?.getAttribute('aria-current')).toBe('true');
  expect(spanish?.getAttribute('translate')).toBe('no');
});

it('is a two-way toggle: one segment per locale, only the current one marked', async () => {
  const el = await render('en');
  const segments = [...el.querySelectorAll('nav a')];
  expect(segments.map((a) => [a.textContent?.trim(), a.getAttribute('title')])).toEqual([
    ['EN', 'English'],
    ['ES', 'Español'],
  ]);
  expect(segments.map((a) => a.getAttribute('aria-current'))).toEqual(['true', null]);
});

it('remembers an explicit choice for unprefixed links, ahead of the browser language', async () => {
  const el = await render('en');
  const spanish = el.querySelector<HTMLAnchorElement>('a[lang="es"]')!;
  spanish.addEventListener('click', (event) => event.preventDefault());
  spanish.click();
  expect(TestBed.inject(DOCUMENT).cookie).toContain(`${LOCALE_COOKIE}=es`);
});
