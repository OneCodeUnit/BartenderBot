using Xunit;

namespace BartenderBot.Tests;

public class DrinkServiceTests
{
    [Theory]
    [InlineData(DrinkAudience.Everyone, 0, "*Не шёпотом:* <@1> заказывает Листолюбское особое! Повторяю, Листолюбское особое для всех. Налетайте!")]
    [InlineData(DrinkAudience.Everyone, 1, "<@1> заказывает Жирный олух для всех!")]
    [InlineData(DrinkAudience.Self, 0, "*кхе-кхе* <@1> заказывает Листолюбское особое и выпивает... всё сам.")]
    [InlineData(DrinkAudience.Self, 1, "<@1> заказывает Жирный олух и всё выпивает сам.")]
    [InlineData(DrinkAudience.Target, 0, "*Громким шёпотом:* <@1> заказывает Листолюбское особое! <@2>, угощайся!")]
    [InlineData(DrinkAudience.Target, 1, "<@1> заказывает Жирный олух для <@2>!")]
    public void PreservesResponses(DrinkAudience audience, int index, string expected)
    {
        var drinks = new DrinkService(max => { Assert.Equal(7, max); return index; });
        Assert.Equal(expected, drinks.Order("<@1>", audience, "<@2>"));
    }

    [Theory]
    [InlineData(0, "Листолюбское особое")]
    [InlineData(1, "Жирный олух")]
    [InlineData(2, "Крушитель глифидов")]
    [InlineData(3, "Аркенстаут")]
    [InlineData(4, "Усладу Камнестрела")]
    [InlineData(5, "Андерхилл делюкс")]
    [InlineData(6, "Сногсшибающий стаут")]
    public void EveryDrinkCanBeSelected(int index, string name) =>
        Assert.Contains(name, new DrinkService(_ => index).Order("<@1>", DrinkAudience.Everyone));

    [Theory]
    [InlineData(DrinkAudience.Self)]
    [InlineData(DrinkAudience.Target)]
    public void SpecialOrderDoesNotUseRandom(DrinkAudience audience)
    {
        var drinks = new DrinkService(_ => throw new InvalidOperationException());
        var answer = drinks.Order("<@1>", audience, "<@2>", special: true);
        Assert.Contains("Листолюбское особое", answer);
        Assert.Contains("<@1>", answer);
        if (audience == DrinkAudience.Target) Assert.Contains("<@2>", answer);
    }

    [Fact]
    public void TargetOrderRequiresRecipient() =>
        Assert.Throws<ArgumentException>(() => new DrinkService().Order("<@1>", DrinkAudience.Target));
}
