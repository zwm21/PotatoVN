using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.Messaging;
using GalgameManager.Contracts.BgTasks;
using GalgameManager.Contracts.Phrase;
using GalgameManager.Contracts.Services;
using GalgameManager.Core.Helpers;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Helpers.Phrase;
using GalgameManager.Models;
using GalgameManager.Models.BgTasks;
using GalgameManager.Models.Sources;
using GalgameManager.Views.Dialog;
using GalgameManager.WinApp.Base.Contracts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using LiteDB;
using FileAttributes = System.IO.FileAttributes;

namespace GalgameManager.Services;

public partial class GalgameCollectionService : IGalgameCollectionService
{
    /// _galgames 无序, _displayGalgames有序，<br/>
    /// <b>所有对这个数组的操作均应该使用UI线程执行，以防出现COMException</b>
    private readonly BatchObservableCollection<Galgame> _galgames = new();
    private readonly GalgameLookupIndex _lookupIndex;
    // A removed game can still be referenced by an in-flight parser/image task. Keep a weak, instance-specific
    // tombstone so those tasks cannot upsert the deleted row again. The instance check also prevents an old task
    // from overwriting a newly-added game that happens to reuse the same UUID.
    private readonly ConditionalWeakTable<Galgame, RemovedGameMarker> _removedGameInstances = new();
    private static readonly object ErrorForwarderMarker = new();
    private readonly ConditionalWeakTable<Galgame, object> _errorForwarders = new();
    private readonly object _gamePersistenceLock = new();
    private Task _gameWriteTail = Task.CompletedTask;
    private readonly Dictionary<Guid, List<Galgame>> _gamesByUuid = new();
    private static ILocalSettingsService LocalSettingsService { get; set; } = null!;
    private readonly IJumpListService _jumpListService;
    private readonly IInfoService _infoService;
    private readonly IBgTaskService _bgTaskService;
    private readonly IGalgameSourceCollectionService _galSrcService;
    private ILiteCollection<Galgame> _dbSet = null!;
    private ILiteCollection<BsonDocument> _rawDbSet = null!;
    private readonly IMessenger _bus;
    public event EventHandler<GalgameMutationEventArgs>? GalgameMutated;
    public event Action<Galgame>? GalgameDeletedEvent; //当有galgame删除时触发
    public event Action<Galgame>? MetaSavedEvent; //当有galgame元数据保存时触发
    public event Action? GalgameLoadedEvent; //当galgame列表加载完成时触发

    public Dictionary<int, IGalInfoPhraser> PhraserList
    {
        get;
    } = [];

    public GalgameCollectionService(ILocalSettingsService localSettingsService, IJumpListService jumpListService,
        IGalgameSourceCollectionService galgameSourceService, IInfoService infoService, IBgTaskService bgTaskService,
        IMessenger bus)
    {
        LocalSettingsService = localSettingsService;
        _lookupIndex = new GalgameLookupIndex(_galgames);
        _galgames.CollectionChanged += HandleGamesCollectionChanged;
        LocalSettingsService.OnSettingChanged += async (key, _) => await OnSettingChanged(key);
        _jumpListService = jumpListService;
        // _filterService.OnFilterChanged += () => UpdateDisplay(UpdateType.ApplyFilter);
        _infoService = infoService;
        _bgTaskService = bgTaskService;
        _galSrcService = galgameSourceService;
        _galSrcService.GalgameMoved += OnGalgameMoved;
        _bus = bus;
        _bus.Register<PluginLoadArgs>(this, OnPluginLoaded);

        BgmPhraser bgmPhraser = new(GetBgmData().Result, infoService);
        VndbPhraser vndbPhraser = new(GetVndbData().Result, infoService);
        PhraserList[(int)RssType.Bangumi] = bgmPhraser;
        PhraserList[(int)RssType.Vndb] = vndbPhraser;
    }

    public async Task InitAsync()
    {
        _dbSet = LocalSettingsService.Database.GetCollection<Galgame>("galgame");
        _rawDbSet = LocalSettingsService.Database.GetCollection<BsonDocument>("galgame");
        await LoadGalgames();
        await _jumpListService.CheckJumpListAsync(_galgames);
        if (await Upgrade())
            _lookupIndex.RefreshAll();
    }

    public async Task StartAsync()
    {
        LocalSettingStatus status = await LocalSettingsService.ReadSettingAsync<LocalSettingStatus>(KeyValues.DataStatus, true)
            ?? new();
        if (!status.GalgameDetectedSavePath)
        {
            try
            {
                foreach (Galgame galgame in _galgames)
#pragma warning disable CS0618 // 类型或成员已过时
                    if (galgame.PreferredLocalInstallation is { } installation)
                    {
                        installation.LocalConfig ??= new LocalInstallationConfig();
                        installation.LocalConfig.DetectedSavePath =
                            GamePortablePath.Create(galgame.DetectedSavePosition, installation.Path);
                        if (installation.Source is not null) _galSrcService.Save(installation.Source);
                    }
#pragma warning restore CS0618 // 类型或成员已过时
            }
            catch (Exception)
            {
                //ignore
            }
            status.GalgameDetectedSavePath = true;
            await LocalSettingsService.SaveSettingAsync(KeyValues.DataStatus, status, true);
        }
    }

    /// <summary>
    /// 从设置中读取galgames
    /// </summary>
    private async Task LoadGalgames()
    {
        await ImportAsync();

        List<Galgame> galgames = [];
        await Task.Run(() =>
        {
            LocalSettingStatus status =
                LocalSettingsService.ReadSettingAsync<LocalSettingStatus>(KeyValues.DataStatus, true).Result ?? new();
            if (status.GameLiteDbUpgrade)
                galgames = _dbSet.FindAll().ToList();
            else
                galgames = LocalSettingsService.ReadSettingAsync<List<Galgame>>(KeyValues.Galgames, true).Result ?? [];
            foreach (Galgame galgame in galgames)
                ManagedPathHelper.HydrateGalgame(galgame, AppStoragePaths.LocalDataPath);
        }); //用Task.Run运行，防止阻塞UI线程
        foreach (Galgame g in galgames)
        {
            AttachErrorForwarder(g);
            // 在加入集合触发索引构建前补齐 Ids 槽位，避免索引短暂退化为线性扫描。
            if (g.Ids.Length < Galgame.PhraserNumber)
                g.Ids = g.Ids.ResizeArray(Galgame.PhraserNumber);
        }
        lock (_gamePersistenceLock)
        {
            _galgames.SyncCollection(galgames);
        }
        GalgameLoadedEvent?.Invoke();
    }

