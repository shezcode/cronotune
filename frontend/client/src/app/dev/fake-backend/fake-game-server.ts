import { normalizePlayerName } from '../../core/auth/player-name.service';
import { passwordProblem } from '../../core/auth/password-rules';
import { isLegalPlacement } from '../../core/game/placement-intervals';
import {
  AudioMode,
  Card,
  DeckDto,
  FinalStanding,
  GameErrorCode,
  GameErrorCodeValue,
  HubEventMap,
  HubEventName,
  JoinRoomResponse,
  LobbyStateResponse,
  PlayerDto,
  PlayerId,
  RoomCode,
  YearInterval,
} from '../../core/api/contract';
import { FAKE_TRACKS } from './fake-tracks';

/** The presets the real server accepts for the two numeric Room settings. */
export const TURN_DURATION_PRESETS: readonly number[] = [30, 45, 60, 90];
export const TARGET_CARDS_PRESETS: readonly number[] = [5, 10, 15, 20];
const DEFAULT_TURN_DURATION_SECONDS = 45;
const DEFAULT_TARGET_CARDS = 10;

export interface FakeServerOptions {
  /** Specs only: a Turn lasts this long whatever the room's Turn duration says. Unset, the room decides. */
  placementMs?: number;
  betweenRoundsMs: number;
  /** Delay before the bot places on its turn. */
  botThinkMs: number;
  /** Latency added to every fake HTTP response. */
  latencyMs: number;
  random: () => number;
}

export const DEFAULT_FAKE_OPTIONS: FakeServerOptions = {
  betweenRoundsMs: 5_000,
  botThinkMs: 4_000,
  latencyMs: 150,
  random: Math.random,
};

const MAX_TOKENS = 3;
/** Like the server's `ShortestTurnTimeLeft`: the least a resumed Turn gets back. */
const SHORTEST_TURN_LEFT_MS = 10_000;
const BOT: PlayerDto = {
  playerId: 'bot-1',
  displayName: 'Botty',
  turnOrder: 1,
  isConnected: true,
  isReady: true,
};

export const FAKE_DECKS: DeckDto[] = [
  { id: 'deck-es', name: 'Cronotune España', region: 'ES', trackCount: 0 },
  { id: 'deck-en', name: 'Cronotune English', region: 'EN', trackCount: FAKE_TRACKS.length },
];

/** Like the real API, a room seat has its own id, distinct from the guest's identity id (CONTEXT.md). */
export const seatIdOf = (identityId: string): string => `seat-${identityId}`;

export class FakeHttpError extends Error {
  constructor(
    readonly status: number,
    message: string,
  ) {
    super(message);
  }
}

export type FakeSink = <K extends HubEventName>(event: K, payload: HubEventMap[K]) => void;

interface Room {
  code: RoomCode;
  sessionId: string;
  deckId: string;
  targetCards: number;
  turnDurationSeconds: number;
  audioMode: AudioMode;
  players: PlayerDto[];
  /** The creator: the first human to join (the real server seats the creator's identity as host). */
  hostPlayerId: PlayerId | null;
  started: boolean;
  ended: boolean;
  /** Ended because too few seats stayed connected (the server's `Abandoned`), not because someone won. */
  abandoned: boolean;
}

interface Round {
  roundId: string;
  roundNumber: number;
  activePlayerId: PlayerId;
  deadlineUtc: string;
  track: Card;
  audioToken: string;
  /** One guess per track; a skip gives the new track a fresh one (the server resets it with the track). */
  guessed: boolean;
  /** The guess was right; its token is granted (cap permitting) only when the round resolves. */
  guessedRight: boolean;
  skipped: boolean;
  locked: boolean;
  /** The active player's unconfirmed pick, which a skip keeps; the timeout places the card there. */
  pick?: YearInterval;
}

const normalise = (s: string) =>
  s
    .normalize('NFD')
    .replace(/[̀-ͯ]/g, '')
    .toLowerCase()
    .replace(/[^a-z0-9]/g, '');

/** Identity matches emails case-insensitively. */
const accountKey = (email: string) => email.trim().toLowerCase();

/** Like the server's broadcaster: its own clock, stamped on every event with an absolute instant. */
const serverNow = () => new Date().toISOString();

