import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { NotFound } from './not-found';

describe('NotFound', () => {
  async function render() {
    TestBed.configureTestingModule({ imports: [NotFound], providers: [provideRouter([])] });
    const fixture = TestBed.createComponent(NotFound);
    await fixture.whenStable();
    return fixture.nativeElement as HTMLElement;
  }

  it('says the page is not in the deck, under an "Error 404" label', async () => {
    const el = await render();
    expect(el.querySelector('main h1')?.textContent).toBe("This page isn't in the deck");
    expect(el.querySelector('main .eyebrow')?.textContent).toBe('Error 404');
    expect(el.querySelector('main p:not(.eyebrow)')?.textContent).toContain(
      "the room you're looking for has already ended",
    );
  });

  it('offers the way back home and the way to join a game', async () => {
    const el = await render();
    const links = [...el.querySelectorAll('main a')].map((a) => [
      a.textContent?.trim(),
      a.getAttribute('href'),
    ]);
    expect(links).toEqual([
      ['Back to home', '/'],
      ['Join a game', '/play'],
    ]);
  });

  it('draws the 404 as an unknown track card that screen readers skip', async () => {
    const el = await render();
    const card = el.querySelector<HTMLElement>('main .card');
    expect(card?.getAttribute('aria-hidden')).toBe('true');
    expect(card?.textContent).toContain('Unknown track');
    expect(card?.textContent).toContain('404');
    expect(card?.textContent).toContain('Artist unknown · Year unknown');
  });
});
