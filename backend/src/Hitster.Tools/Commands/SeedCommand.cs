using System.CommandLine;
using Hitster.Application.Abstractions;
using Hitster.Domain.Entities;
using Hitster.Domain.Rules;
using Hitster.Tools.Csv;
using Hitster.Tools.Spotify;
using Microsoft.Extensions.DependencyInjection;

namespace Hitster.Tools.Commands;

// seed matched.csv --playlist <link> --deck <name> --region <EN|ES> [--corrections year-corrections.csv]: upserts the
// tracks and refreshes the deck (spec.md §8.1). Idempotent on spotify_id for tracks and on the playlist for the deck.
public static class SeedCommand
{
    // catalogue builds the database services only when seed runs, so scrape and match need no connection string.
    public static Command Create(Func<ServiceProvider> catalogue)
    {
        var matchedFile = new Argument<FileInfo>("matched-csv") { Description = "A matched.csv written by match" };
        var playlist = new Option<string>("--playlist") { Description = "The Spotify playlist the deck mirrors (link or id)", Required = true };
        var deckName = new Option<string>("--deck") { Description = "The deck's display name", Required = true };
        var region = new Option<Region>("--region") { Description = "EN or ES", Required = true };
        var correctionsFile = new Option<FileInfo>("--corrections") { Description = "A year-corrections.csv of reviewed years" };
        var command = new Command("seed", "Store the matched tracks and create or refresh their deck")
        {
            matchedFile,
            playlist,
            deckName,
            region,
            correctionsFile,
        };

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var output = parseResult.InvocationConfiguration.Output;
            try
            {
                var playlistId = PlaylistLinks.TryParseId(parseResult.GetRequiredValue(playlist))
                    ?? throw new SeederException($"--playlist is not a Spotify playlist link or id: {parseResult.GetRequiredValue(playlist)}");
                var rows = await MatchedTracksCsv.ReadAsync(parseResult.GetRequiredValue(matchedFile).FullName, cancellationToken);
                var corrections = parseResult.GetValue(correctionsFile) is { } file
                    ? await YearCorrectionsCsv.ReadAsync(file.FullName, cancellationToken)
                    : [];

                await using var services = Catalogue.Build(catalogue);
                await using var scope = services.CreateAsyncScope();
                var tracks = scope.ServiceProvider.GetRequiredService<ITrackRepository>();
                var decks = scope.ServiceProvider.GetRequiredService<IDeckRepository>();

                var seeded = new List<Track>(rows.Count);
                var skipped = new List<string>();
                var corrected = 0;
                foreach (var row in rows)
                {
                    var stored = await tracks.GetBySpotifyIdAsync(row.SpotifyId, cancellationToken);
                    // The file is the reviewed record, so it also replaces a Manual year stored by an earlier correction.
                    var isCorrected = corrections.TryGetValue(row.SpotifyId, out var correctedYear);
                    int? manualYear = isCorrected ? correctedYear
                        : stored is { YearSource: YearSource.Manual } ? stored.ReleaseYear
                        : null;
                    corrected += isCorrected ? 1 : 0;
                    // A rejected candidate's date is some other recording's, so it gets no vote.
                    var decision = YearCorrectionPolicy.Decide(
                        deezerYear: row.Accepted ? YearOf(row.DeezerReleaseDate) : null,
                        spotifyYear: YearOf(row.ReleaseDate),
                        musicBrainzYear: YearOf(row.MusicBrainzReleaseDate),
                        manualYear: manualYear);
                    if (decision is null)
                    {
                        skipped.Add(row.SpotifyId);
                        continue;
                    }

                    seeded.Add(await tracks.UpsertAsync(new Track
                    {
                        SpotifyId = row.SpotifyId,
                        DeezerId = row.Accepted ? row.DeezerId : null, // null = unplayable (spec.md §4.1)
                        Title = row.Title,
                        Artist = row.Artist,
                        ReleaseYear = decision.Year,
                        YearSource = decision.Source,
                        YearVerified = decision.Verified,
                        DurationMs = row.DurationMs,
                        MatchConfidence = (float)row.MatchConfidence,
                    }, cancellationToken));
                }

                // The threshold counts playable tracks only: unplayable ones are never drawn (spec.md §4.1).
                var playable = seeded.Where(track => track.IsPlayable()).ToList();
                var verified = playable.Count(track => track.YearVerified);
                var isActive = Deck.MeetsActivationThreshold(verified, playable.Count);
                var deck = await decks.UpsertAsync(new Deck
                {
                    Name = parseResult.GetRequiredValue(deckName),
                    Region = parseResult.GetRequiredValue(region),
                    SourcePlaylistId = playlistId,
                    IsActive = isActive,
                }, seeded.Select(track => track.Id).ToList(), cancellationToken);

                await output.WriteLineAsync(
                    $"Deck \"{deck.Name}\" ({deck.Id}): {seeded.Count} tracks, {playable.Count} playable, {verified} of those year-verified. "
                    + (isActive ? "Active." : $"Inactive: needs {Deck.ActivationThresholdPercent}% of playable tracks year-verified."));
                if (corrected > 0)
                {
                    await output.WriteLineAsync($"Took {corrected} years from the corrections file.");
                }

                if (skipped.Count > 0)
                {
                    await output.WriteLineAsync($"Skipped {skipped.Count} with no release year from either source: {string.Join(", ", skipped)}");
                }

                return 0;
            }
            catch (SeederException failure)
            {
                await parseResult.InvocationConfiguration.Error.WriteLineAsync(failure.Message);
                return 1;
            }
        });
        return command;
    }

    // Dates are "1975", "1975-10" or "1975-10-31"; anything else, or an empty cell, is no vote.
    private static int? YearOf(string? date) =>
        date is { Length: >= 4 } && int.TryParse(date.AsSpan(0, 4), out var year) && year > 0 ? year : null;
}
