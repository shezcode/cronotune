import { LOCALE_ID } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { LanguagePicker } from './language-picker';

it('switches locale while preserving the current invite URL, query and fragment', async () => {
  TestBed.configureTestingModule({
    providers: [
      provideRouter([{ path: 'play', component: LanguagePicker }]),
      { provide: LOCALE_ID, useValue: 'es' },
    ],
  });
  await TestBed.inject(Router).navigateByUrl('/play?code=ABCDEF#join');
  const fixture = TestBed.createComponent(LanguagePicker);
  await fixture.whenStable();
  const el = fixture.nativeElement as HTMLElement;
  expect(el.querySelector('a[lang="en"]')?.getAttribute('href')).toBe('/en/play?code=ABCDEF#join');
  const spanish = el.querySelector('a[lang="es"]');
  expect(spanish?.getAttribute('href')).toBe('/es/play?code=ABCDEF#join');
  expect(spanish?.getAttribute('aria-current')).toBe('true');
  expect(spanish?.getAttribute('translate')).toBe('no');
});
