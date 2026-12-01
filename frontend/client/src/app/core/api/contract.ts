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

// Settled at Gate A: enums travel as their names (the API serialises `Region` and the room status via
// ToString(); `outcome` is `PlacementOutcome.ToString()`, and the server only ever resolves a round as
// Correct or Incorrect, never Illegal).
export type Region = 'EN' | 'ES';
export type RoomStatus = 'Lobby' | 'InProgress' | 'Finished' | 'Abandoned';
export type RoundOutcome = 'Correct' | 'Incorrect';
/**
 * Which devices play a round's preview (CONTEXT.md, Audio mode). The host sets it in the lobby; the
 * client enforces it, since `AudioReady` still reaches the whole room.
 */
export type AudioMode = 'AllDevices' | 'ActivePlayerOnly';

/**
 * A card on a timeline. Only ever sent after the track was revealed (or as a starting card). Settled at
 * Gate B: the same `{ title, artist, releaseYear }` object in `startingCards[].card`, `RoundResolved.track`,
 * `TimelineChanged.cards[]` and `GameState.timelines[].cards[]`; the server lists timeline cards by year.
 */
export interface Card {
  title: string;
  artist: string;
  releaseYear: number;
}

/** A seat in `players[]` (join response, lobby state, GameStarted, GameState). Settled at Gate A. */
export interface PlayerDto {
  playerId: PlayerId;
  displayName: string;
  turnOrder: number;
  /** Always true for a Bot: it is always there to play, though it never holds a connection. */
  isConnected: boolean;
  isReady: boolean;
  /** A Seat the server plays itself (CONTEXT.md "Bot"). Clients show their own translation of its name. */
  isBot?: boolean;
}

// ---------------------------------------------------------------- REST §6

export interface GuestAuthResponse {
  token: string;
  playerId: PlayerId;
  displayName: string;
}

export interface RegisterRequest {
  email: string;
  password: string;
  displayName: string;
}

export interface LoginRequest {
  email: string;
  password: string;
}

/** `POST /api/auth/login`. `user.id` is the identity id, like `GuestAuthResponse.playerId`. */
export interface LoginResponse {
  accessToken: string;
  refreshToken: string;
  user: { id: string; email: string; displayName: string };
}

/** `POST /api/auth/refresh` → `TokenPairResponse`, or 401 for an unknown, expired or revoked token. */
export interface RefreshRequest {
  refreshToken: string;
}

/** Rotation: the presented refresh token is revoked, so only the returned one renews again. */
export interface TokenPairResponse {
  accessToken: string;
  refreshToken: string;
}

/** `POST /api/auth/logout` → 204, also for an unknown or already revoked token. */
export interface LogoutRequest {
  refreshToken: string;
}

/** `GET /api/decks` (active decks only; never the tracks). */
export interface DeckDto {
  id: string;
  name: string;
  region: Region;
  trackCount: number;
}

/** Without a `deckId` the room starts on the default deck (the first `EN` one by name); the host can change it. */
export interface CreateRoomRequest {
  deckId?: string;
  /** Left out by the client: the host sets Target cards in the lobby. The server defaults it to 10. */
  targetCards?: number;
  /** A Solo game (CONTEXT.md): the Bot is seated once the creator joins, and nobody else can join. */
  solo?: boolean;
}

/** `POST /api/rooms` answers 201 with this body. It carries no playerId: the creator then joins. */
export interface CreateRoomResponse {
  roomCode: RoomCode;
  sessionId: string;
}

/**
 * `POST /api/rooms/{code}/join`. `hostPlayerId` is the server's explicit host (the seat of the identity
 * that created the room), `null` when that identity has not joined. `playerId` is the caller's *seat* id
 * in this room, which differs from the auth identity id (`GuestAuthResponse.playerId`); every `playerId`
 * in room and hub payloads is a seat id. The call is idempotent on the identity.
 * Optional request body `{ displayName }` names a new seat; an existing seat keeps its live name.
 */
export interface JoinRoomResponse {
  sessionId: string;
  playerId: PlayerId;
  hostPlayerId: PlayerId | null;
  players: PlayerDto[];
  audioMode: AudioMode;
  /** The deck the game will draw from; the host changes it in the lobby with `SetDeck`. */
  deckId: string;
  /** Seconds a Turn lasts; the host changes it in the lobby with `SetTurnDuration`. */
  turnDurationSeconds: number;
  /** Cards that win the game; the host changes it in the lobby with `SetTargetCards`. */
  targetCards: number;
  isSolo?: boolean;
}

