using System.Collections.Concurrent;
using GalgameManager.Contracts.Phrase;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Models.BgTasks;
using LiteDB;
using Microsoft.UI.Xaml.Controls;
using Refit;

namespace GalgameManager.Services;

internal enum StaffParseStatus
{
    Success,
    DetailsFailed,
    ImageDownloadFailed,
}

public class StaffService : IStaffService
{
    public event Action<Galgame>? OnGameStaffChanged;
    public event Action<Staff>? OnStaffSaved;
    public event Action<Staff>? OnStaffDeleted;
    private ILiteCollection<Staff> _dbSet = null!;
    private ILiteCollection<BsonDocument> _rawDbSet = null!;
    private readonly ILocalSettingsService _settingsService;
    private readonly IGalgameCollectionService _galgameService;
    private readonly IBgTaskService _bgTaskService;
    private readonly IInfoService _infoService;
    private readonly ConcurrentDictionary<Guid, Staff> _staffs = new();
    private readonly ConcurrentDictionary<Guid, byte> _staffsWithoutImages = new();

    public StaffService(IGalgameCollectionService galgameService, IBgTaskService bgTaskService,
        ILocalSettingsService settingsService, IInfoService infoService)
    {
        _settingsService = settingsService;
        _galgameService = galgameService;
        _bgTaskService = bgTaskService;
        _infoService = infoService;

        galgameService.GalgameMutated += OnGalgameMutated;
        galgameService.GalgameDeletedEvent += OnGalgameDeletedEvent;
    }

    public async Task InitAsync()
    {
        _dbSet = _settingsService.Database.GetCollection<Staff>("staff");
        _rawDbSet = _settingsService.Database.GetCollection<BsonDocument>("staff");
        LocalSettingStatus status =
            await _settingsService.ReadSettingAsync<LocalSettingStatus>(KeyValues.DataStatus, true) ?? new();
        await ImportAsync(status);
        await Task.Run(() =>
        {
            foreach (Staff staff in _dbSet.FindAll())
            {
                ManagedPathHelper.HydrateStaff(staff, AppStoragePaths.LocalDataPath);
                _staffs[staff.Id] = staff;
                List<StaffGame> toRemove = [];
                var containNullGame = false;
                foreach (StaffGame game in staff.Games)
                {
                    // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
                    if (game is null)
                    {
                        containNullGame = true;
                        continue; //按理来说应该绝对不应该出现，但是数据库里就有这种脏数据
                    }
                    Galgame? tmp = _galgameService.GetGalgameFromUuid(game.LoadedGameId);
                    if (tmp is not null) game.Game = tmp;
                    else toRemove.Add(game);
                }
                foreach (StaffGame game in toRemove) staff.Games.Remove(game);
                if (containNullGame)
                {
                    for(var i = staff.Games.Count - 1; i >= 0; i--)
                        // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
                        if (staff.Games[i] is null)
                            staff.Games.RemoveAt(i);
                    _infoService.Log(InfoBarSeverity.Warning,
                        $"Found null game in staff {staff.Name}({staff.Id}), it has been removed.");
                }
                if (containNullGame || toRemove.Count > 0) Save(staff, false);
            }
        });
    }

    public Staff? GetStaff(Guid? id) => id is null ? null : _staffs.GetValueOrDefault(id.Value);

    public Staff? GetStaff(StaffIdentifier identifier)
    {
        Staff? result = null;
        var maxScore = 0;
        foreach (Staff staff in _staffs.Values)
        {
            if (identifier.Match(staff) <= maxScore) continue;
            result = staff;
            maxScore = identifier.Match(staff);
        }
        return result;
    }

    public List<Staff> GetStaffs(Galgame game)
    {
        List<Staff> result = [];
        result.AddRange(_staffs.Values.Where(staff => staff.Games.Any(x => x.Game.Uuid == game.Uuid)));
        return result;
    }

    public List<Staff> GetStaffs() => _staffs.Values.ToList();

