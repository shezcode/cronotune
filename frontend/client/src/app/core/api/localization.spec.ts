import { clearTranslations, loadTranslations } from '@angular/localize';
import { TestBed } from '@angular/core/testing';
import english from '../../../locale/messages.en.json';
import spanish from '../../../locale/messages.es.json';
import { Timeline } from '../../features/game/timeline/timeline';
import { passwordProblem } from '../auth/password-rules';
import { gameErrorMessage } from './game-error-message';

const placeholders = (message: string) =>
  [...message.matchAll(/\{\$([^}]+)\}/g)].map((m) => m[1]).sort();

afterEach(() => clearTranslations());

it('ships a Spanish translation for every extracted message, preserving placeholders', () => {
  expect(Object.keys(spanish.translations).sort()).toEqual(
    Object.keys(english.translations).sort(),
  );
  for (const id of Object.keys(english.translations) as (keyof typeof english.translations)[]) {
    expect(spanish.translations[id].trim(), id).not.toBe('');
    expect(placeholders(spanish.translations[id]), id).toEqual(
      placeholders(english.translations[id]),
    );
  }
});

it('localizes dynamic validation and game errors with the shipped Spanish catalogue', () => {
  loadTranslations(spanish.translations);
  expect(passwordProblem('short')).toBe('Usa al menos 8 caracteres.');
  expect(gameErrorMessage('NotYourTurn')).toBe('No es tu turno.');
  expect(gameErrorMessage('SeatTakenOver')).toBe('Tu sitio se ha abierto en otra pestaña.');
});

it('reorders player names and year ranges in Spanish without translating catalogue values', async () => {
  loadTranslations(spanish.translations);
  const fixture = TestBed.createComponent(Timeline);
  fixture.componentRef.setInput('ownerName', 'Alex');
  fixture.componentRef.setInput('cards', [
    { title: 'Before', artist: 'You', releaseYear: 1985 },
    { title: 'After', artist: 'The Artist', releaseYear: 1992 },
  ]);
  await fixture.whenStable();
  const el = fixture.nativeElement as HTMLElement;
  expect(el.querySelector('h2')?.textContent).toBe('La línea del tiempo de Alex');
  const zones = [...el.querySelectorAll<HTMLButtonElement>('[data-testid="zone"]')];
  expect(zones[1].textContent).toContain('Entre 1985 y 1992');
  expect(zones[1].getAttribute('aria-label')).toBe('Colocar entre 1985 y 1992');
  expect(el.querySelector('.title')?.textContent).toBe('Before');
  expect(el.querySelector('.artist')?.textContent).toBe('You');
  fixture.componentRef.setInput('cards', [{ title: 'After', artist: 'You', releaseYear: 2003 }]);
  await fixture.whenStable();
  expect(el.querySelector('.title')?.textContent).toBe('After');
  expect(el.querySelector('.year')?.textContent).toBe('2003');
});
