namespace Hitster.Application.Game;

// Play-testing aids, read from the "DevMode" configuration section. Only appsettings.Development.json turns them on;
// with Enabled false (the default) the game behaves exactly as specified and the dev endpoint answers 404.
public sealed class DevModeSettings
{
    public bool Enabled { get; init; }

    // Tokens every player holds when the game starts, capped at GamePlayer.MaxTokens.
    public int StartingTokens { get; init; }
}
