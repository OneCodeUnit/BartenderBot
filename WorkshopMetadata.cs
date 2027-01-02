using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BartenderBot;

internal sealed record WorkshopItem(ulong Id, string Title, string Description, Uri? Preview);

// Один объект на сообщение. Превью и чат ждут один запрос независимо друг от друга.
internal sealed class WorkshopBatch(ulong[] ids, Func<Task<Dictionary<ulong, WorkshopItem>>> fetch)
{
    private readonly Lazy<Task<Dictionary<ulong, WorkshopItem>>> details = new(fetch);
    internal ulong[] Ids { get; } = ids;
    internal Task<Dictionary<ulong, WorkshopItem>> ReadAsync(CancellationToken token) =>
        details.Value.WaitAsync(token);
}

internal sealed partial class WorkshopMetadata(HttpClient http)
{
    private const string DetailsUrl = "https://api.steampowered.com/ISteamRemoteStorage/GetPublishedFileDetails/v1/";

    [GeneratedRegex(@"\[/?[a-zA-Z*][^\]]{0,300}\]|<[^>]{1,300}>|(?:https?://|www\.)\S*|\s+", RegexOptions.IgnoreCase, 200)]
    private static partial Regex Formatting();

    private static string Text(JsonElement item, string field, int limit)
    {
        if (!item.TryGetProperty(field, out var value) || value.ValueKind != JsonValueKind.String) return "";
        var text = value.GetString()!;
        text = Formatting().Replace(text[..Math.Min(text.Length, 12000)], " ").Trim();
        if (text.Length <= limit) return text;
        return text[..(char.IsHighSurrogate(text[limit - 1]) ? limit - 1 : limit)];
    }

    internal async Task<Dictionary<ulong, WorkshopItem>> FetchAsync(ulong[] ids, CancellationToken stopping)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        var unique = ids.Take(10).Distinct().ToArray();
        var fields = new Dictionary<string, string> { ["itemcount"] = unique.Length.ToString(CultureInfo.InvariantCulture) };
        for (int i = 0; i < unique.Length; i++)
            fields[$"publishedfileids[{i}]"] = unique[i].ToString(CultureInfo.InvariantCulture);
        using var form = new FormUrlEncodedContent(fields);
        using var details = await http.PostAsync(DetailsUrl, form, token);
        details.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await details.Content.ReadAsByteArrayAsync(token));
        var result = new Dictionary<ulong, WorkshopItem>();
        foreach (var item in json.RootElement.GetProperty("response").GetProperty("publishedfiledetails").EnumerateArray())
        {
            if (!item.TryGetProperty("result", out var status) || !status.TryGetInt32(out var code) || code != 1
                || !item.TryGetProperty("publishedfileid", out var key) || !ulong.TryParse(key.GetString(), out var id)
                || !unique.Contains(id)) continue;

            Uri? preview = null;
            if (item.TryGetProperty("preview_url", out var image) && image.ValueKind == JsonValueKind.String
                && Uri.TryCreate(image.GetString(), UriKind.Absolute, out var uri)
                && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0
                && uri.IdnHost is ("images.steamusercontent.com" or "steamuserimages-a.akamaihd.net"
                    or "cdn.steamusercontent.com" or "shared.fastly.steamstatic.com"))
                preview = uri;

            result[id] = new(id, Text(item, "title", 160), Text(item, "description", 3000), preview);
        }
        return result;
    }
}
