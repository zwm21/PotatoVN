using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GalgameManager.Contracts.Services;
using GalgameManager.Contracts.ViewModels;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Models.Filters;
using GalgameManager.Enums;
using System.Collections.ObjectModel;
using System.Linq;
using System.Collections.Generic;
using GalgameManager.Views.Dialog;
using GalgameManager.WinApp.Base.Contracts.NavigationApi.NavigateParameters;
using Windows.Storage;
using Windows.Storage.Pickers;
using Microsoft.UI.Xaml.Controls;

namespace GalgameManager.ViewModels;

public partial class StaffViewModel(
    INavigationService navigationService, IFilterService filterService,
    IStaffService staffService, IInfoService? infoService = null
) : ObservableRecipient, INavigationAware
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CareerString))] 
    private Staff? _staff;

    [ObservableProperty]
    private bool _isEditing;

    [ObservableProperty]
    private string _editableName = string.Empty;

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
    public string BangumiId => ExternalWebsiteHelper.GetIdSafely(Staff?.Ids, RssType.Bangumi) ?? "-";
    public string VndbId => ExternalWebsiteHelper.GetIdSafely(Staff?.Ids, RssType.Vndb) ?? "-";
    public bool HasExternalIdError => !string.IsNullOrEmpty(ExternalIdError);
    public IAsyncRelayCommand OpenInBgmCommand => ExternalWebsites.OpenInBgmCommand;
    public IAsyncRelayCommand OpenInVndbCommand => ExternalWebsites.OpenInVndbCommand;


    public string CareerString =>
        Staff?.Career.Count > 0 ? string.Join(", ", Staff.Career.Select(c => c.GetLocalized())) : "-";


    public readonly Gender[] Genders = { Gender.Female, Gender.Male, Gender.Unknown };

    public ObservableCollection<StaffViewModelCareerCheckBox> Careers { get; } = [];

    public void OnNavigatedTo(object parameter)
    {
        if (parameter is not StaffPageNavParameter staffPageNavigationParameter)
        {
            Debug.Assert(false, "Invalid navigation parameter");
            return;
        }
        ExternalIdError = string.Empty;
        Staff = staffPageNavigationParameter.Staff;
        UpdateExternalWebsiteUris(Staff);
        
        // 使用LINQ简化Career的添加
        var validCareers = Enum.GetValues<Career>().Where(c => c != Career.Unknown);
        foreach (var career in validCareers)
        {
            Careers.Add(new(career, Staff.Career.Contains(career)));
        }
        EditableName = Staff?.Name ?? string.Empty;
    }

    public void OnNavigatedFrom()
    {
    }

    partial void OnStaffChanged(Staff? value) => UpdateExternalWebsiteUris(value);

    private void UpdateExternalWebsiteUris(Staff? staff)
    {
        ExternalWebsites.SetUris(
            ExternalWebsiteHelper.TryGetStaffBangumiUri(staff),
            ExternalWebsiteHelper.TryGetStaffVndbUri(staff));
        OnPropertyChanged(nameof(BangumiId));
        OnPropertyChanged(nameof(VndbId));
    }

    [RelayCommand]
    private void NaviToGame(StaffGame? game)
    {
        if (game is null) return;
        NavigationHelper.NavigateToGalgamePage(navigationService, new GalgamePageParameter{Galgame = game.Game});
    }

    [RelayCommand]
    private void NaviToHome()
    {
        if (Staff is null) return;
        NavigationHelper.NavigateToHomePage(navigationService, filterService, [new StaffFilter(Staff)]);
    }
    
    [RelayCommand]
    private void EditStaff()
    {
        EditableBangumiId = ExternalWebsiteHelper.GetIdSafely(Staff?.Ids, RssType.Bangumi) ?? string.Empty;
        EditableVndbId = ExternalWebsiteHelper.GetIdSafely(Staff?.Ids, RssType.Vndb) ?? string.Empty;
        ExternalIdError = string.Empty;
        IsEditing = true;
    }

    [RelayCommand]
    private void SaveStaff()
    {
        if (Staff is null) return;

        if (!ExternalWebsiteHelper.TryParseExternalId(EditableBangumiId, ExternalIdKind.BangumiPerson,
                out string? bangumiId, out _))
        {
            ShowExternalIdError("ExternalId_InvalidBangumi");
            return;
        }
        if (!ExternalWebsiteHelper.TryParseExternalId(EditableVndbId, ExternalIdKind.VndbStaff,
                out string? vndbId, out _))
        {
            ShowExternalIdError("ExternalId_InvalidVndb");
            return;
        }

        Staff.Ids = ExternalWebsiteHelper.SetId(Staff.Ids, RssType.Bangumi, bangumiId);
        Staff.Ids = ExternalWebsiteHelper.SetId(Staff.Ids, RssType.Vndb, vndbId);

        // 清空原有的Career列表
        Staff.Career.Clear();

        // 将选中的Career添加到Staff.Career中
        foreach (StaffViewModelCareerCheckBox careerCheckBox in Careers)
        {
            if (careerCheckBox.IsChecked)
            {
                Staff.Career.Add(careerCheckBox.Career);
            }
        }

        // 更新姓名
        var name = EditableName.Trim();
        if (!string.IsNullOrEmpty(name) && name != Staff.Name)
        {
            if (name.IsJapanese())
            {
                Staff.JapaneseName = name;
            }
            else if (name.IsChinese())
            {
                Staff.ChineseName = name;
                Staff.JapaneseName = null;
            }
            else
            {
                Staff.EnglishName = name;
                Staff.JapaneseName = null;
                Staff.ChineseName = null;
            }
        }

        staffService.Save(Staff);
        UpdateExternalWebsiteUris(Staff);
        ExternalIdError = string.Empty;
        IsEditing = false;

        // 刷新CareerString
        OnPropertyChanged(nameof(CareerString));
    }

    private void ShowExternalIdError(string resourceKey)
    {
        ExternalIdError = resourceKey.GetLocalized();
        infoService?.Info(InfoBarSeverity.Warning, msg: ExternalIdError);
    }

    [RelayCommand]
    private void DeleteGame(StaffGame? game)
    {
        if (game is null || Staff is null) return;
        Staff.RemoveGame(game.Game);
        staffService.Save(Staff);
    }

    [RelayCommand]
    private async Task AddGame()
    {
        if (Staff is null) return;
        
        var dialog = new SelectGameDialog();
        var (selectedGame, selectedCareers) = await dialog.ShowAndGetResultAsync();
        if (selectedGame != null && selectedCareers.Count > 0)
        {
            Staff.AddGame(selectedGame, selectedCareers);
            staffService.Save(Staff);
        }
    }

    [RelayCommand]
    private async Task PickImageAsync()
    {
        if (Staff is null) return;
        var imagePath = await DownloadHelper.PickImageAsync();
        if (imagePath is null) return;
        Staff.ImagePath = string.Empty;
        Staff.ImagePath = imagePath;
        Staff.ImageUrl = null;
    }

}


public partial class StaffViewModelCareerCheckBox : ObservableRecipient
{
    public Career Career { get; set; }
    [ObservableProperty] private bool _isChecked;

    public StaffViewModelCareerCheckBox() { }

    public StaffViewModelCareerCheckBox(Career career, bool isChecked)
    {
        Career = career;
        IsChecked = isChecked;
    }
}