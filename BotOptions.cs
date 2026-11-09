using System.Globalization;

namespace BartenderBot;

public sealed class ConfigurationException(string message) : Exception(message);

public sealed class BotOptions
{
    public string Token { get; }
    public ulong GuildId { get; }
    public ulong DwarfRoleId { get; }
    public IReadOnlySet<ulong> ChannelIds { get; }

    private BotOptions(string token, ulong guildId, ulong roleId, HashSet<ulong> channels)
    {
        Token = token;
        GuildId = guildId;
        DwarfRoleId = roleId;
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

        var token = Required("DISCORD_TOKEN");
        var guild = Id(Required("DISCORD_GUILD_ID"), "DISCORD_GUILD_ID");
        var role = Id(Required("DISCORD_DWARF_ROLE_ID"), "DISCORD_DWARF_ROLE_ID");
        var channels = Required("DISCORD_CHANNEL_IDS").Split(',')
            .Select(value => Id(value.Trim(), "DISCORD_CHANNEL_IDS")).ToHashSet();
        return new BotOptions(token, guild, role, channels);
    }

    public bool Allows(ulong? guildId, ulong channelId) => GuildId == guildId && ChannelIds.Contains(channelId);
}
