import { computed, inject, InjectionToken, Service, signal } from '@angular/core';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { API_BASE } from '../api/api-base';
import {
  GuestAuthResponse,
  LoginRequest,
  LoginResponse,
  LogoutRequest,
  RefreshRequest,
  RegisterRequest,
  REST,
  TokenPairResponse,
} from '../api/contract';

export const SESSION_STORAGE_KEY = 'cronotune.session';

/** How long before `exp` a user's access token is renewed, so it can't lapse in flight. */
const RENEW_MARGIN_MS = 30_000;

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

/** A guest's session dies with its token; a user's outlives it, since the refresh token can renew it. */
function isUsable(value: unknown): value is Session {
  if (typeof value !== 'object' || value === null) return false;
  const s = value as Partial<Session>;
  if (!s.token || !s.playerId || !s.displayName) return false;
  if (s.refreshToken) return true;
  const exp = tokenExpiry(s.token);
  return exp !== null && exp * 1000 > Date.now();
}

@Service()
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly apiBase = inject(API_BASE);
  private readonly storage = inject(SESSION_STORAGE);

  private readonly session = signal<Session | null>(this.restore());
  private refreshing: Promise<string | null> | null = null;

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
    if (refreshToken) await this.revoke(refreshToken);
  }

  /** A user's access token that has expired or is about to; a guest's never counts, it cannot be renewed. */
  isExpiring(): boolean {
    const session = this.session();
    if (!session?.refreshToken) return false;
    const exp = tokenExpiry(session.token);
    return exp === null || exp * 1000 - RENEW_MARGIN_MS <= Date.now();
  }

  /** The access token to send now, renewed first when `isExpiring()`; a failed renewal falls back to it. */
  async freshToken(): Promise<string | null> {
    if (!this.isExpiring()) return this.currentToken();
    return this.refresh().catch(() => this.currentToken());
  }

  /**
   * Trades the refresh token for a new pair and keeps it, resolving with the new access token. Concurrent
   * callers share one request: rotation revokes the presented token, so a second call with it would fail.
   * A rejected token (401) resolves with the pair another tab rotated into storage, else ends the session
   * and resolves null; any other failure rejects and keeps it.
   */
  refresh(): Promise<string | null> {
    this.refreshing ??= this.renew().finally(() => (this.refreshing = null));
    return this.refreshing;
  }

  /** Resolves once a usable session exists, creating a guest when there is none. */
  async ensureSession(): Promise<void> {
    if (!this.hasUsableSession()) await this.bootstrapGuest();
  }

  /** Checks expiry at the point of use: time passing alone does not invalidate a computed signal. */
  hasUsableSession(): boolean {
    const session = this.session();
    if (session && !isUsable(session)) this.clear();
    return this.hasSession();
  }

  clear(): void {
    this.session.set(null);
    this.safely(() => this.storage?.removeItem(SESSION_STORAGE_KEY));
  }

  private start(session: Session): void {
    this.session.set(session);
    this.persist(session);
  }

  /** Best effort, see `logout()`. */
  private async revoke(refreshToken: string): Promise<void> {
    const body: LogoutRequest = { refreshToken };
    try {
      await firstValueFrom(this.http.post(`${this.apiBase}${REST.logout}`, body));
    } catch {
      // the session is gone from this device either way
    }
  }

  /** `retried` once this renewal already adopted another tab's pair, so a second 401 ends the session. */
  private async renew(retried = false): Promise<string | null> {
    const session = this.session();
    if (!session?.refreshToken) return null;
    const body: RefreshRequest = { refreshToken: session.refreshToken };
    let pair: TokenPairResponse;
    try {
      pair = await firstValueFrom(
        this.http.post<TokenPairResponse>(`${this.apiBase}${REST.refresh}`, body),
      );
    } catch (error) {
      if (!(error instanceof HttpErrorResponse && error.status === 401)) throw error;
      if (this.session() !== session) return null;
      return this.recover(session, retried);
    }
    // A logout or another login while the request was out wins over the renewed pair, which is revoked.
    if (this.session() !== session) {
      void this.revoke(pair.refreshToken);
      return this.currentToken();
    }
    this.start({ ...session, token: pair.accessToken, refreshToken: pair.refreshToken });
    return pair.accessToken;
  }

  /**
   * After `rejected`'s refresh token was refused. Rotation revokes it, so another tab sharing the storage
   * that renewed first has left the same user's pair, with a different refresh token, there: adopt that, renewing once more only if
   * its access token is expiring too. Otherwise the session ends here, but storage is wiped only while it
   * still holds the rejected token, so another tab's session survives.
   */
  private async recover(rejected: Session, retried: boolean): Promise<string | null> {
    const stored = this.stored();
    const rotatedElsewhere =
      !retried &&
      !!stored?.refreshToken &&
      stored.refreshToken !== rejected.refreshToken &&
      stored.playerId === rejected.playerId;
    if (rotatedElsewhere) {
      this.session.set(stored);
      return this.isExpiring() ? this.renew(true) : stored.token;
    }
    if (stored?.refreshToken === rejected.refreshToken) this.clear();
    else this.session.set(null);
    return null;
  }

  /** The persisted session; an unreadable or unusable one is discarded. */
  private restore(): Session | null {
    const session = this.stored();
    if (!session) this.safely(() => this.storage?.removeItem(SESSION_STORAGE_KEY));
    return session;
  }

  /** The persisted session if it is usable, leaving storage as it is. */
  private stored(): Session | null {
    const raw = this.safely(() => this.storage?.getItem(SESSION_STORAGE_KEY));
    if (!raw) return null;
    try {
      const parsed: unknown = JSON.parse(raw);
      return isUsable(parsed) ? parsed : null;
    } catch {
      return null;
    }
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