/**
 * Dev-only stand-in for the whole backend: one room, the human plus one bot, the real timings and
 * just enough rules (an interval placement is correct when the year falls inside it).
 *
 * Honest to the contract: no event carries a track's identity before `RoundResolved` (spec §7.2, §9).
 * The current track lives in `round.track`, which is only ever read when resolving.
 */
export class FakeGameServer {
  private room: Room | null = null;
  private sink: FakeSink | null = null;
  private humanId: PlayerId | null = null;

  private deck: Card[] = [];
  private timelines = new Map<PlayerId, Card[]>();
  private tokens = new Map<PlayerId, number>();
  private round: Round | null = null;
  /** Whose turn starts after the gap between turns. */
  private nextUp: PlayerId | null = null;
  /** The Host's Pause: when it began and what the open Turn had left. */
  private paused: { atUtc: string; turnLeftMs: number } | null = null;
  private roundCounter = 0;
  private audioCounter = 0;
  private timers = new Set<ReturnType<typeof setTimeout>>();
  private accounts = new Map<string, { id: string; password: string; displayName: string }>();
  private refreshTokens = new Map<string, { id: string; displayName: string }>();
  private refreshCounter = 0;

  constructor(readonly options: FakeServerOptions = DEFAULT_FAKE_OPTIONS) {}

  // ------------------------------------------------------------------ REST

  /** Like Identity: the email is unique (409) and the password follows the server's rules (400). */
  register(email: string, password: string, displayName: string): void {
    const key = accountKey(email);
    if (this.accounts.has(key)) throw new FakeHttpError(409, 'That email is already registered.');
    const problem = passwordProblem(password);
    if (problem) throw new FakeHttpError(400, problem);
    this.accounts.set(key, { id: `user-${Math.floor(this.options.random() * 1e9)}`, password, displayName });
  }

  /** The account for these credentials; 401 for an unknown email or a wrong password, like the server. */
  login(email: string, password: string): { id: string; email: string; displayName: string } {
    const account = this.accounts.get(accountKey(email));
    if (!account || account.password !== password) throw new FakeHttpError(401, 'Unauthorized');
    return { id: account.id, email, displayName: account.displayName };
  }

  /** A new refresh token for the user, valid until consumed by `refresh` or revoked by `logout`. */
  issueRefreshToken(user: { id: string; displayName: string }): string {
    const token = `refresh-${user.id}-${++this.refreshCounter}`;
    this.refreshTokens.set(token, { id: user.id, displayName: user.displayName });
    return token;
  }

  /** Rotation, like the server: the token is consumed, so a replay is 401 like an unknown one. */
  refresh(refreshToken: string): { user: { id: string; displayName: string }; refreshToken: string } {
    const user = this.refreshTokens.get(refreshToken);
    if (!user) throw new FakeHttpError(401, 'Unauthorized');
    this.refreshTokens.delete(refreshToken);
    return { user, refreshToken: this.issueRefreshToken(user) };
  }

  /** Idempotent, like the server. */
  logout(refreshToken: string): void {
    this.refreshTokens.delete(refreshToken);
  }

  /** Without a deck, the default: the first `EN` one by name, like the server. */
  createRoom(
    deckId: string | undefined,
    targetCards: number = DEFAULT_TARGET_CARDS,
  ): { roomCode: RoomCode; sessionId: string } {
    deckId ??= (FAKE_DECKS.find((d) => d.region === 'EN') ?? FAKE_DECKS[0]).id;
    if (!FAKE_DECKS.some((d) => d.id === deckId)) throw new FakeHttpError(404, 'Unknown deck');
    this.dispose();
    this.room = {
      code: Array.from({ length: 6 }, () => 'ABCDEFGHJKLMNPQRSTUVWXYZ23456789'[this.int(32)]).join(''),
      sessionId: `session-${Math.floor(this.options.random() * 1e6)}`,
      deckId,
      targetCards,
      turnDurationSeconds: DEFAULT_TURN_DURATION_SECONDS,
      audioMode: 'AllDevices',
      players: [],
      hostPlayerId: null,
      started: false,
      ended: false,
      abandoned: false,
    };
    return { roomCode: this.room.code, sessionId: this.room.sessionId };
  }