    private void AttachErrorForwarder(Galgame game)
    {
        if (!_errorForwarders.TryAdd(game, ErrorForwarderMarker)) return;
        game.ErrorOccurred += OnGalgameErrorOccurred;
    }

    private void OnGalgameErrorOccurred(Exception e) =>
        _infoService.Event(EventType.GalgameEvent, InfoBarSeverity.Warning, "GalgameEvent", e);

    /// <summary>
    /// 可能不同版本行为不同，需要对已存储的galgame进行升级
    /// </summary>
    private async Task<bool> Upgrade()
    {
        bool idUpgraded = false;
        if (!await LocalSettingsService.ReadSettingAsync<bool>(KeyValues.IdFromMixedUpgraded))
        {
            foreach (Galgame galgame in _galgames)
                galgame.UpdateIdFromMixed();
            await LocalSettingsService.SaveSettingAsync(KeyValues.IdFromMixedUpgraded, true);
            idUpgraded = true;
        }

        if (!await LocalSettingsService.ReadSettingAsync<bool>(KeyValues.SavePathUpgraded))
        {
            _galgames.ToList().ForEach(galgame => galgame.FindSaveInPath());
            await LocalSettingsService.SaveSettingAsync(KeyValues.SavePathUpgraded, true);
        }

        // 游戏列表数据库化
        await UpgradeToLiteDb();
        return idUpgraded;
    }

    public async Task RemoveGalgame(Galgame galgame, bool removeFromDisk = false)
    {
        lock (_gamePersistenceLock)
        {
            if (!_galgames.Contains(galgame)) return;
            _removedGameInstances.GetValue(galgame, static _ => new RemovedGameMarker());
        }
        var removedFromCollection = false;
        try
        {
            if (removeFromDisk)
            {
                foreach (GalgameAndPath installation in galgame.LocalInstallations
                             .Where(e => e.Source is GalgameFolderSource).ToList())
                    await _galSrcService.MoveOutNoOperate(installation, true);
            }
            await UiThreadInvokeHelper.InvokeAsync(() =>
            {
                try
                {
                    lock (_gamePersistenceLock)
                    {
                        removedFromCollection = _galgames.Remove(galgame);
                    }
                }
                catch (COMException)
                {
                    //框架bug：在试图更新UI界面的时候抛出异常，不影响逻辑正常运行
                    //暂时忽略
                }
            });
            lock (_gamePersistenceLock)
                _dbSet.Delete(galgame.Uuid);
            foreach (GalgameAndPath entry in galgame.SourceEntries.ToList())
                await _galSrcService.MoveOutNoOperate(entry);
            await UiThreadInvokeHelper.InvokeAsync(() => GalgameDeletedEvent?.Invoke(galgame));
        }
        catch
        {
            // If removal failed before the game left the collection, allow normal saves again.
            if (!removedFromCollection)
            {
                lock (_gamePersistenceLock)
                    _removedGameInstances.Remove(galgame);
            }
            throw;
        }
    }

    public async Task<Galgame> ParseGalInfoAsync(Galgame galgame, RssType rssType = RssType.None,
        bool requireConfirm = false, GameParseType type = GameParseType.All)
    {
        (Galgame result, _) = await ParseGalInfoInternalAsync(galgame, rssType, requireConfirm, type, notify: true);
        return result;
    }

    public async Task<bool> TryParseGalInfoAsync(Galgame galgame, RssType rssType = RssType.None,
        GameParseType type = GameParseType.All)
    {
        (_, bool parsed) = await ParseGalInfoInternalAsync(galgame, rssType, requireConfirm: false, type,
            notify: true);
        return parsed;
    }

    /// <summary>
    /// Show the parse-result confirmation dialog and return the user's choice.
    /// Production uses ConfirmGalInfoDialog; tests can override to simulate cancel.
    /// </summary>
    protected virtual async Task<ContentDialogResult> ShowConfirmGalInfoDialogAsync(Galgame galgame, Galgame? fetchedMeta)
    {
        ConfirmGalInfoDialog dialog = new(galgame, fetchedMeta, this);
        return await dialog.ShowAsync();
    }

    private async Task<(Galgame Galgame, bool Parsed)> ParseGalInfoInternalAsync(Galgame galgame, RssType rssType,
        bool requireConfirm, GameParseType type, bool notify)
    {
        if (!IsCurrentGameInstance(galgame))
            throw new PvnException($"Game {galgame.Name.Value} is not in game list");
        RssType selectedRss = rssType;
        if(selectedRss == RssType.None)
            selectedRss = galgame.RssType == RssType.None ? await LocalSettingsService.ReadSettingAsync<RssType>(KeyValues.RssType) : galgame.RssType;
        selectedRss = ResolvePhraserType(selectedRss);
        Galgame result = galgame;
        var parsed = true;
        if (type.HasFlag(GameParseType.GameInfo) || type.HasFlag(GameParseType.Character) || type.HasFlag(GameParseType.Image))
            parsed = await ParseAsync(galgame, PhraserList[(int)selectedRss], type);
        if (requireConfirm && await ShowConfirmGalInfoDialogAsync(galgame, result) != ContentDialogResult.Primary)
            throw new PvnUserCanceledException("Canceled".GetLocalized());

        if (type.HasFlag(GameParseType.PlayStatus) &&
            await LocalSettingsService.ReadSettingAsync<bool>(KeyValues.SyncPlayStatusWhenPhrasing))
        {
            // 优先Bgm
            await DownLoadPlayStatusAsync(galgame, RssType.Vndb);
            await DownLoadPlayStatusAsync(galgame, RssType.Bangumi);
        }
        await SaveGalgameAsync(galgame);
        if (parsed && type.HasFlag(GameParseType.Character) && galgame.Characters.Count > 0 &&
            LocalSettingsService.ReadSettingAsync<bool>(KeyValues.DownloadCharacters).Result)
            AddGameToBgTask<GetGalgameCharactersFromRssTask>();
        if (type.HasFlag(GameParseType.HeaderImage))
            AddGameToBgTask<GetHeaderFromRssTask>();
        if (notify && IsCurrentGameInstance(galgame))
            await RaiseGalgameMutatedAsync(new GalgameMutationEventArgs(galgame, GetChangeKind(type),
                GalgameChangeOrigin.Parser, type));
        return (result, parsed);

        void AddGameToBgTask<
            [DynamicallyAccessedMembers(
                DynamicallyAccessedMemberTypes.PublicConstructors)] TBgTask>()
            where TBgTask : BgTaskBase, IGameProcessQueue
        {
            if (!IsCurrentGameInstance(galgame)) return;
            var isNew = false;
            TBgTask? task = _bgTaskService.GetBgTask<TBgTask>(string.Empty);
            if (task is null)
            {
                task = _bgTaskService.CreateBgTask<TBgTask>();
                isNew = true;
            }
            task.AddGalgame(galgame);
            if (isNew) _ = _bgTaskService.AddBgTask(task);
        }
    }

