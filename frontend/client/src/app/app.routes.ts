import { Routes } from '@angular/router';
import { roomExists } from './core/api/room-exists.guard';
import { hasSession } from './core/auth/has-session.guard';
import { isRegistered } from './core/auth/is-registered.guard';
import { devRoutes } from '../environments/dev-routes';

export const routes: Routes = [
  {
    path: '',
    pathMatch: 'full',
    loadComponent: () => import('./features/landing/landing').then((m) => m.Landing),
  },
  {
    path: 'play',
    loadComponent: () => import('./features/play/play').then((m) => m.Play),
  },
  {
    path: 'rules',
    loadComponent: () => import('./features/rules/rules').then((m) => m.Rules),
  },
  {
    path: 'faq',
    loadComponent: () => import('./features/faq/faq').then((m) => m.Faq),
  },
  {
    path: 'about',
    loadComponent: () => import('./features/about/about').then((m) => m.About),
  },
  {
    path: 'contact',
    loadComponent: () => import('./features/contact/contact').then((m) => m.Contact),
  },
  {
    path: 'login',
    loadComponent: () => import('./features/auth/auth').then((m) => m.Auth),
  },
  {
    path: 'profile',
    canActivate: [isRegistered],
    loadComponent: () => import('./features/profile/profile').then((m) => m.Profile),
  },
  {
    path: 'lobby/:roomCode',
    canActivate: [hasSession, roomExists],
    loadComponent: () => import('./features/lobby/lobby').then((m) => m.Lobby),
  },
  {
    path: 'game/:roomCode',
    canActivate: [hasSession, roomExists],
    loadComponent: () => import('./features/game/game-board/game-board').then((m) => m.GameBoard),
  },
  {
    path: 'results/:roomCode',
    canActivate: [hasSession, roomExists],
    loadComponent: () => import('./features/game/results/results').then((m) => m.Results),
  },
  {
    path: 'not-found',
    loadComponent: () => import('./features/not-found/not-found').then((m) => m.NotFound),
  },
  ...devRoutes,
  { path: '**', redirectTo: '' },
];
