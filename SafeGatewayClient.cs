using DSharpPlus.Entities;
using DSharpPlus.Net.Abstractions;
using DSharpPlus.Net.Gateway;

namespace BartenderBot;

/// <summary>Откладывает создание транспорта, чтобы отключение после сбоя REST-входа не затрагивало незапущенный gateway.</summary>
public sealed class SafeGatewayClient(Func<IGatewayClient> factory) : IGatewayClient
{
    // Dispose транспорта DSharpPlus тоже предполагает наличие сокета, поэтому откладываем само создание.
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
