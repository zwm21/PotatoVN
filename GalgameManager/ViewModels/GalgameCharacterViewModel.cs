using System.ComponentModel.DataAnnotations;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GalgameManager.Contracts.Services;
using GalgameManager.Contracts.ViewModels;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.WinApp.Base.Contracts.NavigationApi.NavigateParameters;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GalgameManager.ViewModels;

public partial class GalgameCharacterViewModel (
    INavigationService navigationService,
    IGalgameCollectionService galgameService,
    IInfoService? infoService = null
): ObservableObject, INavigationAware
{
    [ObservableProperty] private GalgameCharacter? _character;
    [ObservableProperty] private Visibility _isSummaryVisible = Visibility.Collapsed;
    [ObservableProperty] private bool _isEditing;
    [ObservableProperty] private DateTimeOffset? _selectedDate;
    [ObservableProperty] private string _editableBangumiId = string.Empty;
    [ObservableProperty] private string _editableVndbId = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasExternalIdError))]
    private string _externalIdError = string.Empty;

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
    public bool CanOpenInBgm => ExternalWebsites.CanOpenInBgm;
    public bool CanOpenInVndb => ExternalWebsites.CanOpenInVndb;
    public bool CanOpenInExternalWebsite => ExternalWebsites.CanOpenInExternalWebsite;
    public bool CanOpenInMultipleWebsites => ExternalWebsites.CanOpenInMultipleWebsites;
    public bool ShowSingleBgmButton => ExternalWebsites.ShowSingleBgmButton;
    public bool ShowSingleVndbButton => ExternalWebsites.ShowSingleVndbButton;
    public string OpenInBgmLabel => ExternalWebsites.OpenInBgmLabel;
    public string OpenInVndbLabel => ExternalWebsites.OpenInVndbLabel;
    public string BangumiId => ExternalWebsiteHelper.GetIdSafely(Character?.Ids, RssType.Bangumi) ?? "-";
    public string VndbId => ExternalWebsiteHelper.GetIdSafely(Character?.Ids, RssType.Vndb) ?? "-";
    public bool HasExternalIdError => !string.IsNullOrEmpty(ExternalIdError);
    public IAsyncRelayCommand OpenInBgmCommand => ExternalWebsites.OpenInBgmCommand;
    public IAsyncRelayCommand OpenInVndbCommand => ExternalWebsites.OpenInVndbCommand;

    public readonly Gender[] Genders = { Gender.Female, Gender.Male, Gender.Unknown };

    public void OnNavigatedTo(object parameter)
    {
        GalgameCharacter? character = parameter switch
        {
            GalgameCharacterPageNavParameter p => p.GalgameCharacter,
            GalgameCharacterParameter p => p.GalgameCharacter, // 兼容旧的内部参数类型
            _ => null
        };

        if (character is null) //参数不正确，返回主菜单
        {
            navigationService.NavigateTo(typeof(HomeViewModel).FullName!);
            return;
        }

        ExternalIdError = string.Empty;
        Character = character;
        UpdateExternalWebsiteUris(character);

        // 初始化日期
        if (Character.BirthYear.HasValue && Character.BirthMon.HasValue && Character.BirthDay.HasValue)
        {
            SelectedDate = new DateTimeOffset(Character.BirthYear.Value, Character.BirthMon.Value, Character.BirthDay.Value, 0, 0, 0, TimeSpan.Zero);
        }
        
        UpdateVisibility();
    }

    public void OnNavigatedFrom()
    {
    }
    
    partial void OnCharacterChanged(GalgameCharacter? value) => UpdateExternalWebsiteUris(value);

    private void UpdateExternalWebsiteUris(GalgameCharacter? character)
    {
        ExternalWebsites.SetUris(
            ExternalWebsiteHelper.TryGetCharacterBangumiUri(character),
            ExternalWebsiteHelper.TryGetCharacterVndbUri(character));
        OnPropertyChanged(nameof(BangumiId));
        OnPropertyChanged(nameof(VndbId));
    }

    private void UpdateVisibility()
    {
        IsSummaryVisible = !string.IsNullOrWhiteSpace(Character?.Summary) ? Visibility.Visible : Visibility.Collapsed;
    }

    [RelayCommand]
    private void Edit()
    {
        if (Character is null) return;
        EditableBangumiId = ExternalWebsiteHelper.GetIdSafely(Character.Ids, RssType.Bangumi) ?? string.Empty;
        EditableVndbId = ExternalWebsiteHelper.GetIdSafely(Character.Ids, RssType.Vndb) ?? string.Empty;
        ExternalIdError = string.Empty;
        IsEditing = true;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (Character is null) return;

        if (!ExternalWebsiteHelper.TryParseExternalId(EditableBangumiId, ExternalIdKind.BangumiCharacter,
                out string? bangumiId, out _))
        {
            ShowExternalIdError("ExternalId_InvalidBangumiCharacter");
            return;
        }
        if (!ExternalWebsiteHelper.TryParseExternalId(EditableVndbId, ExternalIdKind.VndbCharacter,
                out string? vndbId, out _))
        {
            ShowExternalIdError("ExternalId_InvalidVndb");
            return;
        }

        Character.Ids = ExternalWebsiteHelper.SetId(Character.Ids, RssType.Bangumi, bangumiId);
        Character.Ids = ExternalWebsiteHelper.SetId(Character.Ids, RssType.Vndb, vndbId);

        // 遍历所有游戏找到包含该角色的游戏
        var galgame = galgameService.Galgames.FirstOrDefault(g =>
            g.Characters.Contains(Character));

        if (galgame is not null)
        {
            await galgameService.SaveGalgameAsync(galgame);
        }

        UpdateExternalWebsiteUris(Character);
        ExternalIdError = string.Empty;
        IsEditing = false;
    }

    private void ShowExternalIdError(string resourceKey)
    {
        ExternalIdError = resourceKey.GetLocalized();
        infoService?.Info(InfoBarSeverity.Warning, msg: ExternalIdError);
    }

    [RelayCommand]
    private async Task PickImageAsync()
    {
        if (Character is null) return;
        
        Galgame? game = galgameService.Galgames.FirstOrDefault(g => g.Characters.Contains(Character));
        if (game is null) return;
        var imagePath = await DownloadHelper.PickImageWithNameAsync(
            DownloadHelper.GetCharacterImageFileName(game.Uuid, Character.Name));
        if (imagePath is null) return;
        
        Character.ImagePath = imagePath;
        Character.PreviewImagePath = imagePath;
    }

    partial void OnSelectedDateChanged(DateTimeOffset? oldValue, DateTimeOffset? newValue)
    {
        if (Character is null || newValue is null) return;
        
        Character.BirthYear = newValue.Value.Year;
        Character.BirthMon = newValue.Value.Month;
        Character.BirthDay = newValue.Value.Day;
        Character.BirthDate = $"{newValue.Value.Month}月{newValue.Value.Day}日";
    }
}

public class GalgameCharacterParameter
{
    [Required] public GalgameCharacter GalgameCharacter = null!;
}
