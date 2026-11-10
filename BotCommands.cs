using System.ComponentModel;
using DSharpPlus.Commands;
using DSharpPlus.Commands.Processors.SlashCommands;
using DSharpPlus.Entities;
using Microsoft.Extensions.Logging;

namespace BartenderBot;

/// <summary>Slash-команды: передают заказ сервису напитков и разрешают упоминания участников заказа.</summary>
public sealed class BotCommands(DrinkService drinks, ILogger<BotCommands> logger)
{
    [Command("налей"), Description("Заказать случайный напиток для всех!")]
    public ValueTask BeerCommandAll(SlashCommandContext ctx) =>
        RespondAsync(ctx, DrinkAudience.Everyone);

    [Command("налей_этому"), Description("Заказать случайный напиток для определённого дворфа!")]
    public ValueTask BeerCommandTarget(SlashCommandContext ctx,
        [Parameter("дворф"), Description("которому налить")] DiscordUser target) =>
        RespondAsync(ctx, DrinkAudience.Target, target);

    [Command("налей_мне"), Description("Заказать случайный напиток для себя!")]
    public ValueTask BeerCommandMe(SlashCommandContext ctx) =>
        RespondAsync(ctx, DrinkAudience.Self);

    [Command("налей_этому_особого"), Description("Заказать тот самый напиток для определённого дворфа!")]
    public ValueTask BeerCommandSpecialTarget(SlashCommandContext ctx,
        [Parameter("дворф"), Description("которому налить")] DiscordUser target) =>
        RespondAsync(ctx, DrinkAudience.Target, target, special: true);

    [Command("налей_мне_особого"), Description("Заказать тот самый напиток для себя!")]
    public ValueTask BeerCommandSpecialMe(SlashCommandContext ctx) =>
        RespondAsync(ctx, DrinkAudience.Self, special: true);

    private async ValueTask RespondAsync(SlashCommandContext ctx, DrinkAudience audience,
        DiscordUser? target = null, bool special = false)
    {
        logger.LogInformation("Executing command {Command} in guild {GuildId}, channel {ChannelId}, by user {UserId}; audience {Audience}, target {TargetId}, special {Special}.",
            ctx.Command.Name, ctx.Guild?.Id, ctx.Channel.Id, ctx.User.Id, audience, target?.Id, special);
        var content = drinks.Order(ctx.User.Mention, audience, target?.Mention, special);
        var users = target is null ? new[] { ctx.User.Id } : new[] { ctx.User.Id, target.Id };
        // Ошибки передаются общему обработчику CommandErrored и логируются там один раз.
        await ctx.RespondAsync(CommandResponses.Drink(content, users));
        logger.LogInformation("Command {Command} completed in channel {ChannelId} for user {UserId}.",
            ctx.Command.Name, ctx.Channel.Id, ctx.User.Id);
    }
}
