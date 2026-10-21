import { HttpErrorResponse, HttpInterceptorFn, HttpRequest } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, from, of, switchMap, throwError } from 'rxjs';
import { API_BASE } from '../api/api-base';
import { AuthService } from './auth.service';

const AUTH_PATH = '/api/auth/';

/**
 * Attaches the bearer token to requests aimed at our API (never to third-party URLs). A user's token is
 * renewed first when it is about to expire, and a 401 is retried once with a renewed one.
 */
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const auth = inject(AuthService);
  const apiBase = inject(API_BASE);
  const isApiRequest = apiBase ? req.url.startsWith(`${apiBase}/`) : req.url.startsWith('/');
  // The auth endpoints are anonymous: their 401 means bad credentials, not a stale token, and the refresh
  // call waiting on a renewal would wait on itself.
  if (!isApiRequest || req.url.startsWith(`${apiBase}${AUTH_PATH}`)) return next(req);

  const send = (token: string | null) => next(withToken(req, token));
  const sendOrRetry = (token: string | null) =>
    send(token).pipe(
      catchError((error: unknown) => {
        if (!token || !(error instanceof HttpErrorResponse) || error.status !== 401) {
          return throwError(() => error);
        }
        // Another request may have renewed the token meanwhile; otherwise renew it now.
        const current = auth.currentToken();
        const renewed =
          current !== token ? Promise.resolve(current) : auth.refresh().catch(() => null);
        return from(renewed).pipe(
          switchMap((retryToken) => (retryToken ? send(retryToken) : throwError(() => error))),
        );
      }),
    );

  // Synchronous unless a renewal is due, so a request with a valid token goes out at once.
  const token$ = auth.isExpiring() ? from(auth.freshToken()) : of(auth.currentToken());
  return token$.pipe(switchMap(sendOrRetry));
};

function withToken<T>(req: HttpRequest<T>, token: string | null): HttpRequest<T> {
  return token ? req.clone({ setHeaders: { Authorization: `Bearer ${token}` } }) : req;
}