    private static GalgameChangeKind GetChangeKind(GameParseType type)
    {
        GalgameChangeKind result = GalgameChangeKind.None;
        if (type.HasFlag(GameParseType.GameInfo)) result |= GalgameChangeKind.Metadata;
        if (type.HasFlag(GameParseType.Image) || type.HasFlag(GameParseType.HeaderImage))
            result |= GalgameChangeKind.Images;
        if (type.HasFlag(GameParseType.Character)) result |= GalgameChangeKind.Characters;
        if (type.HasFlag(GameParseType.PlayStatus)) result |= GalgameChangeKind.PlayStatus;
        return result;
    }

    private Task RaiseGalgameMutatedAsync(GalgameMutationEventArgs args) =>
        UiThreadInvokeHelper.InvokeAsync(() => RaiseGalgameMutated(args));

    private void RaiseGalgameMutated(GalgameMutationEventArgs args)
    {
        _lookupIndex.RefreshGame(args.Game);
        EventHandler<GalgameMutationEventArgs>? handlers = GalgameMutated;
        if (handlers is null) return;
        foreach (Delegate invocation in handlers.GetInvocationList())
        {
            if (invocation is not EventHandler<GalgameMutationEventArgs> handler) continue;
            try
            {
                handler(this, args);
            }
            catch (Exception e)
            {
                _infoService.Event(EventType.GalgameEvent, InfoBarSeverity.Warning,
                    "Failed On Calling GalgameMutated", e);
            }
        }
    }

    /// 移动到其他库会直接修改游戏的来源条目，移动结束后转为一次来源变更通知以刷新UI
    private async void OnGalgameMoved(Galgame galgame)
    {
        if (!IsCurrentGameInstance(galgame)) return;
        await RaiseGalgameMutatedAsync(new GalgameMutationEventArgs(galgame, GalgameChangeKind.SourceEntries,
            GalgameChangeOrigin.LocalOperation));
    }

    public async Task<Galgame> ParseGalInfoOnlyAsync(Galgame galgame, RssType rssType = RssType.None, bool requireConfirm = false)
    {
        RssType selectedRss = rssType;
        if (selectedRss == RssType.None)
            selectedRss = galgame.RssType == RssType.None
                ? LocalSettingsService.ReadSettingAsync<RssType>(KeyValues.RssType).Result
                : galgame.RssType;
        selectedRss = ResolvePhraserType(selectedRss);
        await ParseAsync(galgame, PhraserList[(int)selectedRss], GameParseType.All);
        if (requireConfirm && await ShowConfirmGalInfoDialogAsync(galgame, galgame) != ContentDialogResult.Primary)
            throw new PvnUserCanceledException("Canceled".GetLocalized());
        return galgame;
    }

    /// <inheritdoc />
    public async Task<GalgameCharacter> PhraseGalCharacterAsync(GalgameCharacter galgameCharacter,
        RssType rssType = RssType.None, Guid? gameUuid = null)
    {
        gameUuid ??= _galgames.FirstOrDefault(g => g.Characters.Contains(galgameCharacter))?.Uuid;
        // 插件可能解析尚未加入游戏的角色，此时使用临时图片命名空间，避免覆盖已有图片。
        RssType resolvedRss = ResolvePhraserType(rssType);
        return await PhraserCharacterAsync(galgameCharacter, PhraserList[(int)resolvedRss], gameUuid ?? Guid.NewGuid());
    }

    public async Task<List<string>> ParserGalImagesAsync(Galgame galgame, GameParseType parseType)
    {
        List<Task<List<string>>> tasks = [];
        foreach ((int rssTypeValue, IGalInfoPhraser phraser) in PhraserList.ToList())
        {
            RssType rssType = (RssType)rssTypeValue;
            string? parserId = rssTypeValue >= 100
                ? galgame.IdForPlugins.GetValueOrDefault(rssTypeValue)
                : rssTypeValue < galgame.Ids.Length ? galgame.Ids[rssTypeValue] : null;
            if (parserId == "-1") continue;
            Galgame game = new()
            {
                RssType = rssType,
                Ids = (string?[])galgame.Ids.Clone(),
                IdForPlugins = galgame.IdForPlugins.ToDictionary(),
            };
            game.Name.Value = galgame.Name.Value;

            if (parseType == GameParseType.HeaderImage)
            {
                if (phraser is IGalHeadersParser headerParser)
                {
                    tasks.Add(Task.Run(async () => await headerParser.GetGalHeadersAsync(game)));
                }
            }
            else if (parseType == GameParseType.Image)
            {
                if (phraser is IGalCoversParser coverParser)
                {
                    tasks.Add(Task.Run(async () => await coverParser.GetGalCoversAsync(game)));
                }
            }
            else
            {
                throw new ArgumentException("Unsupported GameParseType for ParserGalImagesAsync");
            }
        }

        var safeTasks = tasks.Select(async t =>
        {
            try
            {
                return await t;
            }
            catch (Exception)
            {
                return new List<string>();
            }
        });

        var results = await Task.WhenAll(safeTasks);

        List<string> imageUrls = new();
        foreach (List<string> images in results)
        {
            if (images != null)
            {
                imageUrls.AddRange(images.Where(url => !string.IsNullOrEmpty(url)));
            }
        }

        return imageUrls.Distinct().ToList();
    }

