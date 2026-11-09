using BartenderBot;
using DSharpPlus;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

try
{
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
    internal sealed class BotWorker(DiscordClient client) : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                await client.ConnectAsync();
                await Task.Delay(Timeout.Infinite, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
            catch (Exception)
            {
                Environment.ExitCode = 1;
                throw;
            }
            finally
            {
                await client.DisconnectAsync();
            }
        }
    }
}
