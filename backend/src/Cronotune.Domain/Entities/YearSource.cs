namespace Cronotune.Domain.Entities;

public enum YearSource
{
    Spotify,
    Deezer,
    Manual,
    MusicBrainz, // the recording's first release (docs/adr/0006)
    Wikidata, // the song's publication date (docs/adr/0008)
}
