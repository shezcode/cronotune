namespace Cronotune.Domain.Rules;

public static class PlayerDisplayName
{
    public static string? Normalize(string? value)
    {
        var name = value?.Trim();
        return name is { Length: >= 2 and <= 32 } && !name.Any(char.IsControl) ? name : null;
    }
}
