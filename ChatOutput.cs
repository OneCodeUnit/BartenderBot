using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace BartenderBot;

internal static partial class ChatOutput
{
    [GeneratedRegex(@"(?:^|(?<=[\s<(]))https://steamcommunity\.com/sharedfiles/filedetails/\?id=([1-9][0-9]{0,19})(?=$|[\s>)]|[.,!?](?:\s|$))")]
    private static partial Regex WorkshopUrl();

    [GeneratedRegex(@"<[@#][!&]?\d+>|@(?:everyone|here)\b|\p{Cf}", RegexOptions.IgnoreCase)]
    private static partial Regex Mention();

    private static string CompleteSentences(string text, int limit)
    {
        // Смотрим и за предел лимита, чтобы не принять точку в «1.5» за конец фразы.
        for (int end = limit; end > 0; end--)
        {
            if (!char.IsWhiteSpace(text[end])) continue;
            int i = end - 1;
            while (i >= 0 && text[i] is '»' or '”' or '"' or ')' or ']') i--;
            if (i >= 0 && text[i] is '.' or '!' or '?' or '…') return text[..end];
        }
        return "";
    }

    internal static ChatResult Validate(ChatResult result, IReadOnlyList<WorkshopItem> works, int limit)
    {
        if (!result.Generated) return new(ChatText.Take(result.Text, limit));
        var text = Mention().Replace(result.Text.Normalize(NormalizationForm.FormKC), "").Trim();
        if (text.Length > limit) text = CompleteSentences(text, limit);

        // Исключаем из проверки только целые канонические URL фактически полученных работ.
        var remainder = WorkshopUrl().Replace(text, match =>
            ulong.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            && works.Any(w => w.Id == id) ? " " : match.Value).Replace("]( )", " ");
        if (string.IsNullOrWhiteSpace(text) || ChatText.Link().IsMatch(remainder.Replace("\\", ""))
            || remainder.Contains("](", StringComparison.Ordinal) || remainder.Contains("://", StringComparison.Ordinal))
            return new(ChatText.Take(ChatReplies.Invalid, limit));
        return new(text, true);
    }
}