    /// <summary>
    /// 获取角色信息，并下载按游戏隔离的角色图片。
    /// </summary>
    /// <param name="galgameCharacter">接收角色信息和本地图片路径的角色对象</param>
    /// <param name="phraser">提供角色信息的搜刮器</param>
    /// <param name="gameUuid">用于隔离图片文件名的游戏UUID，或未关联游戏时使用的临时图片命名空间</param>
    /// <returns>更新后的角色对象；搜刮器不支持角色或未找到信息时返回原对象</returns>
    private static async Task<GalgameCharacter> PhraserCharacterAsync(GalgameCharacter galgameCharacter,
        IGalInfoPhraser phraser, Guid gameUuid)
    {
        if (phraser is not IGalCharacterPhraser characterPhraser) return galgameCharacter;
        GalgameCharacter? tmp = await characterPhraser.GetGalgameCharacter(galgameCharacter);
        if (tmp == null) return galgameCharacter;

        galgameCharacter.Ids = ExternalWebsiteHelper.MergeIds(galgameCharacter.Ids, tmp.Ids, overwriteExisting: false);
        if (!MetadataComplementHelper.IsMissingText(tmp.Name))
            galgameCharacter.Name = tmp.Name;
        if (!MetadataComplementHelper.IsMissingText(tmp.Summary))
            galgameCharacter.Summary = tmp.Summary;
        if (!MetadataComplementHelper.IsMissingGender(tmp.Gender))
            galgameCharacter.Gender = tmp.Gender;
        if (!MetadataComplementHelper.IsMissingBirthday(tmp))
        {
            galgameCharacter.BirthDay = tmp.BirthDay;
            galgameCharacter.BirthMon = tmp.BirthMon;
            galgameCharacter.BirthDate = !MetadataComplementHelper.IsMissingText(tmp.BirthDate)
                ? tmp.BirthDate
                : $"{tmp.BirthMon}月{tmp.BirthDay}日";
            if (tmp.BirthYear is > 0)
                galgameCharacter.BirthYear = tmp.BirthYear;
        }
        else if (galgameCharacter.BirthYear is null && tmp.BirthYear is > 0)
        {
            galgameCharacter.BirthYear = tmp.BirthYear;
        }
        if (!MetadataComplementHelper.IsMissingText(tmp.BloodType))
            galgameCharacter.BloodType = tmp.BloodType;
        if (!MetadataComplementHelper.IsMissingText(tmp.Height))
            galgameCharacter.Height = tmp.Height;
        if (!MetadataComplementHelper.IsMissingText(tmp.Weight))
            galgameCharacter.Weight = tmp.Weight;
        if (!MetadataComplementHelper.IsMissingText(tmp.BWH))
            galgameCharacter.BWH = tmp.BWH;
        if (tmp.Actors.Count > 0)
            galgameCharacter.Actors = tmp.Actors;
        if (tmp.Appearances.Count > 0)
            galgameCharacter.Appearances = tmp.Appearances;

        HttpClient? client = (phraser as IHttpClientProvider)?.HttpClient;
        string? imagePath = await DownloadHelper.DownloadAndSaveImageWithDiffThread(tmp.ImageUrl,
            fileNameWithoutExtension: DownloadHelper.GetCharacterImageFileName(gameUuid, galgameCharacter.Name),
            client: client);
        if (imagePath is not null)
            galgameCharacter.ImagePath = imagePath;
        else if (string.IsNullOrWhiteSpace(galgameCharacter.ImagePath))
            galgameCharacter.ImagePath = Galgame.DefaultCharacterImagePath;

        string? previewPath = await DownloadHelper.DownloadAndSaveImageWithDiffThread(tmp.PreviewImageUrl,
            fileNameWithoutExtension: DownloadHelper.GetCharacterImageFileName(gameUuid, galgameCharacter.Name, preview: true),
            client: client);
        if (previewPath is not null)
            galgameCharacter.PreviewImagePath = previewPath;
        else if (string.IsNullOrWhiteSpace(galgameCharacter.PreviewImagePath))
            galgameCharacter.PreviewImagePath = Galgame.DefaultCharacterImagePath;

        return galgameCharacter;
    }

    private static void MergeCharacterLinks(IEnumerable<GalgameCharacter> oldCharacters, IEnumerable<GalgameCharacter> newCharacters)
    {
        List<(GalgameCharacter Primary, GalgameCharacter Secondary)> matched =
            MetadataComplementHelper.MatchCharacters(newCharacters, oldCharacters);
        foreach ((GalgameCharacter next, GalgameCharacter prev) in matched)
            MetadataComplementHelper.MergeMissingCharacter(next, prev);
    }

