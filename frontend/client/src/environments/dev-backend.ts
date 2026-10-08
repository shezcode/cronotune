import { Provider } from '@angular/core';
import { HttpInterceptorFn } from '@angular/common/http';

/**
 * Hook for the dev-only fake backend. Empty here; the `fake` build configuration swaps this file for
 * `dev-backend.fake.ts`, so nothing from `src/app/dev/` reaches a production bundle.
 */
export const devInterceptors: HttpInterceptorFn[] = [];
export const devProviders: Provider[] = [];
