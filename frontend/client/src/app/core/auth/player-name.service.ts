import { inject, Service, signal } from '@angular/core';
import { SESSION_STORAGE } from './auth.service';

export const PLAYER_NAME_STORAGE_KEY = 'cronotune.player-name';

export function normalizePlayerName(value: string): string | null {
  const name = value.trim();
  return name.length >= 2 && name.length <= 32 && !/[\u0000-\u001f\u007f-\u009f]/.test(name)
    ? name
    : null;
}

/** A device preference, independent of the guest token and its expiry. */
@Service()
export class PlayerNameService {
  private readonly storage = inject(SESSION_STORAGE);
  private readonly name = signal<string | null>(this.restore());
  readonly preferred = this.name.asReadonly();

  remember(value: string): void {
    const name = normalizePlayerName(value);
    if (!name) return;
    this.name.set(name);
    try {
      this.storage?.setItem(PLAYER_NAME_STORAGE_KEY, name);
    } catch {
      // Keep the preference in memory when browser storage is unavailable.
    }
  }

  private restore(): string | null {
    try {
      const value = this.storage?.getItem(PLAYER_NAME_STORAGE_KEY);
      return value ? normalizePlayerName(value) : null;
    } catch {
      return null;
    }
  }
}