/** `GET /api/rooms/{code}`: readable without a seat. */
export interface LobbyStateResponse {
  roomCode: RoomCode;
  sessionId: string;
  status: RoomStatus;
  deck: { id: string; name: string; region: Region };
  targetCards: number;
  turnDurationSeconds: number;
  audioMode: AudioMode;
  hostPlayerId: PlayerId | null;
  players: PlayerDto[];
  isSolo?: boolean;
}

export const REST = {
  guest: '/api/auth/guest',
  register: '/api/auth/register',
  login: '/api/auth/login',
  refresh: '/api/auth/refresh',
  logout: '/api/auth/logout',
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
  SetDisplayName: 'SetDisplayName',
  SetAudioMode: 'SetAudioMode',
  SetDeck: 'SetDeck',
  SetTurnDuration: 'SetTurnDuration',
  SetTargetCards: 'SetTargetCards',
  StartGame: 'StartGame',
  SubmitGuess: 'SubmitGuess',
  SubmitPlacement: 'SubmitPlacement',
  /** An unconfirmed pick: where the turn's deadline places the card unless `SubmitPlacement` comes first. */
  SelectPlacement: 'SelectPlacement',
  UseSkipToken: 'UseSkipToken',
  ReturnToLobby: 'ReturnToLobby',
  /** Host only, in a Turn or between Turns (CONTEXT.md "Pause"). */
  PauseGame: 'PauseGame',
  /** Host only, while paused (CONTEXT.md "Resume"). */
  ResumeGame: 'ResumeGame',
} as const;

// Settled at Gate B: every hub method with a payload takes exactly one object (`JoinRoom(JoinRoomRequest)`
// and so on in GameHub.cs). Positional arguments make the server throw "an error on the server", and
// `LeaveRoom`, `StartGame`, `UseSkipToken`, `ReturnToLobby`, `PauseGame` and `ResumeGame` take none. Property names are camelCase.
export interface JoinRoomArgs {
  roomCode: RoomCode;
}
export interface SetDisplayNameArgs {
  displayName: string;
}
export interface SetReadyArgs {
  ready: boolean;
}
/** Host only, lobby only. Anything but an `AudioMode` name is `InvalidAudioMode`. */
export interface SetAudioModeArgs {
  mode: AudioMode;
}
/** Host only, lobby only. Anything but an active deck's id is `InvalidDeck`. */
export interface SetDeckArgs {
  deckId: string;
}
/** Host only, lobby only. Anything but 30, 45, 60 or 90 is `InvalidTurnDuration`. */
export interface SetTurnDurationArgs {
  seconds: number;
}
/** Host only, lobby only. Anything but 5, 10, 15 or 20 is `InvalidTargetCards`. */
export interface SetTargetCardsArgs {
  targetCards: number;
}
export interface SubmitGuessArgs {
  title: string;
  artist: string;
}
/**
 * A claimed gap in the player's timeline. `null` is an open end (before the first / after the last
 * card), mirroring `Timeline.PlacementIntervals()` on the backend. Settled at Gate B: the open end is JSON
 * `null` both ways (the hub binds `int?`; `PlacementLocked` echoes `null`).
 */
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
  PlayerReadyChanged: 'PlayerReadyChanged',
  PlayerNameChanged: 'PlayerNameChanged',
  HostChanged: 'HostChanged',
  AudioModeChanged: 'AudioModeChanged',
  DeckChanged: 'DeckChanged',
  TurnDurationChanged: 'TurnDurationChanged',
  TargetCardsChanged: 'TargetCardsChanged',
  GameStarted: 'GameStarted',
  TurnStarted: 'TurnStarted',
  AudioReady: 'AudioReady',
  DeadlineChanged: 'DeadlineChanged',
  GamePaused: 'GamePaused',
  GameResumed: 'GameResumed',
  PlacementLocked: 'PlacementLocked',
  RoundResolved: 'RoundResolved',
  TokensChanged: 'TokensChanged',
  TimelineChanged: 'TimelineChanged',
  GameEnded: 'GameEnded',
  GameState: 'GameState',
  ReturnedToLobby: 'ReturnedToLobby',
  RoomClosed: 'RoomClosed',
  GameError: 'GameError',
} as const;

export type HubEventName = (typeof HubEvent)[keyof typeof HubEvent];

