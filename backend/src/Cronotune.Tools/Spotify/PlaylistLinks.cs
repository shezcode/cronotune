using System.Text.RegularExpressions;

namespace Cronotune.Tools.Spotify;

public static partial class PlaylistLinks
{
    // https://open.spotify.com/playlist/<id>?si=…, the same with a locale segment (/intl-es/), spotify:playlist:<id>,
    // or a bare id. Null for anything else, such as an album link.
    public static string? TryParseId(string link)
    {
        var match = PlaylistLink().Match(link.Trim());
        return match.Success ? match.Groups["id"].Value : null;
    }

    [GeneratedRegex(@"^(?:https://open\.spotify\.com/(?:intl-[a-z-]+/)?playlist/|spotify:playlist:)?(?<id>[A-Za-z0-9]+)(?:\?.*)?$")]
    private static partial Regex PlaylistLink();
}
