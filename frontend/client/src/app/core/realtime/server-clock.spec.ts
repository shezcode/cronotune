import { TestBed } from '@angular/core/testing';
import { ServerClock } from './server-clock';

describe('ServerClock', () => {
  beforeEach(() => vi.useFakeTimers({ now: new Date('2026-01-01T00:00:00Z') }));
  afterEach(() => vi.useRealTimers());

  const clock = () => TestBed.inject(ServerClock);

  it("is the device's time until the server says what time it is", () => {
    expect(clock().now()).toBe(Date.parse('2026-01-01T00:00:00Z'));
  });

  it("keeps the server's offset from the device clock as the device clock moves on", () => {
    clock().sync('2026-01-01T00:00:30Z');
    vi.advanceTimersByTime(5_000);
    expect(clock().now()).toBe(Date.parse('2026-01-01T00:00:35Z'));
  });

  it('follows the latest sample, behind the device as well as ahead of it', () => {
    clock().sync('2026-01-01T00:00:30Z');
    clock().sync('2025-12-31T23:59:00Z');
    expect(clock().now()).toBe(Date.parse('2025-12-31T23:59:00Z'));
  });

  it('ignores a sample it cannot read', () => {
    clock().sync('2026-01-01T00:00:30Z');
    clock().sync('not a time');
    expect(clock().now()).toBe(Date.parse('2026-01-01T00:00:30Z'));
  });
});
