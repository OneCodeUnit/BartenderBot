using DSharpPlus.Commands;
using DSharpPlus.Commands.ContextChecks;
using DSharpPlus.Commands.Processors.SlashCommands;
using DSharpPlus.Entities;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BartenderBot.Tests;

public class CommandMigrationTests
{
    private static BotOptions Options() => BotOptions.FromEnvironment(key => key switch
    {
        "DISCORD_TOKEN" => "test-token",
        "DISCORD_GUILD_ID" => "123",
        "DISCORD_CHANNEL_IDS" => "789",
        _ => null
    });

    [Fact]
    public void RegistersOnlySlashProcessorAndUnconditionalChannelCheck()
    {
        var options = Options();
        var registrations = new ServiceCollection().AddLogging().AddSingleton(options)
            .AddBotCommands(options);
        using var services = registrations.BuildServiceProvider();
        var extension = services.GetRequiredService<CommandsExtension>();
        Assert.Equal(options.GuildId, extension.DebugGuildId);
        Assert.False(extension.RegisterDefaultCommandProcessors);
        Assert.False(extension.UseDefaultCommandErrorHandler);
        Assert.IsType<SlashCommandProcessor>(Assert.Single(extension.Processors).Value);
        Assert.Contains(extension.Checks, check => check.CheckType == typeof(ConfiguredChannelCheck)
            && check.AttributeType == typeof(UnconditionalCheckAttribute));
        Assert.NotNull(ActivatorUtilities.CreateInstance<ConfiguredChannelCheck>(services));
    }

    [Fact]
    public void RoleCallOnlyAllowsConfiguredRole()
    {
        var response = CommandResponses.CallRole(456);
        Assert.Equal("<@&456>, пора в шахту!", response.Content);
        Assert.Equal(456UL, Assert.IsType<RoleMention>(Assert.Single(response.Mentions)).Id);
    }

}
