namespace BartenderBot;

internal readonly record struct Room(ulong Guild, ulong Channel);
internal sealed record ChatLine(ulong Id, ulong Author, string Text, WorkshopBatch? Workshop, ulong? InReplyTo = null);
internal sealed record ChatTurn(Room Room, long Session, ChatLine Question, ChatLine[] Earlier, WorkshopBatch? Selected, bool ExplicitWorkshop,
    ChatLine? Quote);

// Доступ к истории разделяют обработчик событий и один фоновый читатель очереди.
internal sealed class ChatHistory(ChatOptions options, TimeProvider clock)
{
    private sealed class Session(long number)
    {
        internal readonly long Number = number;
        internal readonly List<ChatLine> Lines = [];
        internal readonly List<(ulong Id, WorkshopBatch Batch, long ExpiresAt)> Previews = [];
        internal long LineCount;
        internal DateTimeOffset LastActivity;
    }

    private readonly Dictionary<Room, Session> rooms = [];
    private readonly Lock gate = new();
    private long nextSession;

    public void Expire()
    {
        lock (gate)
        {
            var cutoff = clock.GetUtcNow() - options.HistoryTtl;
            foreach (var key in rooms.Where(x => x.Value.LastActivity <= cutoff).Select(x => x.Key).ToArray())
                rooms.Remove(key);
        }
    }

    private Session? Current(Room room)
    {
        if (!rooms.TryGetValue(room, out var session)) return null;
        if (clock.GetUtcNow() - session.LastActivity < options.HistoryTtl) return session;
        rooms.Remove(room);
        return null;
    }

    private void Append(Session session, ChatLine line)
    {
        session.LastActivity = clock.GetUtcNow();
        session.Lines.Add(line);
        session.LineCount++;
        if (session.Lines.Count > options.HistoryLimit) session.Lines.RemoveAt(0);
        session.Previews.RemoveAll(p => p.ExpiresAt <= session.LineCount);
    }

    public ChatTurn? Remember(Room room, ChatLine line, bool addressed, ChatLine? quote)
    {
        lock (gate)
        {
            var session = Current(room) ?? (rooms[room] = new Session(++nextSession));
            var selected = line.Workshop;
            if (addressed && selected is null && quote is not null)
            {
                var cached = session.Previews.Find(p => p.Id == quote.Id).Batch
                    ?? session.Lines.Find(x => x.Id == quote.Id)?.Workshop;
                // При редактировании исходной ссылки используем актуальные ID из Discord.
                if (quote.Workshop is { } fresh)
                    selected = cached?.Ids.SequenceEqual(fresh.Ids) == true ? cached : fresh;
                else if (quote.Author == 0)
                    selected = cached; // Ответ на превью без текстовой ссылки.
            }
            bool explicitWorkshop = selected is not null;
            if (addressed && quote is null)
                selected ??= session.Lines.LastOrDefault(x => x.Author != 0 && x.Workshop is not null)?.Workshop;
            var earlier = addressed ? session.Lines.ToArray() : [];
            Append(session, line);
            return addressed ? new(room, session.Number, line, earlier, selected, explicitWorkshop, quote) : null;
        }
    }

    // Превью доступно по Reply даже при отказе очереди. Текст отклонённого вопроса не нужен.
    public Action<ulong> BeginPreview(Room room, WorkshopBatch batch)
    {
        long number, expiresAt;
        lock (gate)
        {
            var session = Current(room) ?? (rooms[room] = new Session(++nextSession));
            session.LastActivity = clock.GetUtcNow();
            number = session.Number;
            expiresAt = session.LineCount + options.HistoryLimit;
        }

        return id =>
        {
            lock (gate)
            {
                if (Current(room) is not { } session || session.Number != number || session.LineCount >= expiresAt)
                    return;
                // Ограничиваем и серию превью без единой принятой реплики.
                if (session.Previews.Count >= options.HistoryLimit) session.Previews.RemoveAt(0);
                session.Previews.Add((id, batch, expiresAt));
            }
        };
    }

    public void Answered(ChatTurn turn, ulong id, string text, WorkshopBatch? workshop)
    {
        lock (gate)
        {
            if (Current(turn.Room) is { } session && session.Number == turn.Session)
                Append(session, new(id, 0, text, workshop, turn.Question.Id));
        }
    }

    public ChatLine[]? Context(ChatTurn turn)
    {
        lock (gate)
        {
            var session = Current(turn.Room);
            if (session?.Number != turn.Session) return null;
            // После постановки вопроса в очередь добавляем только ответы на более ранние вопросы.
            var lines = turn.Earlier.ToList();
            foreach (var answer in session.Lines)
            {
                if (answer.InReplyTo is not ulong id || lines.Exists(x => x.Id == answer.Id)) continue;
                int index = lines.FindIndex(x => x.Id == id);
                if (index >= 0) lines.Insert(index + 1, answer);
            }
            // Цитату передаём вместе с вопросом, даже когда остальную историю приходится сокращать.
            if (turn.Quote is { } quote) lines.RemoveAll(x => x.Id == quote.Id);
            return lines.TakeLast(options.HistoryLimit - 1).ToArray();
        }
    }
}
