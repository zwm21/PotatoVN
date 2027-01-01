using System.Diagnostics;
using System.Windows.Input;
using Windows.Storage;
using Windows.System;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Models;
using GalgameManager.Models.Filters;
using GalgameManager.Models.Sources;
using GalgameManager.Services;
using GalgameManager.ViewModels;
using GalgameManager.WinApp.Base.Contracts.NavigationApi.NavigateParameters;
using GalgameManager.WinApp.Base.Models.Filters;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using SourceFilter = GalgameManager.Models.Filters.SourceFilter;

namespace GalgameManager.Helpers;

// Helper class to set the navigation target for a NavigationViewItem.
//
// Usage in XAML:
// <NavigationViewItem x:Uid="Shell_Main" Icon="Document" helpers:NavigationHelper.NavigateTo="AppName.ViewModels.MainViewModel" />
//
// Usage in code:
// NavigationHelper.SetNavigateTo(navigationViewItem, typeof(MainViewModel).FullName);
public class NavigationHelper
{
    public static string GetNavigateTo(NavigationViewItem item) => (string)item.GetValue(NavigateToProperty);

    public static void SetNavigateTo(NavigationViewItem item, string value) => item.SetValue(NavigateToProperty, value);

    public static readonly DependencyProperty NavigateToProperty =
        DependencyProperty.RegisterAttached("NavigateTo", typeof(string), typeof(NavigationHelper), new PropertyMetadata(null));

    /// <summary>
    /// 为分类解析主页筛选器：虚拟派生分类映射为对应维度的专用筛选器，持久化分类使用 <see cref="CategoryFilter"/>。
    /// </summary>
    public static FilterBase CreateCategoryNavigationFilter(
        Category category,
        CategoryGroupType? groupType,
        ICategoryService? categoryService,
        IStaffService? staffService)
    {
        CategoryGroupType? resolvedType = groupType;
        if (resolvedType is null && categoryService is not null && categoryService.IsVirtualCategory(category))
        {
            if (categoryService.IsInCategoryGroup(category, CategoryGroupType.Tag))
                resolvedType = CategoryGroupType.Tag;
            else if (categoryService.IsInCategoryGroup(category, CategoryGroupType.ReleaseYear))
                resolvedType = CategoryGroupType.ReleaseYear;
            else if (categoryService.IsInCategoryGroup(category, CategoryGroupType.PlayTime))
                resolvedType = CategoryGroupType.PlayTime;
            else if (categoryService.IsInCategoryGroup(category, CategoryGroupType.Staff))
                resolvedType = CategoryGroupType.Staff;
            else if (categoryService.IsInCategoryGroup(category, CategoryGroupType.Seiyu))
                resolvedType = CategoryGroupType.Seiyu;
            else if (CategoryDerivationHelper.GetPlayTimeBucketFromId(category.Id).HasValue)
                resolvedType = CategoryGroupType.PlayTime;
            else if (staffService?.GetStaff(category.Id) is not null)
                resolvedType = CategoryGroupType.Staff;
            else if (category.Id == CategoryDerivationHelper.UnknownYearCategoryId ||
                     (int.TryParse(category.Name, out int y) &&
                      CategoryDerivationHelper.GetReleaseYearCategoryId(y) == category.Id))
                resolvedType = CategoryGroupType.ReleaseYear;
            else if (CategoryDerivationHelper.GetTagCategoryId(category.Name) == category.Id)
                resolvedType = CategoryGroupType.Tag;
        }

        return resolvedType switch
        {
            CategoryGroupType.Tag => new TagFilter(category.Name),
            CategoryGroupType.ReleaseYear => new ReleaseYearFilter(
                CategoryDerivationHelper.ParseReleaseYearFromCategory(category)),
            CategoryGroupType.PlayTime when CategoryDerivationHelper.GetPlayTimeBucketFromId(category.Id) is { } bucket
                => new PlayTimeFilter(bucket),
            CategoryGroupType.Staff when staffService?.GetStaff(category.Id) is { } staff
                => new StaffFilter(staff),
            CategoryGroupType.Seiyu when staffService?.GetStaff(category.Id) is { } staff
                => new StaffFilter(staff),
            _ => new CategoryFilter(category),
        };
    }

    /// <summary>
    /// 导航到主页（游戏列表页）
    /// </summary>
    /// <param name="navigationService"></param>
    /// <param name="filterService">若需要添加filter，则填入filterService</param>
    /// <param name="filters">要添加的filter列表</param>
    public static void NavigateToHomePage(INavigationService navigationService, IFilterService? filterService = null,
        IEnumerable<FilterBase>? filters = null)
    {
        Debug.Assert(!(filterService is null ^ filters is null)); // 同时为null或同时不为null
        if (filterService is not null && filters is not null)
        {
            filterService.ClearFilters();
            foreach (FilterBase filter in filters)
            {
                filterService.AddFilter(filter);
                if (filter is CategoryFilter c)
                    c.Category.LastClicked = DateTime.Now;
                if (filter is SourceFilter s)
                    s.Source.LastClicked = DateTime.Now;
                    
            }
        }
        navigationService.NavigateTo(typeof(HomeViewModel).FullName!);
    }

