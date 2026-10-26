namespace Cronotune.Application.Game;

// Which devices play a round's preview (CONTEXT.md "Audio mode"). Clients enforce it: AudioReady still reaches the
// whole room, since the token carries no answer.
public enum AudioMode
{
    AllDevices,

    // Only the active player's device plays, so a group in one room hears the song once.
    ActivePlayerOnly,
}
