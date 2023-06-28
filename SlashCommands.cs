using DSharpPlus.Entities;
using DSharpPlus.SlashCommands;
using System;
using System.Threading.Tasks;

namespace BartenderBot
{
    internal class SlashCommands : ApplicationCommandModule
    {
        private static readonly string[] beer = { "Листолюбское особое", "Жирный олух", "Крушитель глифидов", "Аркенстаут", "Усладу Камнестрела", "Андерхилл делюкс", "Сногсшибающий стаут" };
        private static readonly ulong dwarfrole = Convert.ToUInt64(System.IO.File.ReadAllText("game.txt"));
        private static readonly Random random = new();

        [SlashCommand("налей", "Заказать случайный напиток для всех!")]
        public static async Task BeerCommandAll(InteractionContext ctx)
        {
            string author = ctx.User.Mention;
            int order = random.Next(beer.Length);
            string answer;
            if (order == 0)
            {
                answer = $"*Не шёпотом:* {author} заказывает {beer[order]}! Повторяю, {beer[order]} для всех. Налетайте!";
            }
            else
            {
                answer = $"{author} заказывает {beer[order]} для всех!";
            }
            await ctx.CreateResponseAsync(answer);
        }
        [SlashCommand("налей_этому", "Заказать случайный напиток для определённого дворфа!")]
        public static async Task BeerCommandTarget(InteractionContext ctx, [Option("дворф", "которому налить")] DiscordUser target)
        {
            string author = ctx.User.Mention;
            int order = random.Next(beer.Length);
            string answer;
            if (order == 0)
            {
                answer = $"*Громким шёпотом:* {author} заказывает {beer[order]}! {target.Mention}, угощайся!";
            }
            else
            {
                answer = $"{author} заказывает {beer[order]} для {target.Mention}!";
            }
            await ctx.CreateResponseAsync(answer);
        }
        [SlashCommand("налей_мне", "Заказать случайный напиток для себя!")]
        public static async Task BeerCommandMe(InteractionContext ctx)
        {
            string author = ctx.User.Mention;
            int order = random.Next(beer.Length);
            string answer;
            if (order == 0)
            {
                answer = $"*кхе-кхе* {author} заказывает {beer[order]} и выпивает... всё сам.";
            }
            else
            {
                answer = $"{author} заказывает {beer[order]} и всё выпивает сам.";
            }
            await ctx.CreateResponseAsync(answer);
        }
        [SlashCommand("налей_этому_особого", "Заказать тот самый напиток для определённого дворфа!")]
        public static async Task BeerCommandSpecialTarget(InteractionContext ctx, [Option("дворф", "которому налить")] DiscordUser target)
        {
            string author = ctx.User.Mention;
            string answer = $"*Громким шёпотом:* {author} заказывает {beer[0]}! {target.Mention}, угощайся!";
            await ctx.CreateResponseAsync(answer);
        }
        [SlashCommand("налей_мне_особого", "Заказать тот самый напиток для себя!")]
        public static async Task BeerCommandSpecialMe(InteractionContext ctx)
        {
            string author = ctx.User.Mention;
            string answer = $"*кхе-кхе* {author} заказывает {beer[0]} и выпивает... всё сам.";
            await ctx.CreateResponseAsync(answer);
        }
        [SlashCommand("позови", "Позвать всех дворфов в шахту")]
        public static async Task CallCommandAll(InteractionContext ctx)
        {
            string answer = $"{ctx.Guild.GetRole(dwarfrole).Mention}, пора в шахту!";
            await ctx.CreateResponseAsync(answer);
        }
        [SlashCommand("позови_этого", "Позвать определённого дворфа в шахту")]
        public static async Task CallCommandTarget(InteractionContext ctx, [Option("дворф", "которого позвать")] DiscordUser target)
        {
            string answer = $"{target.Mention}, пора в шахту!";
            await ctx.CreateResponseAsync(answer);
        }
    }
}
