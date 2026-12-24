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
    
    
    public AccountViewModel(ILocalSettingsService localSettingsService,
        IBgmOAuthService bgmService, IVndbAuthService vndbAuthService, IInfoService infoService,
        IPluginService pluginService)
    {
        _localSettingsService = localSettingsService;
        _bgmService = bgmService;
        _infoService = infoService;
        _vndbAuthService = vndbAuthService;
        _pluginService = pluginService;
    }
    
    public async void OnNavigatedTo(object parameter)
    {
        _localSettingsService.OnSettingChanged += OnLocalSettingsChanged;
        _bgmService.OnAuthResultChange += BgmAuthResultNotify;
        await UpdateAccountDisplay();
        await LoadPluginUi(); //加载插件UI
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

    #region BANUGMI_ACCOUNT

    public string BgmName => BgmAccount?.Name ?? "NoName".GetLocalized();
#pragma warning disable MVVMTK0034 //不知道为什么使用生成的属性会导致图片无法显示，暂时关闭未使用生成字段的警告
    public string? BgmAvatar => _bgmAccount?.Avatar;
#pragma warning restore MVVMTK0034
    public string BgmDescription => BgmAccount is null
        ? "AccountPage_Bgm_NoLogin".GetLocalized()
        : "AccountPage_Bgm_LoginedDescription".GetLocalized(BgmAccount.UserId, BgmAccount.Expires.ToStringDefault(),
            BgmAccount.NextRefresh.ToStringDefault());
    public string BgmLoginBtnText => BgmAccount is null ? "Login".GetLocalized() : "Logout".GetLocalized();
    public ICommand BgmLoginBtnCommand => BgmAccount is null ? new RelayCommand(BgmLogin) : new RelayCommand(BgmLogout);
    public bool IsBgmLogin => BgmAccount is not null;
    
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BgmName))]
    [NotifyPropertyChangedFor(nameof(BgmAvatar))]
    [NotifyPropertyChangedFor(nameof(BgmDescription))]
    [NotifyPropertyChangedFor(nameof(BgmLoginBtnText))]
    [NotifyPropertyChangedFor(nameof(BgmLoginBtnCommand))]
    [NotifyPropertyChangedFor(nameof(IsBgmLogin))]
    private BgmAccount? _bgmAccount;

    private void BgmAuthResultNotify(BgmOAuthStatus result)
    {
        switch (result)
        {
            case BgmOAuthStatus.Failed:
                _infoService.Info(InfoBarSeverity.Error); //失败走事件通知，关闭消息栏 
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
            _infoService.Info(InfoBarSeverity.Error); //失败走事件通知，关闭消息栏
    }
    
    #endregion

    #region VNDB_ACCOUNT
    
    public bool IsVndbLogin => VndbAccount is not null;

    public string VndbUsername => VndbAccount?.Username ?? "NoName".GetLocalized();

    
    public string VndbDescription => VndbAccount is null
        ? "AccountPage_Vndb_NoLogin".GetLocalized()
        : "AccountPage_Vndb_LoginedDescription".GetLocalized(
            VndbAccount.Id,
            string.Join(", ", VndbAccount.Permissions.Select(p=>p.GetLocalized()).ToList())
            );

    public string VndbLoginBtnText => VndbAccount is null ? "Login".GetLocalized() : "Logout".GetLocalized();

    public ICommand VndbLoginBtnCommand => VndbAccount is null ? new RelayCommand(VndbLogin) : new RelayCommand(VndbLogout);

    
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsVndbLogin))]
    [NotifyPropertyChangedFor(nameof(VndbUsername))]
    [NotifyPropertyChangedFor(nameof(VndbDescription))]
    [NotifyPropertyChangedFor(nameof(VndbLoginBtnText))]
    [NotifyPropertyChangedFor(nameof(VndbLoginBtnCommand))]
    private VndbAccount? _vndbAccount;
    
    private async void VndbLogin()
    {
        VndbAuthDialog vndbAuthDialog = new VndbAuthDialog();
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
