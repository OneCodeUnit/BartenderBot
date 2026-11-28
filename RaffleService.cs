using System.Security.Cryptography;
using System.Text.Json;

namespace BartenderBot;

public sealed class RaffleException(string message) : Exception(message);

/// <summary>Хранит розыгрыш одного сервера. Все команды одного экземпляра бота выполняются последовательно.</summary>
public sealed class RaffleService(string path, TimeProvider clock)
{
    private sealed record Round(HashSet<ulong> Participants, ulong[]? Winners = null);
    private readonly SemaphoreSlim gate = new(1, 1);

    private Round? Read()
    {
        try
        {
            using var stream = File.OpenRead(path);
            return JsonSerializer.Deserialize<Round>(stream) ?? throw new InvalidDataException("Пустой файл розыгрыша.");
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    private void Save(Round round)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        using (var stream = File.Create(temp))
        {
            JsonSerializer.Serialize(stream, round);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temp, path, overwrite: true);
    }

    private Round Active() => Read() ?? throw new RaffleException("На сервере нет активного розыгрыша.");

    private Round Open()
    {
        var round = Active();
        if (round.Winners != null)
            throw new RaffleException("Победители уже выбраны. Администратор может повторить публикацию результата.");
        return round;
    }

    private async Task<T> Locked<T>(Func<T> action)
    {
        await gate.WaitAsync();
        try { return action(); }
        finally { gate.Release(); }
    }

    public Task<string> Start() => Locked(() =>
    {
        if (Read() != null) throw new RaffleException("На сервере уже идёт розыгрыш.");
        Save(new Round([]));
        return "Розыгрыш начат. Для участия используйте /розыгрыш участвовать.";
    });

    public Task<string> Join(ulong userId, DateTimeOffset? joinedAt) => Locked(() =>
    {
        var round = Open();
        if (round.Participants.Contains(userId)) throw new RaffleException("Вы уже участвуете в розыгрыше.");
        if (joinedAt is null || joinedAt == DateTimeOffset.MinValue)
            throw new RaffleException("Не удалось проверить дату вступления на сервер.");
        if (clock.GetUtcNow() <= joinedAt.Value.ToUniversalTime().AddMonths(1))
            throw new RaffleException("Для участия нужно состоять на сервере больше месяца.");
        round.Participants.Add(userId);
        Save(round);
        return "Вы участвуете в розыгрыше.";
    });

    public Task<string> Leave(ulong userId) => Locked(() =>
    {
        var round = Open();
        if (!round.Participants.Remove(userId)) throw new RaffleException("Вас нет в списке участников.");
        Save(round);
        return "Вы вышли из розыгрыша.";
    });

    public Task<string> Clear() => Locked(() =>
    {
        var round = Open();
        round.Participants.Clear();
        Save(round);
        return "Список участников очищен. Запись продолжается.";
    });

    public Task<string> Cancel() => Locked(() =>
    {
        Active();
        File.Delete(path);
        return "Розыгрыш отменён.";
    });

    public Task<ulong[]> Participants() => Locked(() => Active().Participants.Order().ToArray());

    public async Task Finish(int count, Func<ulong[], Task> publish)
    {
        await gate.WaitAsync();
        try
        {
            var round = Active();
            if (count < 1 || count > round.Participants.Count)
                throw new RaffleException($"Записано участников: {round.Participants.Count}. Выберите хотя бы одного победителя, в пределах числа участников.");
            if (round.Winners == null)
            {
                var ids = round.Participants.ToArray();
                RandomNumberGenerator.Shuffle(ids.AsSpan());
                round = round with { Winners = ids[..count] };
                Save(round);
            }
            else if (round.Winners.Length != count)
                throw new RaffleException($"Результат уже определён. Для публикации укажите прежнее число победителей: {round.Winners.Length}.");

            await publish(round.Winners!);
            File.Delete(path);
        }
        finally { gate.Release(); }
    }
}
