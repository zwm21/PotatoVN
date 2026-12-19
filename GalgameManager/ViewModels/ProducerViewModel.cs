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
using Windows.System;

namespace GalgameManager.ViewModels;

public partial class ProducerViewModel : ObservableRecipient, INavigationAware
{
    private static readonly ConcurrentDictionary<Guid, byte> FailedBgmLookupCategoryIds = new();
    private readonly INavigationService _navigationService;
    private readonly IFilterService _filterService;
    private readonly IGalgameCollectionService? _galgameCollectionService;
    private readonly ICategoryService? _categoryService;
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

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWebsite))]
    private Uri? _websiteUri;

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(CanOpenInBgm),
        nameof(CanOpenInExternalWebsite),
        nameof(CanOpenInMultipleWebsites),
        nameof(ShowSingleBgmButton),
        nameof(ShowSingleVndbButton))]
    private Uri? _bgmUri;

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(CanOpenInVndb),
        nameof(CanOpenInExternalWebsite),
        nameof(CanOpenInMultipleWebsites),
        nameof(ShowSingleBgmButton),
        nameof(ShowSingleVndbButton))]
    private Uri? _vndbUri;

    public ProducerViewModel(
        INavigationService navigationService,
        IFilterService filterService,
        IGalgameCollectionService? galgameCollectionService = null,
        ICategoryService? categoryService = null)
    {
        _navigationService = navigationService;
        _filterService = filterService;
        _galgameCollectionService = galgameCollectionService;
        _categoryService = categoryService;
    }

    public List<Galgame> Games => Category?.GalgamesX ?? [];
    public bool HasWebsite => WebsiteUri is not null;
    public bool CanOpenInBgm => BgmUri is not null;
    public bool CanOpenInVndb => VndbUri is not null;
    public bool CanOpenInExternalWebsite => CanOpenInBgm || CanOpenInVndb;
    public bool CanOpenInMultipleWebsites => CanOpenInBgm && CanOpenInVndb;
    public bool ShowSingleBgmButton => CanOpenInBgm && !CanOpenInVndb;
    public bool ShowSingleVndbButton => !CanOpenInBgm && CanOpenInVndb;
    public string OpenInBgmLabel => "GalgamePage_OpenInBgmMenu/Text".GetLocalized();
    public string OpenInVndbLabel => "GalgamePage_OpenInVndbMenu/Text".GetLocalized();

    public void OnNavigatedTo(object parameter)
    {
        if (parameter is not Category category)
        {
            Debug.Assert(false, "Invalid navigation parameter");
            return;
        }

        Category = category;
        Producer = ProducerDataHelper.FindUniqueByName(category.Name);
        DisplayName = Producer?.Name ?? category.Name;
        ImagePath = category.ImagePath;
        LatinName = Producer?.Latin ?? string.Empty;
        Aliases = Producer is null ? string.Empty : string.Join(", ", Producer.Alias);
        Website = Producer?.Website ?? string.Empty;
        WebsiteUri = CreateWebsiteUri(Website);
        BgmUri = ExternalWebsiteHelper.TryGetCategoryBangumiUri(category);
        VndbUri = ExternalWebsiteHelper.TryGetCategoryVndbUri(category, Producer);
        Description = Producer?.Description ?? string.Empty;
        HasProducerInfo = Producer is not null;
        StatusMessage = HasProducerInfo ? string.Empty : "ProducerPage_NoMatchingInfo".GetLocalized();

        if (BgmUri is null)
            _ = ResolveMissingBangumiIdAsync(category, Producer);
    }

    public void OnNavigatedFrom()
    {
    }

    [RelayCommand]
    private async Task OpenInBgm()
    {
        if (BgmUri is not null)
            await Launcher.LaunchUriAsync(BgmUri);
    }

    [RelayCommand]
    private async Task OpenInVndb()
    {
        if (VndbUri is not null)
            await Launcher.LaunchUriAsync(VndbUri);
    }

    internal async Task ResolveMissingBangumiIdAsync(Category category, Producer? producer)
    {
        if (FailedBgmLookupCategoryIds.ContainsKey(category.Id)) return;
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

            category.Ids = ExternalWebsiteHelper.SetId(category.Ids, RssType.Bangumi, resolvedId.Value.ToString());
            _categoryService?.Save(category: category);
            if (ReferenceEquals(Category, category))
                BgmUri = ExternalWebsiteHelper.TryGetCategoryBangumiUri(category);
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
