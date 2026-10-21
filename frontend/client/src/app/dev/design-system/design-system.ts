import { Component, DOCUMENT, inject, signal } from '@angular/core';
import { contrastRatio } from './contrast';
import { Badge, BadgeTone } from '../../shared/ui/badge/badge';
import { Button, ButtonSize, ButtonVariant } from '../../shared/ui/button/button';
import { Countdown } from '../../shared/ui/countdown/countdown';
import { ICON_NAMES, Icon } from '../../shared/ui/icon/icon';
import { Input } from '../../shared/ui/input/input';
import { PlaybackProgress } from '../../shared/ui/playback-progress/playback-progress';
import { Panel } from '../../shared/ui/panel/panel';
import { Stamp } from '../../shared/ui/stamp/stamp';
import { Toast } from '../../shared/ui/toast/toast';
import { ToastService } from '../../shared/ui/toast/toast.service';

const MIN_TEXT_CONTRAST = 4.5;

interface Swatch {
  token: string;
  value: string;
  textValue: string;
  /** What the contrast is measured with, e.g. "Ink" or "--palette-paper". */
  textLabel: string;
  ratio: number | null;
  passes: boolean;
}

interface SwatchGroup {
  id: string;
  title: string;
  swatches: Swatch[];
}

/** Text drawn on a fill is ink, except on ink itself. */
const INK = '--ink';
const PALETTE = [
  '--palette-paper',
  '--palette-white',
  '--palette-pink',
  '--palette-yellow',
  '--palette-cyan',
  '--palette-lime',
  '--palette-red-orange',
];
const SEMANTIC = [
  '--surface-page',
  '--surface-raised',
  '--accent-primary',
  '--accent-yellow',
  '--accent-cyan',
  '--accent-lime',
  '--status-correct',
  '--status-wrong',
  '--timer-warn',
  '--timer-danger',
];

const COUNTDOWN_SECONDS = 30;
/** Seconds left on each sample bar: calm, warning and danger. */
const COUNTDOWN_SAMPLES = [25, 9, 4];

/** Dev-only style guide for the design tokens and primitives. Registered by `environments/dev-routes.dev.ts`. */
@Component({
  selector: 'app-design-system',
  imports: [Badge, Button, Countdown, Icon, Input, Panel, PlaybackProgress, Stamp, Toast],
  templateUrl: './design-system.html',
  styleUrl: './design-system.css',
})
export class DesignSystem {
  private readonly styles: CSSStyleDeclaration;
  private readonly toasts = inject(ToastService);

  protected readonly swatchGroups: SwatchGroup[];

  protected readonly displaySizes = [
    '--display-xl',
    '--display-lg',
    '--display-md',
    '--display-sm',
  ];
  protected readonly textSizes = [
    '--text-2xl',
    '--text-xl',
    '--text-lg',
    '--text-md',
    '--text-sm',
    '--text-xs',
  ];
  protected readonly weights = [
    '--font-weight-regular',
    '--font-weight-medium',
    '--font-weight-bold',
  ];
  protected readonly spacing = [
    '--space-1',
    '--space-2',
    '--space-3',
    '--space-4',
    '--space-5',
    '--space-6',
    '--space-7',
    '--space-8',
  ];
  protected readonly motion = ['--duration-fast', '--duration-base', '--duration-slow'];

  protected readonly buttonVariants: ButtonVariant[] = ['primary', 'secondary', 'yellow', 'cyan'];
  protected readonly buttonSizes: ButtonSize[] = ['md', 'lg'];
  protected readonly tones: BadgeTone[] = ['raised', 'primary', 'yellow', 'cyan', 'lime'];
  protected readonly iconNames = ICON_NAMES;
  protected readonly countdownSeconds = COUNTDOWN_SECONDS;
  protected readonly countdowns = signal(this.countdownDeadlines());
  protected readonly stampsShown = signal(true);

  constructor() {
    const document = inject(DOCUMENT);
    this.styles = document.defaultView!.getComputedStyle(document.documentElement);
    this.swatchGroups = [
      {
        id: 'palette',
        title: 'Raw palette',
        swatches: [
          ...PALETTE.map((token) => this.swatch(token, INK, 'Ink')),
          this.swatch('--palette-ink', '--palette-paper', '--palette-paper'),
        ],
      },
      {
        id: 'semantic',
        title: 'Semantic tokens',
        swatches: SEMANTIC.map((token) => this.swatch(token, INK, 'Ink')),
      },
    ];
  }

  protected showNotice(): void {
    this.toasts.show('Reconnected to the room.');
  }

  protected showError(): void {
    this.toasts.show('Not your turn', { kind: 'error' });
  }

  /** Remounts the stamps on the next task so their entrance runs again. */
  protected replayStamps(): void {
    this.stampsShown.set(false);
    setTimeout(() => this.stampsShown.set(true));
  }

  protected restartCountdowns(): void {
    this.countdowns.set(this.countdownDeadlines());
  }

  protected cssValue(name: string): string {
    return this.styles.getPropertyValue(name).trim();
  }

  private countdownDeadlines(): string[] {
    return COUNTDOWN_SAMPLES.map((s) => new Date(Date.now() + s * 1000).toISOString());
  }

  private swatch(token: string, textToken: string, textLabel: string): Swatch {
    const value = this.cssValue(token);
    const textValue = this.cssValue(textToken);
    const ratio = contrastRatio(textValue, value);
    return {
      token,
      value,
      textLabel,
      textValue,
      ratio,
      passes: ratio !== null && ratio >= MIN_TEXT_CONTRAST,
    };
  }
}
