import { TestBed } from '@angular/core/testing';
import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { AuthService, SESSION_STORAGE } from '../../core/auth/auth.service';
import { authInterceptor } from '../../core/auth/auth.interceptor';
import { SignalrService } from '../../core/realtime/signalr.service';
import { GameStore } from '../../state/game.store';
import { FakeGameServer } from './fake-game-server';
import { placementIntervals } from '../../core/game/placement-intervals';
import {
  CreateRoomResponse,
  DeckDto,
  GameErrorCode,
  GameErrorCodeValue,
  GameStartedEvent,
  GameStateEvent,
  HubEvent,
  HubEventName,
  JoinRoomResponse,
  LobbyStateResponse,
  LoginResponse,
  RoundOutcome,
  TokenPairResponse,
} from '../../core/api/contract';
import { fakeHttpInterceptor, provideFakeBackend } from './provide-fake-backend';
import { RoomsApi } from '../../core/api/rooms.api';
import { PlayerNameService } from '../../core/auth/player-name.service';
import { FAKE_TRACKS } from './fake-tracks';
import { AudioOutput } from '../../core/audio/audio-output.service';
import { OUTCOME_CLIPS, OutcomeCue } from '../../features/game/outcome-cue/outcome-cue';

function seeded(seed: number): () => number {
  return () => {
    seed = (seed + 0x6d2b79f5) | 0;
    let t = Math.imul(seed ^ (seed >>> 15), 1 | seed);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

function setup(seed = 1) {
  TestBed.configureTestingModule({
    providers: [
      provideHttpClient(withInterceptors([authInterceptor, fakeHttpInterceptor])),
      provideFakeBackend({ latencyMs: 0, random: seeded(seed) }),
      { provide: SESSION_STORAGE, useValue: null },
    ],
  });
  return {
    http: TestBed.inject(HttpClient),
    auth: TestBed.inject(AuthService),
    hub: TestBed.inject(SignalrService),
    store: TestBed.inject(GameStore),
  };
}

async function enterLobby(s: ReturnType<typeof setup>, targetCards: number) {
  await s.auth.bootstrapGuest();
  const decks = await firstValueFrom(s.http.get<DeckDto[]>('/api/decks'));
  const english = decks.find((d) => d.region === 'EN')!;
  const created = await firstValueFrom(
    s.http.post<CreateRoomResponse>('/api/rooms', { deckId: english.id, targetCards }),
  );
  const joined = await firstValueFrom(s.http.post<JoinRoomResponse>(`/api/rooms/${created.roomCode}/join`, {}));
  expect(joined.playerId).not.toBe(s.auth.currentPlayerId()); // a seat id, not the identity id
  s.store.applyJoin(joined);
  await s.hub.connect();
  await s.hub.joinRoom(created.roomCode);
  return created.roomCode;
}

describe('fake backend', () => {
  beforeEach(() => vi.useFakeTimers());
  afterEach(() => vi.useRealTimers());

  it('renames through the live event and uses the remembered name when joining a future room', async () => {
    const s = setup();
    await enterLobby(s, 3);
    await s.hub.setDisplayName('  DJ Ñandú 🎵  ');
    expect(s.store.players().find((p) => p.playerId === s.store.myPlayerId())?.displayName).toBe(
      'DJ Ñandú 🎵',
    );
    TestBed.inject(PlayerNameService).remember('DJ Ñandú 🎵');
    await s.hub.leaveRoom();
    const api = TestBed.inject(RoomsApi);
    const deck = (await api.decks())[0];
    const next = await api.createRoom({ deckId: deck.id, targetCards: 3 });
    const joined = await api.join(next.roomCode);
    expect(joined.players.find((p) => p.playerId === joined.playerId)?.displayName).toBe(
      'DJ Ñandú 🎵',
    );
    await s.hub.joinRoom(next.roomCode);
    await s.hub.startGame();
    await s.hub.setDisplayName('Too late');
    expect(s.store.lastError()?.code).toBe(GameErrorCode.GameAlreadyStarted);
    expect(
      (await api.lobby(next.roomCode)).players.find((p) => p.playerId === joined.playerId)
        ?.displayName,
    ).toBe('DJ Ñandú 🎵');
  });

  it('registers and logs in an account like the server: 400 for a weak password, 409 for a taken email, 401 for a wrong one', async () => {
    const s = setup();
    await expect(s.auth.register('ann@example.com', 'hunter22', 'Ann')).rejects.toMatchObject({ status: 400 });
    await s.auth.register('ann@example.com', 'Hunter22', 'Ann');
    await s.auth.login('ANN@example.com', 'Hunter22');
    expect(s.auth.displayName()).toBe('Ann');
    const id = s.auth.currentPlayerId();

    await expect(s.auth.register('ann@example.com', 'Other-pass1', 'Ann 2')).rejects.toMatchObject({ status: 409 });
    await expect(s.auth.login('ann@example.com', 'wrong-pass')).rejects.toMatchObject({ status: 401 });

    await s.auth.logout();
    expect(s.auth.hasSession()).toBe(false);
    await s.auth.login('ann@example.com', 'Hunter22');
    expect(s.auth.currentPlayerId()).toBe(id);
  });

  it('rotates refresh tokens like the server: a renewal keeps the user, a replayed or revoked token is 401', async () => {
    const s = setup();
    await s.auth.register('ann@example.com', 'Hunter22', 'Ann');
    await s.auth.login('ann@example.com', 'Hunter22');
    const id = s.auth.currentPlayerId();
    const refreshOnce = (refreshToken: string) =>
      firstValueFrom(s.http.post<TokenPairResponse>('/api/auth/refresh', { refreshToken }));
    const login = await firstValueFrom(
      s.http.post<LoginResponse>('/api/auth/login', { email: 'ann@example.com', password: 'Hunter22' }),
    );

    const pair = await refreshOnce(login.refreshToken);
    expect(JSON.parse(atob(pair.accessToken.split('.')[1]))).toMatchObject({ sub: id, name: 'Ann' });
    await expect(refreshOnce(login.refreshToken)).rejects.toMatchObject({ status: 401 });
    await firstValueFrom(s.http.post('/api/auth/logout', { refreshToken: pair.refreshToken }));
    await expect(refreshOnce(pair.refreshToken)).rejects.toMatchObject({ status: 401 });

    expect(await s.auth.refresh()).not.toBeNull();
    expect(s.auth.currentPlayerId()).toBe(id);
    expect(s.auth.displayName()).toBe('Ann');
  });

  it('serves decks (Spanish first) and rejects unknown rooms with 404', async () => {
    const s = setup();
    await s.auth.bootstrapGuest();

    const decks = await firstValueFrom(s.http.get<DeckDto[]>('/api/decks'));
    expect(decks[0].region).toBe('ES');
    expect(decks.some((d) => d.region === 'EN')).toBe(true);

    await expect(firstValueFrom(s.http.post('/api/rooms/NOPE12/join', {}))).rejects.toMatchObject({
      status: 404,
    });
  });

  it('seats the host ready, so the host can start against the always-ready bot at once', async () => {
    const s = setup();
    await enterLobby(s, 3);
    expect(s.store.players().find((p) => p.playerId === s.store.myPlayerId())?.isReady).toBe(true);

    await s.hub.startGame();

    expect(s.store.lastError()).toBeNull();
    expect(s.store.gameStarted()).toBe(true);
  });

  it('plays the Outcome cue for every Round, the timed-out ones and the final one included', async () => {
    const s = setup(3);
    const cue = vi.spyOn(TestBed.inject(AudioOutput), 'cue').mockImplementation(() => {});
    TestBed.inject(OutcomeCue);
    const outcomes: RoundOutcome[] = [];
    let timedOut = 0;
    s.hub.on('RoundResolved').subscribe((e) => {
      outcomes.push(e.outcome);
      if (s.store.roundState()?.activePlayerId === s.store.myPlayerId()) timedOut++;
    });
    await enterLobby(s, 3);
    await s.hub.startGame();

    // I never place: each of my Rounds resolves on the Turn duration's timeout.
    for (let tick = 0; tick < 2000 && s.store.phase() !== 'ended'; tick++) {
      await vi.advanceTimersByTimeAsync(1000);
    }

    expect(s.store.phase()).toBe('ended');
    expect(timedOut).toBeGreaterThan(0);
    expect(cue.mock.calls.map(([clip]) => clip)).toEqual(outcomes.map((o) => OUTCOME_CLIPS[o]));
  });

  it('plays a whole game to GameEnded through the store, with no track identity before RoundResolved', async () => {
    const s = setup(7);
    const TARGET = 3;
    const seen: { event: HubEventName; json: string }[] = [];
    for (const name of Object.values(HubEvent)) {
      s.hub.on(name as HubEventName).subscribe((p) => seen.push({ event: name as HubEventName, json: JSON.stringify(p) }));
    }
    await enterLobby(s, TARGET);
    await s.hub.setReady(true);
    await s.hub.startGame();
    expect(s.store.myTimeline()).toHaveLength(1);

    let placed = 0;
    for (let tick = 0; tick < 2000 && s.store.phase() !== 'ended'; tick++) {
      if (s.store.isMyTurn() && s.store.audioToken()) {
        const zone = placementIntervals(s.store.myTimeline())[tick % (s.store.myTimeline().length + 1)];
        await s.hub.submitPlacement(zone);
        placed++;
      }
      await vi.advanceTimersByTimeAsync(1000);
    }

    expect(s.store.phase()).toBe('ended');
    expect(placed).toBeGreaterThan(0);
    const result = s.store.result()!;
    const winner = result.finalStandings.find((f) => f.playerId === result.winnerId)!;
    expect(winner.cards).toBe(TARGET);
    expect(winner.finalRank).toBe(1);
    expect(result.finalStandings.map((f) => f.finalRank)).toEqual([1, 2]);
    expect(s.store.players()).toHaveLength(2);

    // Anti-cheat: between TurnStarted and RoundResolved nothing names the track.
    let resolutions = 0;
    seen.forEach((entry, i) => {
      if (entry.event !== 'RoundResolved') return;
      resolutions++;
      const track = JSON.parse(entry.json).track as { title: string };
      const turnStart = seen.map((e) => e.event).lastIndexOf('TurnStarted', i);
      for (const earlier of seen.slice(turnStart, i)) {
        expect(earlier.json).not.toContain(track.title);
        expect(earlier.json).not.toContain('releaseYear');
        expect(earlier.json).not.toContain('"track"');
      }
    });
    expect(resolutions).toBeGreaterThan(0);
  });

  it('answers a mid-game JoinRoom with a GameState that names no unrevealed track', async () => {
    const s = setup(3);
    const code = await enterLobby(s, 5);
    await s.hub.setReady(true);
    await s.hub.startGame();
    await vi.advanceTimersByTimeAsync(1000);
    const snapshots: string[] = [];
    s.hub.on('GameState').subscribe((p) => snapshots.push(JSON.stringify(p)));

    await s.hub.joinRoom(code);

    expect(snapshots).toHaveLength(1);
    const snapshot = JSON.parse(snapshots[0]) as GameStateEvent;
    const known = new Set(snapshot.timelines.flatMap((t) => t.cards.map((c) => c.title)));
    for (const track of FAKE_TRACKS.filter((t) => !known.has(t.title))) {
      expect(snapshots[0]).not.toContain(track.title);
    }
    expect(s.store.audioToken()).toBe(snapshot.audioToken);
    expect(s.store.phase()).toBe('awaitingPlacement');
  });

  describe('reconnecting mid-game and losing a seat (Gate D)', () => {
    async function inGame(seed = 3) {
      const s = setup(seed);
      const code = await enterLobby(s, 5);
      await s.hub.setReady(true);
      await s.hub.startGame();
      await vi.advanceTimersByTimeAsync(1000);
      const events: { event: HubEventName; payload: unknown }[] = [];
      for (const name of Object.values(HubEvent)) {
        s.hub.on(name as HubEventName).subscribe((payload) => events.push({ event: name as HubEventName, payload }));
      }
      return { ...s, code, events, server: TestBed.inject(FakeGameServer) };
    }

    it('a dropped connection that returns is announced, then rebuilt from GameState, like the server does', async () => {
      const g = await inGame();
      const me = g.store.myPlayerId()!;
      const before = { timeline: g.store.myTimeline(), round: g.store.roundState(), audio: g.store.audioToken() };

      await g.hub.disconnect();
      g.store.reset();
      g.store.applyJoin(await firstValueFrom(g.http.post<JoinRoomResponse>(`/api/rooms/${g.code}/join`, {})));
      await g.hub.connect();
      await g.hub.joinRoom(g.code);

      expect(g.events.map((e) => e.event)).toEqual(['PlayerConnectionChanged', 'GameState']);
      expect(g.events[0].payload).toEqual({ playerId: me, isConnected: true });
      expect(g.store.myTimeline()).toEqual(before.timeline);
      expect(g.store.roundState()).toEqual(before.round);
      expect(g.store.audioToken()).toBe(before.audio);
      expect(g.store.phase()).toBe('awaitingPlacement');
    });

    it('a seat whose grace ran out leaves (PlayerLeft), and with too few connected the game is abandoned', async () => {
      const g = await inGame();

      g.server.expireGrace('bot-1');

      expect(g.events.map((e) => e.event)).toEqual(['PlayerLeft', 'GameEnded']);
      expect(g.events[1].payload).toEqual({ winnerId: null, finalStandings: [] });
      expect(g.store.players().map((p) => p.playerId)).toEqual([g.store.myPlayerId()]);
      expect(g.store.phase()).toBe('ended');
      expect(g.store.abandoned()).toBe(true);
      const lobby = await firstValueFrom(g.http.get<LobbyStateResponse>(`/api/rooms/${g.code}`));
      expect(lobby.status).toBe('Abandoned');
    });

    it('a host whose grace ran out hands the role to the lowest-turn-order connected seat, in the server\'s order', async () => {
      const g = await inGame();

      g.server.expireGrace(g.store.myPlayerId()!);

      expect(g.events.map((e) => e.event)).toEqual(['PlayerLeft', 'HostChanged', 'GameEnded']);
      expect(g.events[1].payload).toEqual({ playerId: 'bot-1' });
      expect(g.store.host()).toBe('bot-1');
    });

    it('a Pause holds every seat: no grace runs out while paused', async () => {
      const g = await inGame();
      await g.hub.pauseGame();
      g.events.length = 0;

      g.server.expireGrace('bot-1');

      expect(g.events).toEqual([]);
      expect(g.store.players().map((p) => p.playerId)).toContain('bot-1');
    });

    it('leaving a paused game gives up the seat at once, counting the seats held, like the server', async () => {
      const g = await inGame();
      const me = g.store.myPlayerId()!;
      await g.hub.pauseGame();
      g.events.length = 0;

      await g.hub.leaveRoom();

      // The bot's is the one seat left, so the game is abandoned.
      expect(g.events.map((e) => e.event)).toEqual(['PlayerLeft', 'HostChanged', 'GameEnded']);
      expect(g.events[0].payload).toEqual({ playerId: me });
      expect(g.events[1].payload).toEqual({ playerId: 'bot-1' });
      expect(g.store.abandoned()).toBe(true);
    });

    it('stops the clock: nothing more happens in an abandoned game', async () => {
      const g = await inGame();
      g.server.expireGrace('bot-1');
      g.events.length = 0;

      await vi.advanceTimersByTimeAsync(120_000);

      expect(g.events).toEqual([]);
    });
  });

  it('takes an ended game back to the lobby for the host, where the same room can start again', async () => {
    const s = setup(5);
    const code = await enterLobby(s, 3);
    await s.hub.startGame();
    await s.hub.returnToLobby();
    expect(s.store.lastError()?.code).toBe(GameErrorCode.GameNotOver);
    TestBed.inject(FakeGameServer).expireGrace('bot-1');
    expect(s.store.phase()).toBe('ended');

    await s.hub.returnToLobby();

    expect(s.store.returnedToLobby()).toBe(true);
    const lobby = await firstValueFrom(s.http.get<LobbyStateResponse>(`/api/rooms/${code}`));
    expect(lobby.status).toBe('Lobby');
    // What the lobby page does with an empty store: REST join for the seat, then JoinRoom.
    s.store.applyJoin(await firstValueFrom(s.http.post<JoinRoomResponse>(`/api/rooms/${code}/join`, {})));
    await s.hub.joinRoom(code);
    s.store.clearError();
    await s.hub.startGame();
    expect(s.store.lastError()).toBeNull();
    expect(s.store.gameStarted()).toBe(true);
    expect(s.store.returnedToLobby()).toBe(false);
  });

  it("ignores the host's SetReady without an event: the host is ready from seating (spec §7.1)", async () => {
    const s = setup();
    await enterLobby(s, 3);
    const events: unknown[] = [];
    s.hub.on('PlayerReadyChanged').subscribe((e) => events.push(e));

    await s.hub.setReady(false);

    expect(events).toEqual([]);
    expect(s.store.players().find((p) => p.playerId === s.store.myPlayerId())?.isReady).toBe(true);
  });

  it('sends currentRound null (and a null audioToken) when the snapshot lands between turns', async () => {
    const s = setup(3);
    const code = await enterLobby(s, 5);
    await s.hub.setReady(true);
    await s.hub.startGame();
    let resolved = false;
    s.hub.on('RoundResolved').subscribe(() => (resolved = true));
    for (let i = 0; i < 60 && !resolved; i++) await vi.advanceTimersByTimeAsync(1000);
    expect(resolved).toBe(true);
    const snapshots: GameStateEvent[] = [];
    s.hub.on('GameState').subscribe((p) => snapshots.push(p));

    await s.hub.joinRoom(code);

    expect(snapshots).toHaveLength(1);
    expect(snapshots[0].currentRound).toBeNull();
    expect(snapshots[0].audioToken).toBeNull(); // the server sends the key with a null, not nothing
    expect(Object.values(snapshots[0].tokens).every((n) => typeof n === 'number')).toBe(true);
    expect(s.store.roundState()).toBeNull();
  });

  it("names the room creator as host on join, lobby state, GameStarted and GameState (spec §6, §7.2)", async () => {
    const s = setup(2);
    const code = await enterLobby(s, 5);
    const me = s.store.myPlayerId();
    const lobby = await firstValueFrom(s.http.get<LobbyStateResponse>(`/api/rooms/${code}`));
    expect(lobby.hostPlayerId).toBe(me);
    expect(s.store.host()).toBe(me);

    const started: GameStartedEvent[] = [];
    const snapshots: GameStateEvent[] = [];
    s.hub.on('GameStarted').subscribe((p) => started.push(p));
    s.hub.on('GameState').subscribe((p) => snapshots.push(p));
    await s.hub.setReady(true);
    await s.hub.startGame();
    await vi.advanceTimersByTimeAsync(1000);
    await s.hub.joinRoom(code);

    expect(started[0].hostPlayerId).toBe(me);
    expect(snapshots[0].hostPlayerId).toBe(me);
  });

  describe('Room settings', () => {
    it('start at 45 seconds and 10 cards, and every snapshot carries them', async () => {
      const s = setup();
      const code = await enterLobby(s, 10);
      const snapshots: GameStateEvent[] = [];
      s.hub.on('GameState').subscribe((e) => snapshots.push(e));

      const lobby = () => firstValueFrom(s.http.get<LobbyStateResponse>(`/api/rooms/${code}`));
      expect(await lobby()).toMatchObject({ turnDurationSeconds: 45, targetCards: 10 });
      await s.hub.setTurnDuration(60);
      await s.hub.setTargetCards(15);
      expect(await lobby()).toMatchObject({ turnDurationSeconds: 60, targetCards: 15 });
      const joined = await firstValueFrom(s.http.post<JoinRoomResponse>(`/api/rooms/${code}/join`, {}));
      expect(joined).toMatchObject({ turnDurationSeconds: 60, targetCards: 15 });
      await s.hub.joinRoom(code);
      expect(snapshots.at(-1)).toMatchObject({ turnDurationSeconds: 60, targetCards: 15 });
    });

    it('lets the host change the Turn duration and Target cards, telling the room', async () => {
      const s = setup();
      await enterLobby(s, 10);

      await s.hub.setTurnDuration(90);
      await s.hub.setTargetCards(20);

      expect(s.store.turnDurationSeconds()).toBe(90);
      expect(s.store.targetCards()).toBe(20);
    });

    it('refuses a value that is not a preset, and says nothing for a repeat', async () => {
      const s = setup();
      await enterLobby(s, 10);
      const events: string[] = [];
      s.hub.on('TurnDurationChanged').subscribe(() => events.push('duration'));
      s.hub.on('TargetCardsChanged').subscribe(() => events.push('target'));

      await s.hub.setTurnDuration(50);
      expect(s.store.lastError()?.code).toBe(GameErrorCode.InvalidTurnDuration);
      s.store.clearError();
      await s.hub.setTargetCards(7);
      expect(s.store.lastError()?.code).toBe(GameErrorCode.InvalidTargetCards);
      await s.hub.setTurnDuration(45);
      await s.hub.setTargetCards(10);

      expect(events).toEqual([]);
      expect(s.store.turnDurationSeconds()).toBe(45);
      expect(s.store.targetCards()).toBe(10);
    });

    it('refuses once the game has started', async () => {
      const s = setup();
      await enterLobby(s, 10);
      await s.hub.startGame();
      s.store.clearError();

      await s.hub.setTurnDuration(30);
      expect(s.store.lastError()?.code).toBe(GameErrorCode.GameAlreadyStarted);
      s.store.clearError();
      await s.hub.setTargetCards(5);
      expect(s.store.lastError()?.code).toBe(GameErrorCode.GameAlreadyStarted);
    });

    it('sets the Turn deadline and the timeout from the room\'s Turn duration', async () => {
      const s = setup(5);
      await enterLobby(s, 10);
      await s.hub.setTurnDuration(30);
      await s.hub.startGame();
      const locked: unknown[] = [];
      s.hub.on('PlacementLocked').subscribe((p) => locked.push(p));

      expect(Date.parse(s.store.roundState()!.deadlineUtc!)).toBe(Date.now() + 30_000);
      await vi.advanceTimersByTimeAsync(29_000);
      expect(locked).toHaveLength(0);
      await vi.advanceTimersByTimeAsync(1_000);
      expect(locked).toHaveLength(1);
    });
  });

  it('auto-places "after the latest card" when the 45 s deadline passes', async () => {
    const s = setup(5);
    await enterLobby(s, 10);
    await s.hub.setReady(true);
    await s.hub.startGame();
    const locked: unknown[] = [];
    s.hub.on('PlacementLocked').subscribe((p) => locked.push(p));

    await vi.advanceTimersByTimeAsync(46_000);

    const first = s.store.myTimeline()[0].releaseYear;
    expect(locked[0]).toMatchObject({ playerId: s.store.myPlayerId(), lowerBoundYear: first, upperBoundYear: null });
  });

  describe('parity with the server (Gate C)', () => {
    async function startedGame(seed = 11, targetCards = 10) {
      const s = setup(seed);
      const code = await enterLobby(s, targetCards);
      const server = TestBed.inject(FakeGameServer);
      const errors: GameErrorCodeValue[] = [];
      const events: string[] = [];
      s.hub.on('GameError').subscribe((e) => errors.push(e.code));
      for (const name of Object.values(HubEvent)) s.hub.on(name as HubEventName).subscribe(() => events.push(name));
      await s.hub.setReady(true);
      await s.hub.startGame();
      const track = () => server['round']!.track;
      const lastError = () => errors[errors.length - 1];
      // A token to spend this turn: one earned now only arrives with the reveal.
      const giveMeTokens = (tokens: number) => {
        const playerId = s.store.myPlayerId()!;
        server['tokens'].set(playerId, tokens);
        server['emit']('TokensChanged', { playerId, tokens });
      };
      return { ...s, code, server, errors, events, track, lastError, giveMeTokens };
    }

    it('answers rule violations with the server\'s GameError codes', async () => {
      const g = await startedGame();

      await g.hub.startGame();
      expect(g.lastError()).toBe(GameErrorCode.GameAlreadyStarted);
      await g.hub.setReady(true);
      expect(g.lastError()).toBe(GameErrorCode.GameAlreadyStarted);

      await g.hub.submitGuess({ title: 'Song', artist: '   ' });
      expect(g.lastError()).toBe(GameErrorCode.InvalidGuess);

      await g.hub.submitGuess({ title: 'nope', artist: 'nope' });
      expect(g.errors).toHaveLength(3);
      await g.hub.submitGuess({ title: 'again', artist: 'again' });
      expect(g.lastError()).toBe(GameErrorCode.GuessAlreadySubmitted);

      await g.hub.useSkipToken(); // no tokens
      expect(g.lastError()).toBe(GameErrorCode.SkipNotAllowed);

      await g.hub.submitPlacement({ lowerBoundYear: 1, upperBoundYear: 2 });
      expect(g.lastError()).toBe(GameErrorCode.InvalidPlacement);

      await g.hub.joinRoom('ZZZZZZ');
      expect(g.lastError()).toBe(GameErrorCode.NoSuchSeat);
    });

    it('answers calls between turns and out of turn the way the server does', async () => {
      const g = await startedGame();
      await g.hub.submitPlacement(placementIntervals(g.store.myTimeline())[0]);
      expect(g.store.phase()).toBe('revealed');

      await g.hub.submitPlacement(placementIntervals(g.store.myTimeline())[0]);
      expect(g.lastError()).toBe(GameErrorCode.PlacementNotAllowed);
      await g.hub.submitGuess({ title: 'a', artist: 'b' });
      expect(g.lastError()).toBe(GameErrorCode.GuessNotAllowed);
      await g.hub.useSkipToken();
      expect(g.lastError()).toBe(GameErrorCode.SkipNotAllowed);

      await vi.advanceTimersByTimeAsync(5000); // the bot's turn opens
      expect(g.store.roundState()?.activePlayerId).not.toBe(g.store.myPlayerId());
      await g.hub.submitGuess({ title: 'a', artist: 'b' });
      expect(g.lastError()).toBe(GameErrorCode.NotYourTurn);
      await g.hub.submitPlacement(placementIntervals(g.store.myTimeline())[0]);
      expect(g.lastError()).toBe(GameErrorCode.NotYourTurn);
    });

    it('refuses an inverted interval with InvalidPlacement before any turn check, like the hub', async () => {
      const g = await startedGame();
      await vi.advanceTimersByTimeAsync(0);
      await g.hub.submitPlacement({ lowerBoundYear: 2000, upperBoundYear: 1990 });
      expect(g.lastError()).toBe(GameErrorCode.InvalidPlacement);
      expect(g.store.phase()).toBe('awaitingPlacement');
    });

    it('ends the game as soon as the pile is empty after a round resolves, with the single leader as winner', async () => {
      const g = await startedGame();
      g.server['deck'].length = 0;
      const timeline = g.store.myTimeline();
      const year = g.track().releaseYear;
      const zone = placementIntervals(timeline).find(
        (z) => (z.lowerBoundYear === null || z.lowerBoundYear <= year) && (z.upperBoundYear === null || year <= z.upperBoundYear),
      )!;

      await g.hub.submitPlacement(zone);

      expect(g.events.slice(-4)).toEqual(['PlacementLocked', 'RoundResolved', 'TimelineChanged', 'GameEnded']);
      expect(g.store.phase()).toBe('ended');
      expect(g.store.result()?.winnerId).toBe(g.store.myPlayerId());
      expect(g.store.result()?.finalStandings.map((f) => f.finalRank)).toEqual([1, 2]);
    });

    it('sends nothing for a right guess until the reveal, then the token right after RoundResolved', async () => {
      const g = await startedGame();
      const t = g.track();
      g.events.length = 0;

      await g.hub.submitGuess({ title: t.title, artist: t.artist });

      expect(g.events).toEqual([]);
      expect(g.store.myTokens()).toBe(0);

      await g.hub.submitPlacement(placementIntervals(g.store.myTimeline())[0]);
      expect(g.store.lastReveal()?.tokenAwarded).toBe(true);
      expect(g.store.myTokens()).toBe(1);
      expect(g.events.slice(0, 3)).toEqual(['PlacementLocked', 'RoundResolved', 'TokensChanged']);
      if (g.store.lastReveal()?.outcome === 'Correct') {
        expect(g.events.indexOf('RoundResolved')).toBeLessThan(g.events.indexOf('TimelineChanged'));
      }
    });

    it('sends nothing for a wrong guess and awards no token past the cap of 3', async () => {
      const g = await startedGame();
      g.events.length = 0;
      await g.hub.submitGuess({ title: 'wrong', artist: 'wrong' });
      expect(g.events).toEqual([]);

      await vi.advanceTimersByTimeAsync(60_000); // resolves, then the bot plays; my next turn comes round
      for (let i = 0; i < 60 && !g.store.isMyTurn(); i++) await vi.advanceTimersByTimeAsync(1000);
      expect(g.store.isMyTurn()).toBe(true);
      g.server['tokens'].set(g.store.myPlayerId()!, 3);
      g.events.length = 0;
      const t = g.track();

      await g.hub.submitGuess({ title: t.title, artist: t.artist });
      expect(g.events).toEqual([]);
      await g.hub.submitPlacement(placementIntervals(g.store.myTimeline())[0]);
      expect(g.store.lastReveal()?.tokenAwarded).toBe(false);
      expect(g.events).not.toContain('TokensChanged');
    });

    it('reports a skip as the skipper\'s TokensChanged, AudioReady then DeadlineChanged on the same round, once per turn', async () => {
      const g = await startedGame();
      const first = g.track();
      g.giveMeTokens(2);
      await g.hub.submitGuess({ title: first.title, artist: first.artist }); // forfeited by the skip
      const roundNumber = g.store.roundState()!.roundNumber;
      const oldAudio = g.store.audioToken();
      g.events.length = 0;

      await g.hub.useSkipToken();

      expect(g.events).toEqual(['TokensChanged', 'AudioReady', 'DeadlineChanged']);
      expect(g.store.myTokens()).toBe(1);
      expect(g.store.skippedThisTurn()).toBe(true);
      expect(g.store.roundState()?.roundNumber).toBe(roundNumber);
      expect(g.store.audioToken()).not.toBe(oldAudio);
      expect(g.track()).not.toBe(first);

      // the new track takes a fresh guess, even though one was spent on the old one
      const second = g.track();
      await g.hub.submitGuess({ title: second.title, artist: second.artist });
      expect(g.lastError()).toBeUndefined();
      expect(g.store.myTokens()).toBe(1);

      await g.hub.useSkipToken(); // one skip per turn even with a token in hand
      expect(g.lastError()).toBe(GameErrorCode.SkipNotAllowed);
      expect(g.store.myTokens()).toBe(1);
      expect(g.events.filter((e) => e === 'DeadlineChanged')).toHaveLength(1);

      // Only the guess on the new track earns, at the reveal.
      await g.hub.submitPlacement(placementIntervals(g.store.myTimeline())[0]);
      expect(g.store.lastReveal()?.tokenAwarded).toBe(true);
      expect(g.store.myTokens()).toBe(2);
    });

    it("stamps its own clock, like the server's broadcaster, on every event with an absolute instant", async () => {
      const s = setup(11);
      const code = await enterLobby(s, 10);
      const stamped: { event: string; serverNowUtc: string }[] = [];
      for (const event of ['TurnStarted', 'DeadlineChanged', 'GamePaused', 'GameState'] as const) {
        s.hub.on(event).subscribe((e) => stamped.push({ event, serverNowUtc: e.serverNowUtc }));
      }
      await s.hub.setReady(true);
      await s.hub.startGame();
      const server = TestBed.inject(FakeGameServer);
      const first = server['round']!.track;
      await s.hub.submitGuess({ title: first.title, artist: first.artist });
      // A correct guess pays its token only at the reveal, so the skip needs one already held.
      server['tokens'].set(s.store.myPlayerId()!, 1);

      await s.hub.useSkipToken();
      await s.hub.pauseGame();
      await s.hub.joinRoom(code);

      expect(stamped.map((e) => e.event)).toEqual(['TurnStarted', 'DeadlineChanged', 'GamePaused', 'GameState']);
      for (const { serverNowUtc } of stamped) expect(serverNowUtc).toBe(new Date().toISOString());
    });

    it('restarts the turn deadline on a skip, and the timeout places the card at the new one', async () => {
      const g = await startedGame();
      g.giveMeTokens(1);
      await vi.advanceTimersByTimeAsync(20_000);

      await g.hub.useSkipToken();

      expect(Date.parse(g.store.roundState()!.deadlineUtc!)).toBe(Date.now() + 45_000);
      await vi.advanceTimersByTimeAsync(44_000); // past the original deadline
      expect(g.store.phase()).toBe('awaitingPlacement');
      await vi.advanceTimersByTimeAsync(1_000);
      expect(g.store.lastReveal()).not.toBeNull();
    });

    it("pauses the host's game like the server: every clock stops, actions are refused, a resumed Turn gets 10 s", async () => {
      const g = await startedGame();
      await vi.advanceTimersByTimeAsync(40_000);

      await g.hub.pauseGame();
      expect(g.store.pausedAt()).not.toBeNull();
      expect(g.store.audioToken()).toBeNull();
      await g.hub.pauseGame();
      expect(g.lastError()).toBe(GameErrorCode.GamePaused);
      await g.hub.submitPlacement({ lowerBoundYear: null, upperBoundYear: null });
      expect(g.lastError()).toBe(GameErrorCode.GamePaused);
      await vi.advanceTimersByTimeAsync(10 * 60_000);
      expect(g.store.lastReveal()).toBeNull();

      await g.hub.resumeGame();
      expect(g.store.pausedAt()).toBeNull();
      expect(g.store.audioToken()).not.toBeNull();
      expect(Date.parse(g.store.roundState()!.deadlineUtc!)).toBe(Date.now() + 10_000);
      await g.hub.resumeGame();
      expect(g.lastError()).toBe(GameErrorCode.NotPaused);
      await vi.advanceTimersByTimeAsync(10_000);
      expect(g.store.lastReveal()).not.toBeNull();

      // Between turns the gap starts over.
      await g.hub.pauseGame();
      await vi.advanceTimersByTimeAsync(60_000);
      expect(g.store.phase()).toBe('revealed');
      await g.hub.resumeGame();
      await vi.advanceTimersByTimeAsync(5_000);
      expect(g.store.phase()).toBe('awaitingPlacement');
    });
  });
});
