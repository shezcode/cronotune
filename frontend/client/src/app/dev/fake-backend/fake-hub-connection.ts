import { HubConnectionLike } from '../../core/realtime/hub-connection';
import {
  HubMethod,
  SetAudioModeArgs,
  SetDeckArgs,
  SetTargetCardsArgs,
  SetTurnDurationArgs,
  SubmitGuessArgs,
  SubmitPlacementArgs,
} from '../../core/api/contract';
import { FakeGameServer, seatIdOf } from './fake-game-server';

/** Plugs `FakeGameServer` into `SignalrService` through `HUB_CONNECTION_FACTORY`. */
export class FakeServerHubConnection implements HubConnectionLike {
  private handlers = new Map<string, ((payload: never) => void)[]>();
  private closed: (() => void)[] = [];

  constructor(
    private readonly server: FakeGameServer,
    private readonly playerId: () => string,
  ) {}

  async start(): Promise<void> {
    this.server.attach((event, payload) => this.handlers.get(event)?.forEach((h) => h(payload as never)));
  }

  async stop(): Promise<void> {
    this.server.detach();
    this.closed.forEach((h) => h());
  }

  on(event: string, handler: (payload: never) => void): void {
    // like the real HubConnection, every handler registered for an event runs
    this.handlers.set(event, [...(this.handlers.get(event) ?? []), handler]);
  }

  async invoke(method: string, ...args: unknown[]): Promise<unknown> {
    const me = seatIdOf(this.playerId());
    const arg = args[0];
    switch (method) {
      case HubMethod.JoinRoom:
        this.server.joinHub((arg as { roomCode: string }).roomCode, me);
        break;
      case HubMethod.LeaveRoom:
        this.server.leaveHub(me);
        break;
      case HubMethod.SetDisplayName:
        this.server.setDisplayName(me, (arg as { displayName: string }).displayName);
        break;
      case HubMethod.SetReady:
        this.server.setReady(me, (arg as { ready: boolean }).ready);
        break;
      case HubMethod.SetAudioMode:
        this.server.setAudioMode(me, (arg as SetAudioModeArgs).mode);
        break;
      case HubMethod.SetDeck:
        this.server.setDeck(me, (arg as SetDeckArgs).deckId);
        break;
      case HubMethod.SetTurnDuration:
        this.server.setTurnDuration(me, (arg as SetTurnDurationArgs).seconds);
        break;
      case HubMethod.SetTargetCards:
        this.server.setTargetCards(me, (arg as SetTargetCardsArgs).targetCards);
        break;
      case HubMethod.StartGame:
        this.server.startGame(me);
        break;
      case HubMethod.SubmitGuess:
        this.server.submitGuess(me, (arg as SubmitGuessArgs).title, (arg as SubmitGuessArgs).artist);
        break;
      case HubMethod.SubmitPlacement:
        this.server.submitPlacement(me, arg as SubmitPlacementArgs);
        break;
      case HubMethod.SelectPlacement:
        this.server.selectPlacement(me, arg as SubmitPlacementArgs);
        break;
      case HubMethod.UseSkipToken:
        this.server.useSkipToken(me);
        break;
      case HubMethod.ReturnToLobby:
        this.server.returnToLobby(me);
        break;
      case HubMethod.PauseGame:
        this.server.pauseGame(me);
        break;
      case HubMethod.ResumeGame:
        this.server.resumeGame(me);
        break;
      default:
        throw new Error(`Fake hub: unknown method ${method}`);
    }
    return undefined;
  }

  onreconnecting(): void {}
  onreconnected(): void {}
  onclose(handler: () => void): void {
    this.closed.push(handler);
  }
}
