using Cronotune.Domain.ValueObjects;

namespace Cronotune.Domain.Tests.ValueObjects;

public class RoomCodeTests
{
    [Fact]
    public void Generate_ProducesSixCharacterCode()
    {
        var roomCode = RoomCode.Generate();

        Assert.Equal(6, roomCode.Value.Length);
    }

    [Fact]
    public void Generate_OnlyUsesUnambiguousUppercaseAlphanumericCharacters()
    {
        const string allowed = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // excludes O, 0, I, 1

        // Generate many codes so a forbidden character showing up by chance would surface reliably.
        for (var i = 0; i < 1000; i++)
        {
            var roomCode = RoomCode.Generate();

            Assert.All(roomCode.Value, c => Assert.Contains(c, allowed));
        }
    }

    [Fact]
    public void TryParse_AcceptsAValidSixCharacterCode()
    {
        var accepted = RoomCode.TryParse("HX7K2M", out var roomCode);

        Assert.True(accepted);
        Assert.Equal("HX7K2M", roomCode.Value);
    }

    [Theory]
    [InlineData("HX7K2")]      // too short
    [InlineData("HX7K2MX")]    // too long
    [InlineData("hx7k2m")]     // lowercase
    [InlineData("HX7K2O")]     // contains excluded O
    [InlineData("HX7K20")]     // contains excluded 0
    [InlineData("HX7K2I")]     // contains excluded I
    [InlineData("HX7K21")]     // contains excluded 1
    public void TryParse_RejectsInvalidInput(string input)
    {
        var accepted = RoomCode.TryParse(input, out _);

        Assert.False(accepted);
    }

    [Fact]
    public void TwoRoomCodesWithTheSameValue_AreEqual()
    {
        RoomCode.TryParse("HX7K2M", out var first);
        RoomCode.TryParse("HX7K2M", out var second);

        Assert.Equal(first, second);
        Assert.True(first == second);
    }
}
