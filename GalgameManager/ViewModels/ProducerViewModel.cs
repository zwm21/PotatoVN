using System.Collections.Concurrent;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GalgameManager.Contracts.Phrase;
using GalgameManager.Contracts.Services;
using GalgameManager.Contracts.ViewModels;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Helpers.Phrase;
using GalgameManager.Models;
using GalgameManager.Models.Filters;
using Microsoft.UI.Xaml.Controls;

namespace GalgameManager.ViewModels;

public partial class ProducerViewModel : ObservableRecipient, INavigationAware
{
    private static readonly ConcurrentDictionary<Guid, byte> FailedBgmLookupCategoryIds = new();
    private readonly INavigationService _navigationService;
    private readonly IFilterService _filterService;
    private readonly IGalgameCollectionService? _galgameCollectionService;
    private readonly ICategoryService? _categoryService;
    private readonly IInfoService? _infoService;
    private int _bangumiResolutionVersion;
    internal Func<Category, Producer?, Task<int?>>? BangumiIdResolver { get; set; }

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

        if (BgmUri is null)
            _ = ResolveMissingBangumiIdAsync(category, Producer);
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
                RefreshExternalWebsites();
        }
        catch (Exception)
        {
            // 按需补全失败时保留当前可用外链，避免打断详情页浏览。
        }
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

        Interlocked.Increment(ref _bangumiResolutionVersion);
        Category.Ids = ExternalWebsiteHelper.SetId(Category.Ids, RssType.Bangumi, bangumiId);
        Category.Ids = ExternalWebsiteHelper.SetId(Category.Ids, RssType.Vndb, vndbId);
        _categoryService?.Save(category: Category);
        RefreshExternalWebsites();
        ExternalIdError = string.Empty;
        IsEditingExternalIds = false;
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

    private static Uri? CreateWebsiteUri(string? website)
    {
        if (!Uri.TryCreate(website, UriKind.Absolute, out Uri? uri)) return null;
        return uri.Scheme is "http" or "https" ? uri : null;
    }
}
