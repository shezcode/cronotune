import { Component, DOCUMENT, DestroyRef, computed, inject, signal } from '@angular/core';

interface Phase {
  mysteryTop: number;
  mysteryX: number;
  mysteryRot: number;
  abbaTop: number;
  outkastTop: number;
  revealed: boolean;
  /** How long this phase holds before the next one starts. */
  ms: number;
}

// The Mystery Track drops in, overshoots, settles between the two Cards, then is revealed.
const PHASES: Phase[] = [
  {
    mysteryTop: 0,
    mysteryX: 56,
    mysteryRot: 4,
    abbaTop: 108,
    outkastTop: 208,
    revealed: false,
    ms: 1100,
  },
  {
    mysteryTop: 316,
    mysteryX: 56,
    mysteryRot: -3,
    abbaTop: 108,
    outkastTop: 208,
    revealed: false,
    ms: 1100,
  },
  {
    mysteryTop: 158,
    mysteryX: 56,
    mysteryRot: 2,
    abbaTop: 50,
    outkastTop: 266,
    revealed: false,
    ms: 900,
  },
  {
    mysteryTop: 158,
    mysteryX: 0,
    mysteryRot: 0,
    abbaTop: 50,
    outkastTop: 266,
    revealed: false,
    ms: 700,
  },
  {
    mysteryTop: 158,
    mysteryX: 0,
    mysteryRot: 0,
    abbaTop: 50,
    outkastTop: 266,
    revealed: true,
    ms: 2800,
  },
];

const SCORES = [
  { name: $localize`You`, from: 9, to: 10, me: true },
  { name: 'Maya', from: 7, to: 7, me: false },
  { name: 'Jonas', from: 6, to: 6, me: false },
];
const SCORE_TILTS = [-1.5, 1, -0.5];
const TARGET = 10;

// After the reveal: hold, fade the Cards out, slide the scores in, then fill the winning pip.
const HOLD = 3500;
const EXIT = 500;
const SCORES_IN = 900;

// Then loop: hold the final scoreboard, fade it out, and rewind the Cards while they are hidden.
const FINAL_HOLD = 3500;
const RESET = 700;

type Segment = 'place' | 'exit' | 'scores' | 'final' | 'reset';

/**
 * The landing hero's decorative story of one turn: a Mystery Track is placed on a Timeline, comes
 * up correct, and wins the game. It loops forever, holding on the final scoreboard before each
 * restart. Under `prefers-reduced-motion` it plays no motion: it starts on the reveal, swaps to the
 * scores and stays there.
 */
@Component({
  selector: 'app-hero-timeline',
  styleUrl: './hero-timeline.css',
  template: `
    <div
      class="stage"
      role="img"
      aria-label="A mystery track is placed between Dancing Queen (1976) and Hey Ya! (2003). It is Billie Jean from 1982: correct. Your score goes to 10 of 10 and you win."
      [style.--move]="moveMs() + 'ms'"
      i18n-aria-label
    >
      <div class="cards" [class.gone]="segment() !== 'place'">
        <div class="card" [style.transform]="place(phase().abbaTop, 0, -2)">
          <span class="year">1976</span>
          <span class="track"
            ><b translate="no">Dancing Queen</b><span translate="no">ABBA</span></span
          >
        </div>
        <div class="card" [style.transform]="place(phase().outkastTop, 0, -1)">
          <span class="year">2003</span>
          <span class="track"
            ><b translate="no">Hey Ya!</b><span translate="no">OutKast</span></span
          >
        </div>
        <div
          class="card mystery-track"
          [class.revealed]="phase().revealed"
          [style.transform]="place(phase().mysteryTop, phase().mysteryX, phase().mysteryRot)"
        >
          @if (phase().revealed) {
            <span class="year">1982</span>
            <span class="track"
              ><b translate="no">Billie Jean</b><span translate="no">Michael Jackson</span></span
            >
          } @else {
            <span class="year">?</span>
            <span class="track"><b i18n>Mystery track</b><span i18n>Where does it fit?</span></span>
          }
          <span class="stamp correct" [class.shown]="phase().revealed" i18n>✓ Correct!</span>
        </div>
      </div>

      <div class="scores" [class.shown]="segment() === 'scores' || segment() === 'final'">
        <span class="scores-tag" i18n>Scores</span>
        @for (player of scores(); track player.name) {
          <div
            class="score"
            [class.me]="player.me"
            [class.won]="player.won"
            [style.rotate.deg]="player.tilt"
          >
            <div class="score-line">
              <b>{{ player.name }}</b>
              <span class="count">{{ player.count }}/10</span>
            </div>
            <div class="pips">
              @for (filled of player.pips; track $index) {
                <span [class.filled]="filled"></span>
              }
            </div>
            @if (player.me) {
              <span class="stamp win" [class.shown]="player.won" i18n>You win!</span>
            }
          </div>
        }
      </div>
    </div>
  `,
})
export class HeroTimeline {
  private readonly reduced =
    inject(DOCUMENT).defaultView?.matchMedia?.('(prefers-reduced-motion: reduce)').matches ?? false;

  private readonly phaseIndex = signal(this.reduced ? PHASES.length - 1 : 0);
  protected readonly segment = signal<Segment>('place');
  protected readonly phase = computed(() => PHASES[this.phaseIndex()]);

  /** Card move duration: slower after a long phase, so the big drops read as one swoop. */
  protected readonly moveMs = computed(() => {
    const i = this.phaseIndex();
    if (this.reduced) return 0;
    if (i === 0) return 500;
    return PHASES[i - 1].ms > 1000 ? 800 : 600;
  });

  protected readonly scores = computed(() => {
    // 'reset' keeps the final scores while they fade out, so they do not flicker back to 9/10.
    const final = this.segment() === 'final' || this.segment() === 'reset';
    return SCORES.map((p, i) => {
      const count = final ? p.to : p.from;
      return {
        name: p.name,
        me: p.me,
        count,
        won: final && p.me,
        tilt: SCORE_TILTS[i],
        pips: Array.from({ length: TARGET }, (_, k) => k < count),
      };
    });
  });

  private timer?: ReturnType<typeof setTimeout>;

  constructor() {
    inject(DestroyRef).onDestroy(() => clearTimeout(this.timer));
    if (this.reduced) this.later(HOLD, () => this.segment.set('final'));
    else this.step();
  }

  protected place(top: number, x: number, rot: number): string {
    return `translate(${x}px, ${top}px) rotate(${rot}deg)`;
  }

  private step(): void {
    const i = this.phaseIndex();
    if (i < PHASES.length - 1) {
      this.later(PHASES[i].ms, () => {
        this.phaseIndex.set(i + 1);
        this.step();
      });
      return;
    }
    this.later(HOLD, () => {
      this.segment.set('exit');
      this.later(EXIT, () => {
        this.segment.set('scores');
        this.later(SCORES_IN, () => {
          this.segment.set('final');
          this.later(FINAL_HOLD, () => this.restart());
        });
      });
    });
  }

  private restart(): void {
    // The scores fade out and the Cards, still hidden, slide back to their start before fading in.
    this.segment.set('reset');
    this.phaseIndex.set(0);
    this.later(RESET, () => {
      this.segment.set('place');
      this.step();
    });
  }

  private later(ms: number, run: () => void): void {
    this.timer = setTimeout(run, ms);
  }
}
