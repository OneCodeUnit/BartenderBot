using DSharpPlus;
using DSharpPlus.Entities;
using DSharpPlus.EventArgs;
using Microsoft.Extensions.Logging;

namespace BartenderBot;

internal sealed class NicknameHandler(BotOptions options, ILogger<NicknameHandler> logger)
    : IEventHandler<GuildAvailableEventArgs>
{
    public Task HandleEventAsync(DiscordClient client, GuildAvailableEventArgs e) =>
        ApplyAsync(e.Guild.Id, async nickname =>
        {
            var member = e.Guild.CurrentMember ?? await e.Guild.GetMemberAsync(client.CurrentUser.Id);
            if (member.Nickname != nickname)
                await member.ModifyAsync(edit => edit.Nickname = nickname);
        });

    internal async Task ApplyAsync(ulong guildId, Func<string, Task> update)
    {
        if (guildId != options.GuildId || options.Nickname is not { } nickname) return;
        try
        {
            await update(nickname);
        }
        catch (Exception ex)
        {
            logger.LogWarning("Cannot set guild nickname ({ErrorType}). Check Change Nickname.", ex.GetType().Name);
        }
    }
}

internal readonly record struct ConversationInput(bool Addressed, string Text, ChatLine? ReplyTo)
{
    internal static ConversationInput Parse(string content, ulong botId, bool mentioned, ChatLine? replyTo,
        IEnumerable<(ulong Id, bool Managed, ulong? BotId)>? mentionedRoles = null)
    {
        var cleaned = mentioned
            ? content.Replace($"<@{botId}>", "").Replace($"<@!{botId}>", "") : content;
        // Discord предлагает и пользователя, и управляемую роль бота под одним именем.
        // Чужие интеграции и обычные роли, даже выданные боту, обращением не считаются.
        if (mentionedRoles is not null)
        {
            foreach (var role in mentionedRoles)
                if (role.Managed && role.BotId == botId)
                    cleaned = cleaned.Replace($"<@&{role.Id}>", "");
        }
        if (cleaned != content && content.TrimStart().StartsWith("<@", StringComparison.Ordinal))
            cleaned = cleaned.TrimStart(' ', ',', ':');
        return new(cleaned != content || replyTo?.Author == 0, cleaned.Trim(), replyTo);
    }

    internal static bool CanReply(DiscordPermissions permissions, bool thread)
    {
        return permissions.HasPermission(DiscordPermission.ViewChannel)
            && permissions.HasPermission(DiscordPermission.ReadMessageHistory)
            && permissions.HasPermission(thread ? DiscordPermission.SendThreadMessages : DiscordPermission.SendMessages);
    }

    internal static ConversationInput From(DiscordMessage message, ulong botId, WorkshopPreviews previews,
        int maxInput, CancellationToken stopping)
    {
        ChatLine? quote = null;
        if (message.MessageType == DiscordMessageType.Reply
            && message.ReferencedMessage is { Author: { } author } original && original.ChannelId == message.ChannelId)
        {
            // Снимок только непосредственного родителя, без цепочки ответов и вложений.
            var content = original.Content ?? "";
            quote = new(original.Id, author.Id == botId ? 0 : author.Id,
                ChatText.Take(ChatText.Clean(content), maxInput), previews.Prepare(content, stopping));
        }
        return Parse(message.Content ?? "", botId, message.MentionedUsers?.Any(u => u.Id == botId) == true, quote,
            message.MentionedRoles?.OfType<DiscordRole>().Select(role => (role.Id, role.IsManaged, role.Tags?.BotId)));
    }
}
