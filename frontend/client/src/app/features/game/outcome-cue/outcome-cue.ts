import { DestroyRef, inject, Service } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RoundOutcome } from '../../../core/api/contract';
import { AudioOutput } from '../../../core/audio/audio-output.service';
import { SignalrService } from '../../../core/realtime/signalr.service';
import { GameStore } from '../../../state/game.store';

/** The clips shipped in `public/sounds`. */
export const OUTCOME_CLIPS: Record<RoundOutcome, string> = {
  Correct: '/sounds/outcome-correct.mp3',
  Incorrect: '/sounds/outcome-incorrect.mp3',
};

/**
 * The Outcome cue (CONTEXT.md): on a live `RoundResolved`, the Round's outcome clip, on the devices the Audio
 * mode lets play the preview. A snapshot never resolves a Round, so a refresh or reconnect stays silent.
 */
@Service()
export class OutcomeCue {
  constructor() {
    const store = inject(GameStore);
    const output = inject(AudioOutput);
    inject(SignalrService)
      .on('RoundResolved')
      .pipe(takeUntilDestroyed(inject(DestroyRef)))
      .subscribe((e) => {
        // The Round's active player is still known here; the next TurnStarted replaces it.
        if (store.playsAudioHere()) output.cue(OUTCOME_CLIPS[e.outcome]);
      });
  }
}
