using System.Threading;
using System.Threading.Tasks;
using DSharpPlus;
using DSharpPlus.SlashCommands;

namespace BartenderBot
{
    internal class Program
    {
        static void Main()
        {
            MainAsync().GetAwaiter().GetResult();
        }

        static async Task MainAsync()
        {
            DiscordConfiguration config = new()
            {
                Token = System.IO.File.ReadAllText("token.txt"),
                MinimumLogLevel = Microsoft.Extensions.Logging.LogLevel.Information,
                Intents = DiscordIntents.MessageContents | DiscordIntents.GuildMessages | DiscordIntents.Guilds
            };
            DiscordClient discord = new(config);

            var slash = discord.UseSlashCommands();
            slash.RegisterCommands<SlashCommands>();

            await discord.ConnectAsync();
            await Task.Delay(Timeout.Infinite);
        }
    }
}