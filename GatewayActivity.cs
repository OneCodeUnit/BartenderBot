using System.Net.WebSockets;
using DSharpPlus.Net.Gateway;
using DSharpPlus.Net.Gateway.Compression;

namespace BartenderBot;

/// <summary>Отслеживает входящие кадры, включая подтверждения heartbeat в тихих каналах.</summary>
internal sealed class GatewayActivity(TimeProvider clock)
{
    internal static readonly TimeSpan Timeout = TimeSpan.FromMinutes(20);
    private long lastReceived = clock.GetTimestamp();

    internal void RecordFrame() => Interlocked.Exchange(ref lastReceived, clock.GetTimestamp());

    internal async Task WaitForSilenceAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var remaining = Timeout - clock.GetElapsedTime(Interlocked.Read(ref lastReceived));
            if (remaining <= TimeSpan.Zero) return;
            await Task.Delay(remaining, clock, cancellationToken);
        }
    }
}

internal sealed class MonitoredTransport(ITransportService inner, GatewayActivity activity) : ITransportService
{
    public void Initialize(string loggerName, IPayloadDecompressor decompressor) =>
        inner.Initialize(loggerName, decompressor);

    public ValueTask ConnectAsync(string url, CancellationToken cancellationToken) => inner.ConnectAsync(url, cancellationToken);

    public async ValueTask<TransportFrame> ReadAsync(CancellationToken cancellationToken)
    {
        var frame = await inner.ReadAsync(cancellationToken);
        if (frame.TryGetMessage(out _)) activity.RecordFrame();
        return frame;
    }

    public ValueTask WriteAsync(ReadOnlyMemory<byte> payload, WebSocketMessageType messageType) =>
        inner.WriteAsync(payload, messageType);

    public ValueTask DisconnectAsync(WebSocketCloseStatus closeStatus, CancellationToken cancellationToken) => inner.DisconnectAsync(closeStatus, cancellationToken);
    public void Dispose() => inner.Dispose();
}
