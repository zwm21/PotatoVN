using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GalgameManager.Contracts.Services;
using GalgameManager.Contracts.ViewModels;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Models.Filters;
using Windows.System;

namespace GalgameManager.ViewModels;

public partial class ProducerViewModel : ObservableRecipient, INavigationAware
{
    private readonly INavigationService _navigationService;
    private readonly IFilterService _filterService;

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
    [NotifyPropertyChangedFor(nameof(CanOpenInVndb))]
    private Uri? _vndbUri;

    public ProducerViewModel(INavigationService navigationService, IFilterService filterService)
    {
        _navigationService = navigationService;
        _filterService = filterService;
    }

    public List<Galgame> Games => Category?.GalgamesX ?? [];
    public bool HasWebsite => WebsiteUri is not null;
    public bool CanOpenInVndb => VndbUri is not null;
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
        VndbUri = ExternalWebsiteHelper.TryGetProducerVndbUri(Producer);
        Description = Producer?.Description ?? string.Empty;
        HasProducerInfo = Producer is not null;
        StatusMessage = HasProducerInfo ? string.Empty : "ProducerPage_NoMatchingInfo".GetLocalized();
    }

    public void OnNavigatedFrom()
    {
    }

    [RelayCommand]
    private async Task OpenInVndb()
    {
        if (VndbUri is not null)
            await Launcher.LaunchUriAsync(VndbUri);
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
