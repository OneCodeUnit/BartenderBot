using DSharpPlus;
using DSharpPlus.Entities;
using DSharpPlus.EventArgs;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BartenderBot;

/// <summary>Отвечает превью на ссылки Workshop в разрешённых каналах и ограничивает число параллельных обработок.</summary>
public sealed class WorkshopMessageHandler(BotOptions options, WorkshopPreviews previews,
    IHostApplicationLifetime lifetime, ILogger<WorkshopMessageHandler> logger) : IEventHandler<MessageCreatedEventArgs>
{
    private static readonly SemaphoreSlim Slots = new(2);

    public async Task HandleEventAsync(DiscordClient client, MessageCreatedEventArgs e)
    {
        if (e.Guild?.Id != options.GuildId || e.Author.IsBot || e.Message.WebhookId is > 0
            || e.Message.MessageType is not (DiscordMessageType.Default or DiscordMessageType.Reply))
            return;

        var previewEnabled = options.WorkshopChannelIds.Contains(e.Channel.Id);
        if (!previewEnabled && options.Chat is null) return;
        var batch = previews.Prepare(e.Message.Content, lifetime.ApplicationStopping);

        // Не накапливаем очередь: при двух активных обработках новое сообщение пропускается.
        if (!previewEnabled || batch is null) return;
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
            await previews.SendAsync(batch, async (attachments, notice) =>
            {
                var reply = new DiscordMessageBuilder().WithReply(e.Message.Id, false, true);
                if (notice is not null) reply.WithContent(notice);
                foreach (var (name, stream) in attachments)
                    reply.AddFile(name, stream);
                await e.Channel.SendMessageAsync(reply);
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
