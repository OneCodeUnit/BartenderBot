using System.Net;
using System.Net.WebSockets;
using DSharpPlus.Net.Gateway.Compression;
using System.Text;
using DSharpPlus;
using DSharpPlus.Entities;
using DSharpPlus.Exceptions;
using DSharpPlus.Net.Abstractions;
using DSharpPlus.Net.Gateway;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BartenderBot.Tests;

public class ConnectionLifecycleTests
{
    [Fact]
    public async Task FailedRestLoginCanDisconnectAndDisposeWithoutMaskingOriginalError()
    {
        var options = BotOptions.FromEnvironment(key => key switch
        {
            "DISCORD_TOKEN" => "test-token",
            "DISCORD_GUILD_ID" => "123",
            "DISCORD_CHANNEL_IDS" => "789",
            _ => null
        });
        var registrations = new ServiceCollection().AddLogging().AddSingleton(options)
            .AddBotCommands(options);
        var handler = new UnauthorizedHandler();
        registrations.AddHttpClient("DSharpPlus.Rest.HttpClient")
            .ConfigurePrimaryHttpMessageHandler(() => handler);
        await using var services = registrations.BuildServiceProvider();
        var client = services.GetRequiredService<DiscordClient>();

        await Assert.ThrowsAsync<UnauthorizedException>(() => client.ConnectAsync());
        Assert.True(handler.Requests > 0);
        await client.DisconnectAsync();
        await client.DisconnectAsync();
        // DI also disposes the real DiscordClient, invoking DisconnectAsync once more.
    }

    [Fact]
    public async Task DisconnectBeforeGatewayStartDoesNotCallUninitializedLibraryCode()
    {
        var inner = new TestGateway();
        var created = false;
        var gateway = new SafeGatewayClient(() => { created = true; return inner; });
        Assert.False(gateway.IsConnected);
        Assert.Equal(TimeSpan.Zero, gateway.Ping);
        Assert.Equal(0, gateway.ShardId);
        await gateway.DisconnectAsync();
        await gateway.DisconnectAsync();
        Assert.False(created);
        Assert.Equal(0, inner.DisconnectCalls);
    }

    [Fact]
    public async Task DisconnectWhileGatewayTaskIsPendingStillClosesConnection()
    {
        var inner = new TestGateway();
        var gateway = new SafeGatewayClient(() => inner);
        var connection = gateway.ConnectAsync("wss://example.invalid");
        Assert.False(connection.IsCompleted);
        await gateway.DisconnectAsync();
        Assert.Equal(1, inner.DisconnectCalls);
        Assert.True(connection.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task ErrorsAfterGatewayStartAreNotSilenced()
    {
        var error = new InvalidOperationException("Shutdown failure");
        var inner = new TestGateway { DisconnectError = error };
        var gateway = new SafeGatewayClient(() => inner);
        _ = gateway.ConnectAsync("wss://example.invalid");
        Assert.Same(error, await Assert.ThrowsAsync<InvalidOperationException>(gateway.DisconnectAsync));
    }

    [Fact]
    public async Task GatewayWatchdogResetsDeadlineWhenAFrameArrives()
    {
        var clock = new ManualClock();
        var activity = new GatewayActivity(clock, NullLogger<GatewayActivity>.Instance);
        clock.Elapsed = TimeSpan.FromMinutes(19);
        var inner = new FrameTransport();
        using var transport = new MonitoredTransport(inner, activity);
        inner.Frame = new TransportFrame(new byte[] { 1 }, WebSocketMessageType.Binary);
        await transport.ReadAsync(TestContext.Current.CancellationToken);
        clock.Elapsed = TimeSpan.FromMinutes(21);

        using var shutdown = new CancellationTokenSource();
        var waiting = activity.WaitForSilenceAsync(shutdown.Token);
        Assert.False(waiting.IsCompleted);
        shutdown.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);

        inner.Frame = new TransportFrame(1006, WebSocketMessageType.Close);
        await transport.ReadAsync(TestContext.Current.CancellationToken);
        clock.Elapsed = TimeSpan.FromMinutes(39);
        Assert.True(activity.WaitForSilenceAsync(CancellationToken.None).IsCompletedSuccessfully);
    }

    [Fact]
    public async Task ReconnectLogsMeasureFromFirstInterruptionUntilSessionIsEstablished()
    {
        var clock = new ManualClock();
        var log = new GatewayLog();
        var activity = new GatewayActivity(clock, log);
        var inner = new FrameTransport();
        using var transport = new MonitoredTransport(inner, activity);
        var token = TestContext.Current.CancellationToken;
        const string url = "wss://example.invalid/secret";
        await transport.ConnectAsync(url, token);
        activity.SessionEstablished("READY");
        Assert.Empty(log.Messages);

        clock.Elapsed = TimeSpan.FromSeconds(10);
        await transport.DisconnectAsync((WebSocketCloseStatus)4000, token);
        clock.Elapsed = TimeSpan.FromSeconds(15);
        inner.Frame = new TransportFrame(1001, WebSocketMessageType.Close);
        await transport.ReadAsync(token);
        inner.ConnectError = new WebSocketException("secret");
        await Assert.ThrowsAsync<WebSocketException>(() => transport.ConnectAsync(url, token).AsTask());
        inner.ConnectError = null;
        await transport.ConnectAsync(url, token);
        inner.Frame = new TransportFrame(new byte[] { 1 }, WebSocketMessageType.Binary);
        await transport.ReadAsync(token);
        clock.Elapsed = TimeSpan.FromSeconds(30);
        activity.SessionEstablished("RESUMED");
        activity.SessionEstablished("READY");

        Assert.Single(log.Messages, m => m.Contains("interruption detected"));
        Assert.Contains(log.Messages, m => m.Contains("connect failed (WebSocketException"));
        Assert.Contains(log.Messages, m => m.Contains("reconnect attempt 2 after 00:00:05"));
        Assert.Contains("RESUMED after 00:00:20, reconnect attempts 2", Assert.Single(log.Messages, m => m.Contains("recovered")));
        Assert.DoesNotContain(log.Messages, m => m.Contains("secret"));

        await transport.ConnectAsync(url, token);
        activity.SessionEstablished("READY");
        Assert.Contains("READY after 00:00:00, reconnect attempts 1", log.Messages.Last());
    }

    private sealed class GatewayLog : ILogger<GatewayActivity>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Messages.Add(formatter(state, exception));
    }

