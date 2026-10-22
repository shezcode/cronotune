import { TestBed } from '@angular/core/testing';
import { HeroTimeline } from './hero-timeline';

// Placement phases (1100 + 1100 + 900 + 700), then hold 3500, exit 500 and scores 900.
const REVEAL_AT = 3800;
const SCORES_AT = REVEAL_AT + 3500 + 500;
const FINAL_AT = SCORES_AT + 900;
const FINAL_HOLD = 3500;
const RESET = 700;

describe('HeroTimeline', () => {
  beforeEach(() => vi.useFakeTimers());
  afterEach(() => {
    vi.useRealTimers();
    vi.unstubAllGlobals();
  });

  function render() {
    const fixture = TestBed.createComponent(HeroTimeline);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const at = (ms: number) => {
      vi.advanceTimersByTime(ms);
      fixture.detectChanges();
    };
    return { fixture, el, at };
  }

  const mystery = (el: HTMLElement) => el.querySelector('.mystery-track')!;
  const you = (el: HTMLElement) => el.querySelector('.score.me')!;

  it('is one labelled image describing the whole turn', () => {
    const { el } = render();
    expect(el.querySelector('[role="img"]')?.getAttribute('aria-label')).toContain('Billie Jean');
  });

  it('starts with the Mystery Track hidden and reveals it as correct once placed', () => {
    const { el, at } = render();
    expect(mystery(el).textContent).toContain('Mystery track');
    expect(mystery(el).classList).not.toContain('revealed');

    at(REVEAL_AT - 1);
    expect(mystery(el).textContent).toContain('Mystery track');

    at(1);
    expect(mystery(el).textContent).toContain('Billie Jean');
    expect(mystery(el).classList).toContain('revealed');
    expect(el.querySelector('.stamp.correct')?.classList).toContain('shown');
  });

  it('swaps the Cards for the scores, then completes the winning score', () => {
    const { el, at } = render();
    at(SCORES_AT);
    expect(el.querySelector('.cards')?.classList).toContain('gone');
    expect(el.querySelector('.scores')?.classList).toContain('shown');
    expect(you(el).textContent).toContain('9/10');
    expect(you(el).querySelectorAll('.pips .filled')).toHaveLength(9);

    at(FINAL_AT - SCORES_AT);
    expect(you(el).textContent).toContain('10/10');
    expect(you(el).querySelectorAll('.pips .filled')).toHaveLength(10);
    expect(you(el).classList).toContain('won');
    expect(el.querySelector('.stamp.win')?.classList).toContain('shown');
  });

  it('loops: after the final scores it rewinds to the hidden Mystery Track and plays again', () => {
    const { el, at } = render();
    at(FINAL_AT);
    expect(you(el).textContent).toContain('10/10');

    at(FINAL_HOLD);
    expect(el.querySelector('.scores')?.classList).not.toContain('shown');
    expect(you(el).textContent).toContain('10/10');

    at(RESET);
    expect(el.querySelector('.cards')?.classList).not.toContain('gone');
    expect(mystery(el).textContent).toContain('Mystery track');

    at(REVEAL_AT);
    expect(mystery(el).textContent).toContain('Billie Jean');

    at(SCORES_AT - REVEAL_AT + 900);
    expect(you(el).textContent).toContain('10/10');
    expect(el.querySelector('.stamp.win')?.classList).toContain('shown');
  });

  it('under reduced motion starts on the reveal and swaps straight to the final scores', () => {
    vi.stubGlobal('matchMedia', (query: string) => ({ matches: query.includes('reduce') }));
    const { el, at } = render();
    expect(mystery(el).textContent).toContain('Billie Jean');
    expect(el.querySelector<HTMLElement>('.stage')?.style.getPropertyValue('--move')).toBe('0ms');

    at(3500);
    expect(el.querySelector('.scores')?.classList).toContain('shown');
    expect(you(el).textContent).toContain('10/10');
  });
});
