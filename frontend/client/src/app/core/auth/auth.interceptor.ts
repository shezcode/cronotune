import { HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { API_BASE } from '../api/api-base';
import { AuthService } from './auth.service';

/** Attaches the bearer token to requests aimed at our API (never to third-party URLs). */
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const token = inject(AuthService).currentToken();
  const apiBase = inject(API_BASE);
  const isApiRequest = apiBase ? req.url.startsWith(`${apiBase}/`) : req.url.startsWith('/');

  if (!token || !isApiRequest) return next(req);
  return next(req.clone({ setHeaders: { Authorization: `Bearer ${token}` } }));
};
