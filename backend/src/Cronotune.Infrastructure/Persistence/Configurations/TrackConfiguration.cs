using Cronotune.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cronotune.Infrastructure.Persistence.Configurations;

internal sealed class TrackConfiguration : IEntityTypeConfiguration<Track>
{
    public void Configure(EntityTypeBuilder<Track> builder)
    {
        builder.ToTable("tracks");
        builder.HasKey(track => track.Id);

        builder.Property(track => track.SpotifyId).IsRequired();
        builder.HasIndex(track => track.SpotifyId).IsUnique(); // spec.md §4.1: the source of truth for identity
        builder.Property(track => track.Title).IsRequired();
        builder.Property(track => track.Artist).IsRequired();

        // Stored as text: a new member must never renumber rows, and YearSource's zero value is Spotify, which
        // must never silently own a year (CONTEXT.md "Year provenance").
        builder.Property(track => track.YearSource).HasConversion<string>();

        builder.ToTable(table => table.HasCheckConstraint(
            "ck_tracks_match_confidence_range", "match_confidence >= 0 AND match_confidence <= 1")); // §4.1: 0–1

        builder.HasIndex(track => track.DeezerId);

        // spec.md §4.1 timestamps. Shadow properties keep persistence bookkeeping out of the Domain type. now() is
        // the fallback for rows inserted outside EF; CronotuneDbContext stamps both from one clock when EF saves.
        builder.Property<DateTime>(CronotuneDbContext.CreatedAt)
            .HasDefaultValueSql("now()")
            .Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Ignore); // an update, even of a detached track, never rewrites it
        builder.Property<DateTime>(CronotuneDbContext.UpdatedAt).HasDefaultValueSql("now()");

        // The admin verification queue (spec.md §4.1), keyed on TrackRepository.GetUnverifiedAsync's page order:
        // year_verified is constant inside the filter, so it would make a useless key.
        builder.HasIndex(CronotuneDbContext.CreatedAt, nameof(Track.Id))
            .HasFilter("year_verified = false")
            .HasDatabaseName("ix_tracks_unverified_year");
    }
}
