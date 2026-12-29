using System.Collections.ObjectModel;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Models;

namespace GalgameManager.Helpers;

/// <summary>
/// 首页手动排序顺序（CustomSortOrder）的辅助方法。
/// </summary>
public static class CustomSortOrderHelper
{
    private static readonly SemaphoreSlim MoveToTopLock = new(1, 1);

    /// <summary>
    /// 将指定游戏的 Uuid 放到顺序列表最前面；若列表中已存在则先去重。
    /// </summary>
    /// <param name="customSortOrder">现有顺序，null 表示尚未建立手动顺序。</param>
    /// <param name="uuid">要置顶的游戏 Uuid。</param>
    /// <returns>新的顺序列表，不修改原列表。</returns>
    public static List<string> PutFirst(IEnumerable<string>? customSortOrder, Guid uuid)
    {
        string id = uuid.ToString();
        List<string> result = customSortOrder?.ToList() ?? [];
        result.RemoveAll(item => string.Equals(item, id, StringComparison.OrdinalIgnoreCase));
        result.Insert(0, id);
        return result;
    }

    /// <summary>
    /// 若开启了「添加游戏时显示在最顶层」，将单个新游戏写入 CustomSortOrder 最前面；
    /// 当前主页处于手动排序时，同时在底集合中移动到第 0 位。
    /// </summary>
    public static async Task MoveNewGameToTopIfEnabledAsync(
        ILocalSettingsService settingsService,
        ObservableCollection<Galgame> galgames,
        Galgame game,
        bool? isCustomSortOverride = null,
        bool? addGameToTopOverride = null)
    {
        await MoveToTopLock.WaitAsync();
        try
        {
            bool moveToTop = addGameToTopOverride
                ?? await settingsService.ReadSettingAsync<bool>(KeyValues.AddGameToTop);
            if (!moveToTop) return;

            List<string> customSortOrder = await settingsService
                .ReadSettingAsync<List<string>>(KeyValues.CustomSortOrder, true) ?? [];
            customSortOrder = PutFirst(customSortOrder, game.Uuid);
            await settingsService.SaveSettingAsync(KeyValues.CustomSortOrder, customSortOrder, true);

            bool isCustomSort = isCustomSortOverride
                ?? (SortKeys)await settingsService.ReadSettingAsync<int>(KeyValues.PrimarySortKey) == SortKeys.Custom;
            if (!isCustomSort) return;

            await UiThreadInvokeHelper.InvokeAsync(() =>
            {
                int index = galgames.IndexOf(game);
                if (index > 0)
                    galgames.Move(index, 0);
            });
        }
        finally
        {
            MoveToTopLock.Release();
        }
    }
}
