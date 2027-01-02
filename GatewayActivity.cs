using System.Net.Sockets;
using System.Net.WebSockets;
using Microsoft.Extensions.Logging;
using DSharpPlus.Net.Gateway;
using DSharpPlus.Net.Gateway.Compression;

namespace BartenderBot;

/// <summary>Отслеживает входящие кадры, включая подтверждения heartbeat в тихих каналах.</summary>
internal sealed class GatewayActivity(TimeProvider clock, ILogger<GatewayActivity> logger)
{
    internal static readonly TimeSpan Timeout = TimeSpan.FromMinutes(20);
    private long lastReceived = clock.GetTimestamp();

    private readonly Lock sync = new();
    private long? interruptedAt;
    private int attempts;
    private bool connectedBefore;

    internal TimeSpan Silence => clock.GetElapsedTime(Interlocked.Read(ref lastReceived));

    internal void Interrupt(string reason, int? code = null)
    {
        lock (sync)
        {
            if (interruptedAt.HasValue) return;
            interruptedAt = clock.GetTimestamp();
            logger.LogWarning("Discord gateway interruption detected ({Reason}, code {Code}). Last frame or startup {Silence} ago.",
                reason, code, Silence);
        }
    }

    internal void Connecting()
    {
        lock (sync)
        {
            if (connectedBefore) Interrupt("New connection");
            connectedBefore = true;
            if (interruptedAt is long start)
                logger.LogInformation("Discord gateway reconnect attempt {Attempt} after {Elapsed}.",
                    ++attempts, clock.GetElapsedTime(start));
        }
    }

    internal void ConnectFailed(Exception error)
    {
        Interrupt("Connect failed");
        var cause = error.GetBaseException();
        logger.LogWarning("Discord gateway connect failed ({ErrorType}, socket error {SocketError}).",
            cause.GetType().Name, (cause as SocketException)?.SocketErrorCode);
    }

    internal void SessionEstablished(string sessionEvent)
    {
        lock (sync)
        {
            if (interruptedAt is not long start) return;
            logger.LogInformation("Discord gateway recovered via {SessionEvent} after {Elapsed}, reconnect attempts {Attempts}.",
                sessionEvent, clock.GetElapsedTime(start), attempts);
            interruptedAt = null;
            attempts = 0;
        }
    }

    internal void RecordFrame() => Interlocked.Exchange(ref lastReceived, clock.GetTimestamp());

    internal async Task WaitForSilenceAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var remaining = Timeout - Silence;
            if (remaining <= TimeSpan.Zero) return;
            await Task.Delay(remaining, clock, cancellationToken);
        }
    }
}

internal sealed class MonitoredTransport(ITransportService inner, GatewayActivity activity) : ITransportService
{
    public void Initialize(string loggerName, IPayloadDecompressor decompressor) =>
        inner.Initialize(loggerName, decompressor);

    public async ValueTask ConnectAsync(string url, CancellationToken cancellationToken)
    {
        activity.Connecting();
        try
        {
            await inner.ConnectAsync(url, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            activity.ConnectFailed(ex);
            throw;
        }
    }

    public async ValueTask<TransportFrame> ReadAsync(CancellationToken cancellationToken)
    {
        var frame = await inner.ReadAsync(cancellationToken);
        if (frame.TryGetMessage(out _)) activity.RecordFrame();
        else if (frame.TryGetErrorCode(out int code)) activity.Interrupt("WebSocket closed", code);
        else if (frame.TryGetException<WebSocketException>(out _)) activity.Interrupt("WebSocket read failed");
        return frame;
    }

    public ValueTask WriteAsync(ReadOnlyMemory<byte> payload, WebSocketMessageType messageType) =>
        inner.WriteAsync(payload, messageType);

    public ValueTask DisconnectAsync(WebSocketCloseStatus closeStatus, CancellationToken cancellationToken)
    {
        // DSharpPlus закрывает старый сокет до начала нового ConnectAsync.
        if (closeStatus != WebSocketCloseStatus.NormalClosure)
            activity.Interrupt("Closing socket for reconnect", (int)closeStatus);
        return inner.DisconnectAsync(closeStatus, cancellationToken);
    }

    public void Dispose() => inner.Dispose();
}
