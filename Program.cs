using BartenderBot;
using DSharpPlus;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

try
{
    // Переменные окружения развёртывания имеют приоритет над локальным .env.
    DotNetEnv.Env.NoClobber().Load();
    var options = BotOptions.FromEnvironment(Environment.GetEnvironmentVariable);
    var builder = Host.CreateApplicationBuilder(args);
    builder.Services.AddSingleton(options);
    builder.Services.AddSingleton<DrinkService>();
    builder.Services.AddBotCommands(options);
    builder.Services.AddHostedService<BotWorker>();
    await builder.Build().RunAsync();
    return Environment.ExitCode;
}
catch (ConfigurationException ex)
{
    Console.Error.WriteLine($"Ошибка конфигурации: {ex.Message}");
    return 1;
}

namespace BartenderBot
{
    /// <summary>Поддерживает подключение к Discord до остановки host и отключает клиент при завершении.</summary>
    internal sealed class BotWorker(DiscordClient client, GatewayActivity activity, ILogger<BotWorker> logger) : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                logger.LogInformation("Connecting to Discord.");
                try
                {
                    await client.ConnectAsync().WaitAsync(GatewayActivity.Timeout, stoppingToken);
                    logger.LogInformation("Discord connection started.");
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested &&
                    ex is HttpRequestException or OperationCanceledException or TimeoutException)
                {
                    logger.LogWarning(ex, "Discord login unavailable. Waiting for the gateway restart deadline.");
                }
                await activity.WaitForSilenceAsync(stoppingToken);
                stoppingToken.ThrowIfCancellationRequested();
                logger.LogCritical("No Discord gateway frames for {Timeout}. Restarting via the process supervisor.", GatewayActivity.Timeout);
                // Зависший транспорт может заблокировать и DisconnectAsync. Compose запустит чистую сессию.
                Environment.Exit(1);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
            catch (Exception ex)
            {
                // Ненулевой код позволяет среде запуска распознать сбой подключения.
                Environment.ExitCode = 1;
                logger.LogCritical(ex, "Discord connection failed. Check DISCORD_TOKEN and outbound HTTPS access to discord.com.");
                throw;
            }
            finally
            {
                try
                {
                    logger.LogInformation("Disconnecting from Discord.");
                    await client.DisconnectAsync();
                    logger.LogInformation("Discord disconnected.");
                }
                catch (Exception ex)
                {
                    Environment.ExitCode = 1;
                    logger.LogError(ex, "Discord shutdown failed.");
                }
            }
        }
    }
}
