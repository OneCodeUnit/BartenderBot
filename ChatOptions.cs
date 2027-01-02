using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace BartenderBot;

// Обычный класс, чтобы ToString не раскрыл системный промпт в журнале.
internal sealed class ChatOptions
{
    public required Uri Endpoint { get; init; }
    public required string Model { get; init; }
    public required string Prompt { get; init; }
    public required int HistoryLimit { get; init; }
    public required TimeSpan HistoryTtl { get; init; }
    public required int MaxInput { get; init; }
    public required int MaxOutput { get; init; }
    public required TimeSpan Cooldown { get; init; }
    public required TimeSpan RequestTimeout { get; init; }

    public static ChatOptions? Load(Func<string, string?> read)
    {
        if (!bool.TryParse(read("LLM_ENABLED") ?? "false", out var enabled))
            throw new ConfigurationException("LLM_ENABLED должен быть true или false.");
        if (!enabled) return null;

        int Limit(string key, int fallback, int max)
        {
            var value = read(key);
            if (value is null) return fallback;
            return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n > 0 && n <= max
                ? n : throw new ConfigurationException($"{key} должен быть целым числом от 1 до {max}.");
        }

        if (!Uri.TryCreate(read("OLLAMA_BASE_URL") ?? "http://ollama:11434", UriKind.Absolute, out var url)
            || url.Scheme is not ("http" or "https") || url.UserInfo.Length > 0 || url.PathAndQuery != "/" || url.Fragment.Length > 0)
            throw new ConfigurationException("Проверьте OLLAMA_BASE_URL. Укажите адрес без пути и параметров.");
        var model = read("OLLAMA_MODEL") ?? "qwen3.5:9b-q4_K_M";
        if (!Regex.IsMatch(model, @"\A[a-zA-Z0-9][a-zA-Z0-9_.:/-]{0,199}\z"))
            throw new ConfigurationException("Проверьте имя модели OLLAMA_MODEL.");

        var path = read("LLM_SYSTEM_PROMPT_PATH") ?? "prompts/storyteller.txt";
        string prompt;
        try
        {
            prompt = new UTF8Encoding(false, true).GetString(File.ReadAllBytes(path)).TrimStart('\uFEFF').Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new ConfigurationException("Проверьте доступность и кодировку UTF-8 файла LLM_SYSTEM_PROMPT_PATH.");
        }
        if (prompt.Length == 0) throw new ConfigurationException("Пустой файл LLM_SYSTEM_PROMPT_PATH.");

        return new ChatOptions
        {
            Endpoint = new Uri(url, "/api/chat"),
            Model = model,
            Prompt = prompt,
            HistoryLimit = Limit("LLM_HISTORY_LIMIT", 20, 20),
            HistoryTtl = TimeSpan.FromMinutes(Limit("LLM_HISTORY_TTL_MINUTES", 10, 1440)),
            MaxInput = Limit("LLM_MAX_INPUT_LENGTH", 1000, 1000),
            MaxOutput = Limit("LLM_MAX_OUTPUT_LENGTH", 1000, 1000),
            Cooldown = TimeSpan.FromSeconds(Limit("LLM_USER_COOLDOWN_SECONDS", 10, 3600)),
            RequestTimeout = TimeSpan.FromSeconds(Limit("LLM_REQUEST_TIMEOUT_SECONDS", 90, 600))
        };
    }
}
