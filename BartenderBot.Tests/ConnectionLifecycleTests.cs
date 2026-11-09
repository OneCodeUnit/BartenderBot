using System.Net;
using System.Text;
using DSharpPlus;
using DSharpPlus.Entities;
using DSharpPlus.Exceptions;
using DSharpPlus.Net.Abstractions;
using DSharpPlus.Net.Gateway;
using Microsoft.Extensions.DependencyInjection;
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
            .AddSingleton<DrinkService>().AddBotCommands(options);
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