    private async Task<bool> ParseAsync(Galgame galgame, IGalInfoPhraser phraser, GameParseType type)
    {
        _bus.Send(new GalgameParsingEventArgs(galgame, "GalgameCollectionService_ParseAsync_WaitingParser".GetLocalized()));
        Galgame? tmp;
        try
        {
            tmp = await phraser.GetGalgameInfo(galgame);
        }
        catch (Exception e)
        {
            _infoService.Log(InfoBarSeverity.Warning,
                $"Failed to parse galgame info for {galgame.Name.Value} from {phraser.GetPhraseType()}: {e}");
            return false;
        }
        if (tmp == null)
        {
            _infoService.Log(InfoBarSeverity.Warning,
                $"No galgame info found for {galgame.Name.Value} from {phraser.GetPhraseType()}");
            return false;
        }

        await UiThreadInvokeHelper.InvokeAsync(async () =>
        {
            galgame.RssType = phraser.GetPhraseType();
            galgame.Id = tmp.Id;
            if (type.HasFlag(GameParseType.GameInfo))
            {
                if (tmp.Description != Galgame.DefaultString)
                    galgame.Description.Value = tmp.Description.Value;
                if (tmp.Developer != Galgame.DefaultString)
                    galgame.Developer.Value = tmp.Developer.Value;
                if (tmp.Engine != Galgame.DefaultString && !string.IsNullOrEmpty(tmp.Engine.Value))
                    galgame.Engine.Value = tmp.Engine.Value;
                if (tmp.ExpectedPlayTime != Galgame.DefaultString)
                    galgame.ExpectedPlayTime.Value = tmp.ExpectedPlayTime.Value;
                switch (await LocalSettingsService.ReadSettingAsync<DisplayName>(KeyValues.DefaultGameName))
                {
                    case DisplayName.Name:
                        break;
                    case DisplayName.ChineseName:
                        galgame.Name.Value = !string.IsNullOrEmpty(tmp.CnName) ? tmp.CnName : tmp.Name.Value;
                        break;
                    case DisplayName.OriginalName:
                        galgame.Name.Value = tmp.Name.Value;
                        break;
                }
                galgame.ChineseName.Value = tmp.CnName;
                galgame.OriginalName.Value = tmp.Name.Value ?? string.Empty;
                galgame.Rating.Value = tmp.Rating.Value;
                if (!galgame.Tags.IsLock && tmp.Tags.Value?.Count > 0) // Tags不能直接赋值，直接替换容器会抛出奇怪的绑定异常
                {
                    try
                    {
                        galgame.Tags.Value ??= new ObservableCollection<string>(); //不应该发生
                        galgame.Tags.Value.SyncCollection(tmp.Tags.Value);
                    }
                    catch (COMException)
                    {
                        //可能会在某些界面触发ComException（怀疑是框架bug），但不影响正常赋值，暂时忽略
                    }
                }
                galgame.ReleaseDate.Value = tmp.ReleaseDate.Value;
                if (tmp.RelatedGames.Count > 0)
                    galgame.RelatedGames = tmp.RelatedGames;
            }
            if (type.HasFlag(GameParseType.Character))
            {
                MergeCharacterLinks(galgame.Characters, tmp.Characters);
                galgame.Characters = tmp.Characters;
            }
            if (type.HasFlag(GameParseType.Image))
            {
                // ReSharper disable once SuspiciousTypeConversion.Global
                HttpClient? client = phraser is IHttpClientProvider provider ? provider.HttpClient : null;
                await Task.Delay(20);
                _bus.Send(new GalgameParsingEventArgs(galgame, "GalgameCollectionService_ParseAsync_GettingImg".GetLocalized()));
                galgame.ImageUrl = tmp.ImageUrl;
                var oldImg = galgame.ImagePath.Value;
                var newImg = await DownloadHelper.DownloadAndSaveImageWithDiffThread(galgame.ImageUrl,
                    fileNameWithoutExtension: $"{galgame.Name.Value ?? string.Empty}_{DateTime.Now.ToUnixTime()}_cover",
                    client: client);
                for (var i = 0; i < tmp.AlternateImageUrls.Count && string.IsNullOrEmpty(newImg); i++)
                    newImg = await DownloadHelper.DownloadAndSaveImageWithDiffThread(tmp.AlternateImageUrls[i],
                        fileNameWithoutExtension: $"{galgame.Name.Value ?? string.Empty}_{DateTime.Now.ToUnixTime()}_cover",
                        client: client);
                galgame.ImagePath.Value = newImg ?? oldImg;
                if (File.Exists(oldImg) && oldImg != galgame.ImagePath.Value) File.Delete(oldImg);
            }
            galgame.LastFetchInfoTime = DateTime.Now;
        });

        await ComplementFromSecondarySourceAsync(galgame, phraser.GetPhraseType(), type);
        return true;
    }

    internal async Task ComplementFromSecondarySourceAsync(Galgame galgame, RssType primaryRss, GameParseType type)
    {
        if (primaryRss is not (RssType.Bangumi or RssType.Vndb)) return;
        bool checkGameInfo = type.HasFlag(GameParseType.GameInfo);
        bool checkCharacters = type.HasFlag(GameParseType.Character);
        if (!checkGameInfo && !checkCharacters) return;

        RssType secondaryRss = primaryRss == RssType.Bangumi ? RssType.Vndb : RssType.Bangumi;
        try
        {
            if (string.IsNullOrWhiteSpace(ExternalWebsiteHelper.GetIdSafely(galgame.Ids, RssType.Bangumi)) ||
                string.IsNullOrWhiteSpace(ExternalWebsiteHelper.GetIdSafely(galgame.Ids, RssType.Vndb)))
            {
                PotatoDBMapper.Models.MapModel? map = await PhraseHelper.TryGetMapAsync(galgame);
                if (map is not null)
                {
                    if (map.VndbId > 0 && string.IsNullOrWhiteSpace(ExternalWebsiteHelper.GetIdSafely(galgame.Ids, RssType.Vndb)))
                        galgame.Ids = ExternalWebsiteHelper.SetId(galgame.Ids, RssType.Vndb, map.VndbId.ToString());
                    if (map.BgmId > 0 && map.BgmSimilarity >= PhraseHelper.MinSimilarity &&
                        string.IsNullOrWhiteSpace(ExternalWebsiteHelper.GetIdSafely(galgame.Ids, RssType.Bangumi)))
                        galgame.Ids = ExternalWebsiteHelper.SetId(galgame.Ids, RssType.Bangumi, map.BgmId.ToString());
                }
            }
        }
        catch (Exception e)
        {
            _infoService.Log(InfoBarSeverity.Warning,
                $"Offline ID mapping failed while complementing {galgame.Name.Value}: {PhraserDiagnostics.Describe(e)}");
        }

        string? secondaryId = ExternalWebsiteHelper.GetIdSafely(galgame.Ids, secondaryRss);
        if (string.IsNullOrWhiteSpace(secondaryId) || secondaryId == "-1") return;
        if (!MetadataComplementHelper.HasMissingGameOrCharacterFields(galgame, checkGameInfo, checkCharacters)) return;
        if (!PhraserList.TryGetValue((int)secondaryRss, out IGalInfoPhraser? secondaryPhraser)) return;

        try
        {
            Galgame probe = new()
            {
                RssType = secondaryRss,
                Ids = (string?[])galgame.Ids.Clone(),
            };
            probe.Name.Value = galgame.Name.Value;
            Galgame? secondary = await secondaryPhraser.GetGalgameInfo(probe);
            if (secondary is null) return;

            int merged = 0;
            await UiThreadInvokeHelper.InvokeAsync(() =>
            {
                merged = MetadataComplementHelper.MergeMissingGameInfo(galgame, secondary, checkGameInfo, checkCharacters);
            });
            if (merged > 0)
            {
                _infoService.Log(InfoBarSeverity.Informational,
                    $"Complemented {merged} missing field(s) for \"{galgame.Name.Value}\" from {secondaryRss}.");
            }
        }
        catch (Exception e)
        {
            _infoService.Log(InfoBarSeverity.Warning,
                $"Failed to complement \"{galgame.Name.Value}\" from {secondaryRss}: {PhraserDiagnostics.Describe(e)}");
        }
    }

