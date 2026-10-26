using Cronotune.Domain.Entities;

namespace Cronotune.Domain.Tests.Entities;

public class TrackTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData(3135556L, true)]
    public void IsPlayable_DependsOnHavingADeezerId(long? deezerId, bool expected)
    {
        var track = new Track
        {
            SpotifyId = "4u7EnebtmKWzUH433cf5Qv",
            Title = "Bohemian Rhapsody",
            Artist = "Queen",
            ReleaseYear = 1975,
            YearSource = YearSource.Deezer,
            DeezerId = deezerId,
        };

        Assert.Equal(expected, track.IsPlayable());
    }
}