export interface PlayerJoinedEvent {
  playerId: PlayerId;
  displayName: string;
  turnOrder: number;
}
/**
 * Settled at Gate D. Sent to the room when a seat is removed for good: a lobby leave, or its 2-minute reconnect
 * grace running out (in the lobby as in a game). The timeline and tokens go with the seat. In a game, when it
 * was the active player's seat the server sends no `RoundResolved`: it drops the track and waits for the next
 * `TurnStarted`, unless fewer than two seats stay connected, in which case `GameEnded` (abandoned) follows in
 * the same batch. A host's departure is followed in the same batch by `HostChanged`.
 */
export interface PlayerLeftEvent {
  playerId: PlayerId;
}
/** To the room when a seat's connection drops or (re)attaches, in the lobby and in a game. */
export interface PlayerConnectionChangedEvent {
  playerId: PlayerId;
  isConnected: boolean;
}
/**
 * Settled at Gate D. Sent to the room when the host role moves: the host's seat disconnected or left, or a
 * host who kept the role because nobody else was connected hands it over when someone attaches. `playerId`
 * is the lowest-turn-order connected seat, or `null` when a lobby host left and nobody is connected. The old
 * host does not get the role back on return. In the lobby the new host also gets a `PlayerReadyChanged`.
 */
export interface HostChangedEvent {
  playerId: PlayerId | null;
}
/** Lobby-only name change, broadcast to every player including the caller. */
export interface PlayerNameChangedEvent {
  playerId: PlayerId;
  displayName: string;
}
/**
 * Sent to the whole room, sender included, when a non-host seat sets ready in the lobby. The host is ready
 * from seating, so the host's `SetReady` sends nothing; outside the lobby the caller gets `GameError` instead.
 */
export interface PlayerReadyChangedEvent {
  playerId: PlayerId;
  ready: boolean;
}
/** To the room, sender included, when the host changes the audio mode in the lobby. */
export interface AudioModeChangedEvent {
  mode: AudioMode;
}
/** To the room, sender included, when the host changes the deck in the lobby. */
export interface DeckChangedEvent {
  deckId: string;
}
/** To the room, sender included, when the host changes the Turn duration in the lobby. */
export interface TurnDurationChangedEvent {
  seconds: number;
}
/** To the room, sender included, when the host changes Target cards in the lobby. */
export interface TargetCardsChangedEvent {
  targetCards: number;
}

export interface StartingCard {
  playerId: PlayerId;
  card: Card;
}
/** Settled at Gate B: `turnOrder` is the seat ids in play order; `startingCards` is one card per seat. */
export interface GameStartedEvent {
  players: PlayerDto[];
  turnOrder: PlayerId[];
  hostPlayerId: PlayerId | null;
  startingCards: StartingCard[];
}

/**
 * The server's own clock, as an ISO-8601 UTC instant stamped when the event was sent. Every event that carries
 * an absolute instant carries this too, so a device whose clock is off can still count to that instant
 * (`ServerClock`).
 */
interface ServerNow {
  serverNowUtc: string;
}

export interface TurnStartedEvent extends ServerNow {
  roundId: string;
  activePlayerId: PlayerId;
  roundNumber: number;
  /** ISO-8601 UTC instant. */
  deadlineUtc: string;
}
/**
 * Settled at Gate C. Only an opaque GUID: `GET /api/audio/{audioToken}` is anonymous (an `<audio src>`
 * cannot send a bearer header) and streams `audio/mpeg` through the server, never redirecting or
 * exposing the CDN URL. The token lives 90 s. Sent right after `TurnStarted` (same batch) and again after
 * a skip (same `roundId`, preceded by the skipper's `TokensChanged`). No `AudioReady` follows when the
 * track has no Deezer preview or Deezer is down: the round is then silent but playable.
 */
export interface AudioReadyEvent {
  audioToken: string;
}
/**
 * The turn's deadline moved without a new turn: a skip restarts it at the full turn duration, counted from
 * when the new track's audio was issued (CONTEXT.md "Turn"). Same batch as the skip, after its
 * `TokensChanged` and `AudioReady`. Same round, active player, audio token and pending pick.
 */
export interface DeadlineChangedEvent extends ServerNow {
  /** ISO-8601 UTC instant. */
  deadlineUtc: string;
}
/**
 * The Host paused the game (CONTEXT.md "Pause"): the Turn clock, or the gap between Turns, stands still and
 * every game action is refused (`GamePaused`) until `GameResumed`. Its preview's token is not good again.
 */
