import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Landing } from './landing';

describe('Landing', () => {
  async function render() {
    TestBed.configureTestingModule({ imports: [Landing], providers: [provideRouter([])] });
    const fixture = TestBed.createComponent(Landing);
    await fixture.whenStable();
    return fixture.nativeElement as HTMLElement;
  }

  it('shows the headline and sends every game CTA to /play', async () => {
    const el = await render();
    expect(el.querySelector('h1')?.textContent).toContain('Guess the year');
    const ctas = ['Play now', 'Host a game', 'Join with a code'].map((label) =>
      [...el.querySelectorAll('main a')].find((a) => a.textContent?.trim() === label),
    );
    expect(ctas.map((a) => a?.getAttribute('href'))).toEqual(['/play', '/play', '/play']);
  });

  it('lists the three steps in order', async () => {
    const el = await render();
    const steps = [...el.querySelectorAll('.how h3')].map((h) => h.textContent?.trim());
    expect(steps).toEqual(['Listen', 'Place it', 'Collect 10']);
  });
});
