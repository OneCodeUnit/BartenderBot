using System.Globalization;

namespace BartenderBot;

/// <summary>Ошибка настроек, которую можно показать пользователю до подключения к Discord.</summary>
public sealed class ConfigurationException(string message) : Exception(message);

/// <summary>Проверенные настройки подключения и независимые списки каналов команд и превью.</summary>
public sealed class BotOptions
{
    internal ChatOptions? Chat { get; private init; }
    internal string? Nickname { get; private init; }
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

    /// <summary>Читает настройки через переданный источник; отклоняет пустые значения и некорректные ID.</summary>
    /// <exception cref="ConfigurationException">Отсутствует обязательная настройка или ID не является положительным числом.</exception>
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
        var nickname = read("DISCORD_BOT_NICKNAME")?.Trim();
        if (nickname is { Length: > 32 } || nickname?.StartsWith('@') == true)
            throw new ConfigurationException("DISCORD_BOT_NICKNAME должен содержать до 32 символов без @ в начале.");
        return new BotOptions(token, guild, channels)
        {
            Nickname = string.IsNullOrEmpty(nickname) ? null : nickname,
            Chat = ChatOptions.Load(read),
            WorkshopChannelIds = string.IsNullOrWhiteSpace(workshop) ? new HashSet<ulong>()
                : Ids(workshop, "DISCORD_WORKSHOP_CHANNEL_ID")
        };
    }

    /// <summary>Разрешает команды только в указанных каналах настроенного сервера; личные сообщения отклоняются.</summary>
    public bool Allows(ulong? guildId, ulong channelId) => GuildId == guildId && ChannelIds.Contains(channelId);
}
