import { TestBed } from '@angular/core/testing';
import { ToastService } from './toast.service';

describe('ToastService', () => {
  beforeEach(() => vi.useFakeTimers());
  afterEach(() => vi.useRealTimers());

  function setup() {
    const toasts = TestBed.inject(ToastService);
    const render = () => TestBed.tick();
    const find = (role: string) => document.querySelector<HTMLElement>(`[role="${role}"]`);
    return { toasts, render, find };
  }

  it('announces an error as an alert', () => {
    const { toasts, render, find } = setup();

    toasts.show('Not your turn', { kind: 'error' });
    render();

    expect(find('alert')!.textContent).toContain('Not your turn');
  });

  it('announces a notice politely as a status', () => {
    const { toasts, render, find } = setup();

    toasts.show('Reconnected');
    render();

    expect(find('status')!.textContent).toContain('Reconnected');
    expect(find('alert')).toBeNull();
  });

  it('goes away after its duration', async () => {
    const { toasts, render, find } = setup();
    toasts.show('Not your turn', { kind: 'error', durationMs: 5000 });
    render();

    await vi.advanceTimersByTimeAsync(5000);
    render();

    expect(find('alert')).toBeNull();
  });

  it('stays until dismissed when it has no duration', async () => {
    const { toasts, render, find } = setup();
    toasts.show('Connection lost', { kind: 'error', durationMs: null });
    render();

    await vi.advanceTimersByTimeAsync(60_000);
    render();
    expect(find('alert')).not.toBeNull();

    find('alert')!.querySelector('button')!.click();
    render();
    expect(find('alert')).toBeNull();
  });

  it('can be dismissed by the code that showed it', () => {
    const { toasts, render, find } = setup();
    const toast = toasts.show('Reconnecting…', { durationMs: null });
    render();

    toast.dismiss();
    render();

    expect(find('status')).toBeNull();
  });
});
