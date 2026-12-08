using Prometheus;

namespace Cronotune.Api;

// Visitor counters for Prometheus (#172): Guests created, logins, registrations and rooms created.
// Unlabelled so no player or room value can ever appear on a series.
public sealed class VisitorMetrics
{
    private readonly Counter _guestsCreated;
    private readonly Counter _logins;
    private readonly Counter _registrations;
    private readonly Counter _roomsCreated;

    public VisitorMetrics(CollectorRegistry registry)
    {
        var factory = Metrics.WithCustomRegistry(registry);
        _guestsCreated = factory.CreateCounter("cronotune_guests_created_total", "Guests created.");
        _logins = factory.CreateCounter("cronotune_logins_total", "Successful logins.");
        _registrations = factory.CreateCounter("cronotune_registrations_total", "Registered user accounts created.");
        _roomsCreated = factory.CreateCounter("cronotune_rooms_created_total", "Rooms created.");
    }

    public void RecordGuestCreated() => _guestsCreated.Inc();

    public void RecordLogin() => _logins.Inc();

    public void RecordRegistration() => _registrations.Inc();

    public void RecordRoomCreated() => _roomsCreated.Inc();
}
