import { Provider, Type } from '@angular/core';

/**
 * Hook for dev mode's play-test tools (the hub trace and the game board's inspector panel). Empty here; the
 * `development` build configuration swaps this file for `dev-tools.dev.ts`, so they never reach a production
 * bundle. The panel reads the API's `/api/dev/rooms/{code}`, which only answers when `DevMode:Enabled` is set.
 */
export const devToolsProviders: Provider[] = [];
export const devPanel: Type<unknown> | null = null;
