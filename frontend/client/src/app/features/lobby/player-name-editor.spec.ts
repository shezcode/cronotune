import { TestBed } from '@angular/core/testing';
import { Subject } from 'rxjs';
import { HubEvent, HubEventMap, HubEventName } from '../../core/api/contract';
import { SESSION_STORAGE } from '../../core/auth/auth.service';
import { PlayerNameService } from '../../core/auth/player-name.service';
import { SignalrService } from '../../core/realtime/signalr.service';
import { GameStore } from '../../state/game.store';
import { PlayerNameEditor } from './player-name-editor';

async function setup() {
  const streams = new Map<HubEventName, Subject<unknown>>(
    Object.values(HubEvent).map((name) => [name, new Subject<unknown>()]),
  );
  const hub = {
    on: (name: HubEventName) => streams.get(name)!.asObservable(),
    setDisplayName: vi.fn().mockResolvedValue(undefined),
  };
  TestBed.configureTestingModule({
    providers: [
      { provide: SignalrService, useValue: hub },
      { provide: SESSION_STORAGE, useValue: null },
    ],
  });
  const store = TestBed.inject(GameStore);
  store.applyJoin({
    sessionId: 's',
    playerId: 'me',
    hostPlayerId: 'me',
    audioMode: 'AllDevices',
    turnDurationSeconds: 45,
    targetCards: 10,
    deckId: 'deck-en',
    players: [
      {
        playerId: 'me',
        displayName: 'Default name',
        turnOrder: 0,
        isReady: true,
        isConnected: true,
      },
      { playerId: 'other', displayName: 'Other', turnOrder: 1, isReady: false, isConnected: true },
    ],
  });
  const emit = <K extends HubEventName>(name: K, payload: HubEventMap[K]) =>
    streams.get(name)!.next(payload);
  const fixture = TestBed.createComponent(PlayerNameEditor);
  fixture.componentRef.setInput('name', 'Default name');
  await fixture.whenStable();
  const el: HTMLElement = fixture.nativeElement;
  const input = el.querySelector('input')!;
  const button = el.querySelector('button')!;
  async function edit(value: string) {
    input.value = value;
    input.dispatchEvent(new Event('input'));
    await fixture.whenStable();
  }
  return {
    fixture,
    el,
    input,
    button,
    edit,
    hub,
    emit,
    store,
    names: TestBed.inject(PlayerNameService),
  };
}

describe('PlayerNameEditor', () => {
  it('saves a trimmed name through the server, updates the roster and remembers the preference', async () => {
    const s = await setup();
    s.hub.setDisplayName.mockImplementation(async (displayName: string) => {
      s.emit('PlayerNameChanged', { playerId: 'me', displayName });
      s.fixture.componentRef.setInput('name', displayName);
    });
    expect(s.button.disabled).toBe(true);
    await s.edit('  DJ Ñandú 🎵  ');
    s.button.click();
    await s.fixture.whenStable();
    expect(s.hub.setDisplayName).toHaveBeenCalledWith('DJ Ñandú 🎵');
    expect(s.names.preferred()).toBe('DJ Ñandú 🎵');
    expect(s.store.players().map((p) => p.displayName)).toEqual(['DJ Ñandú 🎵', 'Other']);
    expect(s.el.querySelector('[role="status"]')?.textContent).toContain('saved');
  });

  it('blocks blank, short and long names without sending a request', async () => {
    const s = await setup();
    for (const value of [' ', 'x', 'x'.repeat(33)]) {
      await s.edit(value);
      expect(s.button.disabled).toBe(true);
    }
    expect(s.hub.setDisplayName).not.toHaveBeenCalled();
  });

  it('retains the draft and previous preference after a server rejection, allowing a retry', async () => {
    const s = await setup();
    s.names.remember('Previous');
    s.hub.setDisplayName.mockImplementationOnce(async () => {
      s.emit('GameError', { code: 'InvalidDisplayName', message: 'Name rejected.' });
    });
    await s.edit('New name');
    s.button.click();
    await s.fixture.whenStable();
    expect(s.names.preferred()).toBe('Previous');
    expect(s.input.value).toBe('New name');
    expect(s.el.querySelector('[role="alert"]')?.textContent).toContain('Use 2–32 characters for your display name.');
    expect(s.button.disabled).toBe(false);
    s.button.click();
    await s.fixture.whenStable();
    expect(s.names.preferred()).toBe('New name');
  });

  it('does not remember a name when the connection fails', async () => {
    const s = await setup();
    s.hub.setDisplayName.mockRejectedValueOnce(new Error('offline'));
    await s.edit('New name');
    s.button.click();
    await s.fixture.whenStable();
    expect(s.names.preferred()).toBeNull();
    expect(s.el.querySelector('[role="alert"]')?.textContent).toContain('Try again');
    expect(s.button.disabled).toBe(false);
  });
});