  joinRoom(code: RoomCode, identityId: string, displayName: string): JoinRoomResponse {
    const room = this.requireRoom(code);
    const playerId = seatIdOf(identityId);
    if (!room.players.some((p) => p.playerId === playerId)) {
      if (room.started) throw new FakeHttpError(409, 'Game already started');
      this.humanId ??= playerId;
      room.hostPlayerId ??= playerId;
      room.players.push({
        playerId,
        displayName,
        turnOrder: room.players.length === 0 ? 0 : room.players.length + 1,
        isConnected: true,
        isReady: room.hostPlayerId === playerId, // the host is ready from seating (spec §7.1)
      });
      if (!room.players.some((p) => p.playerId === BOT.playerId)) room.players.push({ ...BOT });
    }
    return {
      sessionId: room.sessionId,
      playerId,
      hostPlayerId: room.hostPlayerId,
      players: this.sortedPlayers(),
      audioMode: room.audioMode,
      deckId: room.deckId,
      turnDurationSeconds: room.turnDurationSeconds,
      targetCards: room.targetCards,
    };
  }

  lobbyState(code: RoomCode): LobbyStateResponse {
    const room = this.requireRoom(code);
    const deck = FAKE_DECKS.find((d) => d.id === room.deckId)!;
    return {
      roomCode: room.code,
      sessionId: room.sessionId,
      status: room.abandoned ? 'Abandoned' : room.ended ? 'Finished' : room.started ? 'InProgress' : 'Lobby',
      deck: { id: deck.id, name: deck.name, region: deck.region },
      targetCards: room.targetCards,
      turnDurationSeconds: room.turnDurationSeconds,
      audioMode: room.audioMode,
      hostPlayerId: room.hostPlayerId,
      players: this.sortedPlayers(),
    };
  }

  // ------------------------------------------------------------------ hub

  attach(sink: FakeSink): void {
    this.sink = sink;
  }

  detach(): void {
    this.sink = null;
    // Like the server: a dropped connection only marks the seat disconnected (nobody is left to tell).
    const me = this.room?.players.find((p) => p.playerId === this.humanId);
    if (me) me.isConnected = false;
  }

  joinHub(roomCode: RoomCode, playerId: PlayerId): void {
    const room = this.room;
    if (!room || room.code !== roomCode.toUpperCase() || !room.players.some((p) => p.playerId === playerId)) {
      return this.error(GameErrorCode.NoSuchSeat, 'There is no such room (the fake server forgets on restart).');
    }
    const me = room.players.find((p) => p.playerId === playerId)!;
    const wasConnected = me.isConnected;
    me.isConnected = true;
    this.humanId = playerId;
    // The server announces a returning seat, then rebuilds the caller's lobby or board (spec §7.6).
    if (!room.started) {
      this.emit('PlayerJoined', { playerId, displayName: me.displayName, turnOrder: me.turnOrder });
    }
    if (!wasConnected) this.emit('PlayerConnectionChanged', { playerId, isConnected: true });
    this.sendSnapshot();
  }

  leaveHub(playerId: PlayerId): void {
    const room = this.room;
    if (!room) return;
    // Like the server: once started, only a Pause lets a player leave on purpose, since it holds every seat.
    if (room.started) {
      if (this.paused && !room.ended) this.removeFromGame(playerId);
      return;
    }
    room.players = room.players.filter((p) => p.playerId !== playerId);
    this.emit('PlayerLeft', { playerId });
  }

  setDisplayName(playerId: PlayerId, displayName: string): void {
    const room = this.room;
    const me = room?.players.find((p) => p.playerId === playerId);
    if (!room || !me)
      return this.error(GameErrorCode.NoSuchSeat, 'You no longer have a seat in this room.');
    if (room.started) return this.alreadyStarted();
    const name = normalizePlayerName(displayName);
    if (!name) {
      return this.error(
        GameErrorCode.InvalidDisplayName,
        'Use 2–32 characters without control characters for your name.',
      );
    }
    if (me.displayName === name) return;
    me.displayName = name;
    this.emit('PlayerNameChanged', { playerId, displayName: name });
  }

  setReady(playerId: PlayerId, ready: boolean): void {
    const room = this.room;
    const me = room?.players.find((p) => p.playerId === playerId);
    if (!room || !me) return this.error(GameErrorCode.NoSuchSeat, 'You no longer have a seat in this room.');
    if (room.started) return this.alreadyStarted();
    // Like the real server: the host is ready from seating, so their SetReady changes nothing and says nothing.
    if (room.hostPlayerId === playerId) return;
    me.isReady = ready;
    this.emit('PlayerReadyChanged', { playerId, ready });
  }

