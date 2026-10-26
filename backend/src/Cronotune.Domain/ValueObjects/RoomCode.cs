namespace Cronotune.Domain.ValueObjects;

public readonly record struct RoomCode
{
    public const int Length = 6;

    // Uppercase alphanumeric, excluding O/0 and I/1 (spec.md §4.3: visually ambiguous characters).
    private const string AllowedCharacters = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public string Value { get; }

    private RoomCode(string value)
    {
        Value = value;
    }

    public static RoomCode Generate()
    {
        var chars = new char[Length];
        for (var i = 0; i < Length; i++)
        {
            chars[i] = AllowedCharacters[Random.Shared.Next(AllowedCharacters.Length)];
        }

        return new RoomCode(new string(chars));
    }

    public static bool TryParse(string? input, out RoomCode roomCode)
    {
        if (input is not null && input.Length == Length && input.All(c => AllowedCharacters.Contains(c)))
        {
            roomCode = new RoomCode(input);
            return true;
        }

        roomCode = default;
        return false;
    }

    public override string ToString() => Value;
}
