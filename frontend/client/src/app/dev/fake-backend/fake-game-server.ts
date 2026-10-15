import { isLegalPlacement } from '../../core/game/placement-intervals';
import {
  Card,
  DeckDto,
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

export interface FakeServerOptions {
  placementMs: number;
  betweenRoundsMs: number;
  /** Delay before the bot places on its turn. */
  botThinkMs: number;
  /** Latency added to every fake HTTP response. */
  latencyMs: number;
  random: () => number;
}

export const DEFAULT_FAKE_OPTIONS: FakeServerOptions = {
  placementMs: 45_000,
  betweenRoundsMs: 5_000,
  botThinkMs: 4_000,
  latencyMs: 150,
  random: Math.random,
};

const MAX_TOKENS = 3;
const BOT: PlayerDto = {
  playerId: 'bot-1',
  displayName: 'Botty',
  turnOrder: 1,
  isConnected: true,
  isReady: true,
};

export const FAKE_DECKS: DeckDto[] = [
  { id: 'deck-es', name: 'Hitster España', region: 'ES', trackCount: 0 },
  { id: 'deck-en', name: 'Hitster English', region: 'EN', trackCount: FAKE_TRACKS.length },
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
  players: PlayerDto[];
  /** The creator: the first human to join (the real server seats the creator's identity as host). */
  hostPlayerId: PlayerId | null;
  started: boolean;
  ended: boolean;
}

interface Round {
  roundId: string;
  roundNumber: number;
  activePlayerId: PlayerId;
  deadlineUtc: string;
  track: Card;
  audioToken: string;
  guessedRight: boolean;
  skipped: boolean;
  locked: boolean;
}

const normalise = (s: string) =>
  s
    .normalize('NFD')
    .replace(/[̀-ͯ]/g, '')
    .toLowerCase()
    .replace(/[^a-z0-9]/g, '');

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
  private roundCounter = 0;
  private audioCounter = 0;
  private timers = new Set<ReturnType<typeof setTimeout>>();

  constructor(readonly options: FakeServerOptions = DEFAULT_FAKE_OPTIONS) {}

  // ------------------------------------------------------------------ REST

  createRoom(deckId: string, targetCards: number): { roomCode: RoomCode; sessionId: string } {
    if (!FAKE_DECKS.some((d) => d.id === deckId)) throw new FakeHttpError(404, 'Unknown deck');
    this.dispose();
    this.room = {
      code: Array.from({ length: 6 }, () => 'ABCDEFGHJKLMNPQRSTUVWXYZ23456789'[this.int(32)]).join(''),
      sessionId: `session-${Math.floor(this.options.random() * 1e6)}`,
      deckId,
      targetCards,
      players: [],
      hostPlayerId: null,
      started: false,
      ended: false,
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
    return { sessionId: room.sessionId, playerId, hostPlayerId: room.hostPlayerId, players: this.sortedPlayers() };
  }

  lobbyState(code: RoomCode): LobbyStateResponse {
    const room = this.requireRoom(code);
    const deck = FAKE_DECKS.find((d) => d.id === room.deckId)!;
    return {
      roomCode: room.code,
      sessionId: room.sessionId,
      status: room.ended ? 'Finished' : room.started ? 'InProgress' : 'Lobby',
      deck: { id: deck.id, name: deck.name, region: deck.region },
      targetCards: room.targetCards,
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
  }

  joinHub(roomCode: RoomCode, playerId: PlayerId): void {
    const room = this.room;
    if (!room || room.code !== roomCode.toUpperCase() || !room.players.some((p) => p.playerId === playerId)) {
      return this.error('RoomNotFound', 'That room does not exist (the fake server forgets on restart).');
    }
    const me = room.players.find((p) => p.playerId === playerId)!;
    me.isConnected = true;
    this.humanId = playerId;
    if (room.started && this.round) return this.sendSnapshot();
    this.emit('PlayerJoined', { playerId, displayName: me.displayName, turnOrder: me.turnOrder });
  }

  leaveHub(playerId: PlayerId): void {
    const room = this.room;
    if (!room || room.started) return;
    room.players = room.players.filter((p) => p.playerId !== playerId);
    this.emit('PlayerLeft', { playerId });
  }

  setReady(playerId: PlayerId, ready: boolean): void {
    const room = this.room;
    const me = room?.players.find((p) => p.playerId === playerId);
    if (!room || !me || room.started) return this.error('InvalidState', 'Ready can only change in the lobby.');
    // Like the real server: the host is ready from seating, so their SetReady changes nothing and says nothing.
    if (room.hostPlayerId === playerId) return;
    me.isReady = ready;
    this.emit('PlayerReadyChanged', { playerId, ready });
  }

  startGame(playerId: PlayerId): void {
    const room = this.room;
    if (!room || room.started) return this.error('InvalidState', 'The game cannot be started.');
    const sorted = this.sortedPlayers();
    if (room.hostPlayerId !== playerId) return this.error('NotHost', 'Only the host can start the game.');
    if (sorted.filter((p) => p.isReady).length < 2) return this.error('NotReady', 'Need at least 2 ready players.');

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
    const round = this.activeRound(playerId);
    if (!round) return;
    round.guessedRight = normalise(title) === normalise(round.track.title) && normalise(artist) === normalise(round.track.artist);
  }

  useSkipToken(playerId: PlayerId): void {
    const round = this.activeRound(playerId);
    if (!round) return;
    if (round.skipped) return this.error('AlreadySkipped', 'Only one skip per turn.');
    if ((this.tokens.get(playerId) ?? 0) < 1) return this.error('NoTokens', 'You have no skip tokens.');

    this.tokens.set(playerId, this.tokens.get(playerId)! - 1);
    this.emit('TokensChanged', { playerId, tokens: this.tokens.get(playerId)! });
    this.deck.push(round.track); // back to the bottom of the deck
    round.track = this.draw();
    round.skipped = true;
    round.guessedRight = false;
    round.audioToken = this.newAudioToken();
    this.emit('AudioReady', { audioToken: round.audioToken });
  }

  submitPlacement(playerId: PlayerId, claim: YearInterval): void {
    const round = this.activeRound(playerId);
    if (!round) return;
    if (!isLegalPlacement(this.timelines.get(playerId)!, claim)) {
      return this.error('IllegalPlacement', 'That placement is not one of your timeline gaps.');
    }
    this.resolve(round, claim);
  }

  dispose(): void {
    this.timers.forEach(clearTimeout);
    this.timers.clear();
    this.round = null;
  }

  // ------------------------------------------------------------------ rules

  private startTurn(playerId: PlayerId): void {
    if (this.deck.length === 0) return this.endGame(this.leader());
    const roundNumber = ++this.roundCounter;
    const deadline = new Date(Date.now() + this.options.placementMs);
    this.round = {
      roundId: `round-${roundNumber}`,
      roundNumber,
      activePlayerId: playerId,
      deadlineUtc: deadline.toISOString(),
      track: this.draw(),
      audioToken: this.newAudioToken(),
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
    });
    this.emit('AudioReady', { audioToken: round.audioToken });

    if (playerId === BOT.playerId) {
      this.after(this.options.botThinkMs, () => this.autoPlace(round, true));
    }
    this.after(this.options.placementMs, () => this.autoPlace(round, false));
  }

  /** Bot move, or the 45 s timeout: "after the latest card" counts as a normal attempt (spec §2.4). */
  private autoPlace(round: Round, bot: boolean): void {
    if (this.round !== round || round.locked) return;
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
    const tokenAwarded = round.guessedRight && (this.tokens.get(playerId) ?? 0) < MAX_TOKENS;

    this.emit('RoundResolved', {
      roundId: round.roundId,
      track: round.track,
      outcome: correct ? 'Correct' : 'Incorrect',
      awardedToPlayerId: correct ? playerId : null,
      tokenAwarded,
    });
    if (tokenAwarded) {
      this.tokens.set(playerId, this.tokens.get(playerId)! + 1);
      this.emit('TokensChanged', { playerId, tokens: this.tokens.get(playerId)! });
    }
    if (correct) {
      const cards = [...this.timelines.get(playerId)!, round.track].sort((a, b) => a.releaseYear - b.releaseYear);
      this.timelines.set(playerId, cards);
      this.emit('TimelineChanged', { playerId, cards });
    } else {
      this.deck.unshift(round.track); // fake only: a missed card is recycled so the 15-track deck lasts
    }

    if (this.timelines.get(playerId)!.length >= this.room!.targetCards) return this.endGame(playerId);
    const order = this.sortedPlayers().map((p) => p.playerId);
    const next = order[(order.indexOf(playerId) + 1) % order.length];
    this.after(this.options.betweenRoundsMs, () => this.startTurn(next));
  }

  private endGame(winnerId: PlayerId): void {
    this.room!.ended = true;
    this.round = null;
    this.emit('GameEnded', {
      winnerId,
      finalStandings: this.sortedPlayers().map((p) => ({
        playerId: p.playerId,
        cardCount: this.timelines.get(p.playerId)!.length,
      })),
    });
  }

  /** Fake only: whoever holds the most cards if the small deck runs dry. */
  private leader(): PlayerId {
    return this.sortedPlayers().reduce((best, p) =>
      this.timelines.get(p.playerId)!.length > this.timelines.get(best.playerId)!.length ? p : best,
    ).playerId;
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
      timelines: order.map((p) => ({ playerId: p.playerId, cards: this.timelines.get(p.playerId) ?? [] })),
      currentRound: round && {
        activePlayerId: round.activePlayerId,
        roundNumber: round.roundNumber,
        deadlineUtc: round.deadlineUtc,
      },
      audioToken: round?.audioToken,
    });
  }

  // ------------------------------------------------------------------ helpers

  private activeRound(playerId: PlayerId): Round | null {
    const round = this.round;
    if (!round || round.activePlayerId !== playerId || round.locked) {
      this.error('NotYourTurn', 'You cannot do that right now.');
      return null;
    }
    return round;
  }

  private requireRoom(code: RoomCode): Room {
    if (!this.room || this.room.code !== code.toUpperCase()) throw new FakeHttpError(404, 'Room not found');
    return this.room;
  }

  private sortedPlayers(): PlayerDto[] {
    return [...(this.room?.players ?? [])].sort((a, b) => a.turnOrder - b.turnOrder);
  }

  private draw(): Card {
    return this.deck.shift()!;
  }

  private emit: FakeSink = (event, payload) => this.sink?.(event, payload);

  private error(code: string, message: string): void {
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
