using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GalgameManager.Helpers;
using Windows.System;

namespace GalgameManager.ViewModels;

public partial class ExternalWebsiteState : ObservableObject
{
    private Uri? _bgmUri;
    private Uri? _vndbUri;
    private Uri? _steamUri;

    public Uri? BgmUri
    {
        get => _bgmUri;
        set => SetUris(value, _vndbUri, _steamUri);
    }

    public Uri? VndbUri
    {
        get => _vndbUri;
        set => SetUris(_bgmUri, value, _steamUri);
    }

    public Uri? SteamUri
    {
        get => _steamUri;
        set => SetUris(_bgmUri, _vndbUri, value);
    }

    public bool CanOpenInBgm => BgmUri is not null;
    public bool CanOpenInVndb => VndbUri is not null;
    public bool CanOpenInSteam => SteamUri is not null;
    public int AvailableWebsiteCount => (CanOpenInBgm ? 1 : 0) + (CanOpenInVndb ? 1 : 0) + (CanOpenInSteam ? 1 : 0);
    public bool CanOpenInExternalWebsite => AvailableWebsiteCount > 0;
    public bool CanOpenInMultipleWebsites => AvailableWebsiteCount > 1;
    public bool ShowSingleBgmButton => AvailableWebsiteCount == 1 && CanOpenInBgm;
    public bool ShowSingleVndbButton => AvailableWebsiteCount == 1 && CanOpenInVndb;
    public bool ShowSingleSteamButton => AvailableWebsiteCount == 1 && CanOpenInSteam;

    public string OpenInBgmLabel => "GalgamePage_OpenInBgmMenu/Text".GetLocalized();
    public string OpenInVndbLabel => "GalgamePage_OpenInVndbMenu/Text".GetLocalized();
    public string OpenInSteamLabel => "GalgamePage_OpenInSteamMenu/Text".GetLocalized();

    public void SetUris(Uri? bgmUri, Uri? vndbUri, Uri? steamUri = null)
    {
        if (Equals(_bgmUri, bgmUri) && Equals(_vndbUri, vndbUri) && Equals(_steamUri, steamUri)) return;

        _bgmUri = bgmUri;
        _vndbUri = vndbUri;
        _steamUri = steamUri;
        OnPropertyChanged(nameof(BgmUri));
        OnPropertyChanged(nameof(VndbUri));
        OnPropertyChanged(nameof(SteamUri));
        OnPropertyChanged(nameof(CanOpenInBgm));
        OnPropertyChanged(nameof(CanOpenInVndb));
        OnPropertyChanged(nameof(CanOpenInSteam));
        OnPropertyChanged(nameof(AvailableWebsiteCount));
        OnPropertyChanged(nameof(CanOpenInExternalWebsite));
        OnPropertyChanged(nameof(CanOpenInMultipleWebsites));
        OnPropertyChanged(nameof(ShowSingleBgmButton));
        OnPropertyChanged(nameof(ShowSingleVndbButton));
        OnPropertyChanged(nameof(ShowSingleSteamButton));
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

    [RelayCommand]
    private async Task OpenInSteam()
    {
        if (SteamUri is not null)
            await Launcher.LaunchUriAsync(SteamUri);
    }
}
