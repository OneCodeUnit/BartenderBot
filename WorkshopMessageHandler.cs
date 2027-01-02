using DSharpPlus;
using DSharpPlus.Entities;
using DSharpPlus.EventArgs;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BartenderBot;

/// <summary>Разделяет входящее событие между чатом и независимым показом превью.</summary>
internal sealed class WorkshopMessageHandler(BotOptions options, WorkshopPreviews previews,
    IHostApplicationLifetime lifetime, ILogger<WorkshopMessageHandler> logger,
    ChatQueue? chat = null, ChatHistory? history = null) : IEventHandler<MessageCreatedEventArgs>
{
    private static readonly SemaphoreSlim Slots = new(2);

    internal static bool Accepts(ulong configuredGuild, ulong? guild, bool bot, ulong? webhook, DiscordMessageType? type) =>
        guild == configuredGuild && !bot && webhook is not > 0
        && type is DiscordMessageType.Default or DiscordMessageType.Reply;

    public async Task HandleEventAsync(DiscordClient client, MessageCreatedEventArgs e)
    {
        if (e.Guild is null || !Accepts(options.GuildId, e.Guild.Id, e.Author.IsBot, e.Message.WebhookId, e.Message.MessageType))
            return;

        var room = new Room(options.GuildId, e.Channel.Id);
        var previewEnabled = options.WorkshopChannelIds.Contains(e.Channel.Id);
        if (!previewEnabled && options.Chat is null) return;
        var batch = previews.Prepare(e.Message.Content, lifetime.ApplicationStopping);

        bool canReply = false;
        Task chatReply = Task.CompletedTask;
        if (chat is not null)
        {
            try
            {
                var self = e.Guild.CurrentMember ?? await e.Guild.GetMemberAsync(client.CurrentUser.Id);
                var permissions = self.PermissionsIn(e.Channel);
                canReply = ConversationInput.CanReply(permissions, e.Channel.IsThread);
                var input = ConversationInput.From(e.Message, client.CurrentUser.Id, previews,
                    options.Chat!.MaxInput, lifetime.ApplicationStopping);
                logger.LogDebug("Discord message {MessageId}: addressed={Addressed}, canReply={CanReply}.",
                    e.Message.Id, input.Addressed, canReply);
                if (input.Addressed && !canReply)
                    logger.LogWarning("Cannot reply in channel {ChannelId}: view={View}, history={History}, send={Send}, thread={Thread}.",
                        room.Channel, permissions.HasPermission(DiscordPermission.ViewChannel),
                        permissions.HasPermission(DiscordPermission.ReadMessageHistory),
                        permissions.HasPermission(e.Channel.IsThread ? DiscordPermission.SendThreadMessages : DiscordPermission.SendMessages),
                        e.Channel.IsThread);
                if (canReply)
                {
                    chatReply = chat.ReceiveAsync(room, e.Message.Id, e.Author.Id, input, batch,
                        Destination(e.Channel, e.Message.Id));
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning("Cannot handle chat message {MessageId} ({ErrorType}).", e.Message.Id, ex.GetType().Name);
            }
        }
        if (previewEnabled && batch is not null)
            await PreviewAsync(e, room, batch, canReply);
        await chatReply;
    }

    internal static DiscordMessageBuilder Reply(ulong messageId, string text) =>
        new DiscordMessageBuilder().WithReply(messageId, false, true).WithAllowedMentions(Array.Empty<IMention>()).WithContent(text);

    private static ChatDestination Destination(DiscordChannel channel, ulong messageId) => new(
        async text => (await channel.SendMessageAsync(Reply(messageId, text))).Id,
        channel.TriggerTypingAsync);

    private async Task PreviewAsync(MessageCreatedEventArgs e, Room room, WorkshopBatch batch, bool canReply)
    {
        // Не накапливаем очередь: при двух активных обработках новое сообщение пропускается.
        if (!Slots.Wait(0))
        {
            logger.LogWarning("Workshop message {MessageId} in channel {ChannelId} skipped: all processing slots are busy.",
                e.Message.Id, e.Channel.Id);
            return;
        }

        using var scope = logger.BeginScope(new Dictionary<string, object>
        {
            ["MessageId"] = e.Message.Id,
            ["ChannelId"] = e.Channel.Id
        });
        try
        {
            logger.LogInformation("Processing Workshop message {MessageId} in channel {ChannelId}.", e.Message.Id, e.Channel.Id);
            var previewSent = canReply ? history?.BeginPreview(room, batch) : null;
            await previews.SendAsync(batch, async (attachments, notice) =>
            {
                var reply = new DiscordMessageBuilder().WithReply(e.Message.Id, false, true);
                if (notice is not null) reply.WithContent(notice);
                foreach (var (name, stream) in attachments)
                    reply.AddFile(name, stream);
                var sent = await e.Channel.SendMessageAsync(reply);
                previewSent?.Invoke(sent.Id);
                logger.LogInformation("Workshop reply sent for message {MessageId}: {AttachmentCount} attachments, notice {HasNotice}.",
                    e.Message.Id, attachments.Count, notice is not null);
            }, lifetime.ApplicationStopping);
        }
        catch (OperationCanceledException) when (lifetime.ApplicationStopping.IsCancellationRequested)
        {
            logger.LogInformation("Workshop processing cancelled for message {MessageId}: application is stopping.", e.Message.Id);
        }
        catch (OperationCanceledException)
        {
            logger.LogWarning("Workshop processing timed out for message {MessageId}.", e.Message.Id);
        }
        catch (Exception ex)
        {
            logger.LogWarning("Workshop processing or Discord reply failed for {MessageId} ({ErrorType}, HTTP {Status}).", e.Message.Id, ex.GetType().Name, (ex as HttpRequestException)?.StatusCode);
        }
        finally
        {
            Slots.Release();
        }
    }
}
