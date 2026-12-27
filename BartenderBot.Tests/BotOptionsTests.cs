using Xunit;

namespace BartenderBot.Tests;

public class BotOptionsTests
{
    private static Dictionary<string, string?> Valid() => new()
    {
        ["DISCORD_TOKEN"] = "test-secret",
        ["DISCORD_GUILD_ID"] = "123",
        ["DISCORD_CHANNEL_IDS"] = "789, 987,789"
    };

    [Fact]
    public void ParsesAndDeduplicatesIds()
    {
        var options = BotOptions.FromEnvironment(key => Valid().GetValueOrDefault(key));
        Assert.Equal("test-secret", options.Token);
        Assert.Equal(123UL, options.GuildId);
        Assert.Equal(2, options.ChannelIds.Count);
        Assert.Contains(987UL, options.ChannelIds);
    }

    [Theory]
    [InlineData("321", 1)]
    [InlineData("321, 654,321", 2)]
    [InlineData("", 0)]
    public void ParsesWorkshopChannels(string setting, int count)
    {
        var values = Valid();
        values["DISCORD_WORKSHOP_CHANNEL_ID"] = setting;
        var channels = BotOptions.FromEnvironment(values.GetValueOrDefault).WorkshopChannelIds;
        Assert.Equal(count, channels.Count);
        if (count > 0) Assert.Contains(321UL, channels);
        if (count > 1) Assert.Contains(654UL, channels);
    }

    [Theory]
    [InlineData("DISCORD_TOKEN")]
    [InlineData("DISCORD_GUILD_ID")]
    [InlineData("DISCORD_CHANNEL_IDS")]
    public void RejectsMissingAndBlankSettings(string key)
    {
        foreach (var value in new string?[] { null, "", "  " })
        {
            var values = Valid();
            values[key] = value;
            var error = Assert.Throws<ConfigurationException>(() =>
                BotOptions.FromEnvironment(values.GetValueOrDefault));
            Assert.Contains(key, error.Message);
            Assert.DoesNotContain("test-secret", error.Message);
        }
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("+1")]
    [InlineData("not-an-id")]
    [InlineData("18446744073709551616")]
    public void RejectsInvalidIds(string value)
    {
        foreach (var key in new[] { "DISCORD_GUILD_ID", "DISCORD_CHANNEL_IDS" })
        {
            var values = Valid();
            values[key] = value;
            Assert.Throws<ConfigurationException>(() => BotOptions.FromEnvironment(values.GetValueOrDefault));
        }
    }

    [Theory]
    [InlineData("789,")]
    [InlineData(",789")]
    [InlineData("789,,987")]
    [InlineData("789,no")]
    public void RejectsMalformedChannelLists(string value)
    {
        var values = Valid();
        values["DISCORD_CHANNEL_IDS"] = value;
        Assert.Throws<ConfigurationException>(() => BotOptions.FromEnvironment(values.GetValueOrDefault));
    }

    [Theory]
    [InlineData(123UL, 789UL, true)]
    [InlineData(123UL, 987UL, true)]
    [InlineData(123UL, 999UL, false)]
    [InlineData(999UL, 789UL, false)]
    [InlineData(null, 789UL, false)]
    public void RestrictsCommandsToConfiguredGuildAndChannels(ulong? guild, ulong channel, bool allowed)
    {
        var options = BotOptions.FromEnvironment(key => Valid().GetValueOrDefault(key));
        Assert.Equal(allowed, options.Allows(guild, channel));
    }
}
