using System.Reflection;
using DSharpPlus.Commands;
using DSharpPlus.Commands.ContextChecks;
using DSharpPlus.Commands.Processors.SlashCommands;
using DSharpPlus.Commands.Trees;
using DSharpPlus.Entities;
using DSharpPlus.Net.Abstractions;
using DSharpPlus.Net.Gateway;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace BartenderBot.Tests;

public class CommandMigrationTests
{
    private static BotOptions Options() => BotOptions.FromEnvironment(key => key switch
    {
        "DISCORD_TOKEN" => "test-token",
        "DISCORD_GUILD_ID" => "123",
        "DISCORD_DWARF_ROLE_ID" => "456",
        "DISCORD_CHANNEL_IDS" => "789",
        _ => null
    });

    [Fact]
    public void RegistersOnlySlashProcessorAndUnconditionalChannelCheck()
    {
        var options = Options();
        var registrations = new ServiceCollection().AddLogging().AddSingleton(options)
            .AddSingleton<DrinkService>().AddBotCommands(options);
        registrations.Replace(ServiceDescriptor.Singleton<IGatewayClient, OfflineGatewayClient>());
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
    public void NewCommandBuilderPreservesAllNamesDescriptionsAndUserOptions()
    {
        var expectedNames = new[]
        {
            "налей", "налей_этому", "налей_мне", "налей_этому_особого",
            "налей_мне_особого", "позови", "позови_этого"
        };
        var commands = typeof(BotCommands).GetMethods()
            .Where(method => method.IsDefined(typeof(CommandAttribute)))
            .Select(method => CommandBuilder.From(method, null).Build()).ToArray();
        Assert.Equal(expectedNames.Order(), commands.Select(command => command.Name).Order());
        Assert.All(commands, command =>
        {
            Assert.False(string.IsNullOrWhiteSpace(command.Description));
            Assert.Empty(command.Subcommands);
        });
        var userCommands = commands.Where(command => command.Parameters.Count > 0).ToArray();
        Assert.Equal(3, userCommands.Length);
        Assert.All(userCommands, command =>
        {
            var parameter = Assert.Single(command.Parameters);
            Assert.Equal("дворф", parameter.Name);
            Assert.Equal(typeof(DiscordUser), parameter.Type);
            Assert.False(string.IsNullOrWhiteSpace(parameter.Description));
        });
        Assert.All(typeof(BotCommands).GetMethods().Where(method => method.IsDefined(typeof(CommandAttribute))),
            method => Assert.Equal(typeof(SlashCommandContext), method.GetParameters()[0].ParameterType));
    }

    [Fact]
    public void DrinkResponsesOnlyAllowSpecifiedUsers()
    {
        var response = CommandResponses.Drink("<@1> угощает <@2>", 1, 2, 1);
        Assert.Equal("<@1> угощает <@2>", response.Content);
        Assert.Equal(new ulong?[] { 1, 2 }, response.Mentions.Select(mention => Assert.IsType<UserMention>(mention).Id));
    }

    [Fact]
    public void RoleCallOnlyAllowsConfiguredRole()
    {
        var response = CommandResponses.CallRole(456);
        Assert.Equal("<@&456>, пора в шахту!", response.Content);
        Assert.Equal(456UL, Assert.IsType<RoleMention>(Assert.Single(response.Mentions)).Id);
    }

    // Keep registration tests offline and allow disposal before any gateway connection exists.
    private sealed class OfflineGatewayClient : IGatewayClient
    {
        public bool IsConnected => false;
        public TimeSpan Ping => TimeSpan.Zero;
        public int ShardId => 0;
        public Task DisconnectAsync() => Task.CompletedTask;
        public Task<GatewayConnectionFrame> ConnectAsync(string url, DiscordActivity? activity,
            DiscordUserStatus? status, DateTimeOffset? idleSince, ShardInfo? shardInfo) =>
            throw new InvalidOperationException("Registration tests must not connect to Discord.");
        public Task<GatewayConnectionFrame> ReconnectAsync() =>
            throw new InvalidOperationException("Registration tests must not reconnect to Discord.");
        public Task WriteAsync(byte[] data) =>
            throw new InvalidOperationException("Registration tests must not write to Discord.");
    }
}
