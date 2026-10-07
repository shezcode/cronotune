import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Countdown } from './countdown';

@Component({ imports: [Countdown], template: `<app-countdown [deadlineUtc]="deadline()" />` })
class Host {
  deadline = signal<string | null>(null);
}

describe('Countdown', () => {
  beforeEach(() => vi.useFakeTimers({ now: new Date('2026-01-01T00:00:00Z') }));
  afterEach(() => vi.useRealTimers());

  async function setup(deadline: string | null) {
    TestBed.configureTestingModule({ imports: [Host] });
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
});
