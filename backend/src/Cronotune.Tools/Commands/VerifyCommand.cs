using System.CommandLine;
using Cronotune.Application.Abstractions;
using Cronotune.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;

namespace Cronotune.Tools.Commands;

// verify --deck <id>: what still keeps a deck from being playable (spec.md §8.1). The database keeps only the chosen
// year, so a "year disagreement" shows up as an unverified year (docs/adr/0008).
public static class VerifyCommand
{
    public static Command Create(Func<ServiceProvider> catalogue)
    {
        var deckOption = new Option<string>("--deck") { Description = "The deck id that seed printed", Required = true };
        var command = new Command("verify", "Report a deck's unverified years and tracks with no Deezer id") { deckOption };

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var output = parseResult.InvocationConfiguration.Output;
            try
            {
                var deckId = Guid.TryParse(parseResult.GetRequiredValue(deckOption), out var id)
                    ? id
                    : throw new SeederException($"--deck must be the deck id that seed printed, not {parseResult.GetRequiredValue(deckOption)}.");

                await using var services = Catalogue.Build(catalogue);
                await using var scope = services.CreateAsyncScope();
                var deck = await scope.ServiceProvider.GetRequiredService<IDeckRepository>().GetByIdAsync(deckId, cancellationToken)
                    ?? throw new SeederException($"No deck with id {deckId}.");
                var tracks = await scope.ServiceProvider.GetRequiredService<ITrackRepository>().GetByDeckAsync(deckId, cancellationToken);

                var playable = tracks.Where(track => track.IsPlayable()).ToList();
                var unverified = playable.Where(track => !track.YearVerified).ToList();
                var verifiedCount = playable.Count - unverified.Count;
                var percent = playable.Count == 0 ? 0 : verifiedCount * 100 / playable.Count;

                await output.WriteLineAsync($"Deck \"{deck.Name}\" ({deck.Id}, {deck.Region}): {tracks.Count} tracks, {playable.Count} playable.");
                await output.WriteLineAsync(
                    $"{verifiedCount} of {playable.Count} playable tracks year-verified ({percent}%); "
                    + $"needs {Deck.ActivationThresholdPercent}%. Stored as {(deck.IsActive ? "active" : "inactive")}.");
                await WriteSectionAsync(output, "Unverified years", unverified, track => $"{track.ReleaseYear} ({track.YearSource})");
                await WriteSectionAsync(output, "Missing Deezer id", tracks.Where(track => !track.IsPlayable()).ToList(), _ => "unplayable");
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

    private static async Task WriteSectionAsync(TextWriter output, string heading, IReadOnlyList<Track> tracks, Func<Track, string> detail)
    {
        if (tracks.Count == 0)
        {
            return;
        }

        await output.WriteLineAsync($"{heading} ({tracks.Count}):");
        foreach (var track in tracks)
        {
            await output.WriteLineAsync($"  {track.SpotifyId}  {detail(track)}  {track.Artist} - {track.Title}");
        }
    }
}
