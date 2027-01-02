using DSharpPlus;
using DSharpPlus.Entities;
using DSharpPlus.EventArgs;
using Microsoft.Extensions.Logging;

namespace BartenderBot;

internal sealed class NicknameHandler(BotOptions options, ILogger<NicknameHandler> logger)
    : IEventHandler<GuildAvailableEventArgs>
{
    public async Task HandleEventAsync(DiscordClient client, GuildAvailableEventArgs e)
    {
        if (e.Guild.Id != options.GuildId || options.Nickname is not { } nickname) return;
        try
        {
            var member = e.Guild.CurrentMember ?? await e.Guild.GetMemberAsync(client.CurrentUser.Id);
            if (member.Nickname != nickname)
                await member.ModifyAsync(edit => edit.Nickname = nickname);
        }
        catch (Exception ex)
        {
            logger.LogWarning("Cannot set guild nickname ({ErrorType}). Check Change Nickname.", ex.GetType().Name);
        }
    }
}

internal readonly record struct ConversationInput(bool Addressed, string Text, ulong? ReplyTo)
{
    internal static ConversationInput Parse(string content, ulong botId, bool mentioned, ulong? replyId, ulong? replyAuthor)
    {
        var cleaned = mentioned
            ? content.Replace($"<@{botId}>", "").Replace($"<@!{botId}>", "") : content;
        return new(cleaned != content || (replyId.HasValue && replyAuthor == botId), cleaned.Trim(), replyId);
    }

    internal static bool CanReply(DiscordChannel channel, DiscordMember self)
    {
        var permissions = self.PermissionsIn(channel);
        return permissions.HasPermission(DiscordPermission.ViewChannel)
            && permissions.HasPermission(DiscordPermission.ReadMessageHistory)
            && permissions.HasPermission(channel.IsThread ? DiscordPermission.SendThreadMessages : DiscordPermission.SendMessages);
    }

    internal static ConversationInput From(DiscordMessage message, ulong botId)
    {
        var original = message.MessageType == DiscordMessageType.Reply
            && message.ReferencedMessage?.ChannelId == message.ChannelId ? message.ReferencedMessage : null;
        return Parse(message.Content ?? "", botId, message.MentionedUsers?.Any(u => u.Id == botId) == true,
            original?.Id, original?.Author?.Id);
    }
}
