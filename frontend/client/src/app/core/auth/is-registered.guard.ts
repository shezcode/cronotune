import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from './auth.service';

/** Account-only routes (profile); a guest is sent to log in. */
export const isRegistered: CanActivateFn = () =>
  inject(AuthService).isRegistered() || inject(Router).createUrlTree(['/login']);
