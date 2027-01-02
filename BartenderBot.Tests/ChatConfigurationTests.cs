using DSharpPlus;
using DSharpPlus.Entities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace BartenderBot.Tests;

public class ChatConfigurationTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task FeaturesAreIndependent(bool chat, bool previews)
    {
        using var fixture = new ChatFixture();
        if (!chat)
        {
            fixture.Values.Remove("LLM_ENABLED");
            File.Delete(fixture.Path);
        }
        if (previews) fixture.Values["DISCORD_WORKSHOP_CHANNEL_ID"] = "789";
        var options = fixture.Read();
        using var lifetime = new ChatLifetime();
        await using var services = new ServiceCollection().AddLogging().AddSingleton(options)
            .AddSingleton<IHostApplicationLifetime>(lifetime).AddBotCommands(options).BuildServiceProvider();
        var client = services.GetRequiredService<DiscordClient>();
        Assert.Equal(chat || previews, client.Intents.HasFlag(DiscordIntents.MessageContents));
        Assert.Equal(chat || previews, services.GetService<WorkshopPreviews>() is not null);
        Assert.Equal(chat, services.GetService<OllamaClient>() is not null);
        Assert.Equal(chat, services.GetService<ChatHistory>() is not null);
        var workers = services.GetServices<IHostedService>().OfType<ChatQueue>();
        if (chat) Assert.Same(services.GetRequiredService<ChatQueue>(), Assert.Single(workers));
        else Assert.Empty(workers);
        if (chat || previews) Assert.NotNull(ActivatorUtilities.CreateInstance<WorkshopMessageHandler>(services));
        Assert.False(options.Allows(123, 789));
        Assert.Equal(previews, options.WorkshopChannelIds.Contains(789));
    }

    [Theory]
    [InlineData("DISCORD_BOT_NICKNAME", "@RimDice")]
    [InlineData("OLLAMA_BASE_URL", "http://secret@ollama:11434")]
    [InlineData("OLLAMA_BASE_URL", "file:///tmp")]
    [InlineData("OLLAMA_BASE_URL", "http://server/api/chat")]
    [InlineData("OLLAMA_MODEL", "bad model")]
    [InlineData("LLM_ENABLED", "maybe")]
    [InlineData("LLM_HISTORY_LIMIT", "21")]
    [InlineData("LLM_HISTORY_TTL_MINUTES", "0")]
    [InlineData("LLM_MAX_INPUT_LENGTH", "1001")]
    [InlineData("LLM_MAX_OUTPUT_LENGTH", "1001")]
    [InlineData("LLM_REQUEST_TIMEOUT_SECONDS", "-1")]
    [InlineData("LLM_USER_COOLDOWN_SECONDS", "never")]
    public void RejectsInvalidConfiguration(string key, string value)
    {
        using var fixture = new ChatFixture();
        fixture.Values[key] = value;
        var error = Assert.Throws<ConfigurationException>(() => fixture.Read());
        Assert.Contains(key, error.Message);
        Assert.DoesNotContain("secret", error.Message);
    }

    [Fact]
    public void RequiresReadableUtf8PromptOnlyWhenEnabled()
    {
        using var fixture = new ChatFixture();
        fixture.Values["DISCORD_BOT_NICKNAME"] = " RimDice ";
        Assert.Equal("RimDice", fixture.Read().Nickname);
        Assert.Equal("Тестовый рассказчик.", fixture.Options.Prompt);
        File.WriteAllText(fixture.Path, "  ");
        Assert.Throws<ConfigurationException>(() => fixture.Read());
        File.WriteAllBytes(fixture.Path, [255, 254, 0]);
        Assert.Throws<ConfigurationException>(() => fixture.Read());
        File.Delete(fixture.Path);
        var error = Assert.Throws<ConfigurationException>(() => fixture.Read());
        Assert.DoesNotContain(fixture.Path, error.Message);
        fixture.Values["LLM_ENABLED"] = "false";
        Assert.Null(fixture.Read().Chat);
    }

    [Fact]
    public void MessageGateExcludesForeignAndAutomatedEvents()
    {
        Assert.True(WorkshopMessageHandler.Accepts(123, 123, false, null, DiscordMessageType.Default));
        Assert.True(WorkshopMessageHandler.Accepts(123, 123, false, 0, DiscordMessageType.Reply));
        Assert.False(WorkshopMessageHandler.Accepts(123, null, false, null, DiscordMessageType.Default));
        Assert.False(WorkshopMessageHandler.Accepts(123, 321, false, null, DiscordMessageType.Default));
        Assert.False(WorkshopMessageHandler.Accepts(123, 123, true, null, DiscordMessageType.Reply));
        Assert.False(WorkshopMessageHandler.Accepts(123, 123, false, 1, DiscordMessageType.Default));
        Assert.False(WorkshopMessageHandler.Accepts(123, 123, false, null, (DiscordMessageType)6));
    }

    [Theory]
    [InlineData("Рассказчик, привет", false, false)]
    [InlineData("@RimDice", false, false)]
    [InlineData("<@&42>", true, false)]
    [InlineData("<@4242>", true, false)]
    [InlineData("<@42>", false, false)]
    [InlineData("<@42>", true, true)]
    [InlineData("Привет <@!42>", true, true)]
    public void UserMentionRequiresMatchingIdAndDiscordMetadata(string text, bool mentioned, bool expected) =>
        Assert.Equal(expected, ConversationInput.Parse(text, 42, mentioned, null).Addressed);

    [Fact]
    public void ManagedBotRoleWithoutUserMentionTriggersChat()
    {
        var input = ConversationInput.Parse("<@&77>, привет", 42, false, null,
            [(15, true, 11), (77, true, 42)]);
        Assert.True(input.Addressed);
        Assert.Equal("привет", input.Text);
    }

    [Theory]
    [InlineData(true, 13, 77)]
    [InlineData(false, 42, 77)]
    [InlineData(true, null, 77)]
    [InlineData(true, 42, 78)]
    public void UnrelatedRolesAndUnconfirmedRoleMarkersAreIgnored(bool managed, int? owner, int id)
    {
        var input = ConversationInput.Parse("<@&77> привет", 42, false, null,
            [((ulong)id, managed, (ulong?)owner)]);
        Assert.False(input.Addressed);
    }

    [Fact]
    public void BothMentionKindsAndReplyKeepOneQuestionAndItsQuote()
    {
        var quote = new ChatLine(56, 0, "Первый ответ", null);
        var input = ConversationInput.Parse("<@&77> <@42> А дальше?", 42, true, quote, [(77, true, 42)]);
        Assert.True(input.Addressed);
        Assert.Equal("А дальше?", input.Text);
        Assert.Same(quote, input.ReplyTo);
    }

    [Fact]
    public void ReplyToBotWorksWithoutPingAndOutboundReplyIsStrict()
    {
        Assert.True(ConversationInput.Parse("И что дальше?", 42, false, new(7, 0, "", null)).Addressed);
        Assert.False(ConversationInput.Parse("И что дальше?", 42, false, new(7, 15, "", null)).Addressed);
        var reply = WorkshopMessageHandler.Reply(17, ChatReplies.Timeout);
        Assert.Equal(17UL, reply.ReplyId);
        Assert.False(reply.MentionOnReply);
        Assert.True(reply.FailOnInvalidReply);
        Assert.Empty(reply.Mentions);
    }

    [Fact]
    public void ThreadsRequireTheirOwnSendPermission()
    {
        var read = DiscordPermissions.None + DiscordPermission.ViewChannel + DiscordPermission.ReadMessageHistory;
        Assert.False(ConversationInput.CanReply(read, false));
        Assert.False(ConversationInput.CanReply(read + DiscordPermission.SendMessages, true));
        Assert.True(ConversationInput.CanReply(read + DiscordPermission.SendThreadMessages, true));
        Assert.True(ConversationInput.CanReply(read + DiscordPermission.SendMessages, false));
    }

    [Fact]
    public async Task NicknameFailureIsNonFatalAndOnlyConfiguredGuildIsModified()
    {
        using var fixture = new ChatFixture();
        fixture.Values["DISCORD_BOT_NICKNAME"] = "RimDice";
        var handler = new NicknameHandler(fixture.Read(), Microsoft.Extensions.Logging.Abstractions.NullLogger<NicknameHandler>.Instance);
        List<string> attempts = [];
        Task Update(string name)
        {
            attempts.Add(name);
            throw new UnauthorizedAccessException();
        }
        await handler.ApplyAsync(777, Update);
        await handler.ApplyAsync(123, Update);
        Assert.Equal("RimDice", Assert.Single(attempts));
    }
}
