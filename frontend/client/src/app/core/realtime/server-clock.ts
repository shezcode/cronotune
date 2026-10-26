import { Service } from '@angular/core';

/**
 * The server's clock, as best this device can tell: the device's time plus the offset the latest `serverNowUtc`
 * showed. Countdowns read "now" here, so a device clock that is off shows the same seconds as one that is right.
 * The server stays authoritative about expiry; what is left over is one-way network delay.
 */
@Service()
export class ServerClock {
  private offsetMs = 0;

  /** Milliseconds since the epoch on the server's clock; the device's own until a sample arrives. */
  now(): number {
    return Date.now() + this.offsetMs;
  }

  /** The `serverNowUtc` of an event just received. */
  sync(serverNowUtc: string): void {
    const server = Date.parse(serverNowUtc);
    if (Number.isFinite(server)) this.offsetMs = server - Date.now();
  }
}