    public async Task<Staff> ParseStaffAsync(Staff staff, RssType rss)
    {
        await ParseStaffWithResultAsync(staff, rss);
        return staff;
    }

    internal async Task<StaffParseStatus> ParseStaffWithResultAsync(Staff staff, RssType rss)
    {
        if (!_galgameService.PhraserList.TryGetValue((int)rss, out IGalInfoPhraser? rawPhraser) ||
            rawPhraser is not IGalStaffParser phraser) return StaffParseStatus.DetailsFailed;

        Staff? result;
        try
        {
            result = await phraser.GetStaffAsync(staff);
        }
        catch (Exception e)
        {
            LogStaffDetailsFailure(staff, rss, e);
            await TryDownloadKnownStaffImageAsync(staff, rss);
            return StaffParseStatus.DetailsFailed;
        }

        if (result is null)
        {
            _infoService.Log(InfoBarSeverity.Warning,
                $"No staff details returned for {staff.Name}({staff.Id}) from {rss}.");
            await TryDownloadKnownStaffImageAsync(staff, rss);
            return StaffParseStatus.DetailsFailed;
        }

        try
        {
            bool hasNoImage = string.IsNullOrWhiteSpace(result.ImageUrl);
            if (hasNoImage)
            {
                _infoService.Log(InfoBarSeverity.Informational,
                    $"Staff {staff.Name}({staff.Id}) has no image from {rss}.");
            }

            StaffParseStatus status = StaffParseStatus.Success;
            string? imagePath = null;
            if (!hasNoImage)
            {
                _staffsWithoutImages.TryRemove(staff.Id, out _);
                imagePath = await DownloadHelper.DownloadAndSaveImageWithDiffThread(result.ImageUrl,
                    onException: e => LogStaffImageDownloadFailure(staff, rss, result.ImageUrl, e));
                if (imagePath is null)
                    status = StaffParseStatus.ImageDownloadFailed;
            }

            await UiThreadInvokeHelper.InvokeAsync(() =>
            {
                staff.Ids = ExternalWebsiteHelper.MergeIds(staff.Ids, result.Ids, overwriteExisting: true);
                staff.JapaneseName = result.JapaneseName;
                staff.EnglishName = result.EnglishName;
                staff.ChineseName = result.ChineseName;
                staff.Gender = result.Gender;
                staff.Career.SyncCollection(result.Career);
                staff.ImagePath = imagePath ?? staff.ImagePath;
                staff.ImageUrl = result.ImageUrl;
                staff.Description = result.Description;
                staff.BirthDate = result.BirthDate;
            });
            Save(staff);
            if (hasNoImage)
                _staffsWithoutImages.TryAdd(staff.Id, 0);
            return status;
        }
        catch (Exception e)
        {
            _infoService.Log(InfoBarSeverity.Warning,
                $"Failed to update staff {staff.Name}({staff.Id}) from {rss}: {e}");
            return StaffParseStatus.DetailsFailed;
        }
    }

    private void LogStaffDetailsFailure(Staff staff, RssType rss, Exception e)
    {
        _infoService.Log(InfoBarSeverity.Warning,
            $"Failed to get staff details for {staff.Name}({staff.Id}) from {rss}: {e}");
    }

    private void LogStaffImageDownloadFailure(Staff staff, RssType rss, string? imageUrl, Exception e)
    {
        _infoService.Log(InfoBarSeverity.Warning,
            $"Failed to download staff image for {staff.Name}({staff.Id}) from {rss} ({imageUrl}): {e}");
    }

