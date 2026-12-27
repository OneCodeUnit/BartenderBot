using DSharpPlus.Entities;

namespace BartenderBot;

/// <summary>Создаёт ответы с явным списком разрешённых упоминаний, исключая случайные массовые уведомления.</summary>
public static class CommandResponses
{
    public static DiscordMessageBuilder CallRole(ulong roleId) =>
        new DiscordMessageBuilder().WithContent($"<@&{roleId}>, пора в шахту!")
            .WithAllowedMention(new RoleMention(roleId));
}
