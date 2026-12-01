import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { Router, provideRouter } from '@angular/router';
import { ToastService } from '../../../shared/ui/toast/toast.service';
import { Subject } from 'rxjs';
import { GameBoard } from './game-board';
import { GameStore } from '../../../state/game.store';
import { SignalrService } from '../../../core/realtime/signalr.service';
import { RoomsApi } from '../../../core/api/rooms.api';
import { OUTCOME_CLIPS, OutcomeCue } from '../outcome-cue/outcome-cue';
import { AudioOutput } from '../../../core/audio/audio-output.service';
import { HubConnectionStatus } from '../../../core/realtime/hub-connection';
import { Countdown } from '../../../shared/ui/countdown/countdown';
import {
  AudioMode,
  GameErrorCode,
  GameStateEvent,
  HubEvent,
  HubEventMap,
  HubEventName,
  RoundResolvedEvent,
} from '../../../core/api/contract';

/** The server's clock as it sends an event: this device's, so nothing here is skewed. */
const serverNow = () => new Date().toISOString();

const player = (playerId: string, turnOrder: number) => ({
  playerId,
  displayName: playerId.toUpperCase(),
  turnOrder,
  isConnected: true,
  isReady: true,
});

/** A reconnecting caller's snapshot: me and the bot, one starting card each, nobody up unless a round is given. */
const snapshot = (currentRound: GameStateEvent['currentRound'] = null): GameStateEvent => ({
  players: [player('me', 0), player('bot', 1)],
  turnOrder: ['me', 'bot'],
  hostPlayerId: 'me',
  tokens: { me: 0, bot: 0 },
  timelines: [
    { playerId: 'me', cards: [{ title: 'Mine', artist: 'A', releaseYear: 1990 }] },
    { playerId: 'bot', cards: [{ title: 'Theirs', artist: 'B', releaseYear: 2000 }] },
  ],
  currentRound,
  audioToken: currentRound ? 'tok' : null,
  audioMode: 'AllDevices',
  deckId: 'deck-en',
  turnDurationSeconds: 45,
  targetCards: 10,
  serverNowUtc: serverNow(),
});

const resolved: RoundResolvedEvent = {
  roundId: 'r1',
  track: { title: 'Billie Jean', artist: 'Michael Jackson', releaseYear: 1983 },
  outcome: 'Correct',
  awardedToPlayerId: 'me',
  tokenAwarded: false,
};

async function setup({
  seated = true,
  status = 'InProgress',
  roomGone = false,
  audioMode = 'AllDevices' as AudioMode,
} = {}) {
  vi.spyOn(HTMLMediaElement.prototype, 'load').mockImplementation(() => {});
  vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue(undefined);
  const subjects = new Map<HubEventName, Subject<unknown>>(
    Object.values(HubEvent).map((n) => [n, new Subject<unknown>()]),
  );
  const hub = {
    connectionState: signal<HubConnectionStatus>('connected'),
    on: (name: HubEventName) => subjects.get(name)!.asObservable(),
    reconnected: new Subject<void>(),
    connect: vi.fn().mockResolvedValue(undefined),
    joinRoom: vi.fn().mockResolvedValue(undefined),
    isInRoom: vi.fn(() => false),
    room: vi.fn(() => null),
    disconnect: vi.fn().mockResolvedValue(undefined),
    leaveRoom: vi.fn().mockResolvedValue(undefined),
    submitPlacement: vi.fn().mockResolvedValue(undefined),
    selectPlacement: vi.fn().mockResolvedValue(undefined),
    submitGuess: vi.fn().mockResolvedValue(undefined),
    useSkipToken: vi.fn().mockResolvedValue(undefined),
    pauseGame: vi.fn().mockResolvedValue(undefined),
    resumeGame: vi.fn().mockResolvedValue(undefined),
  };
  const rooms = {
    lobby: roomGone
      ? vi.fn().mockRejectedValue(new Error('404'))
      : vi.fn().mockResolvedValue({ status }),
    join: vi.fn().mockResolvedValue({ sessionId: 's', playerId: 'me', hostPlayerId: 'me', players: [player('me', 0)], audioMode: 'AllDevices', deckId: 'deck-en', turnDurationSeconds: 45, targetCards: 10 }),
  };
  const toasts = { show: vi.fn() };
  TestBed.configureTestingModule({
    imports: [GameBoard],
    providers: [
      provideRouter([]),
      { provide: SignalrService, useValue: hub },
      { provide: RoomsApi, useValue: rooms },
      { provide: ToastService, useValue: toasts },
    ],
  });
  const store = TestBed.inject(GameStore);
  if (seated) store.applyJoin({ sessionId: 's', playerId: 'me', hostPlayerId: 'me', players: [], audioMode, deckId: 'deck-en', turnDurationSeconds: 45, targetCards: 10 });
  const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
  const emit = <K extends HubEventName>(name: K, payload: HubEventMap[K]) => subjects.get(name)!.next(payload);

  const fixture = TestBed.createComponent(GameBoard);
  fixture.componentRef.setInput('roomCode', 'ABC123');
  await fixture.whenStable();
  const el = fixture.nativeElement as HTMLElement;
  const settle = () => fixture.whenStable();
  const q = <T extends HTMLElement>(id: string) => el.querySelector<T>(`[data-testid="${id}"]`);
  const zones = () => [...el.querySelectorAll<HTMLButtonElement>('[data-testid="zone"]')];
  const startGame = async () => {
    emit('GameStarted', {
      players: [player('me', 0), player('bot', 1)],
      turnOrder: ['me', 'bot'],
      hostPlayerId: 'me',
      startingCards: [
        { playerId: 'me', card: { title: 'Mine', artist: 'A', releaseYear: 1990 } },
        { playerId: 'bot', card: { title: 'Theirs', artist: 'B', releaseYear: 2000 } },
      ],
    });
    await settle();
  };
  const turn = async (active: string, roundNumber = 1) => {
    emit('TurnStarted', {
      roundId: `r${roundNumber}`,
      activePlayerId: active,
      roundNumber,
      deadlineUtc: '2099-01-01T00:00:45Z',
      serverNowUtc: serverNow(),
    });
    await settle();
  };
  return { fixture, el, hub, rooms, store, toasts, navigate, emit, settle, q, zones, startGame, turn };
}

