using DSharpPlus;
using DSharpPlus.Commands;
using DSharpPlus.Commands.Processors.SlashCommands;
using DSharpPlus.Extensions;
using DSharpPlus.Net.Gateway;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace BartenderBot;

/// <summary>Регистрирует Discord-клиент, обработчики событий, slash-команды и общую проверку доступа.</summary>
public static class CommandSetup
{
    public static IServiceCollection AddBotCommands(this IServiceCollection services, BotOptions options)
    {
        var intents = SlashCommandProcessor.RequiredIntents;
        if (options.Chat is { } chat)
        {
            services.AddSingleton(chat);
            services.AddSingleton<ChatHistory>();
            services.AddSingleton<ChatQueue>();
            services.AddHostedService(provider => provider.GetRequiredService<ChatQueue>());
            services.AddSingleton(provider => new OllamaClient(OllamaClient.CreateHttpClient(), chat,
                provider.GetRequiredService<ILogger<OllamaClient>>()));
        }
        if (options.WorkshopChannelIds.Count > 0 || options.Chat is not null)
            intents |= DiscordIntents.GuildMessages | DiscordIntents.MessageContents;
        if (options.Nickname is not null || options.Chat is not null) intents |= DiscordIntents.Guilds;
        services.AddDiscordClient(options.Token, intents);
        services.ConfigureEventHandlers(events =>
        {
            events.HandleSessionCreated((client, _) =>
            {
                client.ServiceProvider.GetRequiredService<GatewayActivity>().SessionEstablished("READY");
                client.ServiceProvider.GetRequiredService<ILogger<BotWorker>>()
                    .LogInformation("Discord gateway READY. Chat enabled: {ChatEnabled}.", options.Chat is not null);
                return Task.CompletedTask;
            });
            events.HandleSessionResumed((client, _) =>
            {
                client.ServiceProvider.GetRequiredService<GatewayActivity>().SessionEstablished("RESUMED");
                client.ServiceProvider.GetRequiredService<ILogger<BotWorker>>().LogInformation("Discord gateway RESUMED.");
                return Task.CompletedTask;
            });
            events.HandleSocketClosed((client, e) =>
            {
                client.ServiceProvider.GetRequiredService<ILogger<BotWorker>>()
                    .LogInformation("Discord gateway closed (code {Code}).", e.CloseCode);
                return Task.CompletedTask;
            });
        });
        if (options.Nickname is not null)
            services.ConfigureEventHandlers(events => events.AddEventHandlers<NicknameHandler>());
        if (options.WorkshopChannelIds.Count > 0 || options.Chat is not null)
        {
            services.AddSingleton(provider => new WorkshopPreviews(
                // Редирект не должен обходить проверку разрешённых адресов изображений.
                new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false })
                {
                    MaxResponseContentBufferSize = 1024 * 1024
                }, provider.GetRequiredService<ILogger<WorkshopPreviews>>()));
            services.ConfigureEventHandlers(events => events.AddEventHandlers<WorkshopMessageHandler>());
        }
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(provider => new RaffleService(
            Path.Combine("data", $"raffle-{options.GuildId}.json"), provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton<GatewayActivity>();
        var transport = services.Last(service => service.ServiceType == typeof(ITransportService));
        services.Replace(ServiceDescriptor.Describe(typeof(ITransportService), provider =>
        {
            var inner = transport.ImplementationFactory?.Invoke(provider)
                ?? ActivatorUtilities.CreateInstance(provider, transport.ImplementationType!);
            return new MonitoredTransport((ITransportService)inner, provider.GetRequiredService<GatewayActivity>());
        }, transport.Lifetime));
        services.AddSingleton<GatewayClient>();
        services.Replace(ServiceDescriptor.Singleton<IGatewayClient>(provider =>
            new SafeGatewayClient(() => provider.GetRequiredService<GatewayClient>())));
        services.AddCommandsExtension((provider, extension) =>
        {
            extension.AddCommands([typeof(RaffleCommands)]);
            extension.AddProcessor(new SlashCommandProcessor());
            extension.AddCheck<ConfiguredChannelCheck>();
            extension.CommandErrored += async (_, e) =>
            {
                var logger = provider.GetRequiredService<ILogger<RaffleCommands>>();
                if (!options.Allows(e.Context.Guild?.Id, e.Context.Channel.Id))
                    logger.LogWarning("Command {Command} denied in guild {GuildId}, channel {ChannelId}, for user {UserId}.",
                        e.Context.Command.Name, e.Context.Guild?.Id, e.Context.Channel.Id, e.Context.User.Id);
                else
                    logger.LogError("Command {Command} failed in channel {ChannelId} for user {UserId} ({ErrorType}).",
                        e.Context.Command.Name, e.Context.Channel.Id, e.Context.User.Id, e.Exception.GetType().Name);
                try
                {
                    if (e.Context is SlashCommandContext context)
                        await context.RespondAsync(options.Allows(context.Guild?.Id, context.Channel.Id)
                            ? "Не удалось выполнить команду. Проверьте настройки и права бота."
                            : ConfiguredChannelCheck.DeniedMessage, true);
                }
                catch (Exception responseError)
                {
                    logger.LogWarning("Could not send error response ({ErrorType}).", responseError.GetType().Name);
                }
            };
        }, new CommandsConfiguration
        {
            // Команды регистрируются на одном сервере, без глобальной регистрации.
            DebugGuildId = options.GuildId,
            RegisterDefaultCommandProcessors = false,
            UseDefaultCommandErrorHandler = false
        });
        return services;
    }
}
