using System.CommandLine;
using Hitster.Application.Abstractions;
using Hitster.Domain.Entities;
using Hitster.Domain.Rules;
using Hitster.Tools.Csv;
using Hitster.Tools.Spotify;
using Microsoft.Extensions.DependencyInjection;

namespace Hitster.Tools.Commands;

// seed matched.csv --playlist <link> --deck <name> --region <EN|ES>: upserts the tracks and refreshes the deck
// (spec.md §8.1). Idempotent on spotify_id for tracks and on the playlist for the deck.
public static class SeedCommand
{
    // catalogue builds the database services only when seed runs, so scrape and match need no connection string.
    public static Command Create(Func<ServiceProvider> catalogue)
    {
        var matchedFile = new Argument<FileInfo>("matched-csv") { Description = "A matched.csv written by match" };
        var playlist = new Option<string>("--playlist") { Description = "The Spotify playlist the deck mirrors (link or id)", Required = true };
        var deckName = new Option<string>("--deck") { Description = "The deck's display name", Required = true };
        var region = new Option<Region>("--region") { Description = "EN or ES", Required = true };
        var command = new Command("seed", "Store the matched tracks and create or refresh their deck")
        {
            matchedFile,
            playlist,
            deckName,
            region,
        };

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var output = parseResult.InvocationConfiguration.Output;
            try
            {
                var playlistId = PlaylistLinks.TryParseId(parseResult.GetRequiredValue(playlist))
                    ?? throw new SeederException($"--playlist is not a Spotify playlist link or id: {parseResult.GetRequiredValue(playlist)}");
                var rows = await MatchedTracksCsv.ReadAsync(parseResult.GetRequiredValue(matchedFile).FullName, cancellationToken);

                await using var services = BuildCatalogue(catalogue);
                await using var scope = services.CreateAsyncScope();
                var tracks = scope.ServiceProvider.GetRequiredService<ITrackRepository>();
                var decks = scope.ServiceProvider.GetRequiredService<IDeckRepository>();

                var seeded = new List<Track>(rows.Count);
                var skipped = new List<string>();
                foreach (var row in rows)
                {
                    var stored = await tracks.GetBySpotifyIdAsync(row.SpotifyId, cancellationToken);
                    // A rejected candidate's date is some other recording's, so it gets no vote.
                    var decision = YearCorrectionPolicy.Decide(
                        deezerYear: row.Accepted ? YearOf(row.DeezerReleaseDate) : null,
                        spotifyYear: YearOf(row.ReleaseDate),
                        manualYear: stored is { YearSource: YearSource.Manual } ? stored.ReleaseYear : null);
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

    private static ServiceProvider BuildCatalogue(Func<ServiceProvider> catalogue)
    {
        try
        {
            return catalogue();
        }
        catch (InvalidOperationException failure)
        {
            throw new SeederException($"{failure.Message} Set ConnectionStrings__Default to the database to seed.");
        }
    }

    // Dates are "1975", "1975-10" or "1975-10-31"; anything else, or an empty cell, is no vote.
    private static int? YearOf(string? date) =>
        date is { Length: >= 4 } && int.TryParse(date.AsSpan(0, 4), out var year) && year > 0 ? year : null;
}
