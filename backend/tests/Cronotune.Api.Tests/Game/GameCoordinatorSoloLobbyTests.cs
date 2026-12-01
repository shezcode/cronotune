using Cronotune.Application.Game;

namespace Cronotune.Api.Tests.Game;

// A Solo Lobby: Audio mode is fixed to AllDevices; the other settings work as in any Lobby (CONTEXT.md "Solo game").
public sealed partial class GameCoordinatorTests
{
    [Fact]
    public async Task SoloLobby_RefusesAChangeOfAudioMode_AndItStaysAllDevices()
    {
        var (session, person) = await SoloLobbyAsync();

        AssertError(await _coordinator.SetAudioModeAsync(person, AudioMode.ActivePlayerOnly), GameErrorCodes.InvalidAudioMode);

        Assert.Equal(AudioMode.AllDevices, session.AudioMode);
    }

    [Fact]
    public async Task SoloLobby_StillChangesTurnDurationAndTargetCards()
    {
        var (_, person) = await SoloLobbyAsync();

        Assert.Equal([new TurnDurationChanged(90)], await _coordinator.SetTurnDurationAsync(person, 90));
        Assert.Equal([new TargetCardsChanged(15)], await _coordinator.SetTargetCardsAsync(person, 15));
    }
}
