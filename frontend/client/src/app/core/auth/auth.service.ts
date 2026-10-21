import { computed, inject, InjectionToken, Service, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { API_BASE } from '../api/api-base';
import {
  GuestAuthResponse,
  LoginRequest,
  LoginResponse,
  LogoutRequest,
  RegisterRequest,
  REST,
} from '../api/contract';

export const SESSION_STORAGE_KEY = 'hitster.session';

export type KeyValueStorage = Pick<Storage, 'getItem' | 'setItem' | 'removeItem'>;

/** Where the session is persisted: `localStorage` where it exists, null where even touching it throws. */
export const SESSION_STORAGE = new InjectionToken<KeyValueStorage | null>('SESSION_STORAGE', {
  providedIn: 'root',
  factory: () => {
    try {
      return globalThis.localStorage ?? null;
    } catch {
      return null;
    }
  },
});

/**
 * Session as persisted, for a guest or a registered user: `playerId` is the identity id (the token's `sub`).
 * Only a user has a `refreshToken`.
 */
type Session = GuestAuthResponse & { refreshToken?: string };

/** Reads the `exp` claim (seconds since epoch) of a JWT, or null if it isn't a readable JWT. */
function tokenExpiry(token: string): number | null {
  try {
    const payload = token.split('.')[1];
    const claims = JSON.parse(atob(payload.replace(/-/g, '+').replace(/_/g, '/')));
    return typeof claims.exp === 'number' ? claims.exp : null;
  } catch {
    return null;
  }
}

function isUsable(value: unknown): value is Session {
  if (typeof value !== 'object' || value === null) return false;
  const s = value as Partial<Session>;
  if (!s.token || !s.playerId || !s.displayName) return false;
  const exp = tokenExpiry(s.token);
  return exp !== null && exp * 1000 > Date.now();
}

@Service()
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly apiBase = inject(API_BASE);
  private readonly storage = inject(SESSION_STORAGE);

  private readonly session = signal<Session | null>(this.restore());

  readonly currentToken = computed(() => this.session()?.token ?? null);
  readonly currentPlayerId = computed(() => this.session()?.playerId ?? null);
  readonly displayName = computed(() => this.session()?.displayName ?? null);
  readonly hasSession = computed(() => this.session() !== null);
  /** A logged-in user, as opposed to a guest or no session at all. */
  readonly isRegistered = computed(() => !!this.session()?.refreshToken);

  async bootstrapGuest(): Promise<void> {
    const session = await firstValueFrom(
      this.http.post<GuestAuthResponse>(`${this.apiBase}${REST.guest}`, {}),
    );
    this.start(session);
  }

  /** Replaces the current session with the user's; rejects with the HttpErrorResponse (401 on bad credentials). */
  async login(email: string, password: string): Promise<void> {
    const body: LoginRequest = { email, password };
    const { accessToken, refreshToken, user } = await firstValueFrom(
      this.http.post<LoginResponse>(`${this.apiBase}${REST.login}`, body),
    );
    const session: Session = {
      token: accessToken,
      playerId: user.id,
      displayName: user.displayName,
      refreshToken,
    };
    this.start(session);
  }

  /** Creates the account (409 when the email is taken, 400 for Identity's rules); it does not log in. */
  async register(email: string, password: string, displayName: string): Promise<void> {
    const body: RegisterRequest = { email, password, displayName };
    await firstValueFrom(this.http.post(`${this.apiBase}${REST.register}`, body));
  }

  /**
   * Forgets the session at once, then asks the server to revoke the refresh token. A failed revoke is
   * ignored: the session is gone from this device either way.
   */
  async logout(): Promise<void> {
    const refreshToken = this.session()?.refreshToken;
    this.clear();
    if (!refreshToken) return;
    const body: LogoutRequest = { refreshToken };
    try {
      await firstValueFrom(this.http.post(`${this.apiBase}${REST.logout}`, body));
    } catch {
      // best effort, see above
    }
  }

  /** Resolves once a usable session exists, creating a guest when there is none. */
  async ensureSession(): Promise<void> {
    if (!this.hasSession()) await this.bootstrapGuest();
  }

  clear(): void {
    this.session.set(null);
    this.safely(() => this.storage?.removeItem(SESSION_STORAGE_KEY));
  }

  private start(session: Session): void {
    this.session.set(session);
    this.persist(session);
  }

  private restore(): Session | null {
    const raw = this.safely(() => this.storage?.getItem(SESSION_STORAGE_KEY));
    if (!raw) return null;
    try {
      const parsed: unknown = JSON.parse(raw);
      if (isUsable(parsed)) return parsed;
    } catch {
      // fall through: unreadable session is discarded
    }
    this.safely(() => this.storage?.removeItem(SESSION_STORAGE_KEY));
    return null;
  }

  private persist(session: Session): void {
    this.safely(() => this.storage?.setItem(SESSION_STORAGE_KEY, JSON.stringify(session)));
  }

  /** localStorage can throw (private browsing, storage disabled); the session then lives in memory only. */
  private safely<T>(action: () => T): T | undefined {
    try {
      return action();
    } catch {
      return undefined;
    }
  }
}
