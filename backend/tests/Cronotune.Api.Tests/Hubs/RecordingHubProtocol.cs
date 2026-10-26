using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Protocol;

namespace Cronotune.Api.Tests.Hubs;

// Observe the actual JSON frames, including events with no registered handler. Registering a fixed list of
// event names alone could silently miss a newly introduced event leaking the mystery track (spec.md §9.1).
internal sealed class RecordingHubProtocol(Action<string, JsonElement> record) : IHubProtocol
{
    private readonly JsonHubProtocol _json = new();

    public string Name => _json.Name;
    public int Version => _json.Version;
    public TransferFormat TransferFormat => _json.TransferFormat;
    public bool IsVersionSupported(int version) => _json.IsVersionSupported(version);
    public ReadOnlyMemory<byte> GetMessageBytes(HubMessage message) => _json.GetMessageBytes(message);
    public void WriteMessage(HubMessage message, IBufferWriter<byte> output) => _json.WriteMessage(message, output);

    public bool TryParseMessage(ref ReadOnlySequence<byte> input, IInvocationBinder binder, [NotNullWhen(true)] out HubMessage? message)
    {
        if (input.PositionOf((byte)0x1e) is { } end)
        {
            using var frame = JsonDocument.Parse(input.Slice(0, end));
            var root = frame.RootElement;
            if (root.GetProperty("type").GetInt32() == 1)
            {
                record(root.GetProperty("target").GetString()!, root.GetProperty("arguments")[0]);
            }
        }

        return _json.TryParseMessage(ref input, binder, out message);
    }
}