  setAudioMode(playerId: PlayerId, mode: AudioMode): void {
    const room = this.room;
    if (!room) return this.error(GameErrorCode.NoSuchSeat, 'You no longer have a seat in this room.');
    if (room.started) return this.alreadyStarted();
    if (room.hostPlayerId !== playerId) {
      return this.error(GameErrorCode.NotHost, 'Only the host can change the audio mode.');
    }
    if (room.audioMode === mode) return;
    room.audioMode = mode;
    this.emit('AudioModeChanged', { mode });
  }

  setDeck(playerId: PlayerId, deckId: string): void {
    const room = this.room;
    if (!room) return this.error(GameErrorCode.NoSuchSeat, 'You no longer have a seat in this room.');
    if (room.started) return this.alreadyStarted();
    if (room.hostPlayerId !== playerId) {
      return this.error(GameErrorCode.NotHost, 'Only the host can change the deck.');
    }
    if (room.deckId === deckId) return;
    if (!FAKE_DECKS.some((d) => d.id === deckId)) {
      return this.error(GameErrorCode.InvalidDeck, 'Choose one of the decks on offer.');
    }
    room.deckId = deckId;
    this.emit('DeckChanged', { deckId });
  }

  setTurnDuration(playerId: PlayerId, seconds: number): void {
    const room = this.room;
    if (!room) return this.error(GameErrorCode.NoSuchSeat, 'You no longer have a seat in this room.');
    if (!TURN_DURATION_PRESETS.includes(seconds)) {
      return this.error(GameErrorCode.InvalidTurnDuration, 'Choose 30, 45, 60 or 90 seconds.');
    }
    if (room.started) return this.alreadyStarted();
    if (room.hostPlayerId !== playerId) {
      return this.error(GameErrorCode.NotHost, 'Only the host can change the turn duration.');
    }
    if (room.turnDurationSeconds === seconds) return;
    room.turnDurationSeconds = seconds;
    this.emit('TurnDurationChanged', { seconds });
  }

  setTargetCards(playerId: PlayerId, targetCards: number): void {
    const room = this.room;
    if (!room) return this.error(GameErrorCode.NoSuchSeat, 'You no longer have a seat in this room.');
    if (!TARGET_CARDS_PRESETS.includes(targetCards)) {
      return this.error(GameErrorCode.InvalidTargetCards, 'Choose 5, 10, 15 or 20 cards.');
    }
    if (room.started) return this.alreadyStarted();
    if (room.hostPlayerId !== playerId) {
      return this.error(GameErrorCode.NotHost, 'Only the host can change the target cards.');
    }
    if (room.targetCards === targetCards) return;
    room.targetCards = targetCards;
    this.emit('TargetCardsChanged', { targetCards });
  }

  startGame(playerId: PlayerId): void {
    const room = this.room;
    if (!room) return this.error(GameErrorCode.NoSuchSeat, 'You no longer have a seat in this room.');
    if (room.started) return this.alreadyStarted();
    const sorted = this.sortedPlayers();
    if (room.hostPlayerId !== playerId) return this.error(GameErrorCode.NotHost, 'Only the host can start the game.');
    if (sorted.length < 2) return this.error(GameErrorCode.NotEnoughPlayers, 'A game needs at least 2 players.');
    if (sorted.some((p) => !p.isConnected || !p.isReady)) {
      return this.error(GameErrorCode.PlayersNotReady, 'Every player must be connected and ready.');
    }

    room.started = true;
    this.deck = this.shuffle([...FAKE_TRACKS]);
    this.timelines = new Map(sorted.map((p) => [p.playerId, [this.draw()]]));
    this.tokens = new Map(sorted.map((p) => [p.playerId, 0]));

    this.emit('GameStarted', {
      players: sorted,
      turnOrder: sorted.map((p) => p.playerId),
      hostPlayerId: room.hostPlayerId,
      startingCards: sorted.map((p) => ({ playerId: p.playerId, card: this.timelines.get(p.playerId)![0] })),
    });
    this.startTurn(sorted[0].playerId);
  }

