import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { CdkDropList } from '@angular/cdk/drag-drop';
import { Timeline } from './timeline';
import { Card, YearInterval } from '../../../core/api/contract';

const card = (releaseYear: number): Card => ({ title: `T${releaseYear}`, artist: 'A', releaseYear });

@Component({
  imports: [Timeline],
  template: `<app-timeline [cards]="cards()" [disabled]="disabled()" [showPlacement]="showPlacement()" [ownerName]="ownerName()" (placed)="placements.push($event)" (picked)="picks.push($event)" />`,
})
class Host {
  cards = signal<Card[]>([card(1985), card(1992), card(2001)]);
  disabled = signal(false);
  showPlacement = signal(true);
  ownerName = signal<string | null>(null);
  placements: YearInterval[] = [];
  picks: YearInterval[] = [];
}

async function setup() {
  TestBed.configureTestingModule({ imports: [Host] });
  const fixture = TestBed.createComponent(Host);
  await fixture.whenStable();
  const el = fixture.nativeElement as HTMLElement;
  const zones = () => [...el.querySelectorAll<HTMLElement>('[data-testid="zone"]')];
  const bounds = () =>
    zones().map((z) => ({
      lowerBoundYear: z.dataset['lower'] === '' ? null : Number(z.dataset['lower']),
      upperBoundYear: z.dataset['upper'] === '' ? null : Number(z.dataset['upper']),
    }));
  const confirm = () => el.querySelector<HTMLButtonElement>('[data-testid="confirm"]');
  return { fixture, host: fixture.componentInstance, el, zones, bounds, confirm };
}

