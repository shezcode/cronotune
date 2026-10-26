import { TestBed } from '@angular/core/testing';
import { Subject } from 'rxjs';
import { OUTCOME_CLIPS, OutcomeCue } from './outcome-cue';
import { AudioOutput } from '../../../core/audio/audio-output.service';
import { SignalrService } from '../../../core/realtime/signalr.service';
import { GameStore } from '../../../state/game.store';
import {
  AudioMode,
  HubEvent,
  HubEventMap,
  HubEventName,
  PlayerDto,
  RoundOutcome,
} from '../../../core/api/contract';

const ME = 'me';
const BOT = 'bot';

const player = (playerId: string, turnOrder: number): PlayerDto => ({
  playerId,
  displayName: playerId,
  turnOrder,
  isConnected: true,
  isReady: true,
});
const card = { title: 'T', artist: 'A', releaseYear: 1999 };

function setup(audioMode: AudioMode = 'AllDevices') {
  const subjects = new Map<HubEventName, Subject<unknown>>(
    Object.values(HubEvent).map((n) => [n, new Subject<unknown>()]),
  );
  TestBed.configureTestingModule({
    providers: [
      {
        provide: SignalrService,
        useValue: { on: (n: HubEventName) => subjects.get(n)!.asObservable() },
      },
    ],
  });
  TestBed.inject(GameStore).applyJoin({
    sessionId: 's',
    playerId: ME,
    hostPlayerId: ME,
    players: [player(ME, 0), player(BOT, 1)],
    audioMode,
    turnDurationSeconds: 45,
    targetCards: 10,
    deckId: 'deck-en',
  });
  const cue = vi.spyOn(TestBed.inject(AudioOutput), 'cue').mockImplementation(() => {});
  TestBed.inject(OutcomeCue);
  const emit = <K extends HubEventName>(name: K, payload: HubEventMap[K]) =>
    subjects.get(name)!.next(payload);
  const startTurn = (activePlayerId: string, roundNumber = 1) =>
    emit('TurnStarted', {
      roundId: `r${roundNumber}`,
      activePlayerId,
      roundNumber,
      deadlineUtc: '2099-01-01T00:00:45Z',
      serverNowUtc: new Date().toISOString(),
    });
  const resolve = (outcome: RoundOutcome, roundNumber = 1) =>
    emit('RoundResolved', {
      roundId: `r${roundNumber}`,
      track: card,
      outcome,
      awardedToPlayerId: outcome === 'Correct' ? BOT : null,
      tokenAwarded: false,
    });
  return { cue, emit, startTurn, resolve };
}

describe('OutcomeCue', () => {
  afterEach(() => vi.restoreAllMocks());

  it("plays the Round's outcome, not the listener's: the correct clip for Correct, the incorrect one for Incorrect", () => {
    const { cue, startTurn, resolve } = setup();
    startTurn(BOT);
    resolve('Correct');
    expect(cue).toHaveBeenLastCalledWith(OUTCOME_CLIPS.Correct);

    startTurn(ME, 2);
    resolve('Incorrect', 2);
    expect(cue).toHaveBeenLastCalledWith(OUTCOME_CLIPS.Incorrect);
    expect(cue).toHaveBeenCalledTimes(2);
  });

  it('the two clips are different files', () => {
    expect(OUTCOME_CLIPS.Correct).not.toBe(OUTCOME_CLIPS.Incorrect);
  });

  it("in ActivePlayerOnly plays only on the active player's device", () => {
    const { cue, startTurn, resolve } = setup('ActivePlayerOnly');
    startTurn(BOT);
    resolve('Correct');
    expect(cue).not.toHaveBeenCalled();

    startTurn(ME, 2);
    resolve('Correct', 2);
    expect(cue).toHaveBeenCalledExactlyOnceWith(OUTCOME_CLIPS.Correct);
  });

  it('the final Round plays its cue before the game ends', () => {
    const { cue, emit, startTurn, resolve } = setup();
    startTurn(ME);
    resolve('Correct');
    emit('GameEnded', { winnerId: ME, finalStandings: [] });
    expect(cue).toHaveBeenCalledExactlyOnceWith(OUTCOME_CLIPS.Correct);
  });

  it('a snapshot showing a Round already revealed plays nothing; the next live resolve does', () => {
    const { cue, emit, startTurn, resolve } = setup();
    emit('GameState', {
      players: [player(ME, 0), player(BOT, 1)],
      turnOrder: [ME, BOT],
      hostPlayerId: ME,
      tokens: { [ME]: 0, [BOT]: 0 },
      timelines: [
        { playerId: ME, cards: [card] },
        { playerId: BOT, cards: [card] },
      ],
      currentRound: null,
      audioToken: null,
      audioMode: 'AllDevices',
      deckId: 'deck-en',
      turnDurationSeconds: 45,
      targetCards: 10,
      serverNowUtc: new Date().toISOString(),
    });
    expect(cue).not.toHaveBeenCalled();

    startTurn(BOT, 2);
    resolve('Incorrect', 2);
    expect(cue).toHaveBeenCalledExactlyOnceWith(OUTCOME_CLIPS.Incorrect);
  });

  it('a correct Token guess on its own plays no cue, only the Round resolving does', () => {
    const { cue, emit, startTurn, resolve } = setup();
    startTurn(ME);
    emit('TokensChanged', { playerId: ME, tokens: 1 });
    expect(cue).not.toHaveBeenCalled();

    resolve('Incorrect');
    expect(cue).toHaveBeenCalledExactlyOnceWith(OUTCOME_CLIPS.Incorrect);
  });
});
