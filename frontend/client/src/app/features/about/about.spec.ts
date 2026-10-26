import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { About } from './about';

describe('About', () => {
  async function render() {
    TestBed.configureTestingModule({ imports: [About], providers: [provideRouter([])] });
    const fixture = TestBed.createComponent(About);
    await fixture.whenStable();
    return fixture.nativeElement as HTMLElement;
  }

  it('wraps a main with a single h1 in the site header and footer', async () => {
    const el = await render();
    expect(el.querySelector('app-site-header')).not.toBeNull();
    expect(el.querySelector('app-site-footer')).not.toBeNull();
    expect(el.querySelectorAll('main h1')).toHaveLength(1);
    expect(el.querySelector('main h1')?.textContent).toBe('About Cronotune');
  });

  it('warns that the project is a work in progress with bugs to expect', async () => {
    const el = await render();
    const wip = el.querySelector('main .wip')!;
    expect(wip.querySelector('h2')?.textContent).toBe('Work in progress');
    expect(wip.textContent).toContain('Expect bugs');
  });

  it('lists the three decks that ship', async () => {
    const el = await render();
    const decks = [...el.querySelectorAll('main .decks li')].map((li) => li.textContent?.trim());
    expect(decks).toEqual(['Cronotune Español', 'Cronotune US', 'Cronotune Platinum']);
  });

  it('explains how years are verified', async () => {
    const el = await render();
    const section = el.querySelector('main section[aria-labelledby="years-heading"]')!;
    expect(section.textContent).toContain('MusicBrainz, Wikidata, Spotify and Deezer');
    expect(section.textContent).toContain(
      'agree within a year, one of them is MusicBrainz or Wikidata',
    );
  });

  it('says it is independent and not affiliated', async () => {
    const el = await render();
    expect(el.querySelector('main')?.textContent).toContain('independent project');
    expect(el.querySelector('main')?.textContent).toContain('not affiliated');
  });

  it('links to /play', async () => {
    const el = await render();
    expect(el.querySelector('main a[href="/play"]')?.textContent?.trim()).toBe('Play now');
  });
});