describe('Timeline', () => {
  it('reports every pick before it is confirmed, and none while disabled', async () => {
    const { host, fixture, zones } = await setup();
    zones()[1].click();
    zones()[3].click();
    await fixture.whenStable();
    expect(host.picks).toEqual([
      { lowerBoundYear: 1985, upperBoundYear: 1992 },
      { lowerBoundYear: 2001, upperBoundYear: null },
    ]);
    expect(host.placements).toEqual([]);

    host.disabled.set(true);
    await fixture.whenStable();
    zones()[0].click();
    expect(host.picks).toHaveLength(2);
  });

  it('renders one drop zone per gap with the exact SubmitPlacement bounds', async () => {
    const { bounds } = await setup();
    expect(bounds()).toEqual([
      { lowerBoundYear: null, upperBoundYear: 1985 },
      { lowerBoundYear: 1985, upperBoundYear: 1992 },
      { lowerBoundYear: 1992, upperBoundYear: 2001 },
      { lowerBoundYear: 2001, upperBoundYear: null },
    ]);
  });

  it('renders a { 1990, 1990 } zone between two 1990 cards', async () => {
    const { host, fixture, bounds } = await setup();
    host.cards.set([card(1990), card(1990)]);
    await fixture.whenStable();
    expect(bounds()).toEqual([
      { lowerBoundYear: null, upperBoundYear: 1990 },
      { lowerBoundYear: 1990, upperBoundYear: 1990 },
      { lowerBoundYear: 1990, upperBoundYear: null },
    ]);
  });

  it('shows the owned cards with their years', async () => {
    const { el } = await setup();
    const years = [...el.querySelectorAll('[data-testid="card"]')].map((c) => c.textContent);
    expect(years).toHaveLength(3);
    expect(years[0]).toContain('1985');
    expect(years[2]).toContain('2001');
  });

  it('heads the timeline with its card count', async () => {
    const { fixture, host, el } = await setup();
    expect(el.querySelector('h2')!.textContent!.trim()).toBe('Your timeline');
    expect(el.querySelector('[data-testid="count"]')!.textContent!.trim()).toBe('3 cards');
    host.cards.set([card(1990)]);
    await fixture.whenStable();
    expect(el.querySelector('[data-testid="count"]')!.textContent!.trim()).toBe('1 card');
  });

  it("names another player's timeline in its heading and label", async () => {
    const { fixture, host, el } = await setup();
    expect(el.querySelector('ol')!.getAttribute('aria-label')).toBe('Your timeline');
    host.ownerName.set('Alex');
    await fixture.whenStable();
    expect(el.querySelector('h2')!.textContent!.trim()).toBe("Alex's timeline");
    expect(el.querySelector('ol')!.getAttribute('aria-label')).toBe("Alex's timeline");
    expect(el.querySelector('[data-testid="confirm"]')!.textContent!.trim()).toBe("Pick a spot on Alex's timeline");
  });

  it('shows each card as a row with its year, title and artist', async () => {
    const { fixture, host, el } = await setup();
    host.cards.set([{ title: 'Respect', artist: 'Aretha Franklin', releaseYear: 1967 }]);
    await fixture.whenStable();
    const row = el.querySelector('[data-testid="card"]')!;
    expect(row.querySelector('.year')!.textContent!.trim()).toBe('1967');
    expect(row.querySelector('.title')!.textContent!.trim()).toBe('Respect');
    expect(row.querySelector('.artist')!.textContent!.trim()).toBe('Aretha Franklin');
  });

  it('labels each gap with a visible range that its accessible name contains', async () => {
    const { zones } = await setup();
    expect(zones().map((z) => z.textContent!.replace(/\s+/g, ' ').trim())).toEqual([
      'Before 1985',
      'Between 1985 and 1992',
      'Between 1992 and 2001',
      'After 2001',
    ]);
    expect(zones().map((z) => z.getAttribute('aria-label'))).toEqual([
      'Place before 1985',
      'Place between 1985 and 1992',
      'Place between 1992 and 2001',
      'Place after 2001',
    ]);
  });

  it('labels the gap between two cards of the same year with that year', async () => {
    const { fixture, host, zones } = await setup();
    host.cards.set([card(1990), card(1990)]);
    await fixture.whenStable();
    expect(zones()[1].textContent!.trim()).toBe('In 1990');
    expect(zones()[1].getAttribute('aria-label')).toBe('Place in 1990');
  });

  it('dropping the mystery card on a zone emits that zone\'s bounds', async () => {
    const { fixture, host } = await setup();
    const lists = fixture.debugElement.queryAll(By.directive(CdkDropList)).map((d) => d.injector.get(CdkDropList));
    const source = lists.find((l) => l.data === 'source')!;
    const zone = lists.filter((l) => l.data !== 'source')[2];
    const reset = vi.fn();

    zone.dropped.emit({ previousContainer: source, container: zone, item: { reset } } as never);

    expect(host.placements).toEqual([{ lowerBoundYear: 1992, upperBoundYear: 2001 }]);
    expect(reset).toHaveBeenCalled();
  });

  it('tap-to-select then confirm emits the same payload shape', async () => {
    const { fixture, host, zones, confirm } = await setup();
    expect(confirm()!.disabled).toBe(true);

    zones()[3].click();
    await fixture.whenStable();
    expect(zones()[3].getAttribute('aria-pressed')).toBe('true');
    expect(confirm()!.disabled).toBe(false);

    confirm()!.click();
    await fixture.whenStable();

    expect(host.placements).toEqual([{ lowerBoundYear: 2001, upperBoundYear: null }]);
  });

  it('asks for a spot until one is picked, then offers to place the card there', async () => {
    const { fixture, zones, confirm } = await setup();
    expect(confirm()!.textContent!.trim()).toBe('Pick a spot on your timeline');
    zones()[0].click();
    await fixture.whenStable();
    expect(confirm()!.textContent!.trim()).toBe('Place card here');
  });

  it('keeps a picked spot\'s confirm button, disabled, while the placement is in flight', async () => {
    const { fixture, host, zones, confirm } = await setup();
    zones()[2].click();
    await fixture.whenStable();
    confirm()!.click();
    // The board disables the timeline as soon as it sends the placement.
    host.disabled.set(true);
    await fixture.whenStable();
    expect(confirm()!.disabled).toBe(true);
    expect(confirm()!.textContent!.trim()).toBe('Place card here');
    expect(zones()[2].getAttribute('aria-pressed')).toBe('true');
  });

  it('forgets the picked spot once the round resolves', async () => {
    const { fixture, host, zones, confirm } = await setup();
    zones()[2].click();
    await fixture.whenStable();
    confirm()!.click();
    host.showPlacement.set(false);
    await fixture.whenStable();
    host.showPlacement.set(true);
    await fixture.whenStable();
    expect(zones().some((z) => z.getAttribute('aria-pressed') === 'true')).toBe(false);
    expect(confirm()!.disabled).toBe(true);
  });

  it('marks the selected gap as your guess', async () => {
    const { fixture, zones } = await setup();
    zones()[1].click();
    await fixture.whenStable();
    const text = zones().map((z) => z.textContent!.replace(/\s+/g, ' ').trim());
    expect(text[1]).toContain('Your guess Between 1985 and 1992');
    expect(text.filter((t) => t.includes('Your guess'))).toHaveLength(1);
    // The accessible name still contains everything visible (WCAG 2.5.3).
    expect(zones()[1].getAttribute('aria-label')).toBe('Your guess, between 1985 and 1992');
  });

  it('shows a resolved round\'s cards without placement gaps or a confirm button', async () => {
    const { fixture, host, el, zones, confirm } = await setup();
    host.showPlacement.set(false);
    await fixture.whenStable();
    expect(zones()).toHaveLength(0);
    expect(confirm()).toBeNull();
    expect(el.querySelectorAll('[data-testid="card"]')).toHaveLength(3);
  });

  it('tapping another zone moves the selection', async () => {
    const { fixture, host, zones, confirm } = await setup();
    zones()[0].click();
    zones()[1].click();
    await fixture.whenStable();
    confirm()!.click();
    expect(host.placements).toEqual([{ lowerBoundYear: 1985, upperBoundYear: 1992 }]);
  });

  it('emits nothing while disabled, by drop or by tap', async () => {
    const { fixture, host, zones, confirm } = await setup();
    host.disabled.set(true);
    await fixture.whenStable();

    zones()[0].click();
    await fixture.whenStable();
    expect(zones()[0].getAttribute('aria-pressed')).toBe('false');
    expect(confirm()).toBeNull();

    const lists = fixture.debugElement.queryAll(By.directive(CdkDropList)).map((d) => d.injector.get(CdkDropList));
    const source = lists.find((l) => l.data === 'source')!;
    const zone = lists.filter((l) => l.data !== 'source')[0];
    zone.dropped.emit({ previousContainer: source, container: zone, item: { reset: vi.fn() } } as never);

    expect(host.placements).toEqual([]);
  });

  it('keeps showing every card once when one is placed before them under page translation (#49)', async () => {
    const { fixture, host, el } = await setup();
    host.cards.set([card(1990)]);
    await fixture.whenStable();
    // Google Translate swaps each text node for a translated copy wrapped in <font>, detaching the
    // node Angular holds; any later in-place text update then lands off screen.
    for (const c of el.querySelectorAll('[data-testid="card"]')) {
      const walker = document.createTreeWalker(c, NodeFilter.SHOW_TEXT);
      const texts: Text[] = [];
      while (walker.nextNode()) texts.push(walker.currentNode as Text);
      for (const text of texts) {
        const font = document.createElement('font');
        font.textContent = text.data;
        text.replaceWith(font);
      }
    }

    host.cards.set([card(1980), card(1990)]);
    await fixture.whenStable();

    const shown = [...el.querySelectorAll('[data-testid="card"] strong')].map((s) => s.textContent);
    expect(shown).toEqual(['1980', '1990']);
  });

  it('shows a card held twice twice', async () => {
    const { fixture, host, el } = await setup();
    host.cards.set([card(1990), card(1990)]);
    await fixture.whenStable();
    expect(el.querySelectorAll('[data-testid="card"]')).toHaveLength(2);
  });

  it('opts the cards out of page translation', async () => {
    const { el } = await setup();
    for (const c of el.querySelectorAll('[data-testid="card"]')) {
      expect(c.closest('[translate="no"]')).not.toBeNull();
    }
  });

  it('clears the selection when the timeline changes', async () => {
    const { fixture, host, zones, confirm } = await setup();
    zones()[1].click();
    await fixture.whenStable();

    host.cards.set([card(1985), card(1990), card(1992), card(2001)]);
    await fixture.whenStable();

    expect(confirm()!.disabled).toBe(true);
  });
});
