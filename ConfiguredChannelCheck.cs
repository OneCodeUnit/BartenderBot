using DSharpPlus.Commands;
using DSharpPlus.Commands.ContextChecks;

namespace BartenderBot;

/// <summary>Применяет ограничение сервера и канала ко всем зарегистрированным командам.</summary>
public sealed class ConfiguredChannelCheck(BotOptions options) : IContextCheck<UnconditionalCheckAttribute>
{
    public const string DeniedMessage = "Команды бота доступны только в настроенных каналах сервера.";

    public ValueTask<string?> ExecuteCheckAsync(UnconditionalCheckAttribute attribute, CommandContext context) =>
        ValueTask.FromResult(options.Allows(context.Guild?.Id, context.Channel.Id) ? null : DeniedMessage);
}
