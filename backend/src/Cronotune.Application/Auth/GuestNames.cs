namespace Cronotune.Application.Auth;

// Guests never type a name: it would be a moderation surface (spec.md §3.1).
public static class GuestNames
{
    public static readonly IReadOnlyList<string> Adjectives =
    [
        "Shy", "Wandering", "Groovy", "Mellow", "Electric", "Dusty", "Midnight", "Velvet", "Cosmic", "Sleepy",
        "Funky", "Golden", "Restless", "Neon", "Gentle", "Rowdy", "Smooth", "Lonely", "Jazzy", "Wild",
        "Crimson", "Cheerful", "Sunny", "Brave", "Daydreaming", "Vintage", "Humble", "Lucky", "Moody", "Swinging",
    ];

    public static readonly IReadOnlyList<string> Nouns =
    [
        "Bassist", "Drummer", "Guitarist", "Pianist", "Singer", "Saxophonist", "Violinist", "Trumpeter", "DJ", "Crooner",
        "Rocker", "Poet", "Dancer", "Maestro", "Roadie", "Balladeer", "Cellist", "Flautist", "Songwriter", "Troubadour",
        "Drifter", "Dreamer", "Producer", "Vocalist", "Strummer", "Harpist", "Yodeler", "Beatboxer", "Soloist", "Diva",
    ];

    public static string Generate() =>
        $"{Adjectives[Random.Shared.Next(Adjectives.Count)]} {Nouns[Random.Shared.Next(Nouns.Count)]}";
}