describe('GameBoard', () => {
  afterEach(() => {
    vi.restoreAllMocks();
    vi.useRealTimers();
  });

  it('rebuilds from the server on init: connects and joins the room', async () => {
    const { hub } = await setup();
    expect(hub.connect).toHaveBeenCalled();
    expect(hub.joinRoom).toHaveBeenCalledWith('ABC123');
  });

  it('a refreshed tab (no seat yet) re-joins over REST for its seat id before the hub; a seated one does not', async () => {
    const fresh = await setup({ seated: false });
    expect(fresh.rooms.join).toHaveBeenCalledWith('ABC123');
    expect(fresh.rooms.join.mock.invocationCallOrder[0]).toBeLessThan(fresh.hub.connect.mock.invocationCallOrder[0]);
    expect(fresh.store.myPlayerId()).toBe('me');

    TestBed.resetTestingModule();
    const seated = await setup();
    expect(seated.rooms.join).not.toHaveBeenCalled();
  });

  describe('a snapshot between turns (a rejoin: the game may have ended while this tab was away)', () => {
    it.each([
      ['Abandoned', true],
      ['Finished', false],
    ] as const)('a %s room ends the board: the snapshot has no phase, so the room status says so', async (status, abandoned) => {
      const { rooms, store, emit, settle } = await setup({ status });
      emit('GameState', snapshot());
      await settle();

      expect(rooms.lobby).toHaveBeenCalledWith('ABC123');
      expect(store.phase()).toBe('ended');
      expect(store.abandoned()).toBe(abandoned);
    });

    it('a game still in progress just waits for the next TurnStarted', async () => {
      const { rooms, store, emit, settle, turn } = await setup();
      emit('GameState', snapshot());
      await settle();

      expect(rooms.lobby).toHaveBeenCalledTimes(1);
      expect(store.phase()).toBe('revealed');
      await turn('me', 2);
      expect(store.phase()).toBe('awaitingPlacement');
    });

    it('asks nothing when a round is open, or between turns after a live reveal', async () => {
      const { rooms, emit, settle, startGame, turn } = await setup();
      await startGame();
      await turn('me');
      emit('RoundResolved', resolved);
      await settle();
      emit('GameState', snapshot({ activePlayerId: 'me', roundNumber: 2, deadlineUtc: '2099-01-01T00:00:45Z' }));
      await settle();

      expect(rooms.lobby).not.toHaveBeenCalled();
    });

    it('ignores a status lookup that fails: the hub path reports connection trouble', async () => {
      const { toasts, store, emit, settle } = await setup({ roomGone: true });
      emit('GameState', snapshot());
      await settle();

      expect(store.phase()).toBe('revealed');
      expect(toasts.show).not.toHaveBeenCalled();
    });
  });

  it("plays the Outcome cue in place of the Round's preview, which neither cuts it off nor is held up by it", async () => {
    const { emit, settle, startGame, turn, el } = await setup();
    TestBed.inject(OutcomeCue); // the app creates it up front
    await startGame();
    await turn('me');
    emit('AudioReady', { audioToken: 'tok-1' });
    await settle();
    const play = vi.mocked(HTMLMediaElement.prototype.play);
    const pause = vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(() => {});
    const audio = () => play.mock.contexts.at(-1) as HTMLAudioElement;

    emit('RoundResolved', resolved);
    await settle();
    expect(el.querySelector('app-audio-player')).toBeNull();
    expect(audio().getAttribute('src')).toBe(OUTCOME_CLIPS.Correct);
    expect(pause).not.toHaveBeenCalled();
    expect(el.querySelector('[data-testid="audio-blocked"]')).toBeNull();

    await turn('bot', 2);
    emit('AudioReady', { audioToken: 'tok-2' });
    await settle();
    expect(audio().getAttribute('src')).toContain('/api/audio/tok-2');
  });

  it('drives a whole round: turn, audio, placement, lock, reveal, next turn', async () => {
    const { hub, emit, settle, q, zones, startGame, turn, el } = await setup();
    await startGame();

    // TurnStarted: guess panel and timeline become interactive.
    await turn('me');
    expect(q<HTMLInputElement>('title')!.disabled).toBe(false);
    expect(zones().every((z) => !z.disabled)).toBe(true);
    expect(el.querySelector('app-audio-player')).toBeNull();

    // AudioReady: the player plays the token's track.
    const play = vi.spyOn(TestBed.inject(AudioOutput), 'play');
    emit('AudioReady', { audioToken: 'tok-1' });
    await settle();
    expect(play).toHaveBeenCalledExactlyOnceWith(expect.stringContaining('/api/audio/tok-1'));

    // A pick is sent at once, so the deadline places the card there; confirming then calls SubmitPlacement.
    zones()[1].click();
    await settle();
    expect(hub.selectPlacement).toHaveBeenCalledWith({ lowerBoundYear: 1990, upperBoundYear: null });
    expect(hub.submitPlacement).not.toHaveBeenCalled();
    q('confirm')!.click();
    expect(hub.submitPlacement).toHaveBeenCalledWith({ lowerBoundYear: 1990, upperBoundYear: null });

    // PlacementLocked, then RoundResolved: the locked gap marked in place of the zones, then the reveal.
    emit('PlacementLocked', { playerId: 'me', lowerBoundYear: 1990, upperBoundYear: null });
    await settle();
    expect(zones()).toHaveLength(0);
    expect(q('confirm')).toBeNull();
    expect(q('placed-gap')!.textContent).toContain('After 1990');
    expect(q('outcome')).toBeNull();

    emit('RoundResolved', resolved);
    await settle();
    expect(q('outcome')!.textContent).toContain('Correct');
    expect(el.textContent).toContain('Billie Jean');
    expect(zones()).toHaveLength(0);
    // Also summed up in the timeline, where the player just placed the card.
    expect(el.querySelector('app-timeline [data-testid="result-bar"]')!.textContent).toContain('Correct');

    // Next turn belongs to the bot: reveal gone, and the board watches the bot's timeline without gaps.
    await turn('bot', 2);
    expect(q('outcome')).toBeNull();
    expect(q('result-bar')).toBeNull();
    expect(zones()).toHaveLength(0);
    expect(q('confirm')).toBeNull();

    // My turn again: interactive again.
    await turn('me', 3);
    expect(zones().every((z) => !z.disabled)).toBe(true);
  });

  describe("follows the active player's timeline", () => {
    const heading = (el: HTMLElement) => el.querySelector('app-timeline h2')!.textContent!.trim();
    const cards = (el: HTMLElement) =>
      [...el.querySelectorAll('app-timeline [data-testid="card"] .title')].map((c) => c.textContent!.trim());

    it("shows another player's cards during their turn, with nothing to place", async () => {
      const { el, q, zones, startGame, turn } = await setup();
      await startGame();
      await turn('bot');
      expect(heading(el)).toBe("BOT's timeline");
      expect(el.querySelector('app-timeline ol')!.getAttribute('aria-label')).toBe("BOT's timeline");
      expect(cards(el)).toEqual(['Theirs']);
      expect(el.querySelector('app-timeline .mystery-track')).toBeNull();
      expect(zones()).toHaveLength(0);
      expect(q('confirm')).toBeNull();
    });

    it('shows my own timeline on my turn, ready to place', async () => {
      const { el, zones, startGame, turn } = await setup();
      await startGame();
      await turn('me');
      expect(heading(el)).toBe('Your timeline');
      expect(cards(el)).toEqual(['Mine']);
      expect(el.querySelector('app-timeline .mystery-track')).not.toBeNull();
      expect(zones().every((z) => !z.disabled)).toBe(true);
    });

    it('keeps the player who just placed through the reveal, and switches on the next TurnStarted', async () => {
      const { el, emit, settle, startGame, turn } = await setup();
      await startGame();
      await turn('bot');
      emit('PlacementLocked', { playerId: 'bot', lowerBoundYear: 2000, upperBoundYear: null });
      emit('RoundResolved', { ...resolved, awardedToPlayerId: 'bot' });
      emit('TimelineChanged', {
        playerId: 'bot',
        cards: [
          { title: 'Theirs', artist: 'B', releaseYear: 2000 },
          { title: 'Billie Jean', artist: 'Michael Jackson', releaseYear: 1983 },
        ],
      });
      await settle();
      expect(heading(el)).toBe("BOT's timeline");
      expect(cards(el)).toEqual(['Billie Jean', 'Theirs']);
      expect(el.querySelector('app-timeline [data-testid="result-bar"]')!.textContent).toContain('Correct');

      await turn('me', 2);
      expect(heading(el)).toBe('Your timeline');
      expect(cards(el)).toEqual(['Mine']);
    });

    it('shows my own timeline from a snapshot between turns, which does not say who just played', async () => {
      const { el, emit, settle } = await setup();
      emit('GameState', snapshot());
      await settle();
      expect(heading(el)).toBe('Your timeline');
      expect(cards(el)).toEqual(['Mine']);
    });

    it("shows the active player's timeline from a snapshot mid-turn, and mine from one between turns", async () => {
      const { el, emit, settle, zones, startGame, turn } = await setup();
      await startGame();
      await turn('bot');
      emit('GameState', snapshot({ activePlayerId: 'bot', roundNumber: 1, deadlineUtc: '2099-01-01T00:00:45Z' }));
      await settle();
      expect(heading(el)).toBe("BOT's timeline");
      expect(zones()).toHaveLength(0);

      emit('GameState', snapshot());
      await settle();
      expect(heading(el)).toBe('Your timeline');
      expect(cards(el)).toEqual(['Mine']);
    });

    it('offers nothing to place during the turn of a player the roster does not know', async () => {
      const { el, q, zones, startGame, turn } = await setup();
      await startGame();
      await turn('ghost');
      expect(heading(el)).toBe("Another player's timeline");
      expect(cards(el)).toEqual([]);
      expect(zones()).toHaveLength(0);
      expect(q('confirm')).toBeNull();
    });

    it('leaves the scoreboard listing everyone', async () => {
      const { q, startGame, turn } = await setup();
      await startGame();
      await turn('bot');
      expect(q('scoreboard')!.textContent).toContain('ME');
      expect(q('scoreboard')!.textContent).toContain('BOT');
    });
  });

  describe("marks where the Round's Track went", () => {
    const placedCard = (el: HTMLElement) =>
      [...el.querySelectorAll('app-timeline [data-testid="card"].placed .title')].map((c) => c.textContent!.trim());

    it("marks the locked gap on the active player's timeline for a watcher", async () => {
      const { emit, settle, q, startGame, turn } = await setup();
      await startGame();
      await turn('bot');
      emit('PlacementLocked', { playerId: 'bot', lowerBoundYear: null, upperBoundYear: 2000 });
      await settle();
      expect(q('placed-gap')!.dataset['result']).toBe('locked');
      expect(q('placed-gap')!.textContent).toContain('Before 2000');
    });

    it('marks nothing for a watcher before the placement locks', async () => {
      const { emit, settle, q, startGame, turn } = await setup();
      await startGame();
      await turn('bot');
      // The bot's picks go to the server alone (SelectPlacement); nothing reaches this board until the lock.
      emit('AudioReady', { audioToken: 'tok-1' });
      await settle();
      expect(q('placed-gap')).toBeNull();
      expect(q('zone')).toBeNull();
    });

    it('keeps an incorrect placement marked through the reveal, beside the real year', async () => {
      const { el, emit, settle, q, startGame, turn } = await setup();
      await startGame();
      await turn('bot');
      emit('PlacementLocked', { playerId: 'bot', lowerBoundYear: 2000, upperBoundYear: null });
      emit('RoundResolved', { ...resolved, outcome: 'Incorrect', awardedToPlayerId: null });
      await settle();
      expect(q('placed-gap')!.dataset['result']).toBe('incorrect');
      expect(q('placed-gap')!.textContent).toContain('After 2000');
      expect(q('result-bar')!.textContent).toContain('1983');
      expect(placedCard(el)).toEqual([]);
    });

    it('highlights the new Card after a correct placement', async () => {
      const { el, emit, settle, q, startGame, turn } = await setup();
      await startGame();
      await turn('me');
      emit('PlacementLocked', { playerId: 'me', lowerBoundYear: null, upperBoundYear: 1990 });
      emit('RoundResolved', resolved);
      emit('TimelineChanged', {
        playerId: 'me',
        cards: [resolved.track, { title: 'Mine', artist: 'A', releaseYear: 1990 }],
      });
      await settle();
      expect(q('placed-gap')).toBeNull();
      expect(placedCard(el)).toEqual(['Billie Jean']);
    });

    it('clears both markers on the next TurnStarted', async () => {
      const { el, emit, settle, q, startGame, turn } = await setup();
      await startGame();
      await turn('me');
      emit('PlacementLocked', { playerId: 'me', lowerBoundYear: null, upperBoundYear: 1990 });
      emit('RoundResolved', resolved);
      emit('TimelineChanged', {
        playerId: 'me',
        cards: [resolved.track, { title: 'Mine', artist: 'A', releaseYear: 1990 }],
      });
      await settle();
      await turn('me', 2);
      expect(q('placed-gap')).toBeNull();
      expect(placedCard(el)).toEqual([]);

      emit('PlacementLocked', { playerId: 'me', lowerBoundYear: 1990, upperBoundYear: null });
      emit('RoundResolved', { ...resolved, outcome: 'Incorrect', awardedToPlayerId: null });
      await settle();
      await turn('bot', 3);
      expect(q('placed-gap')).toBeNull();
    });

    it('marks nothing after a GameState snapshot', async () => {
      const { emit, settle, q, startGame, turn } = await setup();
      await startGame();
      await turn('bot');
      emit('PlacementLocked', { playerId: 'bot', lowerBoundYear: 2000, upperBoundYear: null });
      emit('RoundResolved', { ...resolved, outcome: 'Incorrect', awardedToPlayerId: null });
      await settle();
      emit('GameState', snapshot());
      await settle();
      expect(q('placed-gap')).toBeNull();
    });

    it('marks nothing for an unconfirmed pick, which only the picker sees as their guess', async () => {
      const { hub, emit, settle, q, zones, startGame, turn } = await setup();
      await startGame();
      await turn('me');
      zones()[0].click();
      await settle();
      expect(hub.selectPlacement).toHaveBeenCalled();
      expect(q('placed-gap')).toBeNull();
      // The server keeps the pick to itself; the deadline locks it like any other placement.
      emit('PlacementLocked', { playerId: 'me', lowerBoundYear: null, upperBoundYear: 1990 });
      await settle();
      expect(q('placed-gap')!.textContent).toContain('Before 1990');
    });
  });

  describe('in ActivePlayerOnly', () => {
    it("plays only on the active player's device", async () => {
      const { emit, settle, startGame, turn, el } = await setup({ audioMode: 'ActivePlayerOnly' });
      await startGame();

      const play = vi.spyOn(TestBed.inject(AudioOutput), 'play');
      await turn('bot');
      emit('AudioReady', { audioToken: 'tok-1' });
      await settle();
      expect(el.querySelector('app-audio-player')).toBeNull();

      await turn('me', 2);
      emit('AudioReady', { audioToken: 'tok-2' });
      await settle();
      expect(play).toHaveBeenCalledExactlyOnceWith(expect.stringContaining('/api/audio/tok-2'));
    });

    it("a reconnect during someone else's turn mounts no player", async () => {
      const { emit, settle, el } = await setup();
      emit('GameState', {
        ...snapshot({ activePlayerId: 'bot', roundNumber: 2, deadlineUtc: '2099-01-01T00:00:45Z' }),
        audioMode: 'ActivePlayerOnly',
      });
      await settle();

      expect(el.querySelector('app-audio-player')).toBeNull();
    });
  });

  it('shows nothing about the track before RoundResolved', async () => {
    const { emit, settle, startGame, turn, el } = await setup();
    await startGame();
    await turn('me');
    emit('AudioReady', { audioToken: 'tok-1' });
    emit('PlacementLocked', { playerId: 'me', lowerBoundYear: 1990, upperBoundYear: null });
    await settle();

    expect(el.querySelector('[data-testid="outcome"]')).toBeNull();
    expect(el.textContent).not.toContain('Billie Jean');
  });

  it('forwards a guess and a skip to the hub', async () => {
    const { hub, emit, settle, q, startGame, turn } = await setup();
    await startGame();
    await turn('me');
    emit('TokensChanged', { playerId: 'me', tokens: 1 });
    await settle();

    const title = q<HTMLInputElement>('title')!;
    title.value = 'Song';
    title.dispatchEvent(new Event('input'));
    const artist = q<HTMLInputElement>('artist')!;
    artist.value = 'Band';
    artist.dispatchEvent(new Event('input'));
    await settle();
    q('submit-guess')!.click();
    q('skip')!.click();

    expect(hub.submitGuess).toHaveBeenCalledWith({ title: 'Song', artist: 'Band' });
    expect(hub.useSkipToken).toHaveBeenCalled();
  });

  describe('a hub call that fails (the socket is reconnecting)', () => {
    const notSent = new Error("Cannot send data if the connection is not in the 'Connected' State.");

    it('a rejected guess unlocks the guess panel and tells the player', async () => {
      const { hub, store, toasts, settle, q, startGame, turn } = await setup();
      hub.submitGuess.mockRejectedValue(notSent);
      await startGame();
      await turn('me');

      q<HTMLInputElement>('title')!.value = 'Song';
      q<HTMLInputElement>('title')!.dispatchEvent(new Event('input'));
      q<HTMLInputElement>('artist')!.value = 'Band';
      q<HTMLInputElement>('artist')!.dispatchEvent(new Event('input'));
      await settle();
      q('submit-guess')!.click();
      await settle();

      expect(hub.submitGuess).toHaveBeenCalled();
      expect(store.guessSubmitted()).toBe(false);
      expect(q<HTMLInputElement>('title')!.disabled).toBe(false);
      expect(toasts.show).toHaveBeenCalledWith(expect.stringContaining('guess'), { kind: 'error' });
    });

    it('a rejected placement re-enables the timeline and tells the player', async () => {
      const { hub, toasts, settle, q, zones, startGame, turn } = await setup();
      hub.submitPlacement.mockRejectedValue(notSent);
      await startGame();
      await turn('me');

      zones()[1].click();
      await settle();
      q('confirm')!.click();
      await settle();

      expect(hub.submitPlacement).toHaveBeenCalled();
      expect(zones().every((z) => !z.disabled)).toBe(true);
      expect(toasts.show).toHaveBeenCalledWith(expect.stringContaining('placement'), { kind: 'error' });
    });

    it('a pick that is not sent stays quiet: confirming is still the way to place', async () => {
      const { hub, toasts, settle, q, zones, startGame, turn } = await setup();
      hub.selectPlacement.mockRejectedValue(notSent);
      await startGame();
      await turn('me');

      zones()[1].click();
      await settle();

      expect(hub.selectPlacement).toHaveBeenCalled();
      expect(toasts.show).not.toHaveBeenCalled();
      q('confirm')!.click();
      expect(hub.submitPlacement).toHaveBeenCalled();
    });

    it('a rejected skip tells the player', async () => {
      const { hub, toasts, emit, settle, q, startGame, turn } = await setup();
      hub.useSkipToken.mockRejectedValue(notSent);
      await startGame();
      await turn('me');
      emit('TokensChanged', { playerId: 'me', tokens: 1 });
      await settle();

      q('skip')!.click();
      await settle();

      expect(toasts.show).toHaveBeenCalledWith(expect.stringContaining('skip'), { kind: 'error' });
    });
  });

  it('shows that it is reconnecting while the hub connection is', async () => {
    const { hub, settle, q } = await setup();
    expect(q('reconnecting')).toBeNull();

    hub.connectionState.set('reconnecting');
    await settle();
    expect(q('reconnecting')!.textContent).toContain('Reconnecting');

    hub.connectionState.set('connected');
    await settle();
    expect(q('reconnecting')).toBeNull();
  });

  it('keeps the guess locked through a reconnect on the same turn, and a refused repeat locks a fresh tab', async () => {
    const { store, emit, settle, q, startGame, turn } = await setup();
    await startGame();
    await turn('me');
    const guess = async () => {
      q<HTMLInputElement>('title')!.value = 'Song';
      q<HTMLInputElement>('title')!.dispatchEvent(new Event('input'));
      q<HTMLInputElement>('artist')!.value = 'Band';
      q<HTMLInputElement>('artist')!.dispatchEvent(new Event('input'));
      await settle();
      q('submit-guess')!.click();
      await settle();
    };
    await guess();
    expect(store.guessSubmitted()).toBe(true);
    expect(q<HTMLInputElement>('title')!.disabled).toBe(true);

    // SignalR reconnected and the server re-sent the snapshot of the same turn.
    emit('GameState', snapshot({ activePlayerId: 'me', roundNumber: 1, deadlineUtc: '2099-01-01T00:00:45Z' }));
    await settle();
    expect(q<HTMLInputElement>('title')!.disabled).toBe(true);
  });

  it('shows a countdown on the deadline during placement', async () => {
    const { q, startGame, turn } = await setup();
    await startGame();
    await turn('me');
    expect(q('countdown')).not.toBeNull();
  });

  it.each(['me', 'bot'])('restarts the countdown when a skip moves the deadline (%s up)', async (active) => {
    const { fixture, emit, settle, startGame, turn } = await setup();
    await startGame();
    await turn(active);
    const countdown = () => fixture.debugElement.query(By.directive(Countdown)).componentInstance as Countdown;
    expect(countdown().deadlineUtc()).toBe('2099-01-01T00:00:45Z');

    emit('TokensChanged', { playerId: active, tokens: 0 });
    emit('DeadlineChanged', { deadlineUtc: '2099-01-01T00:01:05Z', serverNowUtc: serverNow() });
    await settle();

    expect(countdown().deadlineUtc()).toBe('2099-01-01T00:01:05Z');
    expect(countdown().durationSeconds()).toBe(45);
  });

  it("sizes the countdown from the room's Turn duration, and a reconnect's snapshot restores it", async () => {
    const { fixture, emit, settle, startGame, turn } = await setup();
    const countdown = () => fixture.debugElement.query(By.directive(Countdown)).componentInstance as Countdown;
    emit('TurnDurationChanged', { seconds: 90 });
    await startGame();
    await turn('me');
    expect(countdown().durationSeconds()).toBe(90);

    emit('GameState', {
      ...snapshot({ activePlayerId: 'me', roundNumber: 1, deadlineUtc: '2099-01-01T00:00:45Z' }),
      turnDurationSeconds: 30,
    });
    await settle();

    expect(countdown().durationSeconds()).toBe(30);
  });

  it("shows other players' card counts and tokens", async () => {
    const { el, startGame } = await setup();
    await startGame();
    expect(el.querySelector('[data-testid="scoreboard"]')?.textContent).toContain('BOT');
  });

  it('shows localized GameError messages in a toast and clears them', async () => {
    const { toasts, store, emit, settle } = await setup();
    emit('GameError', { code: GameErrorCode.NotYourTurn, message: 'Not your turn' });
    await settle();

    expect(toasts.show).toHaveBeenCalledWith('It is not your turn.', { kind: 'error' });
    expect(store.lastError()).toBeNull();
  });

  it('shows whose turn it is in the header, but not the room code', async () => {
    const { el, startGame, turn } = await setup();
    await startGame();
    await turn('bot');

    expect(el.querySelector('[data-testid="header-room-code"]')).toBeNull();
    expect(el.querySelector('[data-testid="turn-name"]')?.textContent).toBe('BOT');
  });

  it('leaving the game drops the connection rather than LeaveRoom, which the server refuses once started', async () => {
    const { el, hub, store, navigate, settle, startGame } = await setup();
    await startGame();

    el.querySelector<HTMLButtonElement>('[data-testid="menu-toggle"]')!.click();
    await settle();
    el.querySelector<HTMLButtonElement>('[data-testid="leave"]')!.click();
    await settle();

    expect(hub.leaveRoom).not.toHaveBeenCalled();
    expect(hub.disconnect).toHaveBeenCalledOnce();
    expect(store.myPlayerId()).toBeNull();
    expect(navigate).toHaveBeenCalledWith(['/']);
  });

  it('leaving a paused game gives up the seat with LeaveRoom first, since a Pause holds every seat', async () => {
    const { el, hub, emit, store, navigate, settle, startGame } = await setup();
    await startGame();
    emit('GamePaused', { pausedAtUtc: '2026-01-01T12:00:00Z', serverNowUtc: serverNow() });
    await settle();

    el.querySelector<HTMLButtonElement>('[data-testid="menu-toggle"]')!.click();
    await settle();
    el.querySelector<HTMLButtonElement>('[data-testid="leave"]')!.click();
    await settle();

    expect(hub.leaveRoom).toHaveBeenCalledOnce();
    expect(hub.leaveRoom.mock.invocationCallOrder[0]).toBeLessThan(hub.disconnect.mock.invocationCallOrder[0]);
    expect(store.myPlayerId()).toBeNull();
    expect(navigate).toHaveBeenCalledWith(['/']);
  });

  it('leaving a Solo game gives it up with LeaveRoom first, so the server ends it and removes the room', async () => {
    const { el, hub, emit, navigate, settle } = await setup();
    emit('GameStarted', {
      players: [player('me', 0), { ...player('bot', 1), isBot: true }],
      turnOrder: ['me', 'bot'],
      hostPlayerId: 'me',
      startingCards: [],
    });
    await settle();

    el.querySelector<HTMLButtonElement>('[data-testid="menu-toggle"]')!.click();
    await settle();
    el.querySelector<HTMLButtonElement>('[data-testid="leave"]')!.click();
    await settle();

    expect(hub.leaveRoom).toHaveBeenCalledOnce();
    expect(hub.leaveRoom.mock.invocationCallOrder[0]).toBeLessThan(hub.disconnect.mock.invocationCallOrder[0]);
    expect(navigate).toHaveBeenCalledWith(['/']);
  });

  it('leaving a paused game still goes when LeaveRoom fails', async () => {
    const { el, hub, emit, navigate, settle, startGame } = await setup();
    hub.leaveRoom.mockRejectedValue(new Error('socket down'));
    await startGame();
    emit('GamePaused', { pausedAtUtc: '2026-01-01T12:00:00Z', serverNowUtc: serverNow() });
    await settle();

    el.querySelector<HTMLButtonElement>('[data-testid="menu-toggle"]')!.click();
    await settle();
    el.querySelector<HTMLButtonElement>('[data-testid="leave"]')!.click();
    await settle();

    expect(hub.disconnect).toHaveBeenCalledOnce();
    expect(navigate).toHaveBeenCalledWith(['/']);
  });

  it('navigates to the results after GameEnded, once the last reveal had its moment', async () => {
    const { emit, navigate, fixture } = await setup();
    vi.useFakeTimers();
    emit('GameEnded', { winnerId: 'me', finalStandings: [] });
    fixture.detectChanges();
    expect(navigate).not.toHaveBeenCalled();

    await vi.advanceTimersByTimeAsync(5000);
    expect(navigate).toHaveBeenCalledWith(['/results', 'ABC123']);
  });

  describe("the Host's Pause", () => {
    const PAUSED_AT = '2026-01-01T12:00:00Z';

    it('gives the host a Pause button through the game, from before the first Turn, and nobody else', async () => {
      const { hub, emit, settle, q, startGame, turn } = await setup();
      expect(q('pause')).toBeNull(); // the lobby

      await startGame();
      expect(q('pause')).not.toBeNull(); // the gap before the first Turn
      await turn('bot');
      q<HTMLButtonElement>('pause')!.click();
      expect(hub.pauseGame).toHaveBeenCalledTimes(1);

      emit('HostChanged', { playerId: 'bot' });
      await settle();
      expect(q('pause')).toBeNull();
    });

    it('covers the board with how long it has been paused, no countdown, and Resume for the host only', async () => {
      vi.useFakeTimers({ toFake: ['Date', 'setInterval', 'clearInterval'] });
      vi.setSystemTime(Date.parse(PAUSED_AT) + 252_000);
      const { hub, emit, settle, q, el, startGame, turn } = await setup();
      await startGame();
      await turn('me');

      emit('GamePaused', { pausedAtUtc: PAUSED_AT, serverNowUtc: serverNow() });
      await settle();
      expect(q('paused-overlay')!.textContent).toContain('Paused by the host');
      expect(q('paused-overlay')!.textContent).toContain('The game ends if it stays paused for 30 minutes.');
      expect(q('paused-elapsed')!.textContent).toContain('Paused · 4:12');
      expect(q('pause')).toBeNull();
      expect(q('countdown')).toBeNull();
      expect(el.querySelector('app-timeline h2')!.textContent).toContain('Your timeline'); // still visible
      expect(q<HTMLInputElement>('title')!.disabled).toBe(true);

      vi.advanceTimersByTime(1_000);
      await settle();
      expect(q('paused-elapsed')!.textContent).toContain('Paused · 4:13');

      q<HTMLButtonElement>('resume')!.click();
      expect(hub.resumeGame).toHaveBeenCalledTimes(1);
      emit('HostChanged', { playerId: 'bot' });
      await settle();
      expect(q('resume')).toBeNull();
      expect(q('paused-overlay')).not.toBeNull();
      expect(q('paused-overlay')!.textContent).not.toContain('30 minutes');

      emit('GameResumed', {});
      await settle();
      expect(q('paused-overlay')).toBeNull();
      expect(q('countdown')).not.toBeNull();
    });

    it('announces the pause, and takes the host to Resume and back to Pause after it', async () => {
      const { emit, settle, q, el, startGame, turn } = await setup();
      await startGame();
      await turn('bot');
      expect(document.activeElement).not.toBe(q('pause')); // a game starting takes nobody's focus

      emit('GamePaused', { pausedAtUtc: PAUSED_AT, serverNowUtc: serverNow() });
      await settle();
      expect(el.querySelector('.controls [role="status"]')!.textContent).toContain('The host paused the game.');
      expect(document.activeElement).toBe(q('resume'));

      emit('GameResumed', {});
      await settle();
      expect(el.querySelector('.controls [role="status"]')!.textContent!.trim()).toBe('');
      expect(document.activeElement).toBe(q('pause'));
    });

    it('stops the preview on Pause and plays the fresh one from the start on Resume', async () => {
      const { emit, settle, el, startGame, turn } = await setup();
      await startGame();
      await turn('bot');
      const output = TestBed.inject(AudioOutput);
      const play = vi.spyOn(output, 'play');
      const stop = vi.spyOn(output, 'stop');
      emit('AudioReady', { audioToken: 'tok-1' });
      await settle();

      emit('GamePaused', { pausedAtUtc: PAUSED_AT, serverNowUtc: serverNow() });
      await settle();
      expect(el.querySelector('app-audio-player')).toBeNull();
      expect(stop).toHaveBeenCalledWith(expect.stringContaining('/api/audio/tok-1'));

      emit('GameResumed', {});
      emit('AudioReady', { audioToken: 'tok-2' });
      emit('DeadlineChanged', { deadlineUtc: '2099-01-01T00:00:10Z', serverNowUtc: serverNow() });
      await settle();
      expect(play).toHaveBeenLastCalledWith(expect.stringContaining('/api/audio/tok-2'));
    });

    it('a refresh while paused lands on the overlay, with no preview and no Outcome cue', async () => {
      const { emit, settle, q, el } = await setup();
      TestBed.inject(OutcomeCue);
      const play = vi.spyOn(TestBed.inject(AudioOutput), 'play');
      const cue = vi.spyOn(TestBed.inject(AudioOutput), 'cue');

      emit('GameState', {
        ...snapshot({ activePlayerId: 'me', roundNumber: 2, deadlineUtc: null }),
        audioToken: null,
        pausedAtUtc: PAUSED_AT,
      });
      await settle();

      expect(q('paused-overlay')).not.toBeNull();
      expect(q('resume')).not.toBeNull();
      expect(q('countdown')).toBeNull();
      expect(el.querySelector('app-audio-player')).toBeNull();
      expect(play).not.toHaveBeenCalled();
      expect(cue).not.toHaveBeenCalled();
    });
  });
});


