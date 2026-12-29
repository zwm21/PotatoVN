using System.Collections.Concurrent;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Models;
using GalgameManager.Services;
using Microsoft.UI.Xaml.Controls;

namespace GalgameManager.Helpers;

public sealed record ExternalGameWorkRef(
    string Name,
    string? NameCn,
    string? BangumiId,
    string? VndbId);

public sealed record AddVirtualGameResult(
    Galgame? Game,
    bool Created,
    bool AlreadyInLibrary,
    bool MetadataFailed);

public static class ExternalVirtualGameHelper
{
    private static readonly ConcurrentDictionary<string, byte> ActiveAdditions = new(StringComparer.Ordinal);

    public static bool CanAddAsVirtualGame(string? bangumiId, string? vndbId) =>
        ExternalWebsiteHelper.TryParseBangumiId(bangumiId) is not null ||
        ExternalWebsiteHelper.NormalizeVndbId(vndbId) is not null;

    public static string? BuildDedupKey(string? bangumiId, string? vndbId)
    {
        if (ExternalWebsiteHelper.TryParseBangumiId(bangumiId) is { } bgmId)
            return $"bgm:{bgmId}";
        if (ExternalWebsiteHelper.NormalizeVndbId(vndbId) is { } vndb)
            return $"vndb:{vndb}";
        return null;
    }

    public static Galgame CreateVirtualGameFromExternal(
        ExternalGameWorkRef work,
        PlayType playType = PlayType.WantToPlay)
    {
        int? bgmId = ExternalWebsiteHelper.TryParseBangumiId(work.BangumiId);
        string? normalizedVndb = ExternalWebsiteHelper.NormalizeVndbId(work.VndbId);
        string? vndbDigits = normalizedVndb is { Length: > 1 } && normalizedVndb[0] == 'v'
            ? normalizedVndb[1..]
            : null;

        string?[] ids = new string?[Galgame.PhraserNumber];
        if (bgmId is not null)
            ids = ExternalWebsiteHelper.SetId(ids, RssType.Bangumi, bgmId.Value.ToString());
        if (vndbDigits is not null)
            ids = ExternalWebsiteHelper.SetId(ids, RssType.Vndb, vndbDigits);

        string displayName = !string.IsNullOrWhiteSpace(work.NameCn)
            ? work.NameCn.Trim()
            : work.Name.Trim();
        RssType primaryRss = bgmId is not null ? RssType.Bangumi : RssType.Vndb;

        return new Galgame(displayName)
        {
            OriginalName = work.Name.Trim(),
            ChineseName = !string.IsNullOrWhiteSpace(work.NameCn) ? work.NameCn.Trim() : string.Empty,
            Ids = ids,
            Id = bgmId?.ToString() ?? vndbDigits,
            RssType = primaryRss,
            PlayType = playType,
            AddTime = DateTime.Now,
        };
    }

    public static async Task<AddVirtualGameResult> AddOrFindVirtualGameAsync(
        IGalgameCollectionService galgameService,
        IInfoService? infoService,
        ExternalGameWorkRef work,
        PlayType playType = PlayType.WantToPlay,
        Action<Galgame>? onGameAvailable = null,
        Action<Galgame>? onMetadataUpdated = null)
    {
        string? dedupKey = BuildDedupKey(work.BangumiId, work.VndbId);
        if (dedupKey is null)
            return new AddVirtualGameResult(null, Created: false, AlreadyInLibrary: false, MetadataFailed: false);

        Galgame? existing = MetadataLinkHelper.FindLocalGame(galgameService.Galgames, work.BangumiId, work.VndbId);
        if (existing is not null)
        {
            UiThreadInvokeHelper.Invoke(() => onGameAvailable?.Invoke(existing));
            infoService?.Info(InfoBarSeverity.Informational,
                msg: string.Format("ExternalWork_AlreadyInLibrary".GetLocalized(), existing.Name.Value ?? work.Name));
            return new AddVirtualGameResult(existing, Created: false, AlreadyInLibrary: true, MetadataFailed: false);
        }

        if (!ActiveAdditions.TryAdd(dedupKey, 0))
            return new AddVirtualGameResult(null, Created: false, AlreadyInLibrary: false, MetadataFailed: false);

        try
        {
            // Re-check after acquiring in-flight lock to prevent concurrent double-add.
            existing = MetadataLinkHelper.FindLocalGame(galgameService.Galgames, work.BangumiId, work.VndbId);
            if (existing is not null)
            {
                UiThreadInvokeHelper.Invoke(() => onGameAvailable?.Invoke(existing));
                return new AddVirtualGameResult(existing, Created: false, AlreadyInLibrary: true, MetadataFailed: false);
            }

            Galgame game = CreateVirtualGameFromExternal(work, playType);
            await galgameService.AddVirtualGalgameAsync(game);
            if (galgameService is GalgameCollectionService concreteService)
                await concreteService.FinalizeUserAddedVirtualGameAsync(game);
            UiThreadInvokeHelper.Invoke(() => onGameAvailable?.Invoke(game));

            bool parsed;
            try
            {
                parsed = await galgameService.TryParseGalInfoAsync(game, game.RssType, GameParseType.All);
            }
            catch
            {
                parsed = false;
            }

            if (parsed)
            {
                UiThreadInvokeHelper.Invoke(() => onMetadataUpdated?.Invoke(game));
                infoService?.Info(InfoBarSeverity.Success,
                    msg: string.Format("ExternalWork_AddedVirtualGame".GetLocalized(), game.Name.Value ?? work.Name));
                return new AddVirtualGameResult(game, Created: true, AlreadyInLibrary: false, MetadataFailed: false);
            }

            infoService?.Info(InfoBarSeverity.Warning,
                msg: string.Format("ExternalWork_AddedVirtualGameParseFailed".GetLocalized(), game.Name.Value ?? work.Name));
            return new AddVirtualGameResult(game, Created: true, AlreadyInLibrary: false, MetadataFailed: true);
        }
        finally
        {
            ActiveAdditions.TryRemove(dedupKey, out _);
        }
    }
}
