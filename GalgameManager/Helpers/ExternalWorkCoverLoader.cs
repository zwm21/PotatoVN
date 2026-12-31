using System.Collections.Concurrent;
using GalgameManager.Helpers.Converter;
using GalgameManager.Helpers.Phrase;

namespace GalgameManager.Helpers;

internal static class ExternalWorkCoverLoader
{
    private static readonly ConcurrentDictionary<int, string> SubjectCoverCache = new();
    private static readonly ConcurrentDictionary<int, byte> ActiveCoverDownloads = new();
    private static readonly SemaphoreSlim CoverFetchLimiter = new(4, 4);

    public static void ClearMemoryCache() => SubjectCoverCache.Clear();

    public static void ApplyCachedPath(StaffExternalGameWork work, string cacheFolder)
    {
        if (!work.IsInLibrary &&
            string.IsNullOrWhiteSpace(work.ResolvedImageUrl) &&
            ExternalWebsiteHelper.TryParseBangumiId(work.BangumiId) is { } subjectId &&
            ExternalCoverCache.TryGetCachedPath(cacheFolder, subjectId) is { } cachedPath)
        {
            work.ResolvedImageUrl = cachedPath;
        }
    }

    public static async Task ResolveVisibleCoversAsync(
        IEnumerable<StaffExternalGameWork> visibleWorks,
        BgmPhraser bgmPhraser,
        Func<bool> isStillCurrent)
    {
        string cacheFolder = ExternalCoverCache.GetDefaultCacheFolder();
        List<(StaffExternalGameWork Work, int SubjectId)> pending = [];
        foreach (StaffExternalGameWork work in visibleWorks)
        {
            if (work.IsInLibrary) continue;
            if (ExternalWebsiteHelper.TryParseBangumiId(work.BangumiId) is not { } subjectId) continue;
            if (!string.IsNullOrWhiteSpace(work.ResolvedImageUrl) && File.Exists(work.ResolvedImageUrl)) continue;
            if (ExternalCoverCache.TryGetCachedPath(cacheFolder, subjectId) is { } cachedPath)
                work.ResolvedImageUrl = cachedPath;
            else
                pending.Add((work, subjectId));
        }

        if (pending.Count == 0) return;

        await Task.WhenAll(pending.Select(item =>
            DownloadAndApplyCoverAsync(bgmPhraser, item.Work, item.SubjectId, cacheFolder,
                forceRefresh: false, isStillCurrent)));
    }

    public static async Task<bool> DownloadAndApplyCoverAsync(
        BgmPhraser bgmPhraser,
        StaffExternalGameWork work,
        int subjectId,
        string cacheFolder,
        bool forceRefresh,
        Func<bool> isStillCurrent)
    {
        bool acquiredInFlight = false;
        if (!forceRefresh)
        {
            if (!ActiveCoverDownloads.TryAdd(subjectId, 0)) return false;
            acquiredInFlight = true;
        }

        await CoverFetchLimiter.WaitAsync();
        try
        {
            if (!isStillCurrent()) return false;
            if (!forceRefresh && ExternalCoverCache.TryGetCachedPath(cacheFolder, subjectId) is { } existingPath)
            {
                UiThreadInvokeHelper.Invoke(() =>
                {
                    if (isStillCurrent())
                        work.ResolvedImageUrl = existingPath;
                });
                return true;
            }

            List<string> candidates = [];
            void AddCandidates(string? url)
            {
                foreach (string candidate in ExternalCoverCache.BuildCoverUrlCandidates(url))
                {
                    if (!candidates.Contains(candidate, StringComparer.OrdinalIgnoreCase))
                        candidates.Add(candidate);
                }
            }

            if (!forceRefresh && !string.IsNullOrWhiteSpace(work.ImageUrl))
            {
                AddCandidates(work.ImageUrl);
            }
            else if (!forceRefresh && SubjectCoverCache.TryGetValue(subjectId, out string? cachedUrl))
            {
                AddCandidates(cachedUrl);
            }
            else
            {
                string? remoteUrl = await bgmPhraser.GetSubjectCoverUrlAsync(subjectId);
                if (!string.IsNullOrWhiteSpace(remoteUrl))
                {
                    SubjectCoverCache[subjectId] = remoteUrl;
                    AddCandidates(remoteUrl);
                }
                AddCandidates(work.ImageUrl);
            }

            if (candidates.Count == 0) return false;

            string? localPath = await ExternalCoverCache.DownloadAndCacheAsync(
                subjectId,
                candidates,
                bgmPhraser.HttpClient,
                cacheFolder,
                forceOverwrite: forceRefresh);
            if (string.IsNullOrWhiteSpace(localPath)) return false;

            ImagePathBitmapCache.Instance.InvalidatePath(localPath);
            UiThreadInvokeHelper.Invoke(() =>
            {
                if (isStillCurrent())
                    work.ResolvedImageUrl = localPath;
            });
            return true;
        }
        finally
        {
            CoverFetchLimiter.Release();
            if (acquiredInFlight)
                ActiveCoverDownloads.TryRemove(subjectId, out _);
        }
    }
}
