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
        ExternalWebsites.SetUris(
            ExternalWebsiteHelper.TryGetCategoryBangumiUri(category),
            ExternalWebsiteHelper.TryGetCategoryVndbUri(category, Producer));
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
