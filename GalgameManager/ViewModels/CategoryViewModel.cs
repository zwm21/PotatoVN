using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.WinUI.Collections;
using GalgameManager.Contracts.Services;
using GalgameManager.Contracts.ViewModels;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Models.Filters;
using GalgameManager.WinApp.Base.Models.Filters;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace GalgameManager.ViewModels;

public partial class CategoryViewModel : ObservableObject, INavigationBackHandler, INavigationModeAware, ISearchSuggestionsProvider
{
    private readonly ICategoryService _categoryService;
    private readonly INavigationService _navigationService;
    private readonly ILocalSettingsService _localSettingsService;
    private readonly IFilterService _filterService;
    private readonly IStaffService? _staffService;
    private readonly ObservableCollection<Category> _sourceItems = new();
    private readonly Stack<CategoryGroup> _groupHistory = new();
    private bool _suppressSettingSave;
    private bool _isSuppressingHistory;
    private SearchTextCache.CompiledQuery? _compiledSearchQuery;
    private CategoryGroup? _lastSyncedGroup;
    private CategorySortKey _lastSyncedSortKey;
    private bool _lastSyncedDescending;
    // ReSharper disable once CollectionNeverQueried.Global
    // 必须用new ObservableCollection<Category>()初始化
    public readonly AdvancedCollectionView Source;

    public bool CanGoBack => _groupHistory.Any(group =>
        CategoryGroups.Contains(group) && !ReferenceEquals(group, SelectedCategoryGroup));

    public event EventHandler? CanGoBackChanged;
    
    [ObservableProperty] private ObservableCollection<CategoryGroup> _categoryGroups = new();
    
    private CategoryGroup? _selectedCategoryGroup;
    public CategoryGroup? SelectedCategoryGroup 
    { 
        get => _selectedCategoryGroup;
        set
        {
            CategoryGroup? previous = _selectedCategoryGroup;
            if (SetProperty(ref _selectedCategoryGroup, value) && value != null)
            {
                if (!_isSuppressingHistory && previous != null && !ReferenceEquals(previous, value))
                {
                    _groupHistory.Push(previous);
                    CanGoBackChanged?.Invoke(this, EventArgs.Empty);
                }
                UpdateSourceFromSelectedGroup(value);
            }
        }
    }
    
    private void UpdateSourceFromSelectedGroup(CategoryGroup group)
    {
        List<Category> sorted = CategoryDerivationHelper.SortCategories(
            group.Categories, group.Type, SortKey, IsDescending);
        if (!IsSourceInSync(group, sorted))
        {
            _sourceItems.SyncCollection(sorted, sort: true);
            _lastSyncedGroup = group;
            _lastSyncedSortKey = SortKey;
            _lastSyncedDescending = IsDescending;
        }
        RefreshSourceFilter();

        bool isVirtual = CategoryDerivationHelper.IsVirtualGroupType(group.Type);
        CanDeleteCategoryGroup = group.Type == CategoryGroupType.Custom;
        CanAddCategory = !isVirtual && group.Type != CategoryGroupType.Status;
        CanCombineCategory = !isVirtual && group.Type != CategoryGroupType.Status;
        CanDeleteCategory = !isVirtual && group.Type != CategoryGroupType.Status;
        CanEditCategory = !isVirtual;
        IsStaffGroup = group.Type is CategoryGroupType.Staff or CategoryGroupType.Seiyu;
        IsDeveloperGroup = group.Type == CategoryGroupType.Developer;
        
        _ = _localSettingsService.SaveSettingAsync(KeyValues.CategoryGroup, group.Name);
    }

    private bool IsSourceInSync(CategoryGroup group, List<Category> sorted)
    {
        if (!ReferenceEquals(_lastSyncedGroup, group) || _lastSyncedSortKey != SortKey ||
            _lastSyncedDescending != IsDescending || _sourceItems.Count != sorted.Count)
            return false;
        for (var i = 0; i < sorted.Count; i++)
            if (!ReferenceEquals(_sourceItems[i], sorted[i])) return false;
        return true;
    }
    
