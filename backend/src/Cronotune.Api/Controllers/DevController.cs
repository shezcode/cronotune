using Cronotune.Application.Game;
using Cronotune.Domain.Entities;
using Cronotune.Domain.ValueObjects;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Cronotune.Api.Controllers;

// Dev mode's room inspector: everything the server knows about a room, the mystery track included, for play-testing.
// It breaks spec.md §7.4's secrecy on purpose, so it answers 404 unless DevMode:Enabled is set (Development only).
[AllowAnonymous]
[ApiController]
[Route("api/dev/rooms")]
public sealed class DevController(DevModeSettings devMode, GameSessionRegistry sessions, TimeProvider time)
    : ControllerBase
{
    [HttpGet("{roomCode}")]
    public async Task<IActionResult> Get(string roomCode, CancellationToken cancellationToken)
    {
        if (!devMode.Enabled || !RoomCode.TryParse(roomCode, out var code))
            return NotFound();

        // Polling is not room activity: it must not keep an idle room from expiring.
        var result = await sessions.WithSessionAsync(code, session => Task.FromResult(Inspect(session)),
            cancellationToken, recordActivity: false);
        return result.Found ? Ok(result.Value) : NotFound();
    }

    private object Inspect(GameSession session)
    {
        var track = session.CurrentTrack;
        var pile = session.DrawPile?.Snapshot() ?? [];
        var active = session.ActivePlayerId is { } id ? session.FindSeat(id) : null;
        return new
        {
            ServerNow = time.GetUtcNow(),
            Phase = session.Phase.ToString(),
            session.PhaseDeadline,
            session.RoundId,
            session.RoundNumber,
            session.ActivePlayerId,
            session.PlacementLocked,
            PendingPlacement = session.PendingPlacement is { } pick
                ? new { pick.LowerBound, pick.UpperBound }
                : null,
            session.HasSkippedThisTurn,
            session.HasGuessedCurrentTrack,
            session.CorrectGuessForCurrentTrack,
            session.CurrentAudioToken,
            session.TargetCards,
            CurrentTrack = track is null ? null : Face(track),
            // A skip sends the track to the bottom, and nothing else adds to the pile during a turn.
            SkippedTrack = session.HasSkippedThisTurn && pile.Count > 0 ? Face(pile[^1]) : null,
            NextTracks = pile.Take(3).Select(Face),
            DrawPileCount = pile.Count,
            // The active player's gaps, each judged against the current track exactly as SubmitPlacement would.
            Gaps = active is null ? [] : active.Timeline.PlacementIntervals().Select(gap => new
            {
                gap.LowerBound,
                gap.UpperBound,
                Correct = track is not null && gap.Contains(track.ReleaseYear),
            }),
            Players = session.Players.OrderBy(player => player.TurnOrder).Select(player => new
            {
                player.Id,
                player.DisplayName,
                player.TurnOrder,
                player.IsConnected,
                player.Tokens,
                IsActive = player.Id == session.ActivePlayerId,
                IsHost = player.Id == session.HostSeatId,
                Timeline = player.Timeline.Cards.Select(Face),
            }),
        };
    }

    private static object Face(Track track) =>
        new { track.Title, track.Artist, track.ReleaseYear, track.DeezerId, YearSource = track.YearSource.ToString() };
}
