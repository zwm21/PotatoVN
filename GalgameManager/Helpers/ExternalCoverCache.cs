using System.Net;

namespace GalgameManager.Helpers;

public static class ExternalCoverCache
{
    private static readonly string[] SupportedExtensions = [".jpg", ".png", ".gif", ".webp", ".bmp"];

    public static string GetDefaultCacheFolder() =>
        Path.Combine(AppStoragePaths.LocalDataPath, "Cache", "BgmSubjectCovers");

    public static ExternalCacheStats GetCacheStats(string cacheFolder) =>
        ExternalCacheManager.GetCacheStats(cacheFolder, IsCacheFileName);

    public static ExternalCacheStats ClearCache(string cacheFolder) =>
        ExternalCacheManager.ClearCache(cacheFolder, IsCacheFileName);

    private static bool IsCacheFileName(string fileName)
    {
        if (!fileName.StartsWith("bgm_", StringComparison.OrdinalIgnoreCase)) return false;
        if (fileName.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) return true;
        return SupportedExtensions.Any(ext => fileName.EndsWith(ext, StringComparison.OrdinalIgnoreCase));
    }

    public static string? TryGetCachedPath(string cacheFolder, int subjectId)
    {
        if (subjectId <= 0 || string.IsNullOrWhiteSpace(cacheFolder)) return null;
        foreach (string ext in SupportedExtensions)
        {
            string candidate = Path.Combine(cacheFolder, $"bgm_{subjectId}{ext}");
            try
            {
                FileInfo info = new(candidate);
                if (info.Exists && info.Length > 0)
                    return info.FullName;
            }
            catch
            {
                // Ignore unreadable path entries and keep probing.
            }
        }
        return null;
    }

    public static IReadOnlyList<string> BuildCoverUrlCandidates(string? primaryUrl)
    {
        if (string.IsNullOrWhiteSpace(primaryUrl)) return [];
        string trimmed = primaryUrl.Trim();
        List<string> candidates = [trimmed];

        // Bangumi /r/<size>/pic/cover/... resize endpoints occasionally drop TLS handshakes
        // on flaky proxies while the raw /pic/cover/... file remains reachable.
        if (TryStripBangumiResizeSegment(trimmed) is { } original &&
            !string.Equals(original, trimmed, StringComparison.OrdinalIgnoreCase))
        {
            candidates.Add(original);
        }

        return candidates;
    }

    private static string? TryStripBangumiResizeSegment(string url)
    {
        const string marker = "/r/";
        const string coverSegment = "/pic/cover/";
        int rIndex = url.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (rIndex < 0) return null;
        int coverIndex = url.IndexOf(coverSegment, rIndex + marker.Length, StringComparison.OrdinalIgnoreCase);
        if (coverIndex <= rIndex + marker.Length) return null;
        string sizePart = url[(rIndex + marker.Length)..coverIndex];
        if (sizePart.Length == 0 || !sizePart.All(char.IsAsciiDigit)) return null;
        return string.Concat(url.AsSpan(0, rIndex), url.AsSpan(coverIndex));
    }

    public static string? DetectImageExtension(ReadOnlySpan<byte> bytes) => bytes switch
    {
        [0xFF, 0xD8, ..] => ".jpg",
        [0x89, 0x50, 0x4E, 0x47, ..] => ".png",
        [0x47, 0x49, 0x46, 0x38, ..] => ".gif",
        [0x52, 0x49, 0x46, 0x46, _, _, _, _, 0x57, 0x45, 0x42, 0x50, ..] => ".webp",
        [0x42, 0x4D, ..] => ".bmp",
        _ => null,
    };

    public static async Task<string?> DownloadAndCacheAsync(
        int subjectId,
        IReadOnlyList<string> candidateUrls,
        HttpClient httpClient,
        string cacheFolder,
        bool forceOverwrite = false,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        if (subjectId <= 0 || candidateUrls.Count == 0) return null;
        if (!forceOverwrite && TryGetCachedPath(cacheFolder, subjectId) is { } existing)
            return existing;

        Directory.CreateDirectory(cacheFolder);
        TimeSpan perAttemptTimeout = timeout ?? TimeSpan.FromSeconds(12);

        foreach (string rawUrl in candidateUrls)
        {
            if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out Uri? uri) ||
                uri.Scheme is not ("http" or "https"))
                continue;

            for (int attempt = 0; attempt < 2; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string? tempPath = null;
                try
                {
                    using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    cts.CancelAfter(perAttemptTimeout);
                    using HttpResponseMessage response = await httpClient.GetAsync(uri, cts.Token);
                    if (response.StatusCode == HttpStatusCode.NotFound) break;
                    response.EnsureSuccessStatusCode();

                    byte[] bytes = await response.Content.ReadAsByteArrayAsync(cts.Token);
                    string? ext = DetectImageExtension(bytes);
                    if (ext is null) break;

                    tempPath = Path.Combine(cacheFolder, $"bgm_{subjectId}.{Guid.NewGuid():N}.tmp");
                    await File.WriteAllBytesAsync(tempPath, bytes, cts.Token);

                    string finalPath = Path.Combine(cacheFolder, $"bgm_{subjectId}{ext}");
                    // Atomic replace keeps an existing valid cached cover intact if a reload fails mid-flight.
                    File.Move(tempPath, finalPath, overwrite: true);
                    tempPath = null;
                    CleanupOtherExtensions(cacheFolder, subjectId, ext);
                    return finalPath;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException or TimeoutException)
                {
                    if (e is HttpRequestException { StatusCode: HttpStatusCode.NotFound })
                        break;
                    if (attempt == 0)
                        await Task.Delay(350, cancellationToken);
                }
                finally
                {
                    if (tempPath is not null)
                    {
                        try
                        {
                            if (File.Exists(tempPath)) File.Delete(tempPath);
                        }
                        catch
                        {
                            // Best-effort temp cleanup.
                        }
                    }
                }
            }
        }

        return null;
    }

    private static void CleanupOtherExtensions(string cacheFolder, int subjectId, string keepExtension)
    {
        foreach (string ext in SupportedExtensions)
        {
            if (string.Equals(ext, keepExtension, StringComparison.OrdinalIgnoreCase)) continue;
            string stalePath = Path.Combine(cacheFolder, $"bgm_{subjectId}{ext}");
            try
            {
                if (File.Exists(stalePath)) File.Delete(stalePath);
            }
            catch
            {
                // Best-effort cleanup.
            }
        }
    }
}
