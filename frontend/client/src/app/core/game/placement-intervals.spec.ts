import { isLegalPlacement, placementIntervals } from './placement-intervals';

const cards = (...years: number[]) => years.map((releaseYear) => ({ releaseYear }));

describe('placementIntervals', () => {
  it('gives N+1 zones for N cards, one per gap, with open ends', () => {
    expect(placementIntervals(cards(1985, 1992, 2001))).toEqual([
      { lowerBoundYear: null, upperBoundYear: 1985 },
      { lowerBoundYear: 1985, upperBoundYear: 1992 },
      { lowerBoundYear: 1992, upperBoundYear: 2001 },
      { lowerBoundYear: 2001, upperBoundYear: null },
    ]);
  });

  it('gives two open zones for a single card', () => {
    expect(placementIntervals(cards(1990))).toEqual([
      { lowerBoundYear: null, upperBoundYear: 1990 },
      { lowerBoundYear: 1990, upperBoundYear: null },
    ]);
  });

  it('keeps a { 1990, 1990 } zone between two 1990 cards (ties)', () => {
    expect(placementIntervals(cards(1990, 1990))).toEqual([
      { lowerBoundYear: null, upperBoundYear: 1990 },
      { lowerBoundYear: 1990, upperBoundYear: 1990 },
      { lowerBoundYear: 1990, upperBoundYear: null },
    ]);
  });

  it('gives the single open zone for an empty timeline', () => {
    expect(placementIntervals([])).toEqual([{ lowerBoundYear: null, upperBoundYear: null }]);
  });

  it('does not depend on input order', () => {
    expect(placementIntervals(cards(2001, 1985))).toEqual(placementIntervals(cards(1985, 2001)));
  });
});

describe('isLegalPlacement', () => {
  it('accepts exactly the zones of the timeline', () => {
    const timeline = cards(1985, 1992);
    expect(isLegalPlacement(timeline, { lowerBoundYear: 1985, upperBoundYear: 1992 })).toBe(true);
    expect(isLegalPlacement(timeline, { lowerBoundYear: null, upperBoundYear: 1985 })).toBe(true);
    expect(isLegalPlacement(timeline, { lowerBoundYear: 1985, upperBoundYear: 1990 })).toBe(false);
    expect(isLegalPlacement(timeline, { lowerBoundYear: null, upperBoundYear: null })).toBe(false);
  });
});
