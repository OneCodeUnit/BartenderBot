using System.Text;
using System.Text.RegularExpressions;

namespace BartenderBot;

internal static partial class ChatText
{
    // Пользовательские адреса заменяются данными из проверенных ID Workshop.
    [GeneratedRegex(@"(?:[a-z][a-z0-9+.-]*://|www\.|discord:|mailto:|(?:[\p{L}\p{N}_-]+\.)+[\p{L}]{2,}|(?:\d{1,3}\.){3}\d{1,3})[^\s<>]*", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking, 200)]
    internal static partial Regex Link();

    [GeneratedRegex(@"<[@#][!&]?\d+>|\b\d{17,20}\b|\p{Cf}", RegexOptions.None, 200)]
    private static partial Regex Identifiers();

    internal static string Clean(string text)
    {
        var normalized = Identifiers().Replace(text.Normalize(NormalizationForm.FormKC), "");
        return Link().Replace(normalized, " ").Replace("< >", "").Trim();
    }

    internal static string Take(string text, int limit)
    {
        if (text.Length <= limit) return text;
        if (limit < 1) return "";
        return text[..(char.IsHighSurrogate(text[limit - 1]) ? limit - 1 : limit)];
    }
}