    private sealed class FrameTransport : ITransportService
    {
        public TransportFrame Frame { get; set; }
        public ValueTask<TransportFrame> ReadAsync(CancellationToken cancellationToken) => ValueTask.FromResult(Frame);
        public void Initialize(string loggerName, IPayloadDecompressor decompressor) => throw new NotSupportedException();
        public Exception? ConnectError { get; set; }
        public ValueTask ConnectAsync(string url, CancellationToken cancellationToken) =>
            ConnectError is null ? ValueTask.CompletedTask : ValueTask.FromException(ConnectError);
        public ValueTask DisconnectAsync(WebSocketCloseStatus closeStatus, CancellationToken cancellationToken) => ValueTask.CompletedTask;
        public ValueTask WriteAsync(ReadOnlyMemory<byte> payload, WebSocketMessageType messageType) => throw new NotSupportedException();
        public void Dispose() { }
    }

    private sealed class ManualClock : TimeProvider
    {
        public TimeSpan Elapsed { get; set; }
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Elapsed.Ticks;
    }

    private sealed class UnauthorizedHandler : HttpMessageHandler
    {
        public int Requests { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)
            {
                Content = new StringContent("{\"message\":\"401: Unauthorized\",\"code\":0}", Encoding.UTF8, "application/json")
            });
        }
    }

    private sealed class TestGateway : IGatewayClient
    {
        private readonly TaskCompletionSource<GatewayConnectionFrame> connection = new();
        public int DisconnectCalls { get; private set; }
        public Exception? DisconnectError { get; init; }
        public bool IsConnected => false;
        public TimeSpan Ping => TimeSpan.Zero;
        public int ShardId => 0;
        public Task<GatewayConnectionFrame> ConnectAsync(string url, DiscordActivity? activity = null,
            DiscordUserStatus? status = null, DateTimeOffset? idleSince = null, ShardInfo? shardInfo = null) => connection.Task;
        public Task DisconnectAsync()
        {
            DisconnectCalls++;
            if (DisconnectError is not null) return Task.FromException(DisconnectError);
            connection.TrySetResult(new GatewayConnectionFrame { DisconnectReason = GatewayDisconnectReason.UserRequested });
            return Task.CompletedTask;
        }
        public Task<GatewayConnectionFrame> ReconnectAsync() => connection.Task;
        public Task WriteAsync(byte[] data) => Task.CompletedTask;
    }
}
