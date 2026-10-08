/**
 * The wire contract (spec §6 REST, §7 SignalR). Single source of truth for services, store, fake and
 * tests. Anything the spec leaves open is marked `// PROVISIONAL:` and settled at the integration gate
 * named in docs/frontend_plan.md ("Contract gaps").
 *
 * Anti-cheat (spec §7.2, §9): `RoundResolved` is the first and only event that may carry a track's
 * identity. Do not add title/artist/year fields to any other type here.
 */

// ---------------------------------------------------------------- shared

export type PlayerId = string;
export type RoomCode = string;

// PROVISIONAL (Gate A): enum values travel as strings.
export type Region = 'EN' | 'ES';
export type RoomStatus = 'Lobby' | 'InProgress' | 'Finished' | 'Abandoned';
export type RoundOutcome = 'Correct' | 'Incorrect';

/** A card on a timeline. Only ever sent after the track was revealed (or as a starting card). */
// PROVISIONAL (Gate B): card shape.
export interface Card {
  title: string;
  artist: string;
  releaseYear: number;
}

// PROVISIONAL (Gate A): player shape in players[] (join response, GameStarted, GameState, lobby state).
export interface PlayerDto {
  playerId: PlayerId;
  displayName: string;
  turnOrder: number;
  isConnected: boolean;
  isReady: boolean;
}

// ---------------------------------------------------------------- REST §6

export interface GuestAuthResponse {
  token: string;
  playerId: PlayerId;
  displayName: string;
}

// PROVISIONAL (Gate A): response shapes below are the minimum §6 implies.
export interface DeckDto {
  id: string;
  name: string;
  region: Region;
  trackCount: number;
}

export interface CreateRoomRequest {
  deckId: string;
  targetCards: number;
}

export interface CreateRoomResponse {
  roomCode: RoomCode;
  sessionId: string;
}

export interface JoinRoomResponse {
  sessionId: string;
  playerId: PlayerId;
  players: PlayerDto[];
}

// PROVISIONAL (Gate A): lobby state shape.
export interface LobbyStateResponse {
  roomCode: RoomCode;
  sessionId: string;
  status: RoomStatus;
  deck: { id: string; name: string; region: Region };
  targetCards: number;
  players: PlayerDto[];
}

export const REST = {
  guest: '/api/auth/guest',
  decks: '/api/decks',
  rooms: '/api/rooms',
  room: (code: RoomCode) => `/api/rooms/${code}`,
  joinRoom: (code: RoomCode) => `/api/rooms/${code}/join`,
  audio: (audioToken: string) => `/api/audio/${audioToken}`,
} as const;

// ---------------------------------------------------------------- SignalR §7.1 (client -> server)

export const HUB_PATH = '/hubs/game';

export const HubMethod = {
  JoinRoom: 'JoinRoom',
  LeaveRoom: 'LeaveRoom',
  SetReady: 'SetReady',
  StartGame: 'StartGame',
  SubmitGuess: 'SubmitGuess',
  SubmitPlacement: 'SubmitPlacement',
  UseSkipToken: 'UseSkipToken',
} as const;

// PROVISIONAL (Gate B): one object argument per call, as the payload column of §7.1 shows.
export interface JoinRoomArgs {
  roomCode: RoomCode;
}
export interface SetReadyArgs {
  ready: boolean;
}
export interface SubmitGuessArgs {
  title: string;
  artist: string;
}
/**
 * A claimed gap in the player's timeline. `null` is an open end (before the first / after the last
 * card), mirroring `Timeline.PlacementIntervals()` on the backend.
 */
// PROVISIONAL (Gate B): the wire representation of an open end is assumed to be JSON null.
export interface YearInterval {
  lowerBoundYear: number | null;
  upperBoundYear: number | null;
}
export type SubmitPlacementArgs = YearInterval;

// ---------------------------------------------------------------- SignalR §7.2 (server -> client)