export interface GamePausedEvent extends ServerNow {
  /** ISO-8601 UTC instant, so the overlay can show how long it has been paused. */
  pausedAtUtc: string;
}
/**
 * The Host resumed the game (CONTEXT.md "Resume"). An empty object. Mid-Turn it is followed in the same batch by
 * the Turn's fresh `AudioReady` (its preview plays again from the start) and a `DeadlineChanged`.
 */
export type GameResumedEvent = Record<string, never>;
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
/**
 * Settled at Gate C: the absolute new count, to the whole room. Sent (a) right after `RoundResolved`, in the
 * same batch, when the active player's guess was right and the cap of 3 was not reached (a guess itself
 * sends nothing, right or wrong), and (b) when they spend one to skip, which is how a skip is reported.
 */
export interface TokensChangedEvent {
  playerId: PlayerId;
  tokens: number;
}
export interface TimelineChangedEvent {
  playerId: PlayerId;
  cards: Card[];
}

/**
 * Settled at Gate C: one row per remaining seat, the winner first, then most cards; equal card counts
 * share a rank and the next rank skips the tied seats (competition ranking: 1, 2, 2, 4).
 */
export interface FinalStanding {
  playerId: PlayerId;
  /** Cards on the seat's timeline at the end, starting card included. */
  cards: number;
  finalRank: number;
}
/**
 * `winnerId` is the first seat to reach the target, or the single leader when the draw pile ran out;
 * `null` when the leaders are tied on an empty pile (standings still present) and when too few players
 * stayed connected to go on (session abandoned: `finalStandings` is `[]`). After a placement it follows the
 * last `RoundResolved` (and `TimelineChanged`) in the same batch; when a seat's reconnect grace runs out
 * (abandoned game, or an empty pile after the active player's seat was removed) there is no
 * `RoundResolved` before it.
 */
export interface GameEndedEvent {
  winnerId: PlayerId | null;
  finalStandings: FinalStanding[];
}

/**
 * Settled at Gate D: exactly these three fields. There is no `roundId` (nothing on the client needs one;
 * `RoundResolved` carries its own), and nothing says whether the caller already guessed, skipped or placed.
 * A placement cannot be pending: it locks and resolves in one batch, so a non-null `currentRound` is always
 * still open. A guess or skip is not in the snapshot; the server answers a repeat with `GuessAlreadySubmitted`
 * / `SkipNotAllowed`, which the store reads as the answer.
 */
export interface CurrentRound {
  activePlayerId: PlayerId;
  roundNumber: number;
  /** `null` while the game is paused: the Turn clock stands still. */
  deadlineUtc: string | null;
}
/**
 * Settled at Gate D, sent to the (re)joining caller only, after `PlayerConnectionChanged` (and any
 * `HostChanged`). Sent in every phase, finished or abandoned games included: the snapshot has no phase, so a
 * seat that rejoins an ended game sees no current round. In the lobby `timelines` is empty and
 * `currentRound` null; a game always deals every seat a starting card, so empty timelines mean the lobby
 * (spec §7.6). Never carries the current track.
 */
export interface GameStateEvent extends ServerNow {
  players: PlayerDto[];
  turnOrder: PlayerId[];
  hostPlayerId: PlayerId | null;
  /** An object keyed by seat id (`{ "<seatId>": 0 }`), not an array. */
  tokens: Record<PlayerId, number>;
  /** Settled at Gate B: one `{ playerId, cards }` per seat. */
  timelines: { playerId: PlayerId; cards: Card[] }[];
  /** `null` between turns (after a resolve, before the next `TurnStarted`) and before the first turn. */
  currentRound: CurrentRound | null;
  /** The in-flight round's token, the same GUID `AudioReady` sent; absent (null) when none is live. */
  audioToken?: string | null;
  audioMode: AudioMode;
  /** The room's deck, so a returning lobby seat sees a `DeckChanged` it missed. */
  deckId: string;
  /** Lets a player who reconnects mid-Turn size the countdown. */
  turnDurationSeconds: number;
  targetCards: number;
  /** When the Host paused the game; absent (null) when it isn't paused. */
  pausedAtUtc?: string | null;
  isSolo?: boolean;
}
/**
 * To the room once the host takes a finished (or abandoned) game back to the lobby. The room is a fresh lobby
 * with new seats for the players still on the results, so every seat id is stale: a client joins again over
 * REST (idempotent on identity) to learn its new seat, then sends `JoinRoom`. An empty object.
 */
