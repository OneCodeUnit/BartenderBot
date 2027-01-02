using Xunit;

namespace BartenderBot.Tests;

public class ChatTextTests
{
    private const string Workshop = "https://steamcommunity.com/sharedfiles/filedetails/?id=";
    private static ChatResult Check(string text) => ChatOutput.Validate(new(text, true), [new(42, "Мод", "Описание", null)], 1000);

    [Theory]
    [InlineData(999)]
    [InlineData(1000)]
    public void PreservesValidText(int size)
    {
        string text = "🎲" + new string('я', size - 2);
        Assert.Equal(new ChatResult(text, true), Check(text));
    }

    [Fact]
    public void LongTextEndsOnSentenceOrFallback()
    {
        Assert.Equal("Да.", Check("Да. " + new string('я', 997)).Text);
        Assert.Equal(ChatReplies.Invalid, Check(new string('я', 1001)).Text);
        Assert.Equal("я", ChatText.Take("я🎲", 2));
        Assert.Equal("я🎲", ChatText.Take("я🎲.", 3));
    }

    [Theory]
    [InlineData("https://example.org")]
    [InlineData("https://steamcommunity.com.evil.example/sharedfiles/filedetails/?id=42")]
    [InlineData(Workshop + "42&redirect=x")]
    [InlineData(Workshop + "99")]
    [InlineData("discord.gg/invite")]
    [InlineData("[нажми](https://example.org)")]
    [InlineData("www.example.org")]
    [InlineData("пример.рф")]
    [InlineData("127.0.0.1:8080")]
    [InlineData("https://example.org/" + Workshop + "42")]
    [InlineData("@everyone <@&42>")]
    [InlineData("   ")]
    public void RejectsExternalOrInventedAddressesAndEmptyResult(string text) =>
        Assert.Equal(new ChatResult(ChatReplies.Invalid), Check(text));

    [Theory]
    [InlineData(Workshop + "42")]
    [InlineData("[Мод](" + Workshop + "42)")]
    [InlineData("Вот <" + Workshop + "42>")]
    public void AllowsKnownWorkshopItem(string text) => Assert.Equal(new ChatResult(text, true), Check(text));

    [Fact]
    public void CleansDiscordIdentifiersAndOtherUrls()
    {
        Assert.Equal("Привет", Check("@everyone @here <@1> <@!99> <@&2> Привет").Text);
        Assert.Equal("Привет", ChatText.Clean("<@1> <#2> <@&3> 123456789012345678 Привет https://example.org"));
    }

    [Theory]
    [InlineData(10, "")]
    [InlineData(10, "Да. ")]
    [InlineData(1000, "")]
    [InlineData(1000, "«Да!» ")]
    public void VersionNumberIsNotASentenceBoundary(int limit, string prefix)
    {
        const string version = "1.5 работает.";
        var text = prefix + new string('я', limit - prefix.Length - 3) + " " + version;
        var expected = prefix.Length == 0 ? new ChatResult(ChatReplies.Invalid[..Math.Min(limit, ChatReplies.Invalid.Length)])
            : new ChatResult(prefix.TrimEnd(), true);
        Assert.Equal(expected, ChatOutput.Validate(new(text, true), [], limit));
    }
}
