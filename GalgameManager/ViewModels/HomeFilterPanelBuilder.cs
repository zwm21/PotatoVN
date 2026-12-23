using CommunityToolkit.WinUI.Collections;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Models;
using GalgameManager.Models.Filters;
using GalgameManager.WinApp.Base.Models.Filters;

namespace GalgameManager.ViewModels;

internal static class HomeFilterPanelBuilder
{
    public static Dictionary<string, int> BuildTagCounts(IEnumerable<Galgame> games)
    {
        Dictionary<string, int> allTags = [];
        foreach (Galgame game in games)
        {
            foreach (var tag in game.Tags.Value ?? [])
            {
                if (string.IsNullOrWhiteSpace(tag)) continue;
                allTags.TryAdd(tag, 0);
                allTags[tag]++;
            }
        }
        return allTags;
    }

    public static void BuildFilterList<T, TKey>(
        AdvancedCollectionView list,
        IReadOnlyDictionary<T, int> iter,
        Func<T, TKey> keySelector,
        IReadOnlyDictionary<TKey, FilterBase> activeFilters,
        Func<T, FilterBase> makeNewFilter,
        IFilterService filterService,
        ILocalSettingsService settingsService,
        Dictionary<string, int> clickCount,
        bool deferRefresh = true) where T : notnull where TKey : notnull
    {
        using IDisposable? deferrer = deferRefresh ? list.DeferRefresh() : null;
        list.Clear();
        var maxTagCnt = iter.Count > 0 ? iter.Values.Max() : 0;
        foreach (KeyValuePair<T, int> kv in iter)
        {
            FilterBase? existFilter = activeFilters.GetValueOrDefault(keySelector(kv.Key));
            FilterBase tmp = existFilter ?? makeNewFilter(kv.Key);
            list.Add(new HomeViewModelFilter(tmp,
                kv.Value + maxTagCnt * clickCount.GetValueOrDefault(tmp.ToString()) * 0.3,
                filterService, settingsService, existFilter is null ? false : existFilter.Revert ? null : true));
        }
        list.SortDescriptions.Clear();
        list.SortDescriptions.Add(new SortDescription(nameof(HomeViewModelFilter.SortPoint), SortDirection.Descending));
        list.RefreshSorting();
    }
}
