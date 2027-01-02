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

internal readonly record struct ConversationInput(bool Addressed, string Text, ChatLine? ReplyTo)
{
    internal static ConversationInput Parse(string content, ulong botId, bool mentioned, ChatLine? replyTo)
    {
        var cleaned = mentioned
            ? content.Replace($"<@{botId}>", "").Replace($"<@!{botId}>", "") : content;
        if (cleaned != content && content.TrimStart().StartsWith("<@", StringComparison.Ordinal))
            cleaned = cleaned.TrimStart(' ', ',', ':');
        return new(cleaned != content || replyTo?.Author == 0, cleaned.Trim(), replyTo);
    }

    internal static bool CanReply(DiscordChannel channel, DiscordMember self)
    {
        var permissions = self.PermissionsIn(channel);
        return permissions.HasPermission(DiscordPermission.ViewChannel)
            && permissions.HasPermission(DiscordPermission.ReadMessageHistory)
            && permissions.HasPermission(channel.IsThread ? DiscordPermission.SendThreadMessages : DiscordPermission.SendMessages);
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
        return Parse(message.Content ?? "", botId, message.MentionedUsers?.Any(u => u.Id == botId) == true, quote);
    }
}
