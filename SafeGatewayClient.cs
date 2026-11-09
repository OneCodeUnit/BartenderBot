using DSharpPlus.Entities;
using DSharpPlus.Net.Abstractions;
using DSharpPlus.Net.Gateway;

namespace BartenderBot;

// DSharpPlus currently cannot disconnect a gateway which has never been started.
// The REST login can fail before ConnectAsync is called on the gateway.
public sealed class SafeGatewayClient(Func<IGatewayClient> factory) : IGatewayClient
{
    // Defer the underlying transport too: its Dispose also assumes a socket exists.
    private readonly Lazy<IGatewayClient> inner = new(factory);

    public bool IsConnected => inner.IsValueCreated && inner.Value.IsConnected;
    public TimeSpan Ping => inner.IsValueCreated ? inner.Value.Ping : TimeSpan.Zero;
    public int ShardId => inner.IsValueCreated ? inner.Value.ShardId : 0;

    public Task<GatewayConnectionFrame> ConnectAsync(string url, DiscordActivity? activity = null,
        DiscordUserStatus? status = null, DateTimeOffset? idleSince = null, ShardInfo? shardInfo = null)
    {
        return inner.Value.ConnectAsync(url, activity, status, idleSince, shardInfo);
    }

    public Task DisconnectAsync() => !inner.IsValueCreated
        ? Task.CompletedTask : inner.Value.DisconnectAsync();

    public Task<GatewayConnectionFrame> ReconnectAsync() => inner.Value.ReconnectAsync();
    public Task WriteAsync(byte[] data) => inner.Value.WriteAsync(data);
}
