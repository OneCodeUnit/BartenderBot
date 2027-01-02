using Microsoft.Extensions.Hosting;

namespace BartenderBot.Tests;

internal sealed class ChatFixture : IDisposable
{
    internal string Path { get; } = System.IO.Path.GetTempFileName();
    internal Dictionary<string, string?> Values { get; } = new()
    {
        ["DISCORD_GUILD_ID"] = "123",
        ["DISCORD_CHANNEL_IDS"] = "456",
        ["DISCORD_TOKEN"] = "fake-discord-secret",
        ["LLM_ENABLED"] = "true"
    };

    internal ChatFixture()
    {
        File.WriteAllText(Path, "Тестовый рассказчик.");
        Values["LLM_SYSTEM_PROMPT_PATH"] = Path;
    }

    internal BotOptions Read() => BotOptions.FromEnvironment(Values.GetValueOrDefault);
    internal ChatOptions Options => Read().Chat!;
    public void Dispose() => File.Delete(Path);
}

internal sealed class ChatLifetime : IHostApplicationLifetime, IDisposable
{
    private readonly CancellationTokenSource stopping = new();
    public CancellationToken ApplicationStarted => CancellationToken.None;
    public CancellationToken ApplicationStopping => stopping.Token;
    public CancellationToken ApplicationStopped => CancellationToken.None;
    public void StopApplication() => stopping.Cancel();
    public void Dispose() => stopping.Dispose();
}

internal sealed class ChatClock : TimeProvider
{
    private long ticks;
    public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddTicks(Interlocked.Read(ref ticks));
    public void Advance(TimeSpan by) => Interlocked.Add(ref ticks, by.Ticks);
}
