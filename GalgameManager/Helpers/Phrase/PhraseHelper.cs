using System.Reflection;
using GalgameManager.Enums;
using GalgameManager.Models;
using NugetPackage;
using PotatoDBMapper.Models;
using SQLite;

namespace GalgameManager.Helpers.Phrase;

public static class PhraseHelper
{
    private const string DbFile = @"Assets\Data\vn_mapper.db";

    /// <summary>
    /// 只采用完全匹配（两边游戏名归一化后一模一样）的映射，低于此相似度的一律不用，
    /// 宁可查不到也不要给出错误的映射
    /// </summary>
    public const double MinSimilarity = 1d;

    private static readonly IdleResourceHolder<VnDbMapper> MapperHolder =
        new(CreateMapper, TimeSpan.FromMinutes(5));

    private static VnDbMapper? CreateMapper()
    {
        Assembly assembly = Assembly.GetExecutingAssembly();
        var file = Path.Combine(Path.GetDirectoryName(assembly.Location)!, DbFile);
        if (!File.Exists(file)) return null;
        VnDbMapper mapper = new();
        try
        {
            mapper.Init(file);
        }
        catch
        {
            mapper.Dispose();
            throw;
        }
        return mapper;
    }

    public static async Task<int?> TryGetVndbIdAsync(string name) =>
        await TryGetMapAsync(name) is { } mapModel ? mapModel.VndbId : null;

    public static async Task<int?> TryGetBgmIdAsync(string name) =>
        await TryGetMapAsync(name) is { BgmId: > 0 } mapModel && mapModel.BgmSimilarity >= MinSimilarity
            ? mapModel.BgmId
            : null;

    public static async Task<MapModel?> TryGetMapAsync(Galgame game)
    {
        VnDbMapper? mapper = MapperHolder.Acquire();
        if (mapper is null) return null;
        try
        {
            MapModel? result = null;
            if (!string.IsNullOrEmpty(game.Ids[(int)RssType.Vndb]) &&
                VndbPhraser.GetId(game.Ids[(int)RssType.Vndb]!) is > 0 and var vndbId)
                result ??= await mapper.TryGetMapAsync(vndbId);
            if (!string.IsNullOrEmpty(game.Ids[(int)RssType.Bangumi]) &&
                int.TryParse(game.Ids[(int)RssType.Bangumi], out var bgmId) && bgmId > 0)
                result ??= (await mapper.TryGetMapsWithBgmId(bgmId))
                    .FirstOrDefault(map => map.BgmSimilarity >= MinSimilarity);
            if (!string.IsNullOrEmpty(game.Name.Value))
                result ??= await TryGetMapAsync(mapper, game.Name.Value);
            return result;
        }
        finally
        {
            MapperHolder.Release();
        }
    }

    private static async Task<MapModel?> TryGetMapAsync(string name)
    {
        VnDbMapper? mapper = MapperHolder.Acquire();
        if (mapper is null) return null;
        try
        {
            return await TryGetMapAsync(mapper, name);
        }
        finally
        {
            MapperHolder.Release();
        }
    }

    private static async Task<MapModel?> TryGetMapAsync(VnDbMapper mapper, string name)
    {
        List<(MapModel model, double similarity)> result =
            await mapper.TryGetMapsWithName(name, MinSimilarity);
        // 结果由库按相似度从高到低排好序，取第一个即可
        return result.Count > 0 ? result[0].model : null;
    }
}
