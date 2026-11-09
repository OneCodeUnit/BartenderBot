using System.Globalization;

namespace BartenderBot;

public sealed class ConfigurationException(string message) : Exception(message);

public sealed class BotOptions
{
    public string Token { get; }
    public ulong GuildId { get; }
    public IReadOnlySet<ulong> ChannelIds { get; }
    public IReadOnlySet<ulong> WorkshopChannelIds { get; private init; } = new HashSet<ulong>();

    private BotOptions(string token, ulong guildId, HashSet<ulong> channels)
    {
        Token = token;
        GuildId = guildId;
        ChannelIds = channels;
    }

    public static BotOptions FromEnvironment(Func<string, string?> read)
    {
        string Required(string key) => string.IsNullOrWhiteSpace(read(key))
            ? throw new ConfigurationException($"Задайте {key} в .env или окружении.")
            : read(key)!.Trim();

        static ulong Id(string value, string key) =>
            ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id != 0
                ? id : throw new ConfigurationException($"{key} должен содержать положительный Discord ID.");

        static HashSet<ulong> Ids(string value, string key) =>
            value.Split(',').Select(part => Id(part.Trim(), key)).ToHashSet();

        var token = Required("DISCORD_TOKEN");
        var guild = Id(Required("DISCORD_GUILD_ID"), "DISCORD_GUILD_ID");
        var channels = Ids(Required("DISCORD_CHANNEL_IDS"), "DISCORD_CHANNEL_IDS");
        var workshop = read("DISCORD_WORKSHOP_CHANNEL_ID");
        return new BotOptions(token, guild, channels)
        {
            WorkshopChannelIds = string.IsNullOrWhiteSpace(workshop) ? new HashSet<ulong>()
                : Ids(workshop, "DISCORD_WORKSHOP_CHANNEL_ID")
        };
    }

    public bool Allows(ulong? guildId, ulong channelId) => GuildId == guildId && ChannelIds.Contains(channelId);
}
