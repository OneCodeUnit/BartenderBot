using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace BartenderBot;

/// <summary>Получает метаданные Workshop и скачивает проверенные изображения во временные файлы для одного ответа.</summary>
/// <remarks>Владеет переданным HttpClient и освобождает его при Dispose.</remarks>
public sealed partial class WorkshopPreviews(HttpClient http, ILogger<WorkshopPreviews>? logger = null) : IDisposable
{
    private const int MaxAttachments = 10;
    private const int MaxBytes = 10 * 1024 * 1024;
    private const string DetailsUrl = "https://api.steampowered.com/ISteamRemoteStorage/GetPublishedFileDetails/v1/";

    [GeneratedRegex("""(?:^|[\s<(\["'«])https://steamcommunity\.com/sharedfiles/filedetails/\?id=([0-9]{1,20})(?=$|[&#\s>)\]"'»,!?]|\.(?=\s|$))""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WorkshopLink();

    /// <summary>Извлекает положительные ID из HTTPS-ссылок Workshop, сохраняя порядок и повторы.</summary>
    public static IEnumerable<ulong> FindIds(string? content)
    {
        foreach (Match match in WorkshopLink().Matches(content ?? ""))
            if (ulong.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                && id > 0)
                yield return id;
    }

    /// <summary>Готовит до десяти вложений общим размером до 24 МиБ и вызывает отправку, если есть вложения или уведомление.</summary>
    /// <remarks>Callback должен завершить чтение потоков до возврата: после него временные файлы удаляются.
    /// Минутный тайм-аут ограничивает подготовку; callback отправки не получает токен отмены.</remarks>
    public async Task SendAsync(string? content, Func<IReadOnlyList<(string Name, Stream Stream)>, string?, Task> send,
        CancellationToken cancellation)
    {
        // Одна лишняя ссылка нужна только для уведомления о превышении лимита.
        var ids = FindIds(content).Take(MaxAttachments + 1).ToArray();
        if (ids.Length == 0) return;
        logger?.LogDebug("Preparing Workshop previews for {LinkCount} selected links; link limit exceeded {LimitExceeded}.",
            Math.Min(ids.Length, MaxAttachments), ids.Length > MaxAttachments);

        var attachments = new List<(string Name, Stream Stream)>();
        long remaining = 24L * 1024 * 1024;
        int skipped = 0;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromMinutes(1));
        cancellation = deadline.Token;
        var files = new List<FileStream>();
        try
        {
            var selected = ids.Take(MaxAttachments).ToArray();
            var previews = await FetchDetailsAsync(selected, cancellation);
            foreach (var id in selected)
            {
                cancellation.ThrowIfCancellationRequested();
                try
                {
                    if (!previews.TryGetValue(id, out var uri))
                    {
                        logger?.LogDebug("Workshop preview {WorkshopId} unavailable or its URL is not allowed.", id);
                        continue;
                    }
                    var attachment = await DownloadAsync(id, uri, files, cancellation);
                    if (attachment is { } item)
                    {
                        if (item.Stream.Length <= remaining)
                        {
                            remaining -= item.Stream.Length;
                            attachments.Add(item);
                        }
                        else
                        {
                            await item.Stream.DisposeAsync();
                            skipped++;
                            logger?.LogDebug("Workshop preview {WorkshopId} skipped: combined attachment budget exceeded.", id);
                        }
                    }
                }
                catch (Exception ex) when (!cancellation.IsCancellationRequested)
                {
                    logger?.LogWarning("Could not download Workshop preview {WorkshopId} ({ErrorType}, HTTP {Status}).", id, ex.GetType().Name, (ex as HttpRequestException)?.StatusCode);
                }
            }
            string? notice = null;
            if (ids.Length > MaxAttachments)
                notice = attachments.Count == MaxAttachments
                    ? "Показаны только первые 10 превью."
                    : $"Обработаны только первые 10 ссылок. Доступно превью: {attachments.Count}.";

            cancellation.ThrowIfCancellationRequested();
            if (skipped > 0) notice = $"{notice} Пропущено из-за размера ответа: {skipped}.".Trim();
            if (attachments.Count > 0 || notice is not null)
                await send(attachments, notice);
            logger?.LogInformation("Workshop processing completed: {AttachmentCount} attachments, {TotalBytes} bytes, {BudgetSkippedCount} skipped by combined size, link limit exceeded {LimitExceeded}.",
                attachments.Count, 24L * 1024 * 1024 - remaining, skipped, ids.Length > MaxAttachments);
        }
        finally
        {
            foreach (var file in files)
                await file.DisposeAsync();
        }
    }

    private async Task<Dictionary<ulong, Uri>> FetchDetailsAsync(ulong[] ids, CancellationToken token)
    {
        // Метаданные повторяющихся ссылок запрашиваем один раз; порядок вложений задаёт исходный список.
        var unique = ids.Distinct().ToArray();
        logger?.LogDebug("Requesting Steam metadata for {WorkshopCount} unique items.", unique.Length);
        var fields = new Dictionary<string, string> { ["itemcount"] = unique.Length.ToString(CultureInfo.InvariantCulture) };
        for (int i = 0; i < unique.Length; i++)
            fields[$"publishedfileids[{i}]"] = unique[i].ToString(CultureInfo.InvariantCulture);
        using var form = new FormUrlEncodedContent(fields);
        using var details = await http.PostAsync(DetailsUrl, form, token);
        details.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await details.Content.ReadAsByteArrayAsync(token));
        var items = json.RootElement.GetProperty("response").GetProperty("publishedfiledetails");
        var result = new Dictionary<ulong, Uri>();
        foreach (var item in items.EnumerateArray())
        {
            // URL из внешнего API допускается только с HTTPS, стандартным портом и известным хостом CDN.
            if (item.TryGetProperty("result", out var status) && status.TryGetInt32(out var code) && code == 1
                && item.TryGetProperty("publishedfileid", out var key) && ulong.TryParse(key.GetString(), out var id)
                && item.TryGetProperty("preview_url", out var preview)
                && Uri.TryCreate(preview.GetString(), UriKind.Absolute, out var uri)
                && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0
                && uri.IdnHost is ("images.steamusercontent.com" or "steamuserimages-a.akamaihd.net"
                    or "cdn.steamusercontent.com" or "shared.fastly.steamstatic.com"))
                result[id] = uri;
        }
        return result;
    }

    private async Task<(string Name, Stream Stream)?> DownloadAsync(ulong id, Uri uri, List<FileStream> files, CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        using var image = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token);
        image.EnsureSuccessStatusCode();
        if (image.Content.Headers.ContentLength > MaxBytes)
        {
            logger?.LogDebug("Workshop preview {WorkshopId} skipped: declared size exceeds {MaxBytes} bytes.", id, MaxBytes);
            return null;
        }
        using var source = await image.Content.ReadAsStreamAsync(token);
        var buffer = new byte[81920];
        var headerLength = await source.ReadAtLeastAsync(buffer.AsMemory(0, 12), 12, false, token);
        // Определяем формат по сигнатуре файла, а не по имени URL или Content-Type сервера.
        var extension = ImageExtension(buffer.AsSpan(0, headerLength));
        if (extension is null)
        {
            logger?.LogDebug("Workshop preview {WorkshopId} skipped: unsupported image signature.", id);
            return null;
        }

        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
            8192, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
        try
        {
            await file.WriteAsync(buffer.AsMemory(0, headerLength), token);
            int count;
            while ((count = await source.ReadAsync(buffer, token)) > 0)
            {
                // Проверяем фактический размер даже при отсутствующем или неверном Content-Length.
                if (file.Position + count > MaxBytes)
                {
                    logger?.LogDebug("Workshop preview {WorkshopId} skipped: downloaded size exceeds {MaxBytes} bytes.", id, MaxBytes);
                    return null;
                }
                await file.WriteAsync(buffer.AsMemory(0, count), token);
            }
            file.Position = 0;
            files.Add(file);
            return ($"workshop-{files.Count}-{id}.{extension}", file);
        }
        finally
        {
            if (!files.Contains(file)) await file.DisposeAsync();
        }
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