  submitGuess(playerId: PlayerId, title: string, artist: string): void {
    // Like the hub: both fields, 1-200 characters, checked before any game rule.
    const isGuessText = (text: string) => text.trim() !== '' && text.length <= 200;
    if (!isGuessText(title) || !isGuessText(artist)) {
      return this.error(GameErrorCode.InvalidGuess, 'Title and artist must each contain 1–200 characters.');
    }
    const round = this.activeRound(playerId, GameErrorCode.GuessNotAllowed);
    if (!round) return;
    if (round.guessed) return this.error(GameErrorCode.GuessAlreadySubmitted, 'You have already guessed this track.');

    round.guessed = true;
    // Right or wrong, nothing is announced until the round resolves (spec §7.2).
    round.guessedRight =
      normalise(title) === normalise(round.track.title) && normalise(artist) === normalise(round.track.artist);
  }

  useSkipToken(playerId: PlayerId): void {
    const round = this.activeRound(playerId, GameErrorCode.SkipNotAllowed);
    if (!round) return;
    const held = this.tokens.get(playerId) ?? 0;
    if (round.skipped || held < 1) {
      return this.error(GameErrorCode.SkipNotAllowed, 'Skipping needs a token and is allowed once per turn.');
    }

    // A skip is TokensChanged, AudioReady then DeadlineChanged, on the same round: no TurnStarted, same roundId.
    this.tokens.set(playerId, held - 1);
    this.emit('TokensChanged', { playerId, tokens: held - 1 });
    this.deck.push(round.track); // back to the bottom of the deck
    round.track = this.draw();
    round.skipped = true;
    round.guessed = false;
    round.guessedRight = false;
    round.audioToken = this.newAudioToken();
    this.emit('AudioReady', { audioToken: round.audioToken });
    // The new track gets the full turn duration; the pick, if any, stays.
    round.deadlineUtc = this.deadlineFromNow();
    this.after(this.turnMs(), () => this.autoPlace(round, false));
    this.emit('DeadlineChanged', { deadlineUtc: round.deadlineUtc, serverNowUtc: serverNow() });
  }

  submitPlacement(playerId: PlayerId, claim: YearInterval): void {
    // Like the hub: an inverted interval is refused before any seat or turn check.
    if (claim.lowerBoundYear !== null && claim.upperBoundYear !== null && claim.lowerBoundYear > claim.upperBoundYear) {
      return this.error(GameErrorCode.InvalidPlacement, 'Submit a valid year interval.');
    }
    const round = this.activeRound(playerId, GameErrorCode.PlacementNotAllowed);
    if (!round) return;
    if (!isLegalPlacement(this.timelines.get(playerId)!, claim)) {
      return this.error(GameErrorCode.InvalidPlacement, 'Choose a gap between adjacent cards or an edge of your timeline.');
    }
    this.resolve(round, claim);
  }

  /** Like the hub: kept for the deadline, nothing published. */
  selectPlacement(playerId: PlayerId, claim: YearInterval): void {
    if (claim.lowerBoundYear !== null && claim.upperBoundYear !== null && claim.lowerBoundYear > claim.upperBoundYear) {
      return this.error(GameErrorCode.InvalidPlacement, 'Submit a valid year interval.');
    }
    const round = this.activeRound(playerId, GameErrorCode.PlacementNotAllowed);
    if (!round) return;
    if (!isLegalPlacement(this.timelines.get(playerId)!, claim)) {
      return this.error(GameErrorCode.InvalidPlacement, 'Choose a gap between adjacent cards or an edge of your timeline.');
    }
    round.pick = claim;
  }

  /** Like the server: the host stops every clock; the open round, its skip and its pick are kept. */
  pauseGame(playerId: PlayerId): void {
    const room = this.room;
    if (!room) return this.error(GameErrorCode.NoSuchSeat, 'You no longer have a seat in this room.');
    if (room.hostPlayerId !== playerId) return this.error(GameErrorCode.NotHost, 'Only the host can pause the game.');
    if (!room.started || room.ended) {
      return this.error(GameErrorCode.PauseNotAllowed, 'Only a game in progress can be paused.');
    }
    if (this.paused) return this.pausedError();
    this.timers.forEach(clearTimeout);
    this.timers.clear();
    const open = this.round && !this.round.locked ? this.round : null;
    this.paused = {
      atUtc: new Date().toISOString(),
      turnLeftMs: open ? Math.max(0, Date.parse(open.deadlineUtc) - Date.now()) : 0,
    };
    this.emit('GamePaused', { pausedAtUtc: this.paused.atUtc, serverNowUtc: serverNow() });
  }

