import {
  ApplicationConfig,
  inject,
  provideAppInitializer,
  provideBrowserGlobalErrorListeners,
} from '@angular/core';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { provideRouter, withComponentInputBinding } from '@angular/router';
import { routes } from './app.routes';
import { authInterceptor } from './core/auth/auth.interceptor';
import { AudioOutput } from './core/audio/audio-output.service';
import { OutcomeCue } from './features/game/outcome-cue/outcome-cue';
import { devInterceptors, devProviders } from '../environments/dev-backend';
import { devToolsProviders } from '../environments/dev-tools';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideRouter(routes, withComponentInputBinding()),
    provideHttpClient(withInterceptors([authInterceptor, ...devInterceptors])),
    // Created up front so the first tap anywhere, the lobby's ready or start included, unlocks game audio.
    provideAppInitializer(() => void inject(AudioOutput)),
    // Listens from the start, like the store, so every live RoundResolved gets its cue.
    provideAppInitializer(() => void inject(OutcomeCue)),
    ...devProviders,
    ...devToolsProviders,
  ],
};
