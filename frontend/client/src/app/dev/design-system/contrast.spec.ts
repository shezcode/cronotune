import { contrastRatio } from './contrast';

describe('contrastRatio', () => {
  it('is 21 for black on white', () => {
    expect(contrastRatio('#000000', '#ffffff')).toBeCloseTo(21, 5);
  });

  it('is 1 for a colour on itself', () => {
    expect(contrastRatio('#ff4fa3', '#ff4fa3')).toBeCloseTo(1, 5);
  });

  it('is symmetric', () => {
    expect(contrastRatio('#111111', '#ff4fa3')).toBe(contrastRatio('#ff4fa3', '#111111'));
  });

  it('accepts shorthand hex and ignores case and surrounding whitespace', () => {
    expect(contrastRatio(' #111 ', '#FFF')).toBe(contrastRatio('#111111', '#ffffff'));
  });

  it('matches a known WCAG value', () => {
    // ink #111 on hot pink #ff4fa3 is about 6.2:1
    expect(contrastRatio('#111111', '#ff4fa3')).toBeCloseTo(6.2, 1);
  });

  it('returns null for a value that is not a hex colour', () => {
    expect(contrastRatio('', '#fff')).toBeNull();
    expect(contrastRatio('var(--x)', '#fff')).toBeNull();
  });
});