  /** Like the server: a Turn gets back what it had left (at least 10 s) and a fresh preview; a gap starts over. */
  resumeGame(playerId: PlayerId): void {
    const room = this.room;
    if (!room) return this.error(GameErrorCode.NoSuchSeat, 'You no longer have a seat in this room.');
    if (room.hostPlayerId !== playerId) return this.error(GameErrorCode.NotHost, 'Only the host can resume the game.');
    const paused = this.paused;
    if (!paused) return this.error(GameErrorCode.NotPaused, 'The game is not paused.');
    this.paused = null;
    this.emit('GameResumed', {});
    const round = this.round && !this.round.locked ? this.round : null;
    if (!round) {
      const next = this.nextUp;
      if (next) this.after(this.options.betweenRoundsMs, () => this.startTurn(next));
      return;
    }
    const left = Math.max(paused.turnLeftMs, SHORTEST_TURN_LEFT_MS);
    round.deadlineUtc = new Date(Date.now() + left).toISOString();
    round.audioToken = this.newAudioToken();
    this.emit('AudioReady', { audioToken: round.audioToken });
    this.emit('DeadlineChanged', { deadlineUtc: round.deadlineUtc, serverNowUtc: serverNow() });
    if (round.activePlayerId === BOT.playerId) {
      this.after(Math.min(this.options.botThinkMs, left), () => this.autoPlace(round, true));
    }
    this.after(left, () => this.autoPlace(round, false));
  }

  /** Like the server, but seat ids here are derived from the identity, so they survive the return. */
  returnToLobby(playerId: PlayerId): void {
    const room = this.room;
    if (!room) return this.error(GameErrorCode.NoSuchSeat, 'You no longer have a seat in this room.');
    if (!room.ended) return this.error(GameErrorCode.GameNotOver, 'The game is not over yet.');
    if (room.hostPlayerId !== playerId) {
      return this.error(GameErrorCode.NotHost, 'Only the host can return the room to the lobby.');
    }
    this.dispose();
    room.sessionId = `session-${Math.floor(this.options.random() * 1e6)}`;
    room.started = room.ended = room.abandoned = false;
    // The human's seat waits for their next JoinRoom, ready only as host; the fake lobby always has its bot.
    room.players = [
      ...room.players
        .filter((p) => p.isConnected && p.playerId !== BOT.playerId)
        .map((p) => ({ ...p, isConnected: false, isReady: p.playerId === playerId })),
      { ...BOT },
    ];
    this.timelines.clear();
    this.tokens.clear();
    this.emit('ReturnedToLobby', {});
  }

  /**
   * Stands in for a seat's 2-minute reconnect grace running out (spec §7.6), which no timer here waits for:
   * `PlayerLeft`, `HostChanged` when it was the host's, and `GameEnded` with no winner and no standings once
   * fewer than two seats stay connected. Like the server, nothing runs out while paused. Dev and test trigger only.
   */
  expireGrace(playerId: PlayerId): void {
    if (!this.paused) this.removeFromGame(playerId);
  }

  /** A seat leaves a started game for good; while paused the seats held for players away still count. */
  private removeFromGame(playerId: PlayerId): void {
    const room = this.room;
    const gone = room?.players.find((p) => p.playerId === playerId);
    if (!room || !gone || !room.started || room.ended) return;

    room.players = room.players.filter((p) => p !== gone);
    this.timelines.delete(playerId);
    this.tokens.delete(playerId);
    this.emit('PlayerLeft', { playerId });
    if (room.hostPlayerId === playerId) {
      room.hostPlayerId = this.sortedPlayers().find((p) => p.isConnected)?.playerId ?? null;
      this.emit('HostChanged', { playerId: room.hostPlayerId });
    }
    if (room.players.filter((p) => this.paused || p.isConnected).length < 2) {
      // Abandoned: nothing is scored, and the turn clock stops.
      this.dispose();
      room.ended = true;
      room.abandoned = true;
      this.emit('GameEnded', { winnerId: null, finalStandings: [] });
    }
  }

  dispose(): void {
    this.timers.forEach(clearTimeout);
    this.timers.clear();
    this.round = null;
    this.nextUp = null;
    this.paused = null;
  }

  // ------------------------------------------------------------------ rules

