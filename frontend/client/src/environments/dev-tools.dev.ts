import { Provider, Type } from '@angular/core';
import { provideHubTrace } from '../app/dev/playtest/hub-trace';
import { PlaytestPanel } from '../app/dev/playtest/playtest-panel';

export const devToolsProviders: Provider[] = [provideHubTrace()];
export const devPanel: Type<unknown> | null = PlaytestPanel;
