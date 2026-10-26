import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ServerClock } from '../../../core/realtime/server-clock';
import { Countdown } from './countdown';

@Component({ imports: [Countdown], template: `<app-countdown [deadlineUtc]="deadline()" />` })
class Host {
  deadline = signal<string | null>(null);
}

describe('Countdown', () => {
  beforeEach(() => vi.useFakeTimers({ now: new Date('2026-01-01T00:00:00Z') }));
  afterEach(() => vi.useRealTimers());

  /** `serverNowUtc`: what the server said the time was, for a device clock that is off. */
  async function setup(deadline: string | null, serverNowUtc?: string) {
    TestBed.configureTestingModule({ imports: [Host] });
    if (serverNowUtc) TestBed.inject(ServerClock).sync(serverNowUtc);
    const fixture = TestBed.createComponent(Host);
    fixture.componentInstance.deadline.set(deadline);
    fixture.detectChanges();
    const text = () => (fixture.nativeElement as HTMLElement).textContent!.trim();
    return { fixture, host: fixture.componentInstance, text };
  }

  it('shows the whole seconds left until the absolute UTC deadline', async () => {
    const { text } = await setup('2026-01-01T00:00:45Z');
    expect(text()).toBe('45');
  });

  it('ticks down with the clock', async () => {
    const { fixture, text } = await setup('2026-01-01T00:00:45Z');

    await vi.advanceTimersByTimeAsync(10_000);
    fixture.detectChanges();

    expect(text()).toBe('35');
  });

  it('stops at 0 after the deadline', async () => {
    const { fixture, text } = await setup('2026-01-01T00:00:05Z');
    await vi.advanceTimersByTimeAsync(9_000);
    fixture.detectChanges();
    expect(text()).toBe('0');
  });

  it('follows a new deadline', async () => {
    const { fixture, host, text } = await setup('2026-01-01T00:00:45Z');
    host.deadline.set('2026-01-01T00:01:00Z');
    fixture.detectChanges();
    expect(text()).toBe('60');
  });

  it('renders nothing without a deadline', async () => {
    const { text } = await setup(null);
    expect(text()).toBe('');
  });

  it('stops its timer on destroy', async () => {
    const { fixture } = await setup('2026-01-01T00:00:45Z');
    fixture.destroy();
    expect(vi.getTimerCount()).toBe(0);
  });

  it("counts on the server's clock when the device's is ahead of it", async () => {
    const { fixture, text } = await setup('2025-12-31T23:59:45Z', '2025-12-31T23:59:00Z');
    expect(text()).toBe('45');

    await vi.advanceTimersByTimeAsync(10_000);
    fixture.detectChanges();

    expect(text()).toBe('35');
  });

  it("counts on the server's clock when the device's is behind it", async () => {
    const { text } = await setup('2026-01-01T00:00:45Z', '2026-01-01T00:00:30Z');
    expect(text()).toBe('15');
  });
});

@Component({
  imports: [Countdown],
  template: `<app-countdown [deadlineUtc]="deadline()" [durationSeconds]="duration()" />`,
})
class BarHost {
  deadline = signal<string | null>(null);
  duration = signal<number | undefined>(undefined);
}

describe('Countdown bar', () => {
  beforeEach(() => vi.useFakeTimers({ now: new Date('2026-01-01T00:00:00Z') }));
  afterEach(() => vi.useRealTimers());

  function setup(deadline: string, duration?: number) {
    const fixture = TestBed.createComponent(BarHost);
    fixture.componentInstance.deadline.set(deadline);
    fixture.componentInstance.duration.set(duration);
    fixture.detectChanges();
    const bar = () => (fixture.nativeElement as HTMLElement).querySelector<HTMLElement>('[data-testid="countdown-fill"]')!;
    const tick = async (ms: number) => {
      await vi.advanceTimersByTimeAsync(ms);
      fixture.detectChanges();
    };
    return { fixture, bar, tick };
  }

  it('drains with the time left out of the round duration', async () => {
    const { bar, tick } = setup('2026-01-01T00:00:30Z', 40);
    expect(bar().style.width).toBe('75%');

    await tick(10_000);

    expect(bar().style.width).toBe('50%');
  });

  it('refills when the deadline restarts at the full duration (a skip)', async () => {
    const { fixture, bar, tick } = setup('2026-01-01T00:00:45Z', 45);
    await tick(30_000);
    expect(bar().style.width).toBe(`${(15 / 45) * 100}%`);

    fixture.componentInstance.deadline.set('2026-01-01T00:01:15Z');
    fixture.detectChanges();

    expect(bar().style.width).toBe('100%');
    expect(bar().dataset['level']).toBe('calm');
  });

  it('starts full when no duration is given', () => {
    const { bar } = setup('2026-01-01T00:00:30Z');
    expect(bar().style.width).toBe('100%');
  });

  it('turns to a warning under 10 seconds and to danger in the last 5', async () => {
    const { bar, tick } = setup('2026-01-01T00:00:10Z', 30);
    expect(bar().dataset['level']).toBe('calm');

    await tick(1_000);
    expect(bar().dataset['level']).toBe('warn');

    await tick(4_000);
    expect(bar().dataset['level']).toBe('danger');
  });

  it("drains on the server's clock when the device's is ahead of it", async () => {
    TestBed.inject(ServerClock).sync('2025-12-31T23:59:00Z');
    const { bar, tick } = setup('2025-12-31T23:59:30Z', 40);
    expect(bar().style.width).toBe('75%');
    expect(bar().dataset['level']).toBe('calm');

    await tick(25_000);

    expect(bar().dataset['level']).toBe('danger');
  });

  describe("on a device clock 30 seconds behind the server's", () => {
    beforeEach(() => TestBed.inject(ServerClock).sync('2026-01-01T00:00:30Z'));

    it('drains with the time the server says is left', async () => {
      const { bar, tick } = setup('2026-01-01T00:01:00Z', 40);
      expect(bar().style.width).toBe('75%');

      await tick(10_000);

      expect(bar().style.width).toBe('50%');
    });

    it('starts full with no duration, measured on the same clock as the seconds', async () => {
      const { bar, tick } = setup('2026-01-01T00:00:50Z');
      expect(bar().style.width).toBe('100%');

      await tick(10_000);

      expect(bar().style.width).toBe('50%');
    });

    it('warns and turns to danger on the seconds the server says are left', async () => {
      const { bar, tick } = setup('2026-01-01T00:00:40Z', 30);
      expect(bar().dataset['level']).toBe('calm');

      await tick(1_000);
      expect(bar().dataset['level']).toBe('warn');

      await tick(4_000);
      expect(bar().dataset['level']).toBe('danger');
    });
  });
});