export type ReturnedToLobbyEvent = Record<string, never>;
/** Sent to every connected client when an idle Lobby is removed. An empty object. */
export type RoomClosedEvent = Record<string, never>;
/**
 * Every `GameError.code` the server sends (`GameErrorCodes` in GameEvents.cs), settled at Gate C. Errors go to
 * the calling connection only, except that a takeover's eviction notice goes to the old one. `RoomFull`
 * is not a hub code: REST join answers a full room with 409.
 */
export const GameErrorCode = {
  InvalidDisplayName: 'InvalidDisplayName',
  SkipNotAllowed: 'SkipNotAllowed',
  PlacementNotAllowed: 'PlacementNotAllowed',
  InvalidPlacement: 'InvalidPlacement',
  InvalidGuess: 'InvalidGuess',
  GuessNotAllowed: 'GuessNotAllowed',
  GuessAlreadySubmitted: 'GuessAlreadySubmitted',
  NotYourTurn: 'NotYourTurn',
  NotHost: 'NotHost',
  NotEnoughPlayers: 'NotEnoughPlayers',
  PlayersNotReady: 'PlayersNotReady',
  NoSuchSeat: 'NoSuchSeat',
  GameAlreadyStarted: 'GameAlreadyStarted',
  /**
   * A second live connection for one seat (two tabs, or a stale socket): the newer `JoinRoom` wins. The
   * server sends the old connection this error, removes it from the room's group (it hears no more room
   * events) and answers every later call from it with the same error. It does NOT close the socket, so
   * the client must stop it, or a reconnect would steal the seat back.
   */
  SeatTakenOver: 'SeatTakenOver',
  StartFailed: 'StartFailed',
  DeckTooSmall: 'DeckTooSmall',
  /** `ReturnToLobby` before the game is over. */
  GameNotOver: 'GameNotOver',
  ReturnToLobbyFailed: 'ReturnToLobbyFailed',
  InvalidAudioMode: 'InvalidAudioMode',
  InvalidDeck: 'InvalidDeck',
  InvalidTurnDuration: 'InvalidTurnDuration',
  InvalidTargetCards: 'InvalidTargetCards',
  /** A game action, or a second `PauseGame`, while the Host has the game paused. */
  GamePaused: 'GamePaused',
  /** `ResumeGame` when the game is not paused. */
  NotPaused: 'NotPaused',
  /** `PauseGame` outside a game in progress. */
  PauseNotAllowed: 'PauseNotAllowed',
  /** Not a hub code: the `{ code, message }` body of REST join's 409 for anyone but a Solo game's creator. */
  SoloGame: 'SoloGame',
} as const;

export type GameErrorCodeValue = (typeof GameErrorCode)[keyof typeof GameErrorCode];

/** The client localizes display copy by `code`; `message` remains available for diagnostics. */
export interface GameErrorEvent {
  code: GameErrorCodeValue;
  message: string;
}

/** Event name -> payload, for typed streams. */
export interface HubEventMap {
  PlayerJoined: PlayerJoinedEvent;
  PlayerLeft: PlayerLeftEvent;
  PlayerConnectionChanged: PlayerConnectionChangedEvent;
  PlayerReadyChanged: PlayerReadyChangedEvent;
  PlayerNameChanged: PlayerNameChangedEvent;
  HostChanged: HostChangedEvent;
  AudioModeChanged: AudioModeChangedEvent;
  DeckChanged: DeckChangedEvent;
  TurnDurationChanged: TurnDurationChangedEvent;
  TargetCardsChanged: TargetCardsChangedEvent;
  GameStarted: GameStartedEvent;
  TurnStarted: TurnStartedEvent;
  AudioReady: AudioReadyEvent;
  DeadlineChanged: DeadlineChangedEvent;
  GamePaused: GamePausedEvent;
  GameResumed: GameResumedEvent;
  PlacementLocked: PlacementLockedEvent;
  RoundResolved: RoundResolvedEvent;
  TokensChanged: TokensChangedEvent;
  TimelineChanged: TimelineChangedEvent;
  GameEnded: GameEndedEvent;
  GameState: GameStateEvent;
  ReturnedToLobby: ReturnedToLobbyEvent;
  RoomClosed: RoomClosedEvent;
  GameError: GameErrorEvent;
}
