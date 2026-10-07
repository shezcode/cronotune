import { Routes } from '@angular/router';
import { hasSession } from './core/auth/has-session.guard';

export const routes: Routes = [
  {
    path: '',
    pathMatch: 'full',
    loadComponent: () => import('./features/home/home').then((m) => m.Home),
  },
  {
    path: 'lobby/:roomCode',
    canActivate: [hasSession],
    loadComponent: () => import('./features/lobby/lobby').then((m) => m.Lobby),
  },
  { path: '**', redirectTo: '' },
];
