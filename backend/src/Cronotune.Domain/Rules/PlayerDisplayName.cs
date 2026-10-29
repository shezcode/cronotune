using System.Globalization;

namespace Cronotune.Domain.Rules;

public static class PlayerDisplayName
{
    public const string Requirement = "Use 2–32 characters without control characters for your name.";

    // Control (Cc) and format (Cf) characters are refused: Cf covers zero-width spaces and bidi overrides.
    public static string? Normalize(string? value)
    {
        var name = value?.Trim();
        return name is { Length: >= 2 and <= 32 } && !name.Any(IsHidden) ? name : null;
    }

    private static bool IsHidden(char c) =>
        char.IsControl(c) || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.Format;
}
