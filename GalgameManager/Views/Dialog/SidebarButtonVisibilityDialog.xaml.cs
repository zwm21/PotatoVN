using System.Collections.ObjectModel;
using GalgameManager.Contracts.Services;
using GalgameManager.Models;
using GalgameManager.WinApp.Base.Models.Plugin;
using Microsoft.UI.Xaml.Controls;

namespace GalgameManager.Views.Dialog;

public sealed partial class SidebarButtonVisibilityDialog : ContentDialog
{
    private readonly ISidebarService _sidebarService = App.GetService<ISidebarService>();
    public ObservableCollection<SidebarBtnSettingItem> MenuButtons { get; } = [];
    public ObservableCollection<SidebarBtnSettingItem> FooterButtons { get; } = [];

    public SidebarButtonVisibilityDialog(IEnumerable<SidebarButton> buttons)
    {
        InitializeComponent();
        XamlRoot = App.MainWindow!.Content.XamlRoot;

        foreach (SidebarButton button in buttons.OrderBy(b => b.Order))
        {
            SidebarBtnSettingItem item = new()
            {
                UniqueId = button.UniqueId,
                Title = button.Title,
                Description = button.Description,
                Placement = button.Placement,
                Order = button.Order,
                // Settings 恒显；插件页签由「有插件才显示」规则托管，控制台页签由设置页
                // 「显示控制台页签」开关托管——两者的 AllowOverride 都是 false，
                // 一律不允许在此改写。这些行在 XAML 里会因 IsEnabled=false 呈现为禁用的勾选框，
                // 视觉表现与 Settings 完全一致，不需要新的本地化文案。
                CanToggle = button.UniqueId != SidebarButtonIds.Settings && button.AllowOverride,
                IsVisible = button.IsVisible,
            };

            if (button.Placement == SidebarButtonPlacement.Menu)
                MenuButtons.Add(item);
            else
                FooterButtons.Add(item);
        }
    }

    /// <summary>
    /// 取本次提交的显隐表。<b>只包含可编辑项</b>——锁定项（Settings、插件页签、控制台页签）的覆盖位
    /// 由 <see cref="ISidebarService.SaveVisibilityAsync"/> 内部的合并逻辑从现有表里保留，
    /// 这里若把它们一并返回，点一次「确定」就会把设置页开关写进去的覆盖抹掉。
    /// </summary>
    public Dictionary<string, bool> GetVisibilityMap()
    {
        return MenuButtons.Concat(FooterButtons)
            .Where(item => item.CanToggle)
            .ToDictionary(item => item.UniqueId, item => item.IsVisible);
    }

    private async void ContentDialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var deferral = args.GetDeferral();
        try
        {
            await _sidebarService.SaveVisibilityAsync(GetVisibilityMap());
        }
        finally
        {
            deferral.Complete();
        }
    }
}