  private startTurn(playerId: PlayerId): void {
    this.nextUp = null;
    const roundNumber = ++this.roundCounter;
    this.round = {
      roundId: `round-${roundNumber}`,
      roundNumber,
      activePlayerId: playerId,
      deadlineUtc: this.deadlineFromNow(),
      track: this.draw(),
      audioToken: this.newAudioToken(),
      guessed: false,
      guessedRight: false,
      skipped: false,
      locked: false,
    };
    const round = this.round;
    this.emit('TurnStarted', {
      roundId: round.roundId,
      activePlayerId: playerId,
      roundNumber,
      deadlineUtc: round.deadlineUtc,
      serverNowUtc: serverNow(),
    });
    this.emit('AudioReady', { audioToken: round.audioToken });

    if (playerId === BOT.playerId) {
      this.after(this.options.botThinkMs, () => this.autoPlace(round, true));
    }
    this.after(this.turnMs(), () => this.autoPlace(round, false));
  }

  /** A full turn duration from now: a turn's deadline, and a skip's restarted one. */
  private deadlineFromNow(): string {
    return new Date(Date.now() + this.turnMs()).toISOString();
  }

  private turnMs(): number {
    return this.options.placementMs ?? this.room!.turnDurationSeconds * 1000;
  }

  /** Bot move, or the Turn duration's timeout: the player's unconfirmed pick, else "after the latest card" (spec §2.4). */
  private autoPlace(round: Round, bot: boolean): void {
    if (this.round !== round || round.locked) return;
    // A timeout from before a skip: the restarted deadline has its own.
    if (!bot && Date.now() < Date.parse(round.deadlineUtc)) return;
    if (!bot && round.pick) return this.resolve(round, round.pick);
    const timeline = this.timelines.get(round.activePlayerId)!;
    const zones = bot
      ? Array.from({ length: timeline.length + 1 }, (_, i) => i)
      : [timeline.length];
    const gap = zones[this.int(zones.length)];
    const years = timeline.map((c) => c.releaseYear).sort((a, b) => a - b);
    this.resolve(round, {
      lowerBoundYear: gap === 0 ? null : years[gap - 1],
      upperBoundYear: gap === years.length ? null : years[gap],
    });
  }

  private resolve(round: Round, claim: YearInterval): void {
    round.locked = true;
    const playerId = round.activePlayerId;
    this.emit('PlacementLocked', { playerId, ...claim });

    const year = round.track.releaseYear;
    const correct =
      (claim.lowerBoundYear === null || claim.lowerBoundYear <= year) &&
      (claim.upperBoundYear === null || year <= claim.upperBoundYear);
    // Like the server: a right guess earns its token here, capped now, and TokensChanged follows the reveal.
    const held = this.tokens.get(playerId) ?? 0;
    const tokenAwarded = round.guessedRight && held < MAX_TOKENS;
    this.emit('RoundResolved', {
      roundId: round.roundId,
      track: round.track,
      outcome: correct ? 'Correct' : 'Incorrect',
      awardedToPlayerId: correct ? playerId : null,
      tokenAwarded,
    });
    if (tokenAwarded) {
      this.tokens.set(playerId, held + 1);
      this.emit('TokensChanged', { playerId, tokens: held + 1 });
    }
    if (correct) {
      const cards = [...this.timelines.get(playerId)!, round.track].sort((a, b) => a.releaseYear - b.releaseYear);
      this.timelines.set(playerId, cards);
      this.emit('TimelineChanged', { playerId, cards });
    } else {
      this.deck.unshift(round.track); // fake only: a missed card is recycled so the 15-track deck lasts
    }

    if (this.cardCount(playerId) >= this.room!.targetCards) return this.endGame(playerId);
    // Like the server: an empty pile ends the game as soon as the round resolves, not at the next turn.
    if (this.deck.length === 0) return this.endGame(this.leader());
    const order = this.sortedPlayers().map((p) => p.playerId);
    const next = order[(order.indexOf(playerId) + 1) % order.length];
    this.nextUp = next;
    this.after(this.options.betweenRoundsMs, () => this.startTurn(next));
  }

  private endGame(winnerId: PlayerId | null): void {
    this.room!.ended = true;
    this.round = null;
    this.emit('GameEnded', { winnerId, finalStandings: this.standings(winnerId) });
  }

