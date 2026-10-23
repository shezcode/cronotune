import { InjectionToken } from '@angular/core';
import { HubConnectionBuilder } from '@microsoft/signalr';

export type HubConnectionStatus = 'disconnected' | 'connecting' | 'connected' | 'reconnecting';

/**
 * The slice of `@microsoft/signalr`'s HubConnection the app uses. `SignalrService` talks to this
 * interface only, so tests and the dev fake backend can plug their own connection in through
 * `HUB_CONNECTION_FACTORY`.
 */
export interface HubConnectionLike {
  start(): Promise<void>;
  stop(): Promise<void>;
  on(event: string, handler: (payload: never) => void): void;
  invoke(method: string, ...args: unknown[]): Promise<unknown>;
  onreconnecting(handler: () => void): void;
  onreconnected(handler: () => void): void;
  onclose(handler: () => void): void;
}

export interface HubConnectionOptions {
  url: string;
  accessTokenFactory: () => string | Promise<string>;
}

export type HubConnectionFactory = (options: HubConnectionOptions) => HubConnectionLike;

/** Roughly the 2-minute reconnect grace window of spec §7.6: 0 s, 2 s, 5 s, then every 10 s. */
const RECONNECT_DELAYS_MS = [0, 2000, 5000, ...Array<number>(11).fill(10_000)];

/** The real SignalR connection. Exported so the dev-mode hub trace can wrap it. */
export const createSignalrConnection: HubConnectionFactory = (options) =>
  new HubConnectionBuilder()
    .withUrl(options.url, { accessTokenFactory: options.accessTokenFactory })
    .withAutomaticReconnect(RECONNECT_DELAYS_MS)
    .build() as HubConnectionLike;

export const HUB_CONNECTION_FACTORY = new InjectionToken<HubConnectionFactory>(
  'HUB_CONNECTION_FACTORY',
  {
    providedIn: 'root',
    factory: () => createSignalrConnection,
  },
);
