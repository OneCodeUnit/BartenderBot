using System.ComponentModel;
using DSharpPlus.Commands;
using DSharpPlus.Commands.Processors.SlashCommands;
using DSharpPlus.Entities;

namespace BartenderBot;

public sealed class BotCommands(BotOptions options, DrinkService drinks)
{
    [Command("налей"), Description("Заказать случайный напиток для всех!")]
    public ValueTask BeerCommandAll(SlashCommandContext ctx) =>
        ctx.RespondAsync(CommandResponses.Drink(drinks.Order(ctx.User.Mention, DrinkAudience.Everyone), ctx.User.Id));

    [Command("налей_этому"), Description("Заказать случайный напиток для определённого дворфа!")]
    public ValueTask BeerCommandTarget(SlashCommandContext ctx,
        [Parameter("дворф"), Description("которому налить")] DiscordUser target) =>
        ctx.RespondAsync(CommandResponses.Drink(drinks.Order(ctx.User.Mention, DrinkAudience.Target, target.Mention),
            ctx.User.Id, target.Id));

    [Command("налей_мне"), Description("Заказать случайный напиток для себя!")]
    public ValueTask BeerCommandMe(SlashCommandContext ctx) =>
        ctx.RespondAsync(CommandResponses.Drink(drinks.Order(ctx.User.Mention, DrinkAudience.Self), ctx.User.Id));

    [Command("налей_этому_особого"), Description("Заказать тот самый напиток для определённого дворфа!")]
    public ValueTask BeerCommandSpecialTarget(SlashCommandContext ctx,
        [Parameter("дворф"), Description("которому налить")] DiscordUser target) =>
        ctx.RespondAsync(CommandResponses.Drink(drinks.Order(ctx.User.Mention, DrinkAudience.Target, target.Mention, special: true),
            ctx.User.Id, target.Id));

    [Command("налей_мне_особого"), Description("Заказать тот самый напиток для себя!")]
    public ValueTask BeerCommandSpecialMe(SlashCommandContext ctx) =>
        ctx.RespondAsync(CommandResponses.Drink(drinks.Order(ctx.User.Mention, DrinkAudience.Self, special: true), ctx.User.Id));

    [Command("позови"), Description("Позвать всех дворфов в шахту")]
    public async ValueTask CallCommandAll(SlashCommandContext ctx)
    {
        if (ctx.Guild is null || !ctx.Guild.Roles.TryGetValue(options.DwarfRoleId, out var role))
        {
            await ctx.RespondAsync("Настроенная роль не найдена. Проверьте DISCORD_DWARF_ROLE_ID.", true);
            return;
        }
        await ctx.RespondAsync(CommandResponses.CallRole(role.Id));
    }

    [Command("позови_этого"), Description("Позвать определённого дворфа в шахту")]
    public ValueTask CallCommandTarget(SlashCommandContext ctx,
        [Parameter("дворф"), Description("которого позвать")] DiscordUser target) =>
        ctx.RespondAsync(CommandResponses.Drink($"{target.Mention}, пора в шахту!", target.Id));
}