    private async Task TryDownloadKnownStaffImageAsync(Staff staff, RssType rss)
    {
        if (!string.IsNullOrEmpty(staff.ImagePath) ||
            !Uri.TryCreate(staff.ImageUrl, UriKind.Absolute, out Uri? imageUri) ||
            imageUri.Scheme is not ("http" or "https")) return;

        try
        {
            string? imagePath = await DownloadHelper.DownloadAndSaveImageWithDiffThread(staff.ImageUrl,
                onException: e => LogStaffImageDownloadFailure(staff, rss, staff.ImageUrl, e));
            if (imagePath is null) return;

            await UiThreadInvokeHelper.InvokeAsync(() => staff.ImagePath = imagePath);
            Save(staff);
        }
        catch (Exception e)
        {
            _infoService.Log(InfoBarSeverity.Warning,
                $"Failed to use known staff image for {staff.Name}({staff.Id}) from {rss}: {e}");
        }
    }

    public async Task ParseStaffAsync(Galgame game)
    {
        await RefreshGameStaffAsync(game);
        game.AutoFetchStatus.Staff = true;
        await _galgameService.SaveGalgameAsync(game);
    }

    public void Save(Staff staff, bool sync = true)
    {
        _staffs[staff.Id] = staff;
        _rawDbSet.Upsert(ManagedPathHelper.ToStorageDocument(staff, AppStoragePaths.LocalDataPath));
        if (sync) OnStaffSaved?.Invoke(staff);
    }

    public void Delete(Staff staff, bool sync = true)
    {
        _staffs.TryRemove(staff.Id, out _);
        _dbSet.Delete(staff.Id);
        if (sync) OnStaffDeleted?.Invoke(staff);
    }

    private void OnGalgameMutated(object? sender, GalgameMutationEventArgs args)
    {
        var parsedGameInfo = args.ParsedTypes.HasFlag(GameParseType.GameInfo);
        var addedWithMetadata = args.Changes.HasFlag(GalgameChangeKind.Added) &&
                                args.Changes.HasFlag(GalgameChangeKind.Metadata);
        if (!parsedGameInfo && !addedWithMetadata) return;
        _ = RefreshGameStaffAsync(args.Game);
    }

