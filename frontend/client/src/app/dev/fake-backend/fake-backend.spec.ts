import { TestBed } from '@angular/core/testing';
import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { AuthService, SESSION_STORAGE } from '../../core/auth/auth.service';
import { authInterceptor } from '../../core/auth/auth.interceptor';
import { SignalrService } from '../../core/realtime/signalr.service';
import { GameStore } from '../../state/game.store';
import { placementIntervals } from '../../core/game/placement-intervals';
import {
  CreateRoomResponse,
  DeckDto,
  GameStartedEvent,
  GameStateEvent,
  HubEvent,
  HubEventName,
  JoinRoomResponse,
  LobbyStateResponse,
} from '../../core/api/contract';
import { fakeHttpInterceptor, provideFakeBackend } from './provide-fake-backend';
import { FAKE_TRACKS } from './fake-tracks';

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
    const winnerCards = result.finalStandings.find((f) => f.playerId === result.winnerId)!.cardCount;
    expect(winnerCards).toBe(TARGET);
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

  it("ignores the host's SetReady without an event: the host is ready from seating (spec §7.1)", async () => {
    const s = setup();
    await enterLobby(s, 3);
    const events: unknown[] = [];
    s.hub.on('PlayerReadyChanged').subscribe((e) => events.push(e));

    await s.hub.setReady(false);

    expect(events).toEqual([]);
    expect(s.store.players().find((p) => p.playerId === s.store.myPlayerId())?.isReady).toBe(true);
  });

  it('sends currentRound null (and no audioToken) when the snapshot lands between turns', async () => {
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
    expect(snapshots[0].audioToken).toBeUndefined();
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
});
