import { HubConnectionLike } from './hub-connection';

/** Scriptable in-memory connection for tests: push server events in, inspect client calls out. */
export class FakeHubConnection implements HubConnectionLike {
  readonly invocations: { method: string; args: unknown[] }[] = [];
  started = false;
  stopped = false;
  startError: Error | null = null;

  private readonly handlers = new Map<string, ((payload: never) => void)[]>();
  private reconnecting: (() => void)[] = [];
  private reconnected: (() => void)[] = [];
  private closed: (() => void)[] = [];

  async start(): Promise<void> {
    if (this.startError) throw this.startError;
    this.started = true;
  }
  async stop(): Promise<void> {
    this.stopped = true;
    this.closed.forEach((h) => h());
  }
  on(event: string, handler: (payload: never) => void): void {
    this.handlers.set(event, [...(this.handlers.get(event) ?? []), handler]);
  }
  async invoke(method: string, ...args: unknown[]): Promise<unknown> {
    this.invocations.push({ method, args });
    return undefined;
  }
  onreconnecting(handler: () => void): void {
    this.reconnecting.push(handler);
  }
  onreconnected(handler: () => void): void {
    this.reconnected.push(handler);
  }
  onclose(handler: () => void): void {
    this.closed.push(handler);
  }

  /** Simulate the server sending an event. */
  emit(event: string, payload: unknown): void {
    (this.handlers.get(event) ?? []).forEach((h) => (h as (p: unknown) => void)(payload));
  }
  simulateReconnecting(): void {
    this.reconnecting.forEach((h) => h());
  }
  simulateReconnected(): void {
    this.reconnected.forEach((h) => h());
  }
  simulateClosed(): void {
    this.closed.forEach((h) => h());
  }
}
