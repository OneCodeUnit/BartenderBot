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

    internal static ChatResult Validate(ChatResult result, IReadOnlyList<WorkshopItem> works, int limit)
    {
        if (!result.Generated) return new(ChatText.Take(result.Text, limit));
        var text = Mention().Replace(result.Text.Normalize(NormalizationForm.FormKC), "").Trim();
        if (text.Length > limit)
        {
            int end = text.LastIndexOfAny(['.', '!', '?', '…'], limit - 1);
            text = end < 0 ? "" : text[..(end + 1)];
        }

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
