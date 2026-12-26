using System.Diagnostics;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;

namespace GalgameManager.ViewModels;

/// <summary>
/// 串行化筛选器点击计数的读改写，避免并发丢更新；实际读写在后台线程执行，不阻塞 UI。
/// </summary>
internal static class FilterClickCounter
{
    private static readonly object SyncLock = new();
    private static Task _tail = Task.CompletedTask;

    internal static Task Pending
    {
        get
        {
            lock (SyncLock)
                return _tail;
        }
    }

    public static void RecordClick(ILocalSettingsService settingsService, string filterKey)
    {
        lock (SyncLock)
        {
            _tail = RunAfterAsync(_tail, settingsService, filterKey);
        }
    }

    private static async Task RunAfterAsync(Task previous, ILocalSettingsService settingsService, string filterKey)
    {
        await previous.ConfigureAwait(false);
        try
        {
            await Task.Run(async () =>
            {
                Dictionary<string, int> cntMap =
                    await settingsService.ReadSettingAsync<Dictionary<string, int>>(KeyValues.GameFilterClickCnt)
                        .ConfigureAwait(false) ?? [];
                cntMap[filterKey] = cntMap.GetValueOrDefault(filterKey) + 1;
                await settingsService.SaveSettingAsync(KeyValues.GameFilterClickCnt, cntMap).ConfigureAwait(false);
            }).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            Debug.WriteLine($"FilterClickCounter failed for {filterKey}: {e}");
        }
    }
}
