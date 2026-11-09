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
        if (e.Guild?.Id != options.GuildId || e.Channel.Id != options.WorkshopChannelId || e.Author.IsBot)
            return;

        foreach (var id in WorkshopPreviews.FindIds(e.Message.Content))
        {
            try
            {
                await previews.SendAsync(id, (name, stream) => e.Channel.SendMessageAsync(
                    new DiscordMessageBuilder().WithReply(e.Message.Id, false, true).AddFile(name, stream)),
                    lifetime.ApplicationStopping);
            }
            catch (OperationCanceledException) when (lifetime.ApplicationStopping.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                logger.LogWarning("Could not send Workshop preview {WorkshopId} ({ErrorType}).", id, ex.GetType().Name);
            }
        }
    }
}
