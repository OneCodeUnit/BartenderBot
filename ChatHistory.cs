namespace BartenderBot;

internal readonly record struct Room(ulong Guild, ulong Channel);
internal sealed record ChatLine(ulong Id, ulong Author, string Text, WorkshopBatch? Workshop, ulong? InReplyTo = null);
internal sealed record ChatTurn(Room Room, long Session, ChatLine Question, ChatLine[] Earlier, WorkshopBatch? Selected, bool ExplicitWorkshop);

// Доступ к истории разделяют обработчик событий и один фоновый читатель очереди.
internal sealed class ChatHistory(ChatOptions options, TimeProvider clock)
{
    private sealed class Session(long number)
    {
        internal readonly long Number = number;
        internal readonly List<ChatLine> Lines = [];
        internal readonly Dictionary<ulong, WorkshopBatch> Previews = [];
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
        if (session.Lines.Count <= options.HistoryLimit) return;
        session.Lines.RemoveAt(0);
        foreach (var id in session.Previews.Where(p => !session.Lines.Any(l => l.Workshop == p.Value))
                     .Select(p => p.Key).ToArray())
            session.Previews.Remove(id);
    }

    public ChatTurn? Remember(Room room, ChatLine line, bool addressed, ulong? replyId)
    {
        lock (gate)
        {
            var session = Current(room) ?? (rooms[room] = new Session(++nextSession));
            var selected = line.Workshop;
            if (addressed && selected is null)
            {
                if (replyId is ulong id)
                    selected = session.Previews.GetValueOrDefault(id) ?? session.Lines.Find(x => x.Id == id)?.Workshop;
            }
            bool explicitWorkshop = selected is not null;
            if (addressed) selected ??= session.Lines.LastOrDefault(x => x.Workshop is not null)?.Workshop;
            var earlier = addressed ? session.Lines.ToArray() : [];
            Append(session, line);
            return addressed ? new(room, session.Number, line, earlier, selected, explicitWorkshop) : null;
        }
    }

    public void PreviewSent(Room room, ulong id, WorkshopBatch batch)
    {
        lock (gate)
        {
            if (Current(room) is { } session && session.Lines.Any(l => l.Workshop == batch))
                session.Previews[id] = batch;
        }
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
            return lines.TakeLast(options.HistoryLimit - 1).ToArray();
        }
    }
}
