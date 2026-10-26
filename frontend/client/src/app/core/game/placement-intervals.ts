import { YearInterval } from '../api/contract';

/**
 * The legal drop zones of a timeline. Mirrors `Timeline.PlacementIntervals()` in
 * backend/src/Cronotune.Domain/Entities/Timeline.cs exactly: N cards give N+1 zones, one per gap,
 * including a `{ 1990, 1990 }` zone between two 1990 cards. Any other zone set produces claims the
 * server rejects as illegal.
 */
export function placementIntervals(cards: readonly { releaseYear: number }[]): YearInterval[] {
  const years = cards.map((c) => c.releaseYear).sort((a, b) => a - b);
  return Array.from({ length: years.length + 1 }, (_, gap) => ({
    lowerBoundYear: gap === 0 ? null : years[gap - 1],
    upperBoundYear: gap === years.length ? null : years[gap],
  }));
}

export function isLegalPlacement(
  cards: readonly { releaseYear: number }[],
  claim: YearInterval,
): boolean {
  return placementIntervals(cards).some(
    (zone) =>
      zone.lowerBoundYear === claim.lowerBoundYear && zone.upperBoundYear === claim.upperBoundYear,
  );
}