    /// <summary>
    /// 下载某个游戏的游玩状态
    /// </summary>
    /// <param name="galgame">游戏</param>
    /// <param name="source">下载源</param>
    /// <returns>(下载结果，结果解释)</returns>
    public async Task<(GalStatusSyncResult, string)> DownLoadPlayStatusAsync(Galgame galgame, RssType source)
    {
        if (PhraserList[(int)source] is IGalStatusSync galStatusSync)
            return await galStatusSync.DownloadAsync(galgame);
        return (GalStatusSyncResult.Other, "这个数据源不支持同步游玩状态");
    }

    /// <summary>
    /// 从某个信息源下载所有游戏的游玩状态
    /// </summary>
    /// <param name="source">信息源</param>
    /// <returns>(结果，结果解释)</returns>
    public async Task<(GalStatusSyncResult ,string)> DownloadAllPlayStatus(RssType source)
    {
        var msg = string.Empty;
        GalStatusSyncResult result = GalStatusSyncResult.Other;
        IGalInfoPhraser phraser = PhraserList[(int)source];
        if (phraser is IGalStatusSync sync)
            (result, msg) = await sync.DownloadAllAsync(_galgames);
        await SaveGalgamesAsync();
        return (result, msg);
    }

    /// <summary>
    /// 刷新显示列表
    /// </summary>
    public void RefreshDisplay()
    {
    }

    /// <summary>
    /// 向信息源上传游玩状态
    /// </summary>
    /// <param name="galgame">要同步的游戏</param>
    /// <param name="rssType">信息源</param>
    /// <returns>(上传结果， 结果解释)</returns>
    /// <exception cref="NotSupportedException">若信息源没有实现IGalStatusSync，则抛此异常</exception>
    public async Task<(GalStatusSyncResult, string)> UploadPlayStatusAsync(Galgame galgame, RssType rssType)
    {
        IGalInfoPhraser phraser = PhraserList[(int)rssType];
        if (phraser is IGalStatusSync syncer)
            return await syncer.UploadAsync(galgame);
        throw new NotSupportedException("这个数据源不支持同步游玩状态");
    }

    /// <summary>
    /// 获取所有galgame
    /// </summary>
    public ObservableCollection<Galgame> Galgames => _galgames;

    /// <summary>
    /// 获取搜索建议
    /// </summary>
    /// <param name="current">当前文本串</param>
    /// <param name="searchName">是否包括游戏名的搜索建议</param>
    /// <param name="searchDeveloper">是否包括开发商搜索建议</param>
    /// <param name="searchTag">是否包括Tag搜索建议</param>
    /// <param name="searchChineseName">是否包括中文名搜索建议</param>
    /// <param name="searchOriginalName">是否包括游戏原名搜索建议</param>
    /// <returns>搜索建议，若没有则返回空List</returns>
    public async Task<List<string>> GetSearchSuggestions(string current, bool searchName = true,
        bool searchDeveloper = true, bool searchTag = true, bool searchChineseName = true, bool searchOriginalName = true)
    {
        return await Task.Run(() => BuildSearchSuggestions(current, searchName, searchDeveloper, searchTag,
            searchChineseName, searchOriginalName));
    }

    public Galgame? GetGalgameFromUid(GalgameUid? uid, GalgameUidFetchMode mode = GalgameUidFetchMode.Same)
    {
        if (uid is null) return null;
        if (mode == GalgameUidFetchMode.Same)
            return _lookupIndex.GetGalgameFromUidSame(uid);
        if (mode == GalgameUidFetchMode.MaxSimilarity)
        {
            var max = 0;
            Galgame? result = null;
            foreach(Galgame g in _galgames)
                if (g.Uid.Similarity(uid) > max)
                {
                    result = g;
                    max = g.Uid.Similarity(uid);
                }
            return result;
        }
        return null;
    }

    public Galgame? GetGalgameFromUuid(Guid? uuid)
    {
        if (uuid is null) return null;
        lock (_gamePersistenceLock)
            return _gamesByUuid.TryGetValue(uuid.Value, out List<Galgame>? games) ? games[0] : null;
    }

