using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace BartenderBot;

public sealed partial class WorkshopPreviews(HttpClient http, ILogger<WorkshopPreviews>? logger = null) : IDisposable
{
    private const int MaxAttachments = 10;
    private const int MaxBytes = 10 * 1024 * 1024;
    private const string DetailsUrl = "https://api.steampowered.com/ISteamRemoteStorage/GetPublishedFileDetails/v1/";

    [GeneratedRegex("""(?:^|[\s<(\["'«])https://steamcommunity\.com/sharedfiles/filedetails/\?id=([0-9]{1,20})(?=$|[&#\s>)\]"'»,!?]|\.(?=\s|$))""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WorkshopLink();

    public static IEnumerable<ulong> FindIds(string? content)
    {
        foreach (Match match in WorkshopLink().Matches(content ?? ""))
            if (ulong.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                && id > 0)
                yield return id;
    }

    public async Task SendAsync(string? content, Func<IReadOnlyList<(string Name, Stream Stream)>, string?, Task> send,
        CancellationToken cancellation)
    {
        var ids = FindIds(content).Take(MaxAttachments + 1).ToArray();
        if (ids.Length == 0) return;

        var attachments = new List<(string Name, Stream Stream)>();
        var files = new List<FileStream>();
        try
        {
            foreach (var id in ids.Take(MaxAttachments))
            {
                cancellation.ThrowIfCancellationRequested();
                try
                {
                    var attachment = await DownloadAsync(id, files, cancellation);
                    if (attachment.HasValue) attachments.Add(attachment.Value);
                }
                catch (Exception ex) when (!cancellation.IsCancellationRequested)
                {
                    logger?.LogWarning("Could not download Workshop preview {WorkshopId} ({ErrorType}).", id, ex.GetType().Name);
                }
            }
            string? notice = null;
            if (ids.Length > MaxAttachments)
                notice = attachments.Count == MaxAttachments
                    ? "Показаны только первые 10 превью."
                    : $"Обработаны только первые 10 ссылок. Доступно превью: {attachments.Count}.";

            cancellation.ThrowIfCancellationRequested();
            if (attachments.Count > 0 || notice is not null)
                await send(attachments, notice);
        }
        finally
        {
            foreach (var file in files)
                await file.DisposeAsync();
        }
    }

    private async Task<(string Name, Stream Stream)?> DownloadAsync(ulong id, List<FileStream> files, CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["itemcount"] = "1",
            ["publishedfileids[0]"] = id.ToString(CultureInfo.InvariantCulture)
        });
        using var details = await http.PostAsync(DetailsUrl, form, token);
        details.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await details.Content.ReadAsByteArrayAsync(token));
        var items = json.RootElement.GetProperty("response").GetProperty("publishedfiledetails");
        if (items.GetArrayLength() == 0 || items[0].GetProperty("result").GetInt32() != 1
            || !items[0].TryGetProperty("preview_url", out var preview)
            || !Uri.TryCreate(preview.GetString(), UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || uri.UserInfo.Length != 0
            || uri.IdnHost is not ("images.steamusercontent.com" or "steamuserimages-a.akamaihd.net"
                or "cdn.steamusercontent.com" or "shared.fastly.steamstatic.com"))
            return null;

        using var image = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token);
        image.EnsureSuccessStatusCode();
        if (image.Content.Headers.ContentLength > MaxBytes)
            return null;
        using var source = await image.Content.ReadAsStreamAsync(token);
        var buffer = new byte[81920];
        var headerLength = await source.ReadAtLeastAsync(buffer.AsMemory(0, 12), 12, false, token);
        var extension = ImageExtension(buffer.AsSpan(0, headerLength));
        if (extension is null)
            return null;

        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
            8192, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
        files.Add(file);
        await file.WriteAsync(buffer.AsMemory(0, headerLength), token);
        int count;
        while ((count = await source.ReadAsync(buffer, token)) > 0)
        {
            if (file.Position + count > MaxBytes)
                return null;
            await file.WriteAsync(buffer.AsMemory(0, count), token);
        }
        file.Position = 0;
        return ($"workshop-{files.Count}-{id}.{extension}", file);
    }

    private static string? ImageExtension(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xff, 0xd8, 0xff])) return "jpg";
        if (bytes.StartsWith((ReadOnlySpan<byte>)[137, 80, 78, 71, 13, 10, 26, 10])) return "png";
        if (bytes.StartsWith("GIF87a"u8) || bytes.StartsWith("GIF89a"u8)) return "gif";
        if (bytes.StartsWith("RIFF"u8) && bytes.Length >= 12 && bytes[8..].StartsWith("WEBP"u8)) return "webp";
        return null;
    }

    public void Dispose() => http.Dispose();
}
