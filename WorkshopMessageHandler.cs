using DSharpPlus;
using DSharpPlus.Entities;
using DSharpPlus.EventArgs;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BartenderBot;

public sealed class WorkshopMessageHandler(BotOptions options, WorkshopPreviews previews,
    IHostApplicationLifetime lifetime, ILogger<WorkshopMessageHandler> logger) : IEventHandler<MessageCreatedEventArgs>
{
    public async Task HandleEventAsync(DiscordClient client, MessageCreatedEventArgs e)
    {
        if (e.Guild?.Id != options.GuildId || !options.WorkshopChannelIds.Contains(e.Channel.Id) || e.Author.IsBot)
            return;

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
            logger.LogWarning("Could not reply to message {MessageId} ({ErrorType}).", e.Message.Id, ex.GetType().Name);
        }
    }
}
