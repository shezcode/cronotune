import { GameErrorCodeValue } from './contract';

/** Server codes are stable; display copy belongs to the client's locale, not the server's message. */
export function gameErrorMessage(code: GameErrorCodeValue): string {
  const messages: Record<GameErrorCodeValue, string> = {
    InvalidDisplayName: $localize`Use 2–32 characters for your display name.`,
    SkipNotAllowed: $localize`You cannot skip this track.`,
    PlacementNotAllowed: $localize`You cannot place a card right now.`,
    InvalidPlacement: $localize`Choose a valid gap in the timeline.`,
    InvalidGuess: $localize`Enter both the title and artist.`,
    GuessNotAllowed: $localize`You cannot guess right now.`,
    GuessAlreadySubmitted: $localize`You already guessed this track.`,
    NotYourTurn: $localize`It is not your turn.`,
    NotHost: $localize`Only the host can do that.`,
    NotEnoughPlayers: $localize`At least two players are needed.`,
    PlayersNotReady: $localize`Wait until every player is ready.`,
    NoSuchSeat: $localize`You no longer have a seat in this room.`,
    GameAlreadyStarted: $localize`The game has already started.`,
    SeatTakenOver: $localize`Your seat was opened in another tab.`,
    StartFailed: $localize`Could not start the game. Try again.`,
    DeckTooSmall: $localize`This deck does not have enough tracks. Choose another deck.`,
    GameNotOver: $localize`The game is not over yet.`,
    ReturnToLobbyFailed: $localize`Could not return to the lobby. Try again.`,
    InvalidAudioMode: $localize`Choose a valid audio mode.`,
    InvalidDeck: $localize`Choose one of the available decks.`,
    InvalidTurnDuration: $localize`Choose 30, 45, 60 or 90 seconds.`,
    InvalidTargetCards: $localize`Choose 5, 10, 15 or 20 cards.`,
    GamePaused: $localize`The game is paused.`,
    NotPaused: $localize`The game is not paused.`,
    PauseNotAllowed: $localize`You cannot pause right now.`,
    SoloGame: $localize`This room is someone's Solo game. Nobody else can join it.`,
  };
  return messages[code] ?? $localize`Something went wrong. Please try again.`;
}