  /** Like the server: the winner first, then most cards; equal counts share a rank and the next rank skips them. */
  private standings(winnerId: PlayerId | null): FinalStanding[] {
    const count = (p: PlayerDto) => this.cardCount(p.playerId);
    const ordered = this.sortedPlayers().sort(
      (a, b) => Number(b.playerId === winnerId) - Number(a.playerId === winnerId) || count(b) - count(a),
    );
    let rank = 1;
    return ordered.map((p, i) => {
      if (i > 0 && (ordered[i - 1].playerId === winnerId || count(p) !== count(ordered[i - 1]))) rank = i + 1;
      return { playerId: p.playerId, cards: count(p), finalRank: rank };
    });
  }

  /** Fake only: the single leader if the small deck runs dry, `null` when the lead is tied. */
  private leader(): PlayerId | null {
    const players = this.sortedPlayers();
    const most = Math.max(...players.map((p) => this.cardCount(p.playerId)));
    const leaders = players.filter((p) => this.cardCount(p.playerId) === most);
    return leaders.length === 1 ? leaders[0].playerId : null;
  }

  private sendSnapshot(): void {
    // Between turns (resolved, next TurnStarted pending) the real server has no current round.
    const round = this.round && !this.round.locked ? this.round : null;
    const order = this.sortedPlayers();
    this.emit('GameState', {
      players: order,
      turnOrder: order.map((p) => p.playerId),
      hostPlayerId: this.room!.hostPlayerId,
      tokens: Object.fromEntries(order.map((p) => [p.playerId, this.tokens.get(p.playerId) ?? 0])),
      timelines: this.room!.started
        ? order.map((p) => ({ playerId: p.playerId, cards: this.timelines.get(p.playerId) ?? [] }))
        : [],
      currentRound: round && {
        activePlayerId: round.activePlayerId,
        roundNumber: round.roundNumber,
        deadlineUtc: this.paused ? null : round.deadlineUtc,
      },
      audioToken: this.paused ? null : (round?.audioToken ?? null),
      pausedAtUtc: this.paused?.atUtc ?? null,
      audioMode: this.room!.audioMode,
      deckId: this.room!.deckId,
      turnDurationSeconds: this.room!.turnDurationSeconds,
      targetCards: this.room!.targetCards,
      serverNowUtc: serverNow(),
    });
  }

  // ------------------------------------------------------------------ helpers

  /** The open round for the active player, or the server's error: `notAllowed` when none is open, else NotYourTurn. */
  private activeRound(playerId: PlayerId, notAllowed: GameErrorCodeValue): Round | null {
    if (this.paused) {
      this.pausedError();
      return null;
    }
    const round = this.round;
    if (!round || round.locked) {
      this.error(notAllowed, 'That is not allowed right now.');
      return null;
    }
    if (round.activePlayerId !== playerId) {
      this.error(GameErrorCode.NotYourTurn, 'Only the active player can do that.');
      return null;
    }
    return round;
  }

  private requireRoom(code: RoomCode): Room {
    if (!this.room || this.room.code !== code.toUpperCase()) throw new FakeHttpError(404, 'Room not found');
    return this.room;
  }

  private cardCount(playerId: PlayerId): number {
    return this.timelines.get(playerId)!.length;
  }

  private sortedPlayers(): PlayerDto[] {
    return [...(this.room?.players ?? [])].sort((a, b) => a.turnOrder - b.turnOrder);
  }

  private draw(): Card {
    return this.deck.shift()!;
  }

  private emit: FakeSink = (event, payload) => this.sink?.(event, payload);

  private pausedError(): void {
    this.error(GameErrorCode.GamePaused, 'The host has paused the game.');
  }

  private alreadyStarted(): void {
    this.error(GameErrorCode.GameAlreadyStarted, 'The game has already started.');
  }

  private error(code: GameErrorCodeValue, message: string): void {
    this.emit('GameError', { code, message });
  }

  private after(ms: number, action: () => void): void {
    const handle = setTimeout(() => {
      this.timers.delete(handle);
      action();
    }, ms);
    this.timers.add(handle);
  }

  private newAudioToken(): string {
    return `audio-${++this.audioCounter}-${this.int(1e9)}`;
  }

  private int(max: number): number {
    return Math.floor(this.options.random() * max);
  }

  private shuffle<T>(items: T[]): T[] {
    for (let i = items.length - 1; i > 0; i--) {
      const j = this.int(i + 1);
      [items[i], items[j]] = [items[j], items[i]];
    }
    return items;
  }
}
