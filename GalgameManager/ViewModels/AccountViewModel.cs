using System.Collections.ObjectModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GalgameManager.Contracts.Services;
using GalgameManager.Contracts.ViewModels;
using GalgameManager.Core.Helpers;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Models.BgTasks;
using GalgameManager.Services;
using GalgameManager.Views.Dialog;
using GalgameManager.WinApp.Base.Contracts.PluginUi;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GalgameManager.ViewModels;

public partial class AccountViewModel : ObservableObject, INavigationAware
{
    public ObservableCollection<UIElement?> PluginUis = [];
    private readonly HashSet<Guid> _loadedPluginIds = [];
    private readonly ILocalSettingsService _localSettingsService;
    private readonly IBgmOAuthService _bgmService;
    private readonly IVndbAuthService _vndbAuthService;
    private readonly IInfoService _infoService;
    private readonly IPluginService _pluginService;
    private readonly IBgTaskService _bgTaskService;

    public AccountViewModel(
        ILocalSettingsService localSettingsService,
        IBgmOAuthService bgmService,
        IVndbAuthService vndbAuthService,
        IInfoService infoService,
        IPluginService pluginService,
        IBgTaskService bgTaskService)
    {
        _localSettingsService = localSettingsService;
        _bgmService = bgmService;
        _infoService = infoService;
        _vndbAuthService = vndbAuthService;
        _pluginService = pluginService;
        _bgTaskService = bgTaskService;
    }

    public async void OnNavigatedTo(object parameter)
    {
        _localSettingsService.OnSettingChanged += OnLocalSettingsChanged;
        _bgmService.OnAuthResultChange += BgmAuthResultNotify;
        await UpdateAccountDisplay();
        await LoadPluginUi();
        return;

        async Task LoadPluginUi()
        {
            ObservableCollection<PluginX> plugins = await _pluginService.GetAllPluginsAsync();
            // ReSharper disable once SuspiciousTypeConversion.Global
            foreach (PluginX p in plugins)
            {
                if (p.Plugin is not IPluginAccount accPlugin) continue;
                if (_loadedPluginIds.Contains(p.Id)) continue;
                UIElement? ui = PluginInvokeHelper.Invoke(p.Info, accPlugin.CreateAccountUi, _infoService);
                if (ui is null) continue;
                PluginUis.Add(ui);
                _loadedPluginIds.Add(p.Id);
            }
        }
    }

    public void OnNavigatedFrom()
    {
        _localSettingsService.OnSettingChanged -= OnLocalSettingsChanged;
        _bgmService.OnAuthResultChange -= BgmAuthResultNotify;
    }

    private async void OnLocalSettingsChanged(string key, object? value)
    {
        switch (key)
        {
            case KeyValues.BangumiAccount:
            case KeyValues.VndbAccount:
                await UpdateAccountDisplay();
                break;
        }
    }

    private async Task UpdateAccountDisplay()
    {
        BgmAccount? bgmAccount = await _localSettingsService.ReadSettingAsync<BgmAccount>(KeyValues.BangumiAccount);
        VndbAccount? vndbAccount = await _localSettingsService.ReadSettingAsync<VndbAccount>(KeyValues.VndbAccount);
        await UiThreadInvokeHelper.InvokeAsync(() =>
        {
            BgmAccount = bgmAccount;
            VndbAccount = vndbAccount;
        });
    }

    public bool HasAnyLogin => IsBgmLogin || IsVndbLogin;

