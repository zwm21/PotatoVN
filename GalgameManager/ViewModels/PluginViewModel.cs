using System.Collections.ObjectModel;
using System.Collections.Specialized;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GalgameManager.Contracts.Services;
using GalgameManager.Contracts.ViewModels;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Views.Dialog;
using GalgameManager.WinApp.Base.Contracts.PluginUi;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using GalgameManager.Enums;

namespace GalgameManager.ViewModels;

public partial class PluginViewModel(IPluginService pluginService, IInfoService infoService,
    INavigationService navService, ILocalSettingsService settingsService)
    : ObservableRecipient, INavigationAware
{
    [ObservableProperty] private bool _isDevMode;
    public ObservableCollection<PluginSettingViewModel> Plugins = [];
    private ObservableCollection<PluginX>? _plugins;
    private bool _pluginsSubscribed;
    private int _navigationVersion;

    public static event Action<Guid>? DevPluginHotReloaded;

    public static void NotifyDevPluginHotReloaded(Guid pluginId)
    {
        DevPluginHotReloaded?.Invoke(pluginId);
    }

    public async void OnNavigatedTo(object parameter)
    {
        int version = ++_navigationVersion;
        try
        {
            ObservableCollection<PluginX> plugins = await pluginService.GetAllPluginsAsync();
            if (version != _navigationVersion) return;
            UnsubscribePlugins();
            _plugins = plugins;
            PluginsOnCollectionChanged(null!, null!);
            _plugins.CollectionChanged += PluginsOnCollectionChanged;
            _pluginsSubscribed = true;
            IsDevMode = await settingsService.ReadSettingAsync<bool>(KeyValues.DevelopmentMode);
        }
        catch (Exception)
        {
            //ignore
        }
    }

    public void OnNavigatedFrom()
    {
        _navigationVersion++;
        UnsubscribePlugins();
    }

    private void UnsubscribePlugins()
    {
        if (!_pluginsSubscribed || _plugins is null) return;
        _pluginsSubscribed = false;
        _plugins.CollectionChanged -= PluginsOnCollectionChanged;
    }

    [RelayCommand]
    private async Task AddPluginFromDev()
    {
        try
        {
            PvnFolderPicker folderPicker = new();
            PickerResult result = folderPicker.ShowDialog(App.MainWindow!.GetWindowHandle());
            if (result != PickerResult.OK || string.IsNullOrEmpty(folderPicker.SelectedPath)) return;
            await pluginService.AddPluginAsync(folderPicker.SelectedPath, true);
        }
        catch (Exception e)
        {
            infoService.Info(InfoBarSeverity.Error, "PluginPage_Add_Failed".GetLocalized(),
                e is PvnException pvnE ? pvnE.FullMsg : e.ToString());
        }
    }

    [RelayCommand]
    private async Task AddPluginFromLocalZip()
    {
        PvnFilePicker filePicker = new()
        {
            AllowMultiSelect = false,
            Filters =
            [
                new PvnFilePicker.Filter
                {
                    Name = "Zip",
                    Pattern = "*.zip",
                },
            ],
        };
        PickerResult result = filePicker.ShowDialog(App.MainWindow!.GetWindowHandle());
        if (result != PickerResult.OK || filePicker.SelectedPath is null) return;

        // 解压、目录去重、失败回滚与错误提示全部在服务层（PluginService.InstallPluginFromZipAsync），
        // 设置页的「本地导入 (.zip)」入口复用同一条链路，这里不再重复实现。
        // 该方法内部已弹错误提示且不向调用方抛异常，故此处无需 try/catch。
        await pluginService.InstallPluginFromZipAsync(filePicker.SelectedPath);
    }

    [RelayCommand]
    private void AddPluginFromStore()
    {
        navService.NavigateTo(typeof(PluginStoreViewModel).FullName!);
    }

    private async void PluginsOnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        try
        {
            if (e is null || e.Action == NotifyCollectionChangedAction.Reset)
            {
                await ReloadPlugins();
                return;
            }

            switch (e.Action)
            {
                case NotifyCollectionChangedAction.Add when e.NewItems is not null:
                    foreach (PluginX newItem in e.NewItems)
                    {
                        PluginSettingViewModel newVm = new(newItem, pluginService);
                        var index = 0;
                        while (index < Plugins.Count && Plugins[index].Plugin.CompareTo(newItem) < 0) index++;
                        Plugins.Insert(index, newVm);
                    }
                    break;

                case NotifyCollectionChangedAction.Remove when e.OldItems is not null:
                    foreach (PluginX oldItem in e.OldItems)
                    {
                        PluginSettingViewModel? vm = Plugins.FirstOrDefault(p => p.Plugin == oldItem);
                        if (vm is not null) Plugins.Remove(vm);
                    }
                    break;

                default:
                    await ReloadPlugins();
                    break;
            }
        }
        catch (Exception ex)
        {
            infoService.DeveloperEvent(e: ex);
        }
    }

    private async Task ReloadPlugins()
    {
        Plugins.Clear();
        ObservableCollection<PluginX> sourcePlugins = await pluginService.GetAllPluginsAsync();
        List<PluginX> sorted = [.. sourcePlugins];
        sorted.Sort();
        foreach (PluginX plugin in sorted)
            Plugins.Add(new PluginSettingViewModel(plugin, pluginService));
    }
}

