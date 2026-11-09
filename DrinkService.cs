namespace BartenderBot;

/// <summary>Получатель заказа: все участники, автор или выбранный пользователь.</summary>
public enum DrinkAudience { Everyone, Self, Target }

/// <summary>Выбирает напиток и формирует текст заказа без зависимости от Discord API.</summary>
public sealed class DrinkService
{
    private static readonly string[] Beers =
    [
        "Листолюбское особое", "Жирный олух", "Крушитель глифидов", "Аркенстаут",
        "Усладу Камнестрела", "Андерхилл делюкс", "Сногсшибающий стаут"
    ];
    private readonly Func<int, int> next;

    public DrinkService() : this(Random.Shared.Next) { }
    /// <summary>Принимает генератор индекса из диапазона [0, верхняя граница) для воспроизводимого выбора в тестах.</summary>
    public DrinkService(Func<int, int> next) => this.next = next;

    /// <summary>Формирует заказ; для адресного заказа нужен target, а special выбирает «Листолюбское особое».</summary>
    public string Order(string author, DrinkAudience audience, string? target = null, bool special = false)
    {
        if (audience == DrinkAudience.Target && string.IsNullOrWhiteSpace(target))
            throw new ArgumentException("Для заказа нужен получатель.", nameof(target));
        // Первый напиток имеет отдельные реплики и доступен также при случайном выборе.
        var index = special ? 0 : next(Beers.Length);
        var beer = Beers[index];
        return (audience, index == 0) switch
        {
            (DrinkAudience.Everyone, true) => $"*Не шёпотом:* {author} заказывает {beer}! Повторяю, {beer} для всех. Налетайте!",
            (DrinkAudience.Everyone, false) => $"{author} заказывает {beer} для всех!",
            (DrinkAudience.Self, true) => $"*кхе-кхе* {author} заказывает {beer} и выпивает... всё сам.",
            (DrinkAudience.Self, false) => $"{author} заказывает {beer} и всё выпивает сам.",
            (DrinkAudience.Target, true) => $"*Громким шёпотом:* {author} заказывает {beer}! {target}, угощайся!",
            (DrinkAudience.Target, false) => $"{author} заказывает {beer} для {target}!",
            _ => throw new ArgumentOutOfRangeException(nameof(audience))
        };
    }
}
