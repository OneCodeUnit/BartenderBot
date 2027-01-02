using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BartenderBot;

internal sealed record ChatDestination(Func<string, Task<ulong>> Reply, Func<Task> Typing);
internal sealed record ChatJob(ChatTurn Turn, ChatDestination Destination, DateTimeOffset Enqueued);

internal sealed class ChatQueue(ChatOptions options, ChatHistory history, OllamaClient ollama,
    TimeProvider clock, IHostApplicationLifetime lifetime, ILogger<ChatQueue> logger) : BackgroundService
{
    private readonly Channel<ChatJob> queue = Channel.CreateBounded<ChatJob>(
        new BoundedChannelOptions(5));
    private readonly Lock gate = new();
    private readonly HashSet<ulong> active = [];
    private readonly Dictionary<ulong, DateTimeOffset> accepted = [];
    private readonly Dictionary<ulong, DateTimeOffset> warned = [];
    private readonly Dictionary<ulong, DateTimeOffset> seen = [];
    private static readonly TimeSpan QueueLimit = TimeSpan.FromSeconds(90);

    internal Task ReceiveAsync(Room room, ulong id, ulong author, ConversationInput input,
        WorkshopBatch? workshop, ChatDestination destination)
    {
        if (lifetime.ApplicationStopping.IsCancellationRequested) return Task.CompletedTask;
        string? notice;
        lock (gate)
        {
            var now = clock.GetUtcNow();
            if (!seen.TryAdd(id, now)) return Task.CompletedTask;
            if (!input.Addressed)
            {
                if (input.Text.Length <= options.MaxInput)
                {
                    var text = ChatText.Clean(input.Text);
                    if (text.Length > 0 || workshop is not null)
                        history.Remember(room, new(id, author, text, workshop), false, null);
                }
                return Task.CompletedTask;
            }

            notice = Admit(room, id, author, input, workshop, destination, now);
            if (notice is null || now - warned.GetValueOrDefault(author) < options.Cooldown)
                return Task.CompletedTask;
            warned[author] = now;
        }
        return SendAsync(destination, new(notice), null, null, lifetime.ApplicationStopping);
    }

    private string? Admit(Room room, ulong id, ulong author, ConversationInput input, WorkshopBatch? workshop,
        ChatDestination destination, DateTimeOffset now)
    {
        if (active.Contains(author)) return ChatReplies.Pending;
        if (now - accepted.GetValueOrDefault(author) < options.Cooldown) return ChatReplies.Busy;
        if (input.Text.Length > options.MaxInput)
            return $"Давай покороче. Уложишься в {options.MaxInput} символов?";
        if (input.Text.Length == 0) return "Слушаю. С чем пожаловал?";
        var text = ChatText.Clean(input.Text);
        if (text.Length == 0)
        {
            if (workshop is null) return "Принеси сюда сам текст, тогда и обсудим.";
            text = "Расскажи о присланных работах мастерской.";
        }
        if (queue.Reader.Count >= 5) return ChatReplies.Busy;
        var turn = history.Remember(room, new(id, author, text, workshop), true, input.ReplyTo)!;
        if (!queue.Writer.TryWrite(new(turn, destination, now))) return ChatReplies.Busy;
        logger.LogInformation("Queued chat request for message {MessageId}.", id);
        active.Add(author);
        accepted[author] = now;
        return null;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var shutdown = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, lifetime.ApplicationStopping);
        var token = shutdown.Token;
        using var cleanup = clock.CreateTimer(_ => Cleanup(), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
        var expiration = ExpireWaitingAsync(token);
        try
        {
            while (await queue.Reader.WaitToReadAsync(token))
            {
                token.ThrowIfCancellationRequested();
                ChatJob job;
                lock (gate)
                {
                    if (!queue.Reader.TryRead(out job!)) continue;
                }
                try
                {
                    if (clock.GetUtcNow() - job.Enqueued >= QueueLimit)
                        await SendAsync(job.Destination, new(ChatReplies.Timeout), null, null, token);
                    else
                        await ProcessAsync(job, token);
                }
                finally
                {
                    lock (gate) active.Remove(job.Turn.Question.Author);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            await shutdown.CancelAsync();
            await expiration;
            queue.Writer.TryComplete();
            while (queue.Reader.TryRead(out _)) { }
            lock (gate) active.Clear();
        }
    }

    // Истечение ожидания не зависит от того, когда закончится текущая генерация.
    private async Task ExpireWaitingAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), clock);
        try
        {
            while (await timer.WaitForNextTickAsync(token))
            {
                List<ChatJob>? expired = null;
                lock (gate)
                {
                    while (queue.Reader.TryPeek(out var job) && clock.GetUtcNow() - job.Enqueued >= QueueLimit)
                    {
                        queue.Reader.TryRead(out _);
                        active.Remove(job.Turn.Question.Author);
                        (expired ??= []).Add(job);
                    }
                }
                if (expired is not null)
                    await Task.WhenAll(expired.Select(job =>
                        SendAsync(job.Destination, new(ChatReplies.Timeout), null, null, token)));
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private void Cleanup()
    {
        history.Expire();
        lock (gate)
        {
            var now = clock.GetUtcNow();
            Prune(seen, now - TimeSpan.FromMinutes(10));
            Prune(accepted, now - options.Cooldown);
            Prune(warned, now - options.Cooldown);
        }
    }

    private static void Prune(Dictionary<ulong, DateTimeOffset> entries, DateTimeOffset cutoff)
    {
        foreach (var key in entries.Where(x => x.Value <= cutoff).Select(x => x.Key).ToArray())
            entries.Remove(key);
    }

    private async Task ProcessAsync(ChatJob job, CancellationToken token)
    {
        using var typing = CancellationTokenSource.CreateLinkedTokenSource(token);
        var indicator = IndicateAsync(job.Destination, typing.Token);
        ChatResult result;
        var works = new List<WorkshopItem>();
        try
        {
            result = await GenerateAsync(job.Turn, works, token);
            result = ChatOutput.Validate(result, works, options.MaxOutput);
        }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            logger.LogWarning("Cannot prepare chat answer ({ErrorType}).", ex.GetType().Name);
            result = new(ChatReplies.Invalid);
        }
        finally
        {
            await typing.CancelAsync();
            await indicator;
        }
        await SendAsync(job.Destination, result, job.Turn, works.Count > 0 ? job.Turn.Selected : null, token);
    }

    private async Task<ChatResult> GenerateAsync(ChatTurn turn, List<WorkshopItem> works, CancellationToken token)
    {
        var earlier = history.Context(turn);
        if (earlier is null) return new(ChatReplies.Timeout);
        if (ChatContext.NeedsWorkshop(turn) && turn.Selected is { } batch)
        {
            var ids = batch.Ids.Take(10).Distinct().ToArray();
            if (ids.Length > 1 && !turn.ExplicitWorkshop) return new(ChatReplies.WhichMod);
            try
            {
                var details = await batch.ReadAsync(token);
                foreach (var id in ids)
                {
                    if (!details.TryGetValue(id, out var work)) return new(ChatReplies.MissingMod);
                    work = work with { Description = ChatText.Clean(work.Description) };
                    if (work.Description.Length == 0)
                        return new(ChatReplies.MissingMod);
                    works.Add(work);
                }
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                logger.LogWarning("Workshop details unavailable ({ErrorType}).", ex.GetType().Name);
                return new(ChatReplies.MissingMod);
            }
        }

        var messages = ChatContext.Build(options.Prompt, turn, earlier, works);
        if (messages is null)
        {
            logger.LogWarning("Chat context exceeds input budget for message {MessageId}.", turn.Question.Id);
            return new(ChatReplies.Invalid);
        }
        logger.LogInformation("Requesting Ollama response for message {MessageId}.", turn.Question.Id);
        return await ollama.GenerateAsync(messages, token);
    }

    private async Task IndicateAsync(ChatDestination destination, CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                await destination.Typing().WaitAsync(token);
                await Task.Delay(TimeSpan.FromSeconds(8), clock, token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            logger.LogDebug("Typing unavailable ({ErrorType}).", ex.GetType().Name);
        }
    }

    private async Task SendAsync(ChatDestination destination, ChatResult result, ChatTurn? turn,
        WorkshopBatch? workshop, CancellationToken token)
    {
        if (token.IsCancellationRequested) return;
        try
        {
            var text = ChatText.Take(result.Text, options.MaxOutput);
            var id = await destination.Reply(text).WaitAsync(token);
            logger.LogInformation("Discord chat reply {MessageId} sent. Generated: {Generated}.", id, result.Generated);
            if (result.Generated && turn is not null) history.Answered(turn, id, text, workshop);
        }
        catch (Exception ex)
        {
            logger.LogWarning("Discord chat reply unavailable ({ErrorType}).", ex.GetType().Name);
        }
    }
}
