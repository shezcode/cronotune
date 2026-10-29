using System.Text.Json;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.SignalR.Protocol;
using Microsoft.Extensions.DependencyInjection;

namespace Cronotune.Api.Tests.Hubs;

// A real HubConnection to /hubs/game over the TestServer's WebSocket transport, carrying the JWT as ?access_token=
// the way a browser does (spec.md §7). It records every server event so tests can wait for one.
public sealed class HubClient : IAsyncDisposable
{
    private static readonly string[] EventNames =
    [
        "PlayerJoined", "PlayerNameChanged", "PlayerLeft", "PlayerConnectionChanged", "PlayerReadyChanged", "HostChanged", "GameStarted",
        "GameError", "TurnStarted", "GameEnded", "TokensChanged", "PlacementLocked", "RoundResolved", "RoomClosed",
        "TimelineChanged", "TrackDrawn", "AudioReady", "DeadlineChanged", "GameState",
    ];

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly HubConnection _connection;
    private readonly List<(string Name, JsonElement Payload)> _received = [];
    private TaskCompletionSource _arrived = NewSignal();

    private HubClient(HubConnection connection)
    {
        _connection = connection;
        foreach (var name in EventNames)
        {
            _connection.On<JsonElement>(name, _ => { });
        }
    }

    public static async Task<HubClient> ConnectAsync(TestServer server, string token)
    {
        HubClient? client = null;
        var builder = new HubConnectionBuilder();
        builder.Services.AddSingleton<IHubProtocol>(new RecordingHubProtocol((name, payload) => client!.Record(name, payload)));
        var connection = builder
            .WithUrl(new Uri(server.BaseAddress, $"hubs/game?access_token={Uri.EscapeDataString(token)}"), options =>
            {
                options.Transports = HttpTransportType.WebSockets;
                options.SkipNegotiation = true;
                options.WebSocketFactory = (context, cancellationToken) =>
                    new(server.CreateWebSocketClient().ConnectAsync(context.Uri, cancellationToken));
            })
            .Build();
        client = new HubClient(connection);
        await connection.StartAsync();
        return client;
    }

    public Task InvokeAsync(string method, params object[] args) => _connection.InvokeCoreAsync(method, args);

    // The nth event of that name matching the predicate, received already or within the timeout.
    public async Task<JsonElement> WaitForAsync(string name, Func<JsonElement, bool>? match = null, int nth = 1)
    {
        using var timeout = new CancellationTokenSource(Timeout);
        while (true)
        {
            Task arrived;
            lock (_received)
            {
                var seen = 0;
                foreach (var (eventName, payload) in _received)
                {
                    if (eventName == name && (match?.Invoke(payload) ?? true) && ++seen == nth)
                    {
                        return payload;
                    }
                }

                arrived = _arrived.Task;
            }

            try
            {
                await arrived.WaitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                throw new TimeoutException($"No {name} event arrived within {Timeout.TotalSeconds} s.");
            }
        }
    }

    public Task<JsonElement> WaitForErrorAsync(string code, int nth = 1) =>
        WaitForAsync("GameError", payload => payload.GetProperty("code").GetString() == code, nth);

    public IReadOnlyList<(string Name, JsonElement Payload)> Received
    {
        get
        {
            lock (_received)
            {
                return _received.ToList();
            }
        }
    }

    public bool HasReceived(string name, Func<JsonElement, bool>? match = null)
    {
        lock (_received)
        {
            return _received.Any(received => received.Name == name && (match?.Invoke(received.Payload) ?? true));
        }
    }

    public ValueTask DisposeAsync() => _connection.DisposeAsync();

    private void Record(string name, JsonElement payload)
    {
        lock (_received)
        {
            _received.Add((name, payload.Clone()));
            _arrived.SetResult();
            _arrived = NewSignal();
        }
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
