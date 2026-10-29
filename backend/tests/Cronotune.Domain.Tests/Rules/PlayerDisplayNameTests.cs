using Cronotune.Domain.Rules;

namespace Cronotune.Domain.Tests.Rules;

public class PlayerDisplayNameTests
{
    [Fact]
    public void Normalize_TrimsTheName() => Assert.Equal("Ana", PlayerDisplayName.Normalize(" Ana "));

    [Theory]
    [InlineData(null)]
    [InlineData("A")]
    [InlineData("a\0b")]
    [InlineData("a\tb")]
    [InlineData("\u200B\u200B")] // zero-width spaces render blank
    [InlineData("Ana\u202Eabc")] // right-to-left override can impersonate another player
    public void Normalize_RejectsUnusableNames(string? value) => Assert.Null(PlayerDisplayName.Normalize(value));
}
