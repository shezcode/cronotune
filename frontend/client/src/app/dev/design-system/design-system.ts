import { Component, DOCUMENT, inject } from '@angular/core';
import { contrastRatio } from './contrast';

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

/** Dev-only style guide for the design tokens. Registered by `environments/dev-routes.dev.ts`. */
@Component({
  selector: 'app-design-system',
  templateUrl: './design-system.html',
  styleUrl: './design-system.css',
})
export class DesignSystem {
  private readonly styles: CSSStyleDeclaration;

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

  protected cssValue(name: string): string {
    return this.styles.getPropertyValue(name).trim();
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
