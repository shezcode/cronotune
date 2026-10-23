import { inject, Provider, Service, signal } from '@angular/core';
import {
  createSignalrConnection,
  HUB_CONNECTION_FACTORY,
  HubConnectionFactory,
  HubConnectionLike,
} from '../../core/realtime/hub-connection';

export type TraceDirection = 'in' | 'out' | 'out failed';

export interface TraceEntry {
  readonly id: number;
  readonly at: Date;
  readonly direction: TraceDirection;
  readonly name: string;
  readonly payload: unknown;
}

const MAX_ENTRIES = 200;

/** Every hub event this tab received and every hub call it made, newest first. Dev mode only. */
@Service()
export class HubTrace {
  private nextId = 0;
  private readonly _entries = signal<readonly TraceEntry[]>([]);
  readonly entries = this._entries.asReadonly();

  record(direction: TraceDirection, name: string, payload: unknown): void {
    const entry: TraceEntry = { id: this.nextId++, at: new Date(), direction, name, payload };
    this._entries.update((entries) => [entry, ...entries].slice(0, MAX_ENTRIES));
  }

  clear(): void {
    this._entries.set([]);
  }
}

/** Wraps the real connection so `HubTrace` sees traffic without `SignalrService` knowing. */
export function provideHubTrace(): Provider {
  return {
    provide: HUB_CONNECTION_FACTORY,
    useFactory: (): HubConnectionFactory => {
      const trace = inject(HubTrace);
      return (options): HubConnectionLike => {
        const connection = createSignalrConnection(options);
        return {
          start: () => connection.start(),
          stop: () => connection.stop(),
          on: (event, handler) =>
            connection.on(event, (payload: never) => {
              trace.record('in', event, payload);
              handler(payload);
            }),
          invoke: async (method, ...args) => {
            trace.record('out', method, args[0]);
            try {
              return await connection.invoke(method, ...args);
            } catch (error) {
              trace.record('out failed', method, String(error));
              throw error;
            }
          },
          onreconnecting: (handler) =>
            connection.onreconnecting(() => {
              trace.record('in', '(reconnecting)', null);
              handler();
            }),
          onreconnected: (handler) =>
            connection.onreconnected(() => {
              trace.record('in', '(reconnected)', null);
              handler();
            }),
          onclose: (handler) =>
            connection.onclose(() => {
              trace.record('in', '(closed)', null);
              handler();
            }),
        };
      };
    },
  };
}
