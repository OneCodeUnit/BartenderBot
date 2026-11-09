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
        if (e.Guild?.Id != options.GuildId || !options.WorkshopChannelIds.Contains(e.Channel.Id) || e.Author.IsBot)
            return;

        // Не накапливаем очередь: при двух активных обработках новое сообщение пропускается.
        if (!WorkshopPreviews.FindIds(e.Message.Content).Any() || !Slots.Wait(0)) return;

        try
        {
            await previews.SendAsync(e.Message.Content, (attachments, notice) =>
            {
                var reply = new DiscordMessageBuilder().WithReply(e.Message.Id, false, true);
                if (notice is not null) reply.WithContent(notice);
                foreach (var (name, stream) in attachments)
                    reply.AddFile(name, stream);
                return e.Channel.SendMessageAsync(reply);
            }, lifetime.ApplicationStopping);
        }
        catch (OperationCanceledException) when (lifetime.ApplicationStopping.IsCancellationRequested) { }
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
