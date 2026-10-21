import { TestBed } from '@angular/core/testing';
import { DesignSystem } from './design-system';
import { devRoutes } from '../../../environments/dev-routes.dev';

describe('DesignSystem', () => {
  const root = document.documentElement;

  beforeEach(() => {
    root.style.setProperty('--ink', '#111111');
    root.style.setProperty('--palette-ink', '#111111');
    root.style.setProperty('--palette-pink', '#ff4fa3');
    root.style.setProperty('--palette-paper', '#fff6e5');
  });

  afterEach(() => {
    root.style.removeProperty('--ink');
    root.style.removeProperty('--palette-ink');
    root.style.removeProperty('--palette-pink');
    root.style.removeProperty('--palette-paper');
  });

  function render() {
    const fixture = TestBed.createComponent(DesignSystem);
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  it('shows each swatch with its token name and the contrast of ink on it', () => {
    const pink = render().querySelector('[data-testid="swatch---palette-pink"]')!;

    expect(pink.textContent).toContain('--palette-pink');
    expect(pink.textContent).toContain('#ff4fa3');
    expect(pink.querySelector('[data-testid="contrast"]')!.textContent).toContain('6.20:1');
  });

  it('flags a fill that does not reach 4.5:1', () => {
    root.style.setProperty('--palette-pink', '#3a0a20');

    const pink = render().querySelector('[data-testid="swatch---palette-pink"]')!;

    expect(pink.querySelector('[data-testid="contrast"]')!.textContent).toContain('Fails AA');
  });

  it('lists the type scale, spacing and shadow sections', () => {
    const text = render().textContent!;

    expect(text).toContain('Type scale');
    expect(text).toContain('Spacing');
    expect(text).toContain('Borders, shadows and focus');
  });

  it('is registered under /dev/design-system', () => {
    // The production build swaps dev-routes.ts for an empty list; that is checked against the built bundle.
    expect(devRoutes.map((r) => r.path)).toEqual(['dev/design-system']);
  });
});