export const HubEvent = {
  PlayerJoined: 'PlayerJoined',
  PlayerLeft: 'PlayerLeft',
  PlayerConnectionChanged: 'PlayerConnectionChanged',
  // PROVISIONAL (Gate B): §7.2 names no ready-state broadcast.
  PlayerReadyChanged: 'PlayerReadyChanged',
  GameStarted: 'GameStarted',
  TurnStarted: 'TurnStarted',
  AudioReady: 'AudioReady',
  PlacementLocked: 'PlacementLocked',
  RoundResolved: 'RoundResolved',
  TokensChanged: 'TokensChanged',
  TimelineChanged: 'TimelineChanged',
  GameEnded: 'GameEnded',
  GameState: 'GameState',
  GameError: 'GameError',
} as const;

export type HubEventName = (typeof HubEvent)[keyof typeof HubEvent];

export interface PlayerJoinedEvent {
  playerId: PlayerId;
  displayName: string;
  turnOrder: number;
}
export interface PlayerLeftEvent {
  playerId: PlayerId;
}
export interface PlayerConnectionChangedEvent {
  playerId: PlayerId;
  isConnected: boolean;
}
// PROVISIONAL (Gate B)
export interface PlayerReadyChangedEvent {
  playerId: PlayerId;
  ready: boolean;
}

export interface StartingCard {
  playerId: PlayerId;
  card: Card;
}
// PROVISIONAL (Gate B): turnOrder as PlayerId[].
export interface GameStartedEvent {
  players: PlayerDto[];
  turnOrder: PlayerId[];
  // PROVISIONAL (Gate B): { playerId, card }[]
  startingCards: StartingCard[];
}

export interface TurnStartedEvent {
  roundId: string;
  activePlayerId: PlayerId;
  roundNumber: number;
  /** ISO-8601 UTC instant. */
  deadlineUtc: string;
}
export interface AudioReadyEvent {
  audioToken: string;
}
export interface PlacementLockedEvent extends YearInterval {
  playerId: PlayerId;
}

/** The first and only event carrying a track's identity. */
export interface RoundResolvedEvent {
  roundId: string;
  track: Card;
  outcome: RoundOutcome;
  awardedToPlayerId: PlayerId | null;
  tokenAwarded: boolean;
}
export interface TokensChangedEvent {
  playerId: PlayerId;
  tokens: number;
}
export interface TimelineChangedEvent {
  playerId: PlayerId;
  cards: Card[];
}

export interface FinalStanding {
  playerId: PlayerId;
  // PROVISIONAL (Gate D): standing rows are not specified; only the player and card count are assumed.
  cardCount: number;
}
export interface GameEndedEvent {
  // PROVISIONAL (Gate D): null when the session was abandoned.
  winnerId: PlayerId | null;
  finalStandings: FinalStanding[];
}

export interface CurrentRound {
  activePlayerId: PlayerId;
  roundNumber: number;
  deadlineUtc: string;
}
export interface GameStateEvent {
  players: PlayerDto[];
  turnOrder: PlayerId[];
  // PROVISIONAL (Gate D): { playerId, tokens }[]
  tokens: { playerId: PlayerId; tokens: number }[];
  // PROVISIONAL (Gate B): one { playerId, cards } per player.
  timelines: { playerId: PlayerId; cards: Card[] }[];
  currentRound: CurrentRound;
  audioToken?: string;
}
export interface GameErrorEvent {
  // PROVISIONAL (Gate C): free strings; show `message`, branch on no codes.
  code: string;
  message: string;
}

/** Event name -> payload, for typed streams. */
export interface HubEventMap {
  PlayerJoined: PlayerJoinedEvent;
  PlayerLeft: PlayerLeftEvent;
  PlayerConnectionChanged: PlayerConnectionChangedEvent;
  PlayerReadyChanged: PlayerReadyChangedEvent;
  GameStarted: GameStartedEvent;
  TurnStarted: TurnStartedEvent;
  AudioReady: AudioReadyEvent;
  PlacementLocked: PlacementLockedEvent;
  RoundResolved: RoundResolvedEvent;
  TokensChanged: TokensChangedEvent;
  TimelineChanged: TimelineChangedEvent;
  GameEnded: GameEndedEvent;
  GameState: GameStateEvent;
  GameError: GameErrorEvent;
}
