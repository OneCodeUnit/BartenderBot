using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace BartenderBot;

internal static class ChatReplies
{
    internal const string Unavailable = "Связь барахлит. Давай попробуем чуть позже.";
    internal const string Timeout = "Что-то я задумался и потерял нить. Спросишь ещё раз?";
    internal const string Busy = "У стойки сегодня тесновато. Загляни через минуту.";
    internal const string Invalid = "Складно ответить с первого раза не вышло. Попробуй спросить иначе.";
    internal const string Pending = "Погоди, я ещё над первым вопросом думаю. Дай мне закончить.";
    internal const string MissingMod = "В мастерской мне не удалось прочитать описание. Скинь его сюда, разберёмся.";
    internal const string WhichMod = "Там несколько работ. О какой из них ты спрашиваешь?";
}

internal readonly record struct ChatResult(string Text, bool Generated = false);

internal sealed class OllamaClient(HttpClient http, ChatOptions options, ILogger<OllamaClient> logger) : IDisposable
{
    // Соединение с локальной моделью не должно проходить через прокси Discord.
    internal static HttpClient CreateHttpClient() => new(new SocketsHttpHandler
    {
        UseProxy = false,
        AllowAutoRedirect = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    })
    {
        MaxResponseContentBufferSize = 128 * 1024,
        Timeout = Timeout.InfiniteTimeSpan
    };

    private sealed record Response(bool Done, string? DoneReason, ChatMessage? Message, int PromptEvalCount,
        long TotalDuration, JsonElement? Error);

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    internal async Task<ChatResult> GenerateAsync(IReadOnlyList<ChatMessage> messages, CancellationToken stopping)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        timeout.CancelAfter(options.RequestTimeout);
        try
        {
            using var response = await http.PostAsJsonAsync(options.Endpoint, new
            {
                model = options.Model,
                messages,
                stream = false,
                think = false,
                options = new { num_predict = 512, temperature = 0.5, top_p = 0.9, repeat_penalty = 1.1 }
            }, Json, timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Ollama returned HTTP {Status}.", (int)response.StatusCode);
                return new(response.StatusCode == System.Net.HttpStatusCode.ServiceUnavailable
                    ? ChatReplies.Busy : ChatReplies.Unavailable);
            }

            var reply = await response.Content.ReadFromJsonAsync<Response>(Json, timeout.Token);
            if (reply is not { Done: true, DoneReason: "stop", Error: null, Message: { Role: "assistant" } message }
                || string.IsNullOrWhiteSpace(message.Content)
                || message.Content.Contains("<think", StringComparison.OrdinalIgnoreCase)
                || message.Content.Contains("</think", StringComparison.OrdinalIgnoreCase))
            {
                logger.LogWarning("Ollama returned an incomplete or invalid answer.");
                return new(ChatReplies.Invalid);
            }
            logger.LogInformation("Ollama input: {Tokens} tokens, duration: {DurationMs} ms.",
                reply.PromptEvalCount, reply.TotalDuration / 1_000_000);
            return new(message.Content.Trim(), true);
        }
        catch (OperationCanceledException) when (!stopping.IsCancellationRequested)
        {
            logger.LogWarning("Ollama request timed out.");
            return new(ChatReplies.Timeout);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException)
        {
            logger.LogWarning("Ollama request failed ({ErrorType}).", ex.GetType().Name);
            return new(ex is JsonException ? ChatReplies.Invalid : ChatReplies.Unavailable);
        }
    }

    public void Dispose() => http.Dispose();
}
