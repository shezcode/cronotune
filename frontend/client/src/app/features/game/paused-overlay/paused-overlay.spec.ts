import { TestBed } from '@angular/core/testing';
import { ServerClock } from '../../../core/realtime/server-clock';
import { PausedOverlay } from './paused-overlay';

describe('PausedOverlay', () => {
  beforeEach(() => vi.useFakeTimers({ now: new Date('2026-01-01T12:00:00Z') }));
  afterEach(() => vi.useRealTimers());

  function setup(pausedAtUtc: string) {
    const fixture = TestBed.createComponent(PausedOverlay);
    fixture.componentRef.setInput('pausedAtUtc', pausedAtUtc);
    fixture.detectChanges();
    const elapsed = () =>
      (fixture.nativeElement as HTMLElement)
        .querySelector('[data-testid="paused-elapsed"]')!
        .textContent!.trim();
    const tick = async (ms: number) => {
      await vi.advanceTimersByTimeAsync(ms);
      fixture.detectChanges();
    };
    return { elapsed, tick };
  }

  it('shows how long the game has been paused, in minutes and seconds', async () => {
    const { elapsed, tick } = setup('2026-01-01T11:55:48Z');
    expect(elapsed()).toBe('Paused · 4:12');

    await tick(3_000);

    expect(elapsed()).toBe('Paused · 4:15');
  });

  it("times the pause on the server's clock when the device's is behind it", () => {
    TestBed.inject(ServerClock).sync('2026-01-01T12:05:00Z');
    const { elapsed } = setup('2026-01-01T12:04:30Z');
    expect(elapsed()).toBe('Paused · 0:30');
  });

  it("times the pause on the server's clock when the device's is ahead of it", async () => {
    TestBed.inject(ServerClock).sync('2026-01-01T11:50:00Z');
    const { elapsed, tick } = setup('2026-01-01T11:49:50Z');
    expect(elapsed()).toBe('Paused · 0:10');

    await tick(5_000);

    expect(elapsed()).toBe('Paused · 0:15');
  });
});
