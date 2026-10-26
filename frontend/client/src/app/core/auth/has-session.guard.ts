import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from './auth.service';

/** Lobby and game routes need a guest/user token; without one, go home to get one. */
export const hasSession: CanActivateFn = () =>
  inject(AuthService).hasUsableSession() || inject(Router).createUrlTree(['/']);