    [ObservableProperty] private bool _canDeleteCategoryGroup; //能否删除当前分类组（仅custom分类组能删除）
    [ObservableProperty] private bool _canAddCategory; //能否添加分类（状态与派生分类组不能添加）
    [ObservableProperty] private bool _canCombineCategory; //能否组合分类
    [ObservableProperty] private bool _canDeleteCategory; //能否删除分类
    [ObservableProperty] private bool _canEditCategory; //能否编辑分类（派生分类组只读）
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanViewRelatedGames))]
    private bool _isStaffGroup; //当前是否处于制作人员或声优分类组

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanViewRelatedGames))]
    private bool _isDeveloperGroup;

    public bool CanViewRelatedGames => IsStaffGroup || IsDeveloperGroup;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanToggleDescending))]
    private CategorySortKey _sortKey = CategorySortKey.Default;

    [ObservableProperty] private bool _isDescending;
    [ObservableProperty] private bool _hideEmptyCategories;

    public bool CanToggleDescending => SortKey != CategorySortKey.Default;
    public CategorySortKey DefaultSortKey => CategorySortKey.Default;
    public CategorySortKey NameSortKey => CategorySortKey.Name;
    public CategorySortKey GameCountSortKey => CategorySortKey.GameCount;
    public CategorySortKey LastPlayedSortKey => CategorySortKey.LastPlayed;

    public CategoryViewModel(ICategoryService categoryService, INavigationService navigationService,
        ILocalSettingsService localSettingsService, IFilterService filterService, IStaffService? staffService = null)
    {
        _categoryService = categoryService;
        _localSettingsService = localSettingsService;
        _navigationService = navigationService;
        _filterService = filterService;
        _staffService = staffService;
        Source = new AdvancedCollectionView(_sourceItems);
    }

    partial void OnSortKeyChanged(CategorySortKey value)
    {
        if (_suppressSettingSave) return;
        _ = _localSettingsService.SaveSettingAsync(KeyValues.CategorySortKey, value);
        if (SelectedCategoryGroup is not null)
            UpdateSourceFromSelectedGroup(SelectedCategoryGroup);
    }

    partial void OnIsDescendingChanged(bool value)
    {
        if (_suppressSettingSave) return;
        _ = _localSettingsService.SaveSettingAsync(KeyValues.CategorySortDescending, value);
        if (SelectedCategoryGroup is not null)
            UpdateSourceFromSelectedGroup(SelectedCategoryGroup);
    }

    partial void OnHideEmptyCategoriesChanged(bool value)
    {
        if (_suppressSettingSave) return;
        _ = _localSettingsService.SaveSettingAsync(KeyValues.CategoryHideEmpty, value);
        RefreshSourceFilter();
    }

    [RelayCommand]
    private void SetSortKey(CategorySortKey key) => SortKey = key;

    [RelayCommand]
    private void OnItemClick(Category category)
    {
        category.LastClicked = DateTime.Now;
        if (NavigationHelper.TryNavigateToCategoryDetail(_navigationService, category,
                SelectedCategoryGroup?.Type, _categoryService, _staffService))
            return;
        ViewRelatedGames(category);
    }

    [RelayCommand]
    private void ViewRelatedGames(Category category)
    {
        category.LastClicked = DateTime.Now;
        FilterBase filter = NavigationHelper.CreateCategoryNavigationFilter(
            category, SelectedCategoryGroup?.Type, _categoryService, _staffService);
        NavigationHelper.NavigateToHomePage(_navigationService, _filterService, [filter]);
    }
    
    [RelayCommand]
    private async Task CategoryNow()
    {
        var confirm = false;
        ContentDialog dialog = new()
        {
            XamlRoot = App.MainWindow!.Content.XamlRoot,
            RequestedTheme = App.MainWindow.Content is FrameworkElement element ? element.RequestedTheme : ElementTheme.Default,
            Title = "CategoryPage_CategoryNow_ConfirmTitle".GetLocalized(),
            Content = "CategoryPage_CategoryNow_ConfirmMsg".GetLocalized(),
            PrimaryButtonText = "Yes".GetLocalized(),
            SecondaryButtonText = "Cancel".GetLocalized(),
            PrimaryButtonCommand = new RelayCommand(() => confirm = true),
            DefaultButton = ContentDialogButton.Secondary,
            Width = 400 
        };
        await dialog.ShowAsync();

        if (!confirm) return;
        
        await _categoryService.UpdateAllGames();
        SelectCategoryGroup(await GetCategoryGroup());
    }

    public async void OnNavigatedTo(object parameter) => await OnNavigatedToAsync(parameter, NavigationMode.New);

    public async void OnNavigatedTo(object parameter, NavigationMode navigationMode) =>
        await OnNavigatedToAsync(parameter, navigationMode);

    internal async Task OnNavigatedToAsync(object parameter, NavigationMode navigationMode = NavigationMode.New)
    {
        _suppressSettingSave = true;
        try
        {
            SortKey = await _localSettingsService.ReadSettingAsync<CategorySortKey>(KeyValues.CategorySortKey);
            IsDescending = await _localSettingsService.ReadSettingAsync<bool>(KeyValues.CategorySortDescending);
            HideEmptyCategories = await _localSettingsService.ReadSettingAsync<bool>(KeyValues.CategoryHideEmpty);
        }
        finally
        {
            _suppressSettingSave = false;
        }

        Source.Filter = s =>
        {
            if (s is Category source)
            {
                if (HideEmptyCategories && source.GalgamesX.Count == 0)
                    return false;
                if (_compiledSearchQuery is { } query)
                    return source.ApplySearchKey(query);
                return SearchKey.IsNullOrEmpty() || source.ApplySearchKey(SearchKey);
            }

            return false;
        };

        _isSuppressingHistory = true;
        try
        {
            if (navigationMode != NavigationMode.Back)
                _groupHistory.Clear();

            CategoryGroups = await _categoryService.GetCategoryGroupsAsync();
            PruneGroupHistory();

            // 仅在首次进入或显式传参时更新分组，避免返回页面时重建集合导致滚动位置丢失；
            // 从子页面返回时保留用户在页面内切换后的分组与页内返回栈。
            if (parameter is CategoryGroup paramGroup &&
                (navigationMode != NavigationMode.Back || SelectedCategoryGroup is null ||
                 !CategoryGroups.Contains(SelectedCategoryGroup)))
            {
                if (SelectedCategoryGroup != paramGroup)
                    SelectedCategoryGroup = paramGroup;
                else
                    UpdateSourceFromSelectedGroup(paramGroup);
            }
            else if (SelectedCategoryGroup is null || !CategoryGroups.Contains(SelectedCategoryGroup))
            {
                SelectedCategoryGroup = await GetCategoryGroup();
            }
            else
            {
                UpdateSourceFromSelectedGroup(SelectedCategoryGroup);
            }
        }
        finally
        {
            _isSuppressingHistory = false;
        }

        CanGoBackChanged?.Invoke(this, EventArgs.Empty);
    }

    public bool TryGoBack()
    {
        while (_groupHistory.Count > 0)
        {
            CategoryGroup previous = _groupHistory.Pop();
            if (!CategoryGroups.Contains(previous) || ReferenceEquals(previous, SelectedCategoryGroup))
                continue;

            _isSuppressingHistory = true;
            try
            {
                SelectedCategoryGroup = previous;
            }
            finally
            {
                _isSuppressingHistory = false;
            }

            CanGoBackChanged?.Invoke(this, EventArgs.Empty);
            return true;
        }

        CanGoBackChanged?.Invoke(this, EventArgs.Empty);
        return false;
    }

    private void PruneGroupHistory(CategoryGroup? removedGroup = null)
    {
        if (_groupHistory.Count == 0) return;
        List<CategoryGroup> valid = _groupHistory
            .Reverse()
            .Where(g => !ReferenceEquals(g, removedGroup) && CategoryGroups.Contains(g))
            .ToList();
        _groupHistory.Clear();
        foreach (CategoryGroup group in valid)
            _groupHistory.Push(group);
    }

    /// <summary>
    /// 获取设置中要显示的分类组
    /// </summary>
    private async Task<CategoryGroup> GetCategoryGroup()
    {
        var groupStr = await _localSettingsService.ReadSettingAsync<string>(KeyValues.CategoryGroup);
        CategoryGroup? result = CategoryGroups.FirstOrDefault(c => c.Name == groupStr);
        if (result == null)
        {
            result = _categoryService.StatusGroup;
            await _localSettingsService.SaveSettingAsync(KeyValues.CategoryGroup, result.Name);
        }
        return result;
    }

    public void OnNavigatedFrom()
    {
    }

    [RelayCommand]
    private async Task DeleteCategory(Category category)
    {
        var delete = false;
        ContentDialog dialog = new()
        {
            XamlRoot = App.MainWindow!.Content.XamlRoot,
            RequestedTheme = App.MainWindow.Content is FrameworkElement element ? element.RequestedTheme : ElementTheme.Default,
            Title = "CategoryPage_DeleteCategory_Title".GetLocalized(),
            Content = "CategoryPage_DeleteCategory_Msg".GetLocalized(),
            PrimaryButtonText = "Yes".GetLocalized(),
            SecondaryButtonText = "Cancel".GetLocalized(),
            PrimaryButtonCommand = new RelayCommand(() => delete = true),
            DefaultButton = ContentDialogButton.Secondary
        };
        await dialog.ShowAsync();
        if (!delete) return;
        
        _categoryService.DeleteCategory(category);
        _sourceItems.Remove(category);
    }

    [RelayCommand]
    private async Task CombineCategory(Category source)
    {
        if (SelectedCategoryGroup == null) return;
        CombineCategoryDialog dialog = new(SelectedCategoryGroup, source);
        await dialog.ShowAsync();
        if (dialog.Target == null) return;
        _categoryService.Merge(dialog.Target, source);
        _sourceItems.Remove(source);
    }

    private class CombineCategoryDialog : ContentDialog
    {
        public Category? Target;
        public CombineCategoryDialog(CategoryGroup group, Category source)
        {
            XamlRoot = App.MainWindow!.Content.XamlRoot;
            Title = "CategoryPage_CombineCategory_Title".GetLocalized();

            StackPanel panel = new();
            panel.Children.Add(new TextBlock { Text = "CategoryPage_CombineCategory_Msg".GetLocalized() });
            ComboBox comboBox = new();
            List<Category> categories = new();
            group.Categories.ForEach(c => categories.Add(c));
            categories.Remove(source);
            comboBox.ItemsSource = categories;
            comboBox.HorizontalAlignment = HorizontalAlignment.Center;
            comboBox.Margin = new Thickness(0, 10, 0, 0);
            panel.Children.Add(comboBox);
            Content = panel;
            
            PrimaryButtonText = "Yes".GetLocalized();
            SecondaryButtonText = "Cancel".GetLocalized();
            PrimaryButtonCommand = new RelayCommand(() => Target = comboBox.SelectedItem as Category);
            SecondaryButtonCommand = new RelayCommand(() => Target = null);
            DefaultButton = ContentDialogButton.Secondary;
        }
    }

    [RelayCommand]
    private void EditCategory(Category category)
    {
        _navigationService.NavigateTo(typeof(CategorySettingViewModel).FullName!, category);
        // _categoryService.UpdateCategory(category);
    }

    /// <summary>
    /// 选择当前要展示的分类组（更新显示），并将当前选中的组保存到设置中
    /// </summary>
    /// <param name="group">分类组</param>
    [RelayCommand]
    private void SelectCategoryGroup(CategoryGroup group)
    {
        if (SelectedCategoryGroup != group)
            SelectedCategoryGroup = group;
        else
            UpdateSourceFromSelectedGroup(group);
    }

    [RelayCommand]
    private async Task AddCategory()
    {
        var name = string.Empty;
        ContentDialog dialog = new()
        {
            XamlRoot = App.MainWindow!.Content.XamlRoot,
            RequestedTheme = App.MainWindow.Content is FrameworkElement element ? element.RequestedTheme : ElementTheme.Default,
            Title = "CategoryPage_AddCategoryDialog_Title".GetLocalized(),
            PrimaryButtonText = "Yes".GetLocalized(),
            SecondaryButtonText = "Cancel".GetLocalized(),
            DefaultButton = ContentDialogButton.Primary,
            Content = new TextBox
            {
                Header = "CategoryPage_AddCategoryDialog_Msg".GetLocalized(),
                Text = name
            }
        };
        dialog.PrimaryButtonClick += (_, _) =>
        {
            if (SelectedCategoryGroup is null) return;
            name = (dialog.Content as TextBox)!.Text;
            Category category = new(name);
            _categoryService.AddCategoryToGroup(SelectedCategoryGroup, category);
            UpdateSourceFromSelectedGroup(SelectedCategoryGroup);
        };
        
        await dialog.ShowAsync();
    }

    [RelayCommand]
    private async Task AddCategoryGroup()
    {
        var name = string.Empty;
        ContentDialog dialog = new()
        {
            XamlRoot = App.MainWindow!.Content.XamlRoot,
            RequestedTheme = App.MainWindow.Content is FrameworkElement element ? element.RequestedTheme : ElementTheme.Default,
            Title = "CategoryPage_AddCategoryGroupDialog_Title".GetLocalized(),
            PrimaryButtonText = "Yes".GetLocalized(),
            SecondaryButtonText = "Cancel".GetLocalized(),
            DefaultButton = ContentDialogButton.Primary,
            Content = new TextBox
            {
                Header = "CategoryPage_AddCategoryGroupDialog_Msg".GetLocalized(),
                Text = name
            }
        };
        dialog.PrimaryButtonClick += async (_, _) =>
        {
            CategoryGroup? previousGroup = SelectedCategoryGroup;
            name = (dialog.Content as TextBox)!.Text;
            CategoryGroup group = _categoryService.AddCategoryGroup(name);
            _isSuppressingHistory = true;
            try
            {
                CategoryGroups = await _categoryService.GetCategoryGroupsAsync();
                SelectCategoryGroup(group);
            }
            finally
            {
                _isSuppressingHistory = false;
            }
            if (previousGroup is not null && !ReferenceEquals(previousGroup, group))
            {
                _groupHistory.Push(previousGroup);
                CanGoBackChanged?.Invoke(this, EventArgs.Empty);
            }
        };
        
        await dialog.ShowAsync();
    }

    [RelayCommand]
    private async Task DeleteCategoryGroup()
    {
        ContentDialog dialog = new()
        {
            XamlRoot = App.MainWindow!.Content.XamlRoot,
            RequestedTheme = App.MainWindow.Content is FrameworkElement element ? element.RequestedTheme : ElementTheme.Default,
            Title = "CategoryPage_DeleteCategoryGroupDialog_Title".GetLocalized(),
            Content = "CategoryPage_DeleteCategoryGroupDialog_Msg".GetLocalized(),
            PrimaryButtonText = "Yes".GetLocalized(),
            SecondaryButtonText = "Cancel".GetLocalized(),
            DefaultButton = ContentDialogButton.Secondary
        };
        dialog.PrimaryButtonClick += async (_, _) =>
        {
            if (SelectedCategoryGroup == null) return;
            CategoryGroup deleted = SelectedCategoryGroup;
            _categoryService.DeleteCategoryGroup(deleted);
            _isSuppressingHistory = true;
            try
            {
                CategoryGroups = await _categoryService.GetCategoryGroupsAsync();
                PruneGroupHistory(deleted);
                SelectCategoryGroup(_categoryService.StatusGroup);
            }
            finally
            {
                _isSuppressingHistory = false;
            }
            CanGoBackChanged?.Invoke(this, EventArgs.Empty);
        };
        
        await dialog.ShowAsync();
    }
    
    #region SERACH
    
    [ObservableProperty] private string _searchTitle = "Search".GetLocalized();
    [ObservableProperty] private string _searchKey = "";
    [ObservableProperty] private ObservableCollection<string> _searchSuggestions = [];
    
    [RelayCommand]
    private void Search(string searchKey)
    {
        SearchTitle = searchKey == string.Empty ? "Search".GetLocalized() : "Search".GetLocalized() + " ●";
        RefreshSourceFilter();
    }

    private void RefreshSourceFilter()
    {
        SearchTextCache.CompiledQuery? query = SearchKey.IsNullOrEmpty()
            ? null
            : SearchTextCache.Instance.CompileQuery(SearchKey);
        _compiledSearchQuery = query;
        try
        {
            Source.RefreshFilter();
        }
        finally
        {
            _compiledSearchQuery = null;
            query?.Dispose();
        }
    }

    #endregion

    public async Task<IEnumerable<string>?> GetSearchSuggestionsAsync(string key)
    {
        await Task.CompletedTask;
        if (SelectedCategoryGroup is null) return [];
        return from category in SelectedCategoryGroup.Categories
            where (!HideEmptyCategories || category.GalgamesX.Count > 0) && category.Name.ContainX(key)
            select category.Name;
    }
}