    private void HandleGamesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        lock (_gamePersistenceLock)
        {
            _lookupIndex.OnCollectionChanged(args);
            switch (args.Action)
            {
                case NotifyCollectionChangedAction.Add:
                    if (args.NewItems is not null)
                        foreach (Galgame game in args.NewItems.OfType<Galgame>())
                            AddToUuidIndex(game);
                    break;
                case NotifyCollectionChangedAction.Remove:
                    if (args.OldItems is not null)
                        foreach (Galgame game in args.OldItems.OfType<Galgame>())
                            RemoveFromUuidIndex(game);
                    break;
                case NotifyCollectionChangedAction.Replace:
                    if (args.OldItems is not null)
                        foreach (Galgame game in args.OldItems.OfType<Galgame>())
                            RemoveFromUuidIndex(game);
                    if (args.NewItems is not null)
                        foreach (Galgame game in args.NewItems.OfType<Galgame>())
                            AddToUuidIndex(game);
                    break;
                case NotifyCollectionChangedAction.Move:
                case NotifyCollectionChangedAction.Reset:
                    RebuildUuidIndex();
                    break;
            }
        }
    }

    private void RebuildUuidIndex()
    {
        _gamesByUuid.Clear();
        foreach (Galgame game in _galgames)
            AddToUuidIndex(game);
    }

    private void AddToUuidIndex(Galgame game)
    {
        if (!_gamesByUuid.TryGetValue(game.Uuid, out List<Galgame>? games))
        {
            games = [];
            _gamesByUuid.Add(game.Uuid, games);
        }
        games.Add(game);
    }

    private void RemoveFromUuidIndex(Galgame game)
    {
        if (!_gamesByUuid.TryGetValue(game.Uuid, out List<Galgame>? games)) return;
        games.Remove(game);
        if (games.Count == 0)
            _gamesByUuid.Remove(game.Uuid);
    }

    public Galgame? GetGalgameFromId(string? id, RssType rssType)
    {
        return _lookupIndex.GetGalgameFromId(id, rssType);
    }

    public Galgame? GetGalgameFromName(string? name)
    {
        return _lookupIndex.GetGalgameFromName(name);
    }

    public Task SaveGalgamesAsync()
    {
        lock (_gamePersistenceLock)
        {
            Task task = SaveAllGamesDocumentAsync(_gameWriteTail);
            _gameWriteTail = task;
            return task;
        }
    }

    private async Task SaveAllGamesDocumentAsync(Task previous)
    {
        try
        {
            await previous.ConfigureAwait(false);
        }
        catch (Exception)
        {
            // 前序保存失败不应阻断整体保存
        }
        await Task.Run(() =>
        {
            lock (_gamePersistenceLock)
            {
                List<Galgame> gamesToSave = _galgames
                    .Where(CanPersistGameLocked)
                    .ToList();
                List<BsonDocument> documents = gamesToSave
                    .Select(game => ManagedPathHelper.ToStorageDocument(game, AppStoragePaths.LocalDataPath))
                    .ToList();
                _rawDbSet.Upsert(documents);
                _lookupIndex.RefreshAll();
            }
        }).ConfigureAwait(false);
    }

    public async Task SaveGalgameAsync(Galgame galgame)
    {
        Task writeTask;
        lock (_gamePersistenceLock)
        {
            _lookupIndex.RefreshGame(galgame);
            if (!CanPersistGameLocked(galgame)) return;
            BsonDocument document = ManagedPathHelper.ToStorageDocument(galgame, AppStoragePaths.LocalDataPath);
            writeTask = PersistGameDocumentAsync(_gameWriteTail, galgame, document);
            _gameWriteTail = writeTask;
        }
        // 在调用线程完成元数据来源枚举/快照，再等待后台写盘
        Task metaTask = SaveMetaAsync(galgame);
        await Task.WhenAll(writeTask, metaTask);
    }

    private async Task PersistGameDocumentAsync(Task previous, Galgame galgame, BsonDocument document)
    {
        try
        {
            await previous.ConfigureAwait(false);
        }
        catch (Exception)
        {
            // 前序保存失败不应阻断后续同游戏保存
        }
        await Task.Run(() =>
        {
            lock (_gamePersistenceLock)
            {
                if (!CanPersistGameLocked(galgame)) return;
                _rawDbSet.Upsert(document);
            }
        }).ConfigureAwait(false);
    }

    private bool IsCurrentGameInstance(Galgame galgame)
    {
        lock (_gamePersistenceLock)
        {
            if (_removedGameInstances.TryGetValue(galgame, out _)) return false;
            return _galgames.Any(current => ReferenceEquals(current, galgame));
        }
    }

    private bool CanPersistGameLocked(Galgame galgame)
    {
        if (_removedGameInstances.TryGetValue(galgame, out _)) return false;
        Galgame? current = _gamesByUuid.TryGetValue(galgame.Uuid, out List<Galgame>? games) ? games[0] : null;
        return current is null || ReferenceEquals(current, galgame);
    }

    private sealed class RemovedGameMarker;

    public Task SaveGalgameMetaAsync(Galgame galgame, GalgameSourceBase? targetSource = null)
    {
        if (targetSource is null) return SaveMetaAsync(galgame);
        if (!targetSource.Contain(galgame))
            throw new PvnException($"{targetSource.Name} does not contain {galgame.Name.Value}");
        return SourceServiceFactory.GetSourceService(targetSource.SourceType).SaveMetaAsync(galgame, targetSource);
    }

    /// <summary>
    /// 保存galgame的信息备份（包括meta.json和封面图）
    /// </summary>
    /// <param name="galgame"></param>
    private async Task SaveMetaAsync(Galgame galgame)
    {
        IEnumerable<GalgameSourceType> types = galgame.Sources.Select(s => s.SourceType)
            .Where(t => t != GalgameSourceType.Virtual).Distinct();
        List<(Task, GalgameSourceType)> tasks = new();
        foreach (GalgameSourceType type in types)
            tasks.Add((SourceServiceFactory.GetSourceService(type).SaveMetaAsync(galgame), type));
        foreach ((Task, GalgameSourceType) t in tasks)
        {
            try
            {
                await t.Item1;
            }
            catch (Exception e)
            {
                _infoService.Event(EventType.GalgameEvent, InfoBarSeverity.Warning,
                    "GalgameCollectionService_BackupMetaFailed".GetLocalized(galgame.Name.Value
                                                                             ?? string.Empty, t.Item2.ToString()), e);
            }
        }
    }

    /// <summary>
    /// 保存所有galgame的信息备份（包括meta.json和封面图）
    /// </summary>
    public async Task SaveAllMetaAsync()
    {
        foreach (Galgame galgame in _galgames)
        {
            MetaSavedEvent?.Invoke(galgame);
            await SaveMetaAsync(galgame);
        }
    }

    /// <summary>
    /// 获取并设置指定安装实例的可执行文件。
    /// </summary>
    /// <param name="galgame">逻辑游戏</param>
    /// <param name="installation">目标安装实例</param>
    /// <returns>可执行文件地址，如果用户取消或找不到可执行文件则返回null</returns>
    public async Task<string?> GetGalgameExeAsync(Galgame galgame, GalgameAndPath installation)
    {
        if (!installation.IsLocalInstallation || !Directory.Exists(installation.Path)) return null;
        installation.LocalConfig ??= new LocalInstallationConfig();
        List<string> exes = galgame.GetExesAndBats(installation);
        switch (exes.Count)
        {
            case 0:
            {
                ContentDialog dialog = new()
                {
                    XamlRoot = App.MainWindow!.Content.XamlRoot,
                    RequestedTheme = App.MainWindow?.Content is Microsoft.UI.Xaml.FrameworkElement element ? element.RequestedTheme : Microsoft.UI.Xaml.ElementTheme.Default,
                    Title = "Error".GetLocalized(),
                    Content = "GalgameCollectionService_NotExeFounded".GetLocalized(),
                    PrimaryButtonText = "Yes".GetLocalized()
                };
                await dialog.ShowAsync();
                return null;
            }
            case 1:
                installation.LocalConfig.ExePath = exes[0];
                break;
            default:
            {
                SelectFileDialog dialog = new(installation.Path, new[] {".exe", ".bat", ".lnk"},
                    "GalgameCollectionService_SelectExe".GetLocalized(), false);
                await dialog.ShowAsync();
                if (dialog.SelectedFilePath == null) return null;
                installation.LocalConfig.ExePath = dialog.SelectedFilePath;
                break;
            }
        }
        if (installation.Source is not null) _galSrcService.Save(installation.Source);
        return installation.LocalConfig.ExePath;
    }

    /// <summary>
    /// 从设置中读取bangumi的设置
    /// </summary>
    private async Task<BgmPhraserData> GetBgmData()
    {
        BgmPhraserData data = new()
        {
            Token = (await LocalSettingsService.ReadSettingAsync<BgmAccount>(KeyValues.BangumiAccount))?.BangumiAccessToken ?? ""
        };
        return data;
    }

    /// <summary>
    /// 从设置中读取Vndb的设置
    /// </summary>
    private async Task<VndbPhraserData> GetVndbData()
    {
        LanguageEnum language = LocalSettingsService.ReadSettingAsync<LanguageEnum>(KeyValues.Language).Result;
        var isChineseCulture = language == LanguageEnum.ChineseSimplified ||
                                (language == LanguageEnum.Auto &&
                                 System.Globalization.CultureInfo.CurrentUICulture.Name.StartsWith("zh"));

        var translateTags = await LocalSettingsService.ReadSettingAsync<bool>(KeyValues.VndbTranslateTags);
        var censorTags = await LocalSettingsService.ReadSettingAsync<bool>(KeyValues.VndbCensorTags);
        var removeSpoilerTags = await LocalSettingsService.ReadSettingAsync<bool>(KeyValues.VndbRemoveSpoilerTags);

        VndbPhraserData data = new()
        {
            Token = (await LocalSettingsService.ReadSettingAsync<VndbAccount>(KeyValues.VndbAccount))?.Token,
            IsChineseCulture = isChineseCulture,
            TranslateTags = translateTags,
            CensorTags = censorTags,
            RemoveSpoilerTags = removeSpoilerTags
        };
        return data;
    }

    private RssType ResolvePhraserType(RssType candidate)
    {
        if (PhraserList.ContainsKey((int)candidate)) return candidate;
        // 兼容旧存档里保存的 Mixed/Ymgal/Cngal/Steam/Hikarinagi/None 值。
        return PhraserList.ContainsKey((int)RssType.Bangumi) ? RssType.Bangumi : RssType.Vndb;
    }

    private async Task OnSettingChanged(string key)
    {
        switch (key)
        {
            case KeyValues.BangumiAccount:
                PhraserList[(int)RssType.Bangumi].UpdateData(await GetBgmData());
                break;
            case KeyValues.VndbAccount:
                PhraserList[(int)RssType.Vndb].UpdateData(await GetVndbData());
                break;
            case KeyValues.VndbTranslateTags:
            case KeyValues.VndbCensorTags:
            case KeyValues.VndbRemoveSpoilerTags:
                PhraserList[(int)RssType.Vndb].UpdateData(await GetVndbData());
                break;
        }
    }

    private async void OnPluginLoaded(object recipient, PluginLoadArgs message)
    {
        try
        {
            // ReSharper disable once SuspiciousTypeConversion.Global
            if (message.Plugin is IParserProvider provider)
            {
                IGalInfoPhraser parser = provider.GetPhraser();
                RssType type = parser.GetPhraseType();
                PhraserList[(int)type] = parser;
                EnumExtension.Register(type.GetType(), (int)type, provider.ParserName);
            }

            // 插件加载后（可能包含网络代理插件注册了 DefaultProxy），刷新内置 Bangumi 数据源以应用最新代理
            PhraserList[(int)RssType.Bangumi].UpdateData(await GetBgmData());
        }
        catch (Exception e)
        {
            _infoService.DeveloperEvent(e: e);
        }
    }

    #region UPGRADE
    /// <summary>
    /// 升级存储格式到LiteDB
    /// </summary>
    /// <returns></returns>
    private async Task UpgradeToLiteDb()
    {
        LocalSettingStatus status = await LocalSettingsService.ReadSettingAsync<LocalSettingStatus>(KeyValues.DataStatus, true) ?? new();
        if (status.GameLiteDbUpgrade) return;
        try
        {
            foreach (Galgame game in _galgames)
                _rawDbSet.Upsert(ManagedPathHelper.ToStorageDocument(game, AppStoragePaths.LocalDataPath));
            await LocalSettingsService.SaveSettingAsync(KeyValues.DataStatus, status, true);
            await LocalSettingsService.RemoveSettingAsync(KeyValues.Galgames, true); //先保存标识再删除，防止删除出错导致读取继续使用旧json方案
        }
        catch (Exception e)
        {
            _infoService.Event(EventType.UpgradeError, InfoBarSeverity.Warning, "GalgameCollectionService_UpgradeToLiteDB_Failed".GetLocalized(), e);
        }
        status.GameLiteDbUpgrade = true;
    }

    #endregion

    private async Task ImportAsync()
    {
        LocalSettingStatus? status =
            await LocalSettingsService.ReadSettingAsync<LocalSettingStatus>(KeyValues.DataStatus, true);
        if (status?.ImportGalgame is not false) return;
        foreach (Galgame game in await LocalSettingsService.ReadSettingAsync<List<Galgame>>
                     (KeyValues.Galgames, true) ?? [])
            _galgames.Add(game);
        foreach (Galgame game in _galgames)
        {
            game.ImagePath.ForceSet(await LocalSettingsService.GetImageFromImportAsync(game.ImagePath.Value));
            game.HeaderImagePath.ForceSet(await LocalSettingsService.GetImageFromImportAsync(game.HeaderImagePath.Value));
            foreach (GalgameCharacter character in game.Characters)
            {
                character.ImagePath = (await LocalSettingsService.GetImageFromImportAsync(character.ImagePath))!;
                character.PreviewImagePath =
                    (await LocalSettingsService.GetImageFromImportAsync(character.PreviewImagePath))!;
            }
        }
        status.ImportGalgame = true;
        await LocalSettingsService.SaveSettingAsync(KeyValues.DataStatus, status, true);
        await SaveGalgamesAsync();
        _galgames.Clear(); //只是为了保存临时借用数组，还原回之前的状态（全空）
    }
}