describe('personal volume availability', () => {
  afterEach(() => vi.restoreAllMocks());
  it('remains available with no preview, on an excluded device, between Tracks and during a Pause', async () => {
    const { el, startGame, turn, emit, settle } = await setup({ audioMode: 'ActivePlayerOnly' });
    const volume = () => el.querySelector('app-personal-volume input[type="range"]');
    await startGame();
    expect(volume()).not.toBeNull();
    await turn('bot');
    emit('AudioReady', { audioToken: 'tok' });
    await settle();
    expect(el.querySelector('app-audio-player')).toBeNull();
    expect(volume()).not.toBeNull();
    emit('RoundResolved', resolved);
    await settle();
    expect(volume()).not.toBeNull();
    emit('GamePaused', { pausedAtUtc: new Date().toISOString(), serverNowUtc: serverNow() });
    await settle();
    expect(volume()).not.toBeNull();
    expect(el.querySelector('app-game-header app-personal-volume')).toBeNull();
  });

  it('is one control, attached under the player while the track plays and standalone otherwise', async () => {
    const { el, startGame, turn, emit, settle } = await setup();
    const volumes = () => el.querySelectorAll('app-personal-volume');
    await startGame();
    expect(volumes()).toHaveLength(1);
    expect(volumes()[0].classList).not.toContain('attached');

    await turn('me');
    emit('AudioReady', { audioToken: 'tok' });
    await settle();
    expect(volumes()).toHaveLength(1);
    expect(volumes()[0].classList).toContain('attached');
    expect(volumes()[0].previousElementSibling?.tagName).toBe('APP-AUDIO-PLAYER');

    emit('RoundResolved', resolved);
    await settle();
    expect(volumes()).toHaveLength(1);
    expect(volumes()[0].classList).not.toContain('attached');
  });
});