public partial class PluginSettingViewModel(PluginX plugin, IPluginService pluginService) : ObservableRecipient
{
    public PluginX Plugin { get; } = plugin;
    [ObservableProperty] private FrameworkElement? _ui;
    [ObservableProperty] private bool _isExpanded;

    static PluginSettingViewModel()
    {
        PluginViewModel.DevPluginHotReloaded += pluginId =>
        {
            foreach (PluginSettingViewModel vm in App.GetService<PluginViewModel>().Plugins)
            {
                if (vm.Plugin.Id != pluginId) continue;
                vm.Ui = null;
                vm.IsExpanded = false;
            }
        };
    }

    partial void OnIsExpandedChanged(bool value)
    {
        if (!value) return;
        if (Ui != null) return;
        // ReSharper disable once SuspiciousTypeConversion.Global
        if (Plugin.Plugin is not IPluginSetting setting) return;
        try
        {
            FrameworkElement pluginUi = PluginInvokeHelper.Invoke(Plugin.Info, setting.CreateSettingUi,
                App.GetService<IInfoService>())!;
            if (pluginUi is null) return;
            Ui = pluginUi;
        }
        catch (Exception ex)
        {
            App.GetService<IPluginService>().ThrowPluginExceptionEvent(Plugin, ex,
                "PluginSettingViewModel_CreateUiFailed".GetLocalized());
        }
    }

    [RelayCommand]
    private async Task DeletePlugin()
    {
        BasicDialog dialog = new("PluginPage_DeleteDialog_Title".GetLocalized(),
            checkBoxText: "PluginPage_DeleteDialog_DeleteData".GetLocalized(),
            primaryButton: "PluginPage_DeleteDialog_Yes".GetLocalized());
        await dialog.ShowAsync();
        if (!dialog.PrimaryButtonClicked) return;
        await pluginService.DeletePluginAsync(Plugin, dialog.CheckBoxChecked);
    }

    [RelayCommand]
    private async Task HotReloadDevPlugin()
    {
        BasicDialog dialog = new("PluginPage_HotReloadDialog_Title".GetLocalized(),
            checkBoxText: "PluginPage_HotReloadDialog_DeleteData".GetLocalized(),
            primaryButton: "PluginPage_HotReloadDialog_Yes".GetLocalized());
        await dialog.ShowAsync();
        if (!dialog.PrimaryButtonClicked) return;
        var pluginPath = Plugin.Path;
        IsExpanded = false;
        Ui = null;
        await pluginService.DeletePluginAsync(Plugin, dialog.CheckBoxChecked);
        await pluginService.AddPluginAsync(pluginPath, true);
        PluginViewModel.NotifyDevPluginHotReloaded(Plugin.Id);
    }

}
