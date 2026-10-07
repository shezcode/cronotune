import { InjectionToken } from '@angular/core';
import { environment } from '../../../environments/environment';

/** API origin, without a trailing slash. `''` means same origin (dev proxy). */
export const API_BASE = new InjectionToken<string>('API_BASE', {
  providedIn: 'root',
  factory: () => environment.apiBase,
});