    [RelayCommand]
    private async Task UploadAllPlayStatus()
    {
        try
        {
            UploadAllPlayStatusDialog dialog = new();
            ContentDialogResult dlgResult = await dialog.ShowAsync();
            if (dlgResult != ContentDialogResult.Primary || dialog.Canceled) return;

            bool uploadBangumi = dialog.SelectedBangumi;
            bool uploadVndb = dialog.SelectedVndb;
            if (!uploadBangumi && !uploadVndb)
            {
                _infoService.Info(InfoBarSeverity.Warning, msg: "UploadAllPlayStatusDialog_NoTargetSelected".GetLocalized());
                return;
            }

            if (_bgTaskService.GetBgTask<UploadAllPlayStatusTask>(string.Empty) is not null)
            {
                _infoService.Info(InfoBarSeverity.Warning, msg: "UploadAllPlayStatusTask_AlreadyRunning".GetLocalized());
                return;
            }

            UploadAllPlayStatusTask task = _bgTaskService.CreateBgTask<UploadAllPlayStatusTask>(uploadBangumi, uploadVndb);
            await _bgTaskService.AddBgTask(task);
            _infoService.Info(InfoBarSeverity.Success, msg: "UploadAllPlayStatusTask_Started".GetLocalized());
        }
        catch (Exception e)
        {
            _infoService.DeveloperEvent(e: e);
        }
    }

    #region BANGUMI_ACCOUNT

