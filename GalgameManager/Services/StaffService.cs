using System.Collections.Concurrent;
using GalgameManager.Contracts.Phrase;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Helpers.Phrase;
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
    private readonly StaffIndex _staffIndex;

    public StaffService(IGalgameCollectionService galgameService, IBgTaskService bgTaskService,
        ILocalSettingsService settingsService, IInfoService infoService)
    {
        _settingsService = settingsService;
        _galgameService = galgameService;
        _bgTaskService = bgTaskService;
        _infoService = infoService;
        _staffIndex = new StaffIndex(_staffs);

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
                List<StaffGame>? toRemove = null;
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
                    else (toRemove ??= []).Add(game);
                }
                if (toRemove is not null)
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
                if (containNullGame || toRemove is not null) Save(staff, false);
                else _staffIndex.AddOrUpdate(staff);
            }
        });
    }

    public Staff? GetStaff(Guid? id) => id is null ? null : _staffs.GetValueOrDefault(id.Value);

    public Staff? GetStaff(StaffIdentifier identifier) => _staffIndex.GetBestMatch(identifier);

    public List<Staff> GetStaffs(Galgame game) => _staffIndex.GetByGame(game.Uuid);

    public List<Staff> GetStaffs() => _staffIndex.GetAll();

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
                if (!MetadataComplementHelper.IsMissingText(result.JapaneseName))
                    staff.JapaneseName = result.JapaneseName;
                if (!MetadataComplementHelper.IsMissingText(result.EnglishName))
                    staff.EnglishName = result.EnglishName;
                if (!MetadataComplementHelper.IsMissingText(result.ChineseName))
                    staff.ChineseName = result.ChineseName;
                if (result.Aliases.Count > 0)
                    staff.Aliases = result.Aliases;
                if (!MetadataComplementHelper.IsMissingGender(result.Gender))
                    staff.Gender = result.Gender;
                if (result.Career.Count > 0)
                    staff.Career.SyncCollection(result.Career);
                staff.ImagePath = imagePath ?? staff.ImagePath;
                if (!MetadataComplementHelper.IsMissingText(result.ImageUrl))
                    staff.ImageUrl = result.ImageUrl;
                if (!MetadataComplementHelper.IsMissingText(result.Description))
                    staff.Description = result.Description;
                if (result.BirthDate.HasValue)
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

    internal async Task<bool> ComplementStaffFromSecondaryAsync(Staff staff, RssType primaryRss)
    {
        if (primaryRss is not (RssType.Bangumi or RssType.Vndb)) return false;
        if (!MetadataComplementHelper.HasMissingStaffFields(staff)) return false;

        RssType secondaryRss = primaryRss == RssType.Bangumi ? RssType.Vndb : RssType.Bangumi;
        if (!_galgameService.PhraserList.TryGetValue((int)secondaryRss, out IGalInfoPhraser? rawPhraser) ||
            rawPhraser is not IGalStaffParser secondaryParser) return false;

        try
        {
            bool changed = false;
            string? secondaryId = ExternalWebsiteHelper.GetIdSafely(staff.Ids, secondaryRss);
            if (string.IsNullOrWhiteSpace(secondaryId))
            {
                List<Galgame> linkedGames = staff.Games.Select(g => g.Game).Where(g => g is not null).ToList();
                string? resolvedId = secondaryRss switch
                {
                    RssType.Vndb when rawPhraser is VndbPhraser vndbPhraser =>
                        await vndbPhraser.ResolveStaffIdFromGamesAsync(staff, linkedGames),
                    RssType.Bangumi when rawPhraser is BgmPhraser bgmPhraser =>
                        await bgmPhraser.ResolveStaffIdFromGamesAsync(staff, linkedGames),
                    _ => null,
                };
                if (!string.IsNullOrWhiteSpace(resolvedId))
                {
                    secondaryId = resolvedId;
                    await UiThreadInvokeHelper.InvokeAsync(() =>
                        staff.Ids = ExternalWebsiteHelper.SetId(staff.Ids, secondaryRss, resolvedId));
                    changed = true;
                }
            }

            if (string.IsNullOrWhiteSpace(secondaryId))
            {
                if (changed) Save(staff);
                return changed;
            }

            Staff probe = new()
            {
                Ids = (string?[])staff.Ids.Clone(),
                JapaneseName = staff.JapaneseName,
                EnglishName = staff.EnglishName,
                ChineseName = staff.ChineseName,
                Aliases = staff.Aliases.ToList(),
            };
            Staff? result = await secondaryParser.GetStaffAsync(probe);
            if (result is not null)
            {
                await UiThreadInvokeHelper.InvokeAsync(() =>
                    changed |= MetadataComplementHelper.MergeMissingStaff(staff, result));
            }

            if (string.IsNullOrWhiteSpace(staff.ImagePath) &&
                !MetadataComplementHelper.IsMissingText(staff.ImageUrl))
            {
                string? downloaded = await DownloadHelper.DownloadAndSaveImageWithDiffThread(staff.ImageUrl,
                    onException: e => LogStaffImageDownloadFailure(staff, secondaryRss, staff.ImageUrl, e));
                if (downloaded is not null)
                {
                    await UiThreadInvokeHelper.InvokeAsync(() => staff.ImagePath = downloaded);
                    changed = true;
                }
            }

            if (changed)
                Save(staff);
            return changed;
        }
        catch (Exception e)
        {
            _infoService.Log(InfoBarSeverity.Warning,
                $"Failed to complement staff {staff.Name}({staff.Id}) from {secondaryRss}: {e}");
            return false;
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
        if (!await RefreshGameStaffAsync(game)) return;
        game.AutoFetchStatus.Staff = true;
        await _galgameService.SaveGalgameAsync(game);
    }

    public void Save(Staff staff, bool sync = true)
    {
        _staffIndex.AddOrUpdate(staff);
        _rawDbSet.Upsert(ManagedPathHelper.ToStorageDocument(staff, AppStoragePaths.LocalDataPath));
        if (sync) OnStaffSaved?.Invoke(staff);
    }

    public void Delete(Staff staff, bool sync = true)
    {
        _staffIndex.Remove(staff.Id);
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

    private async Task<bool> RefreshGameStaffAsync(Galgame galgame)
    {
        RssType resolvedRss = galgame.RssType;
        try
        {
            IGalStaffParser? phraser = null;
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
            if (phraser is null) return false;

            List<StaffRelation> tmpStaffs;
            if (phraser is VndbPhraser vndbPhraser)
            {
                (List<StaffRelation> staffs, bool succeeded) = await vndbPhraser.GetStaffsWithStatusAsync(galgame);
                if (!succeeded)
                {
                    _infoService.Log(InfoBarSeverity.Warning,
                        $"Failed to refresh staffs for {galgame.Name.Value}({galgame.Uuid}) from {resolvedRss}: VNDB request failed");
                    return false;
                }
                tmpStaffs = staffs;
            }
            else
            {
                tmpStaffs = await phraser.GetStaffsAsync(galgame);
            }

            MergeStaffRelations(tmpStaffs);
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
            List<Staff> toRemove = GetStaffs(galgame)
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

            if (!await _settingsService.ReadSettingAsync<bool>(KeyValues.DownloadStaffs)) return true;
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
            return true;
        }
        catch (Exception e)
        {
            if (e is HttpRequestException or ApiException)
            {
                _infoService.Log(InfoBarSeverity.Warning,
                    $"Failed to refresh staffs for {galgame.Name.Value}({galgame.Uuid}) from {resolvedRss}: {PhraserDiagnostics.Describe(e)}");
                return false;
            }
            _infoService.DeveloperEvent(msg: "failed on listening galgame phrased event", e: e);
            return false;
        }
    }

    internal static void MergeStaffRelations(List<StaffRelation> staffs)
    {
        if (staffs.Count < 2) return;
        Dictionary<string, List<int>> japaneseNameIndex = new(StringComparer.Ordinal);
        Dictionary<string, List<int>> englishNameIndex = new(StringComparer.Ordinal);
        Dictionary<string, List<int>> chineseNameIndex = new(StringComparer.Ordinal);
        Dictionary<string, List<int>>[] idIndexes =
            new Dictionary<string, List<int>>[Galgame.PhraserNumber];
        for (var i = 0; i < idIndexes.Length; i++)
            idIndexes[i] = new Dictionary<string, List<int>>(StringComparer.Ordinal);

        for (var i = 0; i < staffs.Count; i++)
        {
            StaffRelation staff = staffs[i];
            AddToIndex(japaneseNameIndex, staff.JapaneseName, i);
            AddToIndex(englishNameIndex, staff.EnglishName, i);
            AddToIndex(chineseNameIndex, staff.ChineseName, i);
            for (var idIndex = 0; idIndex < Math.Min(staff.Ids.Length, idIndexes.Length); idIndex++)
                AddToIndex(idIndexes[idIndex], staff.Ids[idIndex], i);
        }

        HashSet<StaffRelation> removed = new(ReferenceEqualityComparer.Instance);
        List<StaffRelation> toRemove = [];
        HashSet<int> candidateIndexes = [];
        for (var i = 0; i < staffs.Count; i++)
        {
            StaffRelation staff = staffs[i];
            if (removed.Contains(staff)) continue;
            candidateIndexes.Clear();
            AddCandidates(japaneseNameIndex, staff.JapaneseName);
            AddCandidates(englishNameIndex, staff.EnglishName);
            AddCandidates(chineseNameIndex, staff.ChineseName);
            for (var idIndex = 0; idIndex < Math.Min(staff.Ids.Length, idIndexes.Length); idIndex++)
                AddCandidates(idIndexes[idIndex], staff.Ids[idIndex]);
            if (candidateIndexes.Count == 0) continue;

            List<int> orderedCandidates = new(candidateIndexes);
            orderedCandidates.Sort();
            foreach (int candidateIndex in orderedCandidates)
            {
                StaffRelation staff2 = staffs[candidateIndex];
                if (ReferenceEquals(staff, staff2)) continue;
                foreach (Career career in staff2.Career.Where(c => !staff.Career.Contains(c)))
                    staff.Career.Add(career);
                foreach (Career career in staff2.Relation.Where(c => !staff.Relation.Contains(c)))
                    staff.Relation.Add(career);
                if (removed.Add(staff2)) toRemove.Add(staff2);
            }
        }
        foreach (StaffRelation staff in toRemove)
            staffs.Remove(staff);

        void AddCandidates(Dictionary<string, List<int>> fieldIndex, string? value)
        {
            if (value is null || !fieldIndex.TryGetValue(value, out List<int>? indexes)) return;
            foreach (int candidate in indexes)
                candidateIndexes.Add(candidate);
        }
    }

    private static void AddToIndex(Dictionary<string, List<int>> index, string? key, int staffIndex)
    {
        if (key is null) return;
        if (!index.TryGetValue(key, out List<int>? indexes))
            index[key] = indexes = [];
        indexes.Add(staffIndex);
    }

    private void OnGalgameDeletedEvent(Galgame galgame)
    {
        try
        {
            foreach (Staff staff in GetStaffs(galgame))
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
