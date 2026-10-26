import { HttpErrorResponse } from '@angular/common/http';
import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { RoomsApi } from './rooms.api';

/**
 * The room pages (lobby, game, results) need a room to show: a code the server has no room for goes to the
 * not-found page. Only a 404 says so. Any other failure lets the page load, which reports it itself, so a
 * server that is down or rate limiting is not mistaken for a missing room.
 */
export const roomExists: CanActivateFn = async (route) => {
  const rooms = inject(RoomsApi);
  const notFound = inject(Router).createUrlTree(['/not-found']);
  try {
    await rooms.lobby(route.paramMap.get('roomCode') ?? '');
    return true;
  } catch (e) {
    return e instanceof HttpErrorResponse && e.status === 404 ? notFound : true;
  }
};
