using DotNetEnv;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BartenderBot.Tests;

public class ConfigurationIntegrationTests
{
    [Fact]
    public void LoadsDotEnvWithoutMutatingProcessEnvironment()
    {
        var values = Env.LoadContents("""
            # Example server configuration
            DISCORD_TOKEN=test-token
            DISCORD_GUILD_ID=123
            DISCORD_DWARF_ROLE_ID=456
            DISCORD_CHANNEL_IDS=789,987
            """, Env.NoEnvVars()).ToDictionary(pair => pair.Key, pair => pair.Value);
        var options = BotOptions.FromEnvironment(key => values.GetValueOrDefault(key));
        Assert.Equal("test-token", options.Token);
        Assert.True(options.Allows(123, 789));
        Assert.True(options.Allows(123, 987));
    }

    [Fact]
    public void CommandModuleDependenciesCanBeResolvedWithoutDiscordConnection()
    {
        var options = BotOptions.FromEnvironment(key => key switch
        {
            "DISCORD_TOKEN" => "test-token",
            "DISCORD_GUILD_ID" => "123",
            "DISCORD_DWARF_ROLE_ID" => "456",
            "DISCORD_CHANNEL_IDS" => "789",
            _ => null
        });
        using var services = new ServiceCollection().AddSingleton(options)
            .AddSingleton<DrinkService>().BuildServiceProvider();
        Assert.NotNull(ActivatorUtilities.CreateInstance<BotCommands>(services));
        Assert.Equal(7, typeof(BotCommands).GetMethods()
            .Count(method => Attribute.IsDefined(method, typeof(DSharpPlus.Commands.CommandAttribute))));
    }
}
