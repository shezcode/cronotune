import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter, withComponentInputBinding } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { Subject } from 'rxjs';
import { GameBoard } from './game-board';
import { GameStore } from '../../../state/game.store';
import { SignalrService } from '../../../core/realtime/signalr.service';
import { RoomsApi } from '../../../core/api/rooms.api';
import { OutcomeCue } from '../outcome-cue/outcome-cue';
import { AudioOutput } from '../../../core/audio/audio-output.service';
import { HubConnectionStatus } from '../../../core/realtime/hub-connection';
import { HubEvent, HubEventMap, HubEventName } from '../../../core/api/contract';

@Component({ template: 'home' })
class Home {}

const player = (playerId: string, turnOrder: number) => ({
  playerId,
  displayName: playerId,
  turnOrder,
  isConnected: true,
  isReady: true,
});

it('a player who leaves the board by navigating home hears no Outcome cue when a later Round resolves', async () => {
  vi.spyOn(HTMLMediaElement.prototype, 'load').mockImplementation(() => {});
  vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue(undefined);
  const subjects = new Map<HubEventName, Subject<unknown>>(
    Object.values(HubEvent).map((n) => [n, new Subject<unknown>()]),
  );
  // A hub that, like the real one, keeps delivering events until disconnect() is called.
  let connected = true;
  const hub = {
    connectionState: signal<HubConnectionStatus>('connected'),
    on: (name: HubEventName) => subjects.get(name)!.asObservable(),
    reconnected: new Subject<void>(),
    connect: vi.fn().mockResolvedValue(undefined),
    joinRoom: vi.fn().mockResolvedValue(undefined),
    isInRoom: vi.fn(() => connected),
    room: vi.fn(() => (connected ? 'ABC123' : null)),
    disconnect: vi.fn(async () => void (connected = false)),
  };
  const emit = <K extends HubEventName>(name: K, payload: HubEventMap[K]) => {
    if (connected) subjects.get(name)!.next(payload);
  };
  TestBed.configureTestingModule({
    providers: [
      provideRouter(
        [
          { path: '', component: Home },
          { path: 'game/:roomCode', component: GameBoard },
        ],
        withComponentInputBinding(),
      ),
      { provide: SignalrService, useValue: hub },
      { provide: RoomsApi, useValue: { lobby: vi.fn().mockResolvedValue({ status: 'InProgress' }) } },
    ],
  });
  TestBed.inject(GameStore).applyJoin({
    sessionId: 's', playerId: 'me', hostPlayerId: 'me', players: [player('me', 0), player('bot', 1)],
    audioMode: 'AllDevices', turnDurationSeconds: 45, targetCards: 10, deckId: 'deck-en',
  });
  const cue = vi.spyOn(TestBed.inject(AudioOutput), 'cue').mockImplementation(() => {});
  TestBed.inject(OutcomeCue); // what provideAppInitializer does in app.config.ts

  const harness = await RouterTestingHarness.create('/game/ABC123');
  emit('TurnStarted', {
    roundId: 'r1',
    activePlayerId: 'bot',
    roundNumber: 1,
    deadlineUtc: '2099-01-01T00:00:45Z',
    serverNowUtc: new Date().toISOString(),
  });

  // The wordmark in the game header (routerLink="/") or the browser's Back button.
  await TestBed.inject(Router).navigateByUrl('/');
  await harness.fixture.whenStable();

  emit('RoundResolved', {
    roundId: 'r1', track: { title: 'T', artist: 'A', releaseYear: 1999 }, outcome: 'Correct',
    awardedToPlayerId: 'bot', tokenAwarded: false,
  });
  expect(cue).not.toHaveBeenCalled();
});
