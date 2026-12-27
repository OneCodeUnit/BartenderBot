using System.ComponentModel;
using System.Text;
using System.Runtime.CompilerServices;
using DSharpPlus.Exceptions;
using DSharpPlus.Commands;
using DSharpPlus.Commands.ArgumentModifiers;
using DSharpPlus.Commands.Processors.SlashCommands;
using DSharpPlus.Entities;
using Microsoft.Extensions.Logging;

namespace BartenderBot;

[Command("розыгрыш"), Description("Участие в розыгрыше и управление им")]
public sealed class RaffleCommands(RaffleService raffle, ILogger<RaffleCommands> logger)
{
    [Command("участвовать"), Description("Записаться на текущий розыгрыш")]
    public ValueTask Join(SlashCommandContext ctx) =>
        Run(ctx, () => raffle.Join(ctx.User.Id, ctx.Member?.JoinedAt));

    [Command("выйти"), Description("Отказаться от участия")]
    public ValueTask Leave(SlashCommandContext ctx) =>
        Run(ctx, () => raffle.Leave(ctx.User.Id));

    [Command("начать"), Description("Начать новый розыгрыш")]
    public ValueTask Start(SlashCommandContext ctx) => Run(ctx, raffle.Start);

    [Command("отменить"), Description("Отменить текущий розыгрыш")]
    public ValueTask Cancel(SlashCommandContext ctx) => Run(ctx, raffle.Cancel);

    [Command("очистить"), Description("Удалить всех участников и оставить запись открытой")]
    public ValueTask Clear(SlashCommandContext ctx) => Run(ctx, raffle.Clear);

    [Command("список"), Description("Посмотреть участников розыгрыша")]
    public ValueTask List(SlashCommandContext ctx,
        [Parameter("страница"), Description("Номер страницы, начиная с 1")] int page = 1) => Run(ctx, async () =>
    {
        var ids = await raffle.Participants();
        if (ids.Length == 0) return "Пока никто не записался.";
        const int pageSize = 50;
        var pages = (ids.Length - 1) / pageSize + 1;
        if (page < 1 || page > pages) throw new RaffleException($"Укажите страницу от 1 до {pages}.");
        var mentions = ids.Skip((page - 1) * pageSize).Take(pageSize).Select(id => $"<@{id}>");
        return $"Участников: {ids.Length}. Страница {page} из {pages}.\n{string.Join(", ", mentions)}";
    });

    [Command("завершить"), Description("Выбрать победителей и отправить результат в канал")]
    public ValueTask Finish(SlashCommandContext ctx,
        [Parameter("канал"), Description("Текстовый канал для результата"), ChannelTypes(DiscordChannelType.Text, DiscordChannelType.News)] DiscordChannel channel,
        [Parameter("победителей"), Description("Количество победителей")] int count = 1,
        [Parameter("проверено"), Description("Подтверждаю, что проверил прежний канал и результата там нет")] bool confirmedMissing = false) => Run(ctx, async () =>
    {
        if (channel.GuildId != ctx.Guild?.Id || channel.Type is not (DiscordChannelType.Text or DiscordChannelType.News))
            throw new RaffleException("Выберите текстовый канал этого сервера.");
        return await raffle.Finish(count, channel.Id, async winners =>
        {
            const string title = "Победители розыгрыша";
            var names = string.Join(", ", winners.Select(id => $"<@{id}>"));
            var message = new DiscordMessageBuilder().WithAllowedMentions([]);
            try
            {
                if (title.Length + 2 + names.Length <= 2000)
                    return (await channel.SendMessageAsync(message.WithContent($"{title}: {names}"))).Id;

                using var file = new MemoryStream(Encoding.UTF8.GetBytes(string.Join("\n", winners)));
                return (await channel.SendMessageAsync(message.WithContent($"{title}: {winners.Length}. Список Discord ID во вложении.")
                    .AddFile("winners.txt", file))).Id;
            }
            catch (Exception ex) when (ex is UnauthorizedException or BadRequestException or RequestSizeException)
            {
                logger.LogWarning("Discord rejected raffle publication in {ChannelId} ({ErrorType}).", channel.Id, ex.GetType().Name);
                return null;
            }
        }, confirmedMissing);
    });

    private ValueTask Run(SlashCommandContext ctx, Func<Task<string>> action, [CallerMemberName] string command = "") =>
        Dispatch(command, ctx.Member?.Permissions.HasPermission(DiscordPermission.Administrator) == true,
            ctx.Guild?.OwnerId == ctx.User.Id,
            async (text, ephemeral) => await ctx.RespondAsync(text, ephemeral),
            () => Execute(ctx, action));

    internal static ValueTask Dispatch(string command, bool administrator, bool owner,
        Func<string, bool, ValueTask> deny, Func<ValueTask> execute) =>
        command is nameof(Join) or nameof(Leave) || administrator || owner
            ? execute()
            : deny("Эта команда доступна только администратору сервера.", true);

    private async ValueTask Execute(SlashCommandContext ctx, Func<Task<string>> action)
    {
        await ctx.DeferResponseAsync(true);
        string reply;
        try { reply = await action(); }
        catch (RaffleException ex)
        {
            if (ex.InnerException is { } cause)
                logger.LogError("Raffle publication or cleanup failed in guild {GuildId} ({ErrorType}).",
                    ctx.Guild?.Id, cause.GetType().Name);
            reply = ex.Message;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Raffle command {Command} failed in guild {GuildId}.", ctx.Command.Name, ctx.Guild?.Id);
            reply = "Не удалось выполнить команду. Проверьте права бота в выбранном канале и доступ к хранилищу, затем повторите команду.";
        }
        await ctx.EditResponseAsync(new DiscordMessageBuilder().WithContent(reply).WithAllowedMentions([]));
    }
}
