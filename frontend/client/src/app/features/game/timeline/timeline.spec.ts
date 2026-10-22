import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { CdkDropList } from '@angular/cdk/drag-drop';
import { Timeline } from './timeline';
import { Card, YearInterval } from '../../../core/api/contract';

const card = (releaseYear: number): Card => ({ title: `T${releaseYear}`, artist: 'A', releaseYear });

@Component({
  imports: [Timeline],
  template: `<app-timeline [cards]="cards()" [disabled]="disabled()" (placed)="placements.push($event)" />`,
})
class Host {
  cards = signal<Card[]>([card(1985), card(1992), card(2001)]);
  disabled = signal(false);
  placements: YearInterval[] = [];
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
    expect(confirm()!.disabled).toBe(true);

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
