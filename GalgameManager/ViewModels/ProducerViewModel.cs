using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Diagnostics;
using Windows.System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GalgameManager.Contracts.Phrase;
using GalgameManager.Contracts.Services;
using GalgameManager.Contracts.ViewModels;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Helpers.API.Bgm;
using GalgameManager.Helpers.Phrase;
using GalgameManager.Models;
using GalgameManager.Models.Filters;
using Microsoft.UI.Xaml.Controls;

namespace GalgameManager.ViewModels;

public partial class ProducerViewModel : ObservableRecipient, INavigationAware
{
    private const int InitialOtherWorkCount = 12;
    private const int OtherWorkPageSize = 24;
    private static readonly ConcurrentDictionary<Guid, byte> FailedBgmLookupCategoryIds = new();
    private readonly INavigationService _navigationService;
    private readonly IFilterService _filterService;
    private readonly IGalgameCollectionService? _galgameCollectionService;
    private readonly ICategoryService? _categoryService;
    private readonly IInfoService? _infoService;
    private int _bangumiResolutionVersion;
    private int _otherWorksLoadVersion;
    private List<StaffExternalGameWork> _allOtherWorks = [];
    private List<PersonSubjectDto>? _lastRawSubjects;
    private Category? _lastRawSubjectsCategory;
    private int _shownOtherWorkCount = InitialOtherWorkCount;
    internal Func<Category, Producer?, Task<int?>>? BangumiIdResolver { get; set; }
    internal string? WorksCacheFolderOverride { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Games))]
    private Category? _category;

    [ObservableProperty] private Producer? _producer;
    [ObservableProperty] private string _displayName = string.Empty;
    [ObservableProperty] private string _imagePath = string.Empty;
    [ObservableProperty] private string _latinName = string.Empty;
    [ObservableProperty] private string _aliases = string.Empty;
    [ObservableProperty] private string _website = string.Empty;
    [ObservableProperty] private string _description = string.Empty;
    [ObservableProperty] private bool _hasProducerInfo;
    [ObservableProperty] private bool _isLoadingOtherWorks;
    [ObservableProperty] private bool _hasOtherWorksLoadFailed;
    [ObservableProperty] private string _statusMessage = string.Empty;
    [ObservableProperty] private bool _isEditingExternalIds;
    [ObservableProperty] private string _editableBangumiId = string.Empty;
    [ObservableProperty] private string _editableVndbId = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasExternalIdError))]
    private string _externalIdError = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWebsite))]
    private Uri? _websiteUri;

    public ExternalWebsiteState ExternalWebsites { get; } = new();

    public Uri? BgmUri
    {
        get => ExternalWebsites.BgmUri;
        set => ExternalWebsites.BgmUri = value;
    }

    public Uri? VndbUri
    {
        get => ExternalWebsites.VndbUri;
        set => ExternalWebsites.VndbUri = value;
    }

    public List<Galgame> Games => Category?.GalgamesX ?? [];
    public ObservableCollection<StaffExternalGameWork> VisibleOtherWorks { get; } = [];
    public bool HasOtherWorks => VisibleOtherWorks.Count > 0;
    public bool HasMoreOtherWorks => _allOtherWorks.Count > VisibleOtherWorks.Count;
    public bool CanShowAllOtherWorks => _allOtherWorks.Count - VisibleOtherWorks.Count > OtherWorkPageSize;
    public string ShowMoreWorksLabel =>
        string.Format("StaffPage_ShowMoreWorks".GetLocalized(), _allOtherWorks.Count - VisibleOtherWorks.Count);
    public bool HasWebsite => WebsiteUri is not null;
    public bool CanOpenInBgm => ExternalWebsites.CanOpenInBgm;
    public bool CanOpenInVndb => ExternalWebsites.CanOpenInVndb;
    public bool CanOpenInExternalWebsite => ExternalWebsites.CanOpenInExternalWebsite;
    public bool CanOpenInMultipleWebsites => ExternalWebsites.CanOpenInMultipleWebsites;
    public bool ShowSingleBgmButton => ExternalWebsites.ShowSingleBgmButton;
    public bool ShowSingleVndbButton => ExternalWebsites.ShowSingleVndbButton;
    public string OpenInBgmLabel => ExternalWebsites.OpenInBgmLabel;
    public string OpenInVndbLabel => ExternalWebsites.OpenInVndbLabel;
    public IAsyncRelayCommand OpenInBgmCommand => ExternalWebsites.OpenInBgmCommand;
    public IAsyncRelayCommand OpenInVndbCommand => ExternalWebsites.OpenInVndbCommand;
    public string BangumiId => ExternalWebsiteHelper.GetIdSafely(Category?.Ids, RssType.Bangumi) ?? "-";
    public string VndbId
    {
        get
        {
            string? manualId = ExternalWebsiteHelper.GetIdSafely(Category?.Ids, RssType.Vndb);
            if (!string.IsNullOrWhiteSpace(manualId)) return manualId;
            return string.IsNullOrWhiteSpace(Producer?.Id) ? "-" : Producer.Id;
        }
    }
    public bool HasVndbProducerFallback =>
        string.IsNullOrWhiteSpace(ExternalWebsiteHelper.GetIdSafely(Category?.Ids, RssType.Vndb))
        && !string.IsNullOrWhiteSpace(Producer?.Id);
    public bool HasExternalIdError => !string.IsNullOrEmpty(ExternalIdError);
    public string VndbFallbackHint => "ExternalId_VndbFallbackHint".GetLocalized();
    public string CancelLabel => "Cancel".GetLocalized();

    public ProducerViewModel(
        INavigationService navigationService,
        IFilterService filterService,
        IGalgameCollectionService? galgameCollectionService = null,
        ICategoryService? categoryService = null,
        IInfoService? infoService = null)
    {
        _navigationService = navigationService;
        _filterService = filterService;
        _galgameCollectionService = galgameCollectionService;
        _categoryService = categoryService;
        _infoService = infoService;
    }

    public void OnNavigatedTo(object parameter)
    {
        if (parameter is not Category category)
        {
            Debug.Assert(false, "Invalid navigation parameter");
            return;
        }

        IsEditingExternalIds = false;
        ExternalIdError = string.Empty;
        Category = category;
        Producer = ProducerDataHelper.FindUniqueByName(category.Name);
        DisplayName = Producer?.Name ?? category.Name;
        ImagePath = category.ImagePath;
        LatinName = Producer?.Latin ?? string.Empty;
        Aliases = Producer is null ? string.Empty : string.Join(", ", Producer.Alias);
        Website = Producer?.Website ?? string.Empty;
        WebsiteUri = CreateWebsiteUri(Website);
        RefreshExternalWebsites();
        Description = Producer?.Description ?? string.Empty;
        HasProducerInfo = Producer is not null;
        StatusMessage = HasProducerInfo ? string.Empty : "ProducerPage_NoMatchingInfo".GetLocalized();
        ResetOtherWorks();

        if (BgmUri is null)
            _ = ResolveMissingBangumiIdAsync(category, Producer);
        else
            _ = LoadOtherWorksAsync(category, forceRefresh: false);
    }

    public void OnNavigatedFrom()
    {
    }

    internal async Task ResolveMissingBangumiIdAsync(Category category, Producer? producer)
    {
        if (FailedBgmLookupCategoryIds.ContainsKey(category.Id)) return;
        int resolutionVersion = Volatile.Read(ref _bangumiResolutionVersion);
        Func<Category, Producer?, Task<int?>>? resolver = GetBangumiIdResolver();
        if (resolver is null) return;

        bool shouldLoadWorks = false;
        try
        {
            var resolvedId = await resolver(category, producer);
            if (resolvedId is null or <= 0)
            {
                FailedBgmLookupCategoryIds.TryAdd(category.Id, 0);
                return;
            }

            if (resolutionVersion != Volatile.Read(ref _bangumiResolutionVersion)
                || !string.IsNullOrWhiteSpace(ExternalWebsiteHelper.GetIdSafely(category.Ids, RssType.Bangumi)))
                return;

            category.Ids = ExternalWebsiteHelper.SetId(category.Ids, RssType.Bangumi, resolvedId.Value.ToString());
            _categoryService?.Save(category: category);
            if (ReferenceEquals(Category, category))
            {
                RefreshExternalWebsites();
                shouldLoadWorks = true;
            }
        }
        catch (Exception)
        {
            // 按需补全失败时保留当前可用外链，避免打断详情页浏览。
        }

        if (shouldLoadWorks && ReferenceEquals(Category, category))
            await LoadOtherWorksAsync(category, forceRefresh: false);
    }

    private Func<Category, Producer?, Task<int?>>? GetBangumiIdResolver()
    {
        if (BangumiIdResolver is not null) return BangumiIdResolver;
        if (_galgameCollectionService?.PhraserList.TryGetValue((int)RssType.Bangumi, out IGalInfoPhraser? phraser) == true
            && phraser is BgmPhraser bgmPhraser)
            return bgmPhraser.ResolveDeveloperIdAsync;
        return null;
    }

    [RelayCommand]
    private void EditExternalIds()
    {
        EditableBangumiId = ExternalWebsiteHelper.GetIdSafely(Category?.Ids, RssType.Bangumi) ?? string.Empty;
        EditableVndbId = ExternalWebsiteHelper.GetIdSafely(Category?.Ids, RssType.Vndb) ?? string.Empty;
        ExternalIdError = string.Empty;
        IsEditingExternalIds = true;
    }

    [RelayCommand]
    private void SaveExternalIds()
    {
        if (Category is null) return;

        if (!ExternalWebsiteHelper.TryParseExternalId(EditableBangumiId, ExternalIdKind.BangumiPerson,
                out string? bangumiId, out _))
        {
            ShowExternalIdError("ExternalId_InvalidBangumi");
            return;
        }
        if (!ExternalWebsiteHelper.TryParseExternalId(EditableVndbId, ExternalIdKind.VndbProducer,
                out string? vndbId, out _))
        {
            ShowExternalIdError("ExternalId_InvalidVndb");
            return;
        }

        int? previousBangumiId = ExternalWebsiteHelper.TryParseBangumiId(
            ExternalWebsiteHelper.GetIdSafely(Category.Ids, RssType.Bangumi));
        Interlocked.Increment(ref _bangumiResolutionVersion);
        Category.Ids = ExternalWebsiteHelper.SetId(Category.Ids, RssType.Bangumi, bangumiId);
        Category.Ids = ExternalWebsiteHelper.SetId(Category.Ids, RssType.Vndb, vndbId);
        _categoryService?.Save(category: Category);
        RefreshExternalWebsites();
        ExternalIdError = string.Empty;
        IsEditingExternalIds = false;

        int? newBangumiId = ExternalWebsiteHelper.TryParseBangumiId(bangumiId);
        if (previousBangumiId != newBangumiId)
        {
            ResetOtherWorks();
            if (newBangumiId is not null)
                _ = LoadOtherWorksAsync(Category, forceRefresh: false);
        }
    }

    [RelayCommand]
    private void CancelEditExternalIds()
    {
        ExternalIdError = string.Empty;
        IsEditingExternalIds = false;
    }

    private void RefreshExternalWebsites()
    {
        ExternalWebsites.SetUris(
            ExternalWebsiteHelper.TryGetCategoryBangumiUri(Category),
            ExternalWebsiteHelper.TryGetCategoryVndbUri(Category, Producer));
        OnPropertyChanged(nameof(BangumiId));
        OnPropertyChanged(nameof(VndbId));
        OnPropertyChanged(nameof(HasVndbProducerFallback));
    }

    private void ShowExternalIdError(string resourceKey)
    {
        ExternalIdError = resourceKey.GetLocalized();
        _infoService?.Info(InfoBarSeverity.Warning, msg: ExternalIdError);
    }

    [RelayCommand]
    private void NaviToGame(Galgame? game)
    {
        if (game is null) return;
        NavigationHelper.NavigateToGalgamePage(_navigationService, new GalgamePageParameter { Galgame = game });
    }

    [RelayCommand]
    private void NaviToHome()
    {
        if (Category is null) return;
        NavigationHelper.NavigateToHomePage(_navigationService, _filterService, [new CategoryFilter(Category)]);
    }

    [RelayCommand]
    private async Task OpenOtherWorkAsync(StaffExternalGameWork? work)
    {
        if (work is null) return;
        if (work.LocalGame is not null)
        {
            NavigationHelper.NavigateToGalgamePage(_navigationService,
                new GalgamePageParameter { Galgame = work.LocalGame });
            return;
        }
        if (work.ExternalUri is not null)
            await Launcher.LaunchUriAsync(work.ExternalUri);
    }

    [RelayCommand]
    private void ShowMoreWorks()
    {
        _shownOtherWorkCount += OtherWorkPageSize;
        ApplyVisibleOtherWorks();
    }

    [RelayCommand]
    private void ShowAllWorks()
    {
        _shownOtherWorkCount = _allOtherWorks.Count;
        ApplyVisibleOtherWorks();
    }

    [RelayCommand]
    private async Task ReloadOtherWorkCoverAsync(StaffExternalGameWork? work)
    {
        if (Category is null || _galgameCollectionService is null || work is null || work.IsInLibrary) return;
        if (ExternalWebsiteHelper.TryParseBangumiId(work.BangumiId) is not { } subjectId) return;
        if (GetBgmPhraser() is not { } bgmPhraser) return;

        Category targetCategory = Category;
        string? previousPath = work.ResolvedImageUrl;
        work.ResolvedImageUrl = null;
        string cacheFolder = ExternalCoverCache.GetDefaultCacheFolder();

        bool succeeded = await ExternalWorkCoverLoader.DownloadAndApplyCoverAsync(
            bgmPhraser, work, subjectId, cacheFolder, forceRefresh: true,
            () => ReferenceEquals(Category, targetCategory));
        if (!succeeded && ReferenceEquals(Category, targetCategory))
        {
            work.ResolvedImageUrl = previousPath;
            _infoService?.Info(InfoBarSeverity.Warning, msg: "StaffPage_ReloadCoverFailed".GetLocalized());
        }
    }

    [RelayCommand]
    private async Task AddOtherWorkAsVirtualGameAsync(StaffExternalGameWork? work)
    {
        if (_galgameCollectionService is null || work is null || !work.CanAddAsVirtualGame) return;
        await ExternalVirtualGameHelper.AddOrFindVirtualGameAsync(
            _galgameCollectionService,
            _infoService,
            new ExternalGameWorkRef(work.Name, work.NameCn, work.BangumiId, null),
            onGameAvailable: game => work.LocalGame = game,
            onMetadataUpdated: _ => work.RefreshLocalGameCover());
    }

    private void ResetOtherWorks()
    {
        Interlocked.Increment(ref _otherWorksLoadVersion);
        _allOtherWorks = [];
        _lastRawSubjects = null;
        _lastRawSubjectsCategory = null;
        _shownOtherWorkCount = InitialOtherWorkCount;
        VisibleOtherWorks.Clear();
        IsLoadingOtherWorks = false;
        HasOtherWorksLoadFailed = false;
        NotifyOtherWorkProperties();
    }

    private void NotifyOtherWorkProperties()
    {
        OnPropertyChanged(nameof(HasOtherWorks));
        OnPropertyChanged(nameof(HasMoreOtherWorks));
        OnPropertyChanged(nameof(CanShowAllOtherWorks));
        OnPropertyChanged(nameof(ShowMoreWorksLabel));
    }

    private BgmPhraser? GetBgmPhraser() =>
        _galgameCollectionService?.PhraserList.TryGetValue((int)RssType.Bangumi, out IGalInfoPhraser? raw) == true
        && raw is BgmPhraser bgmPhraser
            ? bgmPhraser
            : null;

    [RelayCommand]
    private Task RetryLoadOtherWorksAsync() => LoadOtherWorksAsync(Category, forceRefresh: true);

    private string GetWorksCacheFolder() =>
        WorksCacheFolderOverride ?? ExternalPersonWorksCache.GetDefaultCacheFolder();

    internal async Task LoadOtherWorksAsync(Category? targetCategory, bool forceRefresh)
    {
        if (targetCategory is null || _galgameCollectionService is null) return;
        int? bgmPersonId = ExternalWebsiteHelper.TryParseBangumiId(
            ExternalWebsiteHelper.GetIdSafely(targetCategory.Ids, RssType.Bangumi));
        if (bgmPersonId is null) return;

        int loadVersion = Interlocked.Increment(ref _otherWorksLoadVersion);
        string cacheFolder = GetWorksCacheFolder();
        CachedPersonWorks? cached = forceRefresh
            ? null
            : ExternalPersonWorksCache.TryGet(cacheFolder, ExternalPersonWorksKind.Company, bgmPersonId.Value);
        if (cached is not null)
        {
            _lastRawSubjects = cached.Subjects;
            _lastRawSubjectsCategory = targetCategory;
            HasOtherWorksLoadFailed = false;
            RebuildOtherWorksFromLastRaw();
            if (ExternalPersonWorksCache.IsFresh(cached))
            {
                IsLoadingOtherWorks = false;
                return;
            }
        }

        if (GetBgmPhraser() is not { } bgmPhraser) return;

        bool hasExistingDisplay = cached is not null || HasOtherWorks;
        if (!hasExistingDisplay)
        {
            IsLoadingOtherWorks = true;
            HasOtherWorksLoadFailed = false;
        }
        try
        {
            var fetched = await bgmPhraser.GetPersonGameSubjectsWithStatusAsync(bgmPersonId.Value);
            if (!ReferenceEquals(Category, targetCategory) || loadVersion != Volatile.Read(ref _otherWorksLoadVersion))
                return;

            if (fetched.Succeeded)
            {
                ExternalPersonWorksCache.Save(cacheFolder, ExternalPersonWorksKind.Company, bgmPersonId.Value,
                    [], fetched.Subjects);
                _lastRawSubjects = fetched.Subjects;
                _lastRawSubjectsCategory = targetCategory;
                HasOtherWorksLoadFailed = false;
                RebuildOtherWorksFromLastRaw();
            }
            else if (!hasExistingDisplay)
            {
                HasOtherWorksLoadFailed = true;
            }
        }
        catch (Exception e)
        {
            _infoService?.Log(InfoBarSeverity.Warning,
                $"Failed to load external works for producer {targetCategory.Name}: {PhraserDiagnostics.Describe(e)}");
            if (ReferenceEquals(Category, targetCategory) && loadVersion == Volatile.Read(ref _otherWorksLoadVersion) &&
                !hasExistingDisplay)
                HasOtherWorksLoadFailed = true;
        }
        finally
        {
            if (ReferenceEquals(Category, targetCategory) && loadVersion == Volatile.Read(ref _otherWorksLoadVersion))
                IsLoadingOtherWorks = false;
        }
    }

    private void RebuildOtherWorksFromLastRaw()
    {
        if (Category is null || _galgameCollectionService is null ||
            !ReferenceEquals(_lastRawSubjectsCategory, Category) ||
            _lastRawSubjects is null)
            return;

        HashSet<Guid> linkedIds = Category.GalgamesX.Select(g => g.Uuid).ToHashSet();
        _allOtherWorks = MetadataLinkHelper.BuildExternalGameWorks(
            [],
            _lastRawSubjects,
            _galgameCollectionService.Galgames,
            linkedIds,
            count => string.Format("StaffPage_MoreRolesFormat".GetLocalized(), count));
        ApplyVisibleOtherWorks();
    }

    private void ApplyVisibleOtherWorks()
    {
        int targetCount = Math.Min(_shownOtherWorkCount, _allOtherWorks.Count);
        // Append incrementally when expanding ("显示更多"/"显示全部") so existing card containers
        // and already-opened cover Images are preserved instead of resetting placeholders.
        bool isPrefix = VisibleOtherWorks.Count <= targetCount;
        if (isPrefix)
        {
            for (int i = 0; i < VisibleOtherWorks.Count; i++)
            {
                if (!ReferenceEquals(VisibleOtherWorks[i], _allOtherWorks[i]))
                {
                    isPrefix = false;
                    break;
                }
            }
        }

        if (!isPrefix)
            VisibleOtherWorks.Clear();

        string cacheFolder = ExternalCoverCache.GetDefaultCacheFolder();
        for (int i = VisibleOtherWorks.Count; i < targetCount; i++)
        {
            StaffExternalGameWork work = _allOtherWorks[i];
            ExternalWorkCoverLoader.ApplyCachedPath(work, cacheFolder);
            VisibleOtherWorks.Add(work);
        }
        NotifyOtherWorkProperties();
        _ = ResolveVisibleOtherWorkCoversAsync(Category);
    }

    private async Task ResolveVisibleOtherWorkCoversAsync(Category? targetCategory)
    {
        if (targetCategory is null || GetBgmPhraser() is not { } bgmPhraser) return;
        await ExternalWorkCoverLoader.ResolveVisibleCoversAsync(
            VisibleOtherWorks.ToList(),
            bgmPhraser,
            () => ReferenceEquals(Category, targetCategory));
    }

    private static Uri? CreateWebsiteUri(string? website)
    {
        if (!Uri.TryCreate(website, UriKind.Absolute, out Uri? uri)) return null;
        return uri.Scheme is "http" or "https" ? uri : null;
    }
}