    public string BgmName => BgmAccount?.Name ?? "NoName".GetLocalized();
#pragma warning disable MVVMTK0034 // 保持与原头像绑定一致，避免图片刷新异常
    public string? BgmAvatar => _bgmAccount?.Avatar;
#pragma warning restore MVVMTK0034
    public string BgmUserId => BgmAccount?.UserId ?? Galgame.DefaultString;
    public string BgmExpiresText => BgmAccount is null ? Galgame.DefaultString : BgmAccount.Expires.ToStringDefault();
    public string BgmNextRefreshText => BgmAccount is null ? Galgame.DefaultString : BgmAccount.NextRefresh.ToStringDefault();
    public string BgmStatusText => (IsBgmLogin ? "AccountPage_Status_Connected" : "AccountPage_Status_Disconnected").GetLocalized();
    public string BgmDescription => BgmAccount is null
        ? "AccountPage_Bgm_NoLogin".GetLocalized()
        : "AccountPage_Bgm_LoginedDescription".GetLocalized(BgmAccount.UserId, BgmAccount.Expires.ToStringDefault(),
            BgmAccount.NextRefresh.ToStringDefault());
    public string BgmLoginBtnText => BgmAccount is null ? "Login".GetLocalized() : "Logout".GetLocalized();
    public ICommand BgmLoginBtnCommand => BgmAccount is null ? new RelayCommand(BgmLogin) : new RelayCommand(BgmLogout);
    public bool IsBgmLogin => BgmAccount is not null;
    public bool IsBgmNotLogin => BgmAccount is null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BgmName))]
    [NotifyPropertyChangedFor(nameof(BgmAvatar))]
    [NotifyPropertyChangedFor(nameof(BgmUserId))]
    [NotifyPropertyChangedFor(nameof(BgmExpiresText))]
    [NotifyPropertyChangedFor(nameof(BgmNextRefreshText))]
    [NotifyPropertyChangedFor(nameof(BgmStatusText))]
    [NotifyPropertyChangedFor(nameof(BgmDescription))]
    [NotifyPropertyChangedFor(nameof(BgmLoginBtnText))]
    [NotifyPropertyChangedFor(nameof(BgmLoginBtnCommand))]
    [NotifyPropertyChangedFor(nameof(IsBgmLogin))]
    [NotifyPropertyChangedFor(nameof(IsBgmNotLogin))]
    [NotifyPropertyChangedFor(nameof(HasAnyLogin))]
    private BgmAccount? _bgmAccount;

    private void BgmAuthResultNotify(BgmOAuthStatus result)
    {
        switch (result)
        {
            case BgmOAuthStatus.Failed:
                _infoService.Info(InfoBarSeverity.Error);
                break;
            case BgmOAuthStatus.Done:
                _infoService.Info(InfoBarSeverity.Success, msg: result.GetLocalized());
                break;
            default:
                _infoService.Info(InfoBarSeverity.Informational, msg: result.GetLocalized(), displayTimeMs: 1000 * 60);
                break;
        }
    }

    private async void BgmLogin()
    {
        BgmAuthDialog selectAuthModeDialog = new();
        ContentDialogResult result = await selectAuthModeDialog.ShowAsync();
        if (result != ContentDialogResult.Primary) return;
        switch (selectAuthModeDialog.SelectItem)
        {
            case 0:
                await _bgmService.StartOAuthAsync();
                break;
            case 1:
                if (!string.IsNullOrEmpty(selectAuthModeDialog.AccessToken))
                    await _bgmService.AuthWithAccessToken(selectAuthModeDialog.AccessToken);
                break;
        }
    }

    private async void BgmLogout()
    {
        await _bgmService.LogoutAsync();
        _infoService.Info(InfoBarSeverity.Success, msg: "AccountPage_LogoutSuccess".GetLocalized());
    }

    [RelayCommand]
    private async Task BgmRefreshToken()
    {
        _infoService.Info(InfoBarSeverity.Informational, msg: "AccountPage_Bgm_Refreshing".GetLocalized(),
            displayTimeMs: 1000 * 60);
        var result = await _bgmService.RefreshAccountAsync();
        if (result == false)
            _infoService.Info(InfoBarSeverity.Error);
    }

    #endregion

    #region VNDB_ACCOUNT

    public bool IsVndbLogin => VndbAccount is not null;
    public bool IsVndbNotLogin => VndbAccount is null;
    public string VndbUsername => VndbAccount?.Username ?? "NoName".GetLocalized();
    public string VndbUserId => VndbAccount?.Id ?? Galgame.DefaultString;
    public string VndbPermissionsText => VndbAccount is null
        ? Galgame.DefaultString
        : string.Join(", ", VndbAccount.Permissions.Select(p => p.GetLocalized()));
    public string VndbStatusText => (IsVndbLogin ? "AccountPage_Status_Connected" : "AccountPage_Status_Disconnected").GetLocalized();
    public string VndbDescription => VndbAccount is null
        ? "AccountPage_Vndb_NoLogin".GetLocalized()
        : "AccountPage_Vndb_LoginedDescription".GetLocalized(VndbAccount.Id, VndbPermissionsText);
    public string VndbLoginBtnText => VndbAccount is null ? "Login".GetLocalized() : "Logout".GetLocalized();
    public ICommand VndbLoginBtnCommand => VndbAccount is null ? new RelayCommand(VndbLogin) : new RelayCommand(VndbLogout);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsVndbLogin))]
    [NotifyPropertyChangedFor(nameof(IsVndbNotLogin))]
    [NotifyPropertyChangedFor(nameof(VndbUsername))]
    [NotifyPropertyChangedFor(nameof(VndbUserId))]
    [NotifyPropertyChangedFor(nameof(VndbPermissionsText))]
    [NotifyPropertyChangedFor(nameof(VndbStatusText))]
    [NotifyPropertyChangedFor(nameof(VndbDescription))]
    [NotifyPropertyChangedFor(nameof(VndbLoginBtnText))]
    [NotifyPropertyChangedFor(nameof(VndbLoginBtnCommand))]
    [NotifyPropertyChangedFor(nameof(HasAnyLogin))]
    private VndbAccount? _vndbAccount;

    private async void VndbLogin()
    {
        VndbAuthDialog vndbAuthDialog = new();
        ContentDialogResult result = await vndbAuthDialog.ShowAsync();
        if (result != ContentDialogResult.Primary) return;
        if (vndbAuthDialog.Token.IsNullOrEmpty()) return;
        await _vndbAuthService.AuthWithToken(vndbAuthDialog.Token);
    }

    private async void VndbLogout()
    {
        await _vndbAuthService.LogoutAsync();
        _infoService.Info(InfoBarSeverity.Success, msg: "AccountPage_LogoutSuccess".GetLocalized());
    }

    #endregion
}
