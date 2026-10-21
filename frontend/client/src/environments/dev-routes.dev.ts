import { Routes } from '@angular/router';

export const devRoutes: Routes = [
  {
    path: 'dev/design-system',
    loadComponent: () =>
      import('../app/dev/design-system/design-system').then((m) => m.DesignSystem),
  },
];