    /// <summary>
    /// 导航到游戏详情页
    /// </summary>
    /// <param name="navigationService"></param>
    /// <param name="parameter"></param>
    public static void NavigateToGalgamePage(INavigationService navigationService, GalgamePageParameter parameter)
    {
        navigationService.SetListDataItemForNextConnectedAnimation(parameter.Galgame);
        NavigateWithoutTransition(navigationService, typeof(GalgameViewModel).FullName!, parameter);
    }

    /// <summary>
    /// 导航到指定页面并禁用 WinUI 3 Frame 默认的滑入转场；仅当实现为
    /// <see cref="NavigationService"/> 时走带 transitionInfo 的 internal 重载。
    /// </summary>
    internal static bool NavigateWithoutTransition(INavigationService navigationService, string pageKey,
        object? parameter = null)
    {
        if (navigationService is NavigationService navigationServiceImpl)
            return navigationServiceImpl.NavigateTo(pageKey, parameter, false, string.Empty,
                new SuppressNavigationTransitionInfo());
        return navigationService.NavigateTo(pageKey, parameter);
    }
    
    /// <summary>
    /// 导航到游戏设置页
    /// </summary>
    /// <param name="navigationService"></param>
    /// <param name="target"></param>
    public static void NavigateToGalgameSettingPage(INavigationService navigationService, Galgame target)
    {
        navigationService.NavigateTo(typeof(GalgameSettingViewModel).FullName!, target);
    }

    public static void NavigateToStaffPage(INavigationService navigationService,
        StaffPageNavParameter parameter)
    {
        navigationService.NavigateTo(typeof(StaffViewModel).FullName!, parameter);
    }

    /// <summary>
    /// 分类项目的主操作是查看详情；Staff、Seiyu 和 Developer 有详情页，其他分类由调用方回退到游戏列表。
    /// </summary>
    public static bool TryNavigateToCategoryDetail(
        INavigationService navigationService,
        Category category,
        CategoryGroupType? groupType,
        ICategoryService? categoryService,
        IStaffService? staffService)
    {
        CategoryGroupType? resolvedType = groupType;
        if (resolvedType is null && categoryService is not null)
        {
            if (categoryService.IsInCategoryGroup(category, CategoryGroupType.Staff))
                resolvedType = CategoryGroupType.Staff;
            else if (categoryService.IsInCategoryGroup(category, CategoryGroupType.Seiyu))
                resolvedType = CategoryGroupType.Seiyu;
            else if (categoryService.IsInCategoryGroup(category, CategoryGroupType.Developer))
                resolvedType = CategoryGroupType.Developer;
        }

        if (resolvedType is null && staffService?.GetStaff(category.Id) is not null)
            resolvedType = CategoryGroupType.Staff;

        if ((resolvedType == CategoryGroupType.Staff || resolvedType == CategoryGroupType.Seiyu) &&
            staffService?.GetStaff(category.Id) is { } staff)
        {
            NavigateToStaffPage(navigationService, new StaffPageNavParameter { Staff = staff });
            return true;
        }

        if (resolvedType == CategoryGroupType.Developer)
        {
            navigationService.NavigateTo(typeof(ProducerViewModel).FullName!, category);
            return true;
        }

        return false;
    }

    internal static void PopulateInstallationFoldersMenu(MenuFlyout flyout, Galgame? game, ICommand openCommand)
    {
        MenuFlyoutSubItem? folders = flyout.Items.OfType<MenuFlyoutSubItem>()
            .FirstOrDefault(item => item.Tag as string == "InstallationFolders");
        if (folders is null) return;

        folders.Items.Clear();
        foreach (GalgameAndPath installation in game?.LocalInstallations ?? [])
        {
            folders.Items.Add(new MenuFlyoutItem
            {
                Text = installation.DisplayName,
                Command = openCommand,
                CommandParameter = installation,
            });
        }
        folders.IsEnabled = folders.Items.Count > 0;
    }

    internal static async Task OpenInstallationInExplorerAsync(GalgameAndPath? installation)
    {
        if (installation is null || !Directory.Exists(installation.Path)) return;
        StorageFolder? folder = await StorageFolder.GetFolderFromPathAsync(installation.Path);
        await Launcher.LaunchFolderAsync(folder);
    }
}