    private async Task RefreshGameStaffAsync(Galgame galgame)
    {
        try
        {
            IGalStaffParser? phraser = null;
            RssType resolvedRss = galgame.RssType;
            if (_galgameService.PhraserList.TryGetValue((int)galgame.RssType, out IGalInfoPhraser? tmpPhraser)
                && tmpPhraser is IGalStaffParser tmpStaffPhraser)
            {
                phraser = tmpStaffPhraser;
            }
            else
            {
                foreach (RssType candidate in new[] { RssType.Bangumi, RssType.Vndb })
                {
                    if (!string.IsNullOrEmpty(galgame.Ids[(int)candidate]) &&
                        _galgameService.PhraserList.TryGetValue((int)candidate, out IGalInfoPhraser? idPhraser) &&
                        idPhraser is IGalStaffParser idStaffPhraser)
                    {
                        phraser = idStaffPhraser;
                        resolvedRss = candidate;
                        break;
                    }
                }
                if (phraser is null)
                {
                    foreach (RssType candidate in new[] { RssType.Bangumi, RssType.Vndb })
                    {
                        if (_galgameService.PhraserList.TryGetValue((int)candidate, out IGalInfoPhraser? fallbackPhraser) &&
                            fallbackPhraser is IGalStaffParser fallbackStaffPhraser)
                        {
                            phraser = fallbackStaffPhraser;
                            resolvedRss = candidate;
                            break;
                        }
                    }
                }
            }
            if (phraser is null) return;
            List<StaffRelation> tmpStaffs = await phraser.GetStaffsAsync(galgame);
            {
                // 一个人可能身兼多职，需要合并
                List<StaffRelation> tmpToRemove = [];
                foreach (StaffRelation staff in tmpStaffs)
                {
                    if(tmpToRemove.Contains(staff)) continue;
                    foreach (StaffRelation staff2 in tmpStaffs)
                    {
                        if (staff == staff2 || staff.GetIdentifier().Match(staff2) == 0) continue;
                        foreach(Career c in staff2.Career.Where(c => !staff.Career.Contains(c)))
                            staff.Career.Add(c);
                        foreach (Career c in staff2.Relation.Where(c => !staff.Relation.Contains(c)))
                            staff.Relation.Add(c);
                        tmpToRemove.Add(staff2);
                    }
                }
                foreach (StaffRelation staff in tmpToRemove)
                    tmpStaffs.Remove(staff);
            }
            List<Staff> toFetch = [];
            foreach (StaffRelation staff in tmpStaffs)
            {
                Staff? tmp = GetStaff(staff.GetIdentifier());
                if (tmp is null)
                {
                    tmp = staff;
                    toFetch.Add(tmp);
                }
                else
                {
                    string?[] mergedIds = ExternalWebsiteHelper.MergeIds(tmp.Ids, staff.Ids);
                    if (!ExternalWebsiteHelper.AreIdsEqual(tmp.Ids, mergedIds))
                        tmp.Ids = mergedIds;
                    if (tmp.ImagePath is null && !_staffsWithoutImages.ContainsKey(tmp.Id)) toFetch.Add(tmp);
                }
                tmp.AddGame(galgame, staff.Relation);
                Save(tmp);
            }
            // 去掉不在搜刮到的人员列表里的但曾经记录是该游戏staff的人员
            List<Staff> toRemove = _staffs.Values
                .Where(x => x.Games.Any(g => g.Game.Uuid == galgame.Uuid))
                .Where(x => tmpStaffs.All(y => y.GetIdentifier().Match(x) == 0))
                .ToList();
            foreach (Staff staff in toRemove)
            {
                staff.RemoveGame(galgame);
                Save(staff);
            }

            await UiThreadInvokeHelper.InvokeAsync(() =>
            {
                OnGameStaffChanged?.Invoke(galgame);
            });

            if (!await _settingsService.ReadSettingAsync<bool>(KeyValues.DownloadStaffs)) return;
            GetStaffFromRssTask? task = _bgTaskService.GetBgTask<GetStaffFromRssTask>(string.Empty);
            foreach (Staff staff in toFetch)
            {
                if (task is null || !task.TryAddStaff(staff, resolvedRss))
                {
                    task = new(this);
                    _ = _bgTaskService.AddBgTask(task);
                    if (!task.TryAddStaff(staff, resolvedRss))
                    {
                        _infoService.Log(InfoBarSeverity.Warning,
                            $"Failed to enqueue staff {staff.Name}({staff.Id}) for {resolvedRss}.");
                    }
                }
            }
        }
        catch (Exception e)
        {
            if (e is HttpRequestException or ApiException) return; // ignore
            _infoService.DeveloperEvent(msg: "failed on listening galgame phrased event", e: e);
        }
    }

    private void OnGalgameDeletedEvent(Galgame galgame)
    {
        try
        {
            foreach (Staff staff in _staffs.Values.Where(x => x.Games.Any(g => g.Game.Uuid == galgame.Uuid)))
            {
                UiThreadInvokeHelper.Invoke(() =>
                {
                    List<StaffGame> toRemove = staff.Games.Where(x => x.Game.Uuid == galgame.Uuid).ToList();
                    foreach (StaffGame game in toRemove)
                        staff.Games.Remove(game);
                });
                if (staff.Games.Count > 0) Save(staff);
                else Delete(staff);
            }
        }
        catch (Exception e)
        {
            _infoService.DeveloperEvent(msg: "failed on listening galgame deleted event", e: e);
        }
    }

    private async Task ImportAsync(LocalSettingStatus status)
    {
        if (status.ImportStaff) return;
        List<Staff> tmp = await _settingsService.ReadSettingAsync<List<Staff>>("staff", true) ?? [];
        foreach (Staff staff in tmp)
        {
            staff.ImagePath = await _settingsService.GetImageFromImportAsync(staff.ImagePath);
            Save(staff);
        }
        await _settingsService.RemoveSettingAsync("staff", true);
        status.ImportStaff = true;
    }
}
